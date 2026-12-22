import { useEffect, useMemo, useRef, useState } from 'react'
import { Select, Spin } from 'antd'
import { api, type Paged, type Params } from '../api/client'

type Row = { id: number; [k: string]: unknown }

export type EntitySelectProps = {
  /** List endpoint, e.g. "/masters/brands". Must support ?search=&pageSize= and GET /{id}. */
  url: string
  value?: number | number[] | null
  onChange?: (value: any, row?: any) => void
  labelOf?: (r: any) => string
  params?: Params
  multiple?: boolean
  placeholder?: string
  allowClear?: boolean
  disabled?: boolean
  style?: React.CSSProperties
  autoFocus?: boolean
  /** Set by a Form.Item so its label points at this field. */
  id?: string
}

export const defaultLabel = (r: any) => (r.code && r.name ? `${r.name} (${r.code})` : r.name ?? r.code ?? String(r.id))

/** Remote, searchable select for master records. Loads the label of the current value on its own. */
export function EntitySelect({ url, value, onChange, labelOf = defaultLabel, params, multiple, placeholder, allowClear = true, disabled, style, autoFocus, id }: EntitySelectProps) {
  const [rows, setRows] = useState<Row[]>([])
  const [loading, setLoading] = useState(false)
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)
  const paramsKey = JSON.stringify(params ?? {})

  const load = (search?: string) => {
    setLoading(true)
    api
      .get<Paged<Row>>(url, { search, pageSize: 30, active: true, ...params })
      .then((r) => setRows((prev) => merge(r.items, prev.filter((p) => ids(value).includes(p.id)))))
      .finally(() => setLoading(false))
  }

  useEffect(() => {
    load()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [url, paramsKey])

  // Make sure the selected value(s) have labels even when not in the first page.
  useEffect(() => {
    const missing = ids(value).filter((id) => !rows.some((r) => r.id === id))
    missing.forEach((id) =>
      api.get<Row>(`${url}/${id}`).then((r) => setRows((prev) => merge(prev, [r]))).catch(() => undefined),
    )
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [JSON.stringify(value)])

  const options = useMemo(() => rows.map((r) => ({ value: r.id, label: labelOf(r) })), [rows, labelOf])

  return (
    <Select
      id={id}
      showSearch={{ filterOption: false, onSearch: (s) => { clearTimeout(timer.current); timer.current = setTimeout(() => load(s), 250) } }}
      mode={multiple ? 'multiple' : undefined}
      value={value ?? undefined}
      onChange={(v) => onChange?.(v ?? null, rows.find((r) => r.id === v))}
      options={options}
      notFoundContent={loading ? <Spin size="small" /> : 'No matches'}
      placeholder={placeholder}
      allowClear={allowClear}
      disabled={disabled}
      style={{ width: '100%', ...style }}
      autoFocus={autoFocus}
    />
  )
}

const ids = (v: unknown): number[] => (Array.isArray(v) ? v : v ? [v as number] : [])
const merge = (a: Row[], b: Row[]) => {
  const map = new Map<number, Row>()
  ;[...a, ...b].forEach((r) => map.set(r.id, r))
  return [...map.values()]
}
