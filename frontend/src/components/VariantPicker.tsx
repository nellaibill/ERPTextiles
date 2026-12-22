import { useEffect, useRef, useState } from 'react'
import { Select, Spin } from 'antd'
import { api } from '../api/client'
import { money, qty } from '../lib/format'

export type VariantInfo = {
  variantId: number
  itemId: number
  itemCode: string
  name: string
  sku: string
  barcode: string
  size?: string
  color?: string
  uom: string
  uomDecimals: number
  hsnCode: string
  taxGroupId: number
  kind: 'Piece' | 'Fabric'
  trackLots: boolean
  mrp: number
  salePrice: number
  wholesalePrice: number
  purchasePrice: number
  lotId?: number
  lotNo?: string
  shade?: string
  stock?: number
}

type Props = {
  value?: number
  onSelect: (v: VariantInfo) => void
  placeholder?: string
  locationId?: number
  style?: React.CSSProperties
  autoFocus?: boolean
  initialLabel?: string
}

/** Searches items by barcode, SKU or name. Shows stock when a location is given. */
export function VariantPicker({ value, onSelect, placeholder = 'Scan barcode or search item', locationId, style, autoFocus, initialLabel }: Props) {
  const [rows, setRows] = useState<VariantInfo[]>([])
  const [loading, setLoading] = useState(false)
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)

  const load = (search: string) => {
    setLoading(true)
    api
      .get<VariantInfo[]>(locationId ? '/inventory/search' : '/masters/variants', { search, pageSize: 25, locationId })
      .then(setRows)
      .finally(() => setLoading(false))
  }
  useEffect(() => load(''), [locationId]) // eslint-disable-line react-hooks/exhaustive-deps

  const options = rows.map((r) => ({
    value: r.variantId,
    label: (
      <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8 }}>
        <span>
          {r.name} <span style={{ color: '#999' }}>{r.sku}</span>
        </span>
        <span style={{ color: '#666' }}>
          ₹{money(r.salePrice)}
          {r.stock !== undefined && r.stock !== null ? ` · ${qty(r.stock)} ${r.uom}` : ''}
        </span>
      </div>
    ),
  }))
  if (value && initialLabel && !rows.some((r) => r.variantId === value)) options.unshift({ value, label: <span>{initialLabel}</span> })

  return (
    <Select
      showSearch={{ filterOption: false, onSearch: (s) => { clearTimeout(timer.current); timer.current = setTimeout(() => load(s), 200) } }}
      value={value}
      placeholder={placeholder}
      notFoundContent={loading ? <Spin size="small" /> : 'No items found'}
      options={options}
      onChange={(id) => {
        const r = rows.find((x) => x.variantId === id)
        if (r) onSelect(r)
      }}
      style={{ width: '100%', ...style }}
      autoFocus={autoFocus}
      popupMatchSelectWidth={520}
    />
  )
}
