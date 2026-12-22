import { useMemo, useState } from 'react'
import { App, Button, Card, Checkbox, DatePicker, Empty, Flex, Form, Select, Space, Table, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { FileExcelOutlined, PlayCircleOutlined, PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import dayjs, { type Dayjs } from 'dayjs'
import { useNavigate } from 'react-router'
import { api, type Params } from '../../api/client'
import { EntitySelect } from '../../components/EntitySelect'
import { errorText } from '../../components/forms'
import { PrintPortal } from '../../components/PrintPortal'
import { date, money, qty } from '../../lib/format'

export type ColType = 'Text' | 'Money' | 'Qty' | 'Int' | 'Date' | 'Percent'
export type ReportColumn = { key: string; title: string; type: ColType; total: boolean }
export type ReportParam = { name: string; label: string; type: string; required: boolean; default?: string; options?: { value: string; label: string }[] }
export type ReportInfo = { key: string; title: string; group: string; description: string; params: ReportParam[] }
export type ReportRow = Record<string, unknown> & { _key?: number; _style?: 'group' | 'total' | 'header' | 'muted'; _indent?: number; _doc?: { type: string; id: number } }
export type ReportResult = { title: string; subtitle?: string; columns: ReportColumn[]; rows: ReportRow[]; showTotals: boolean }

const entityUrl: Record<string, { url: string; params?: Params }> = {
  party: { url: '/masters/parties' },
  customer: { url: '/masters/parties', params: { type: 'Customer' } },
  supplier: { url: '/masters/parties', params: { type: 'Supplier' } },
  account: { url: '/accounts/ledgers', params: { type: 'NotParty' } },
  location: { url: '/masters/locations' },
  category: { url: '/masters/categories' },
  item: { url: '/masters/items' },
  agent: { url: '/masters/agents' },
  salesman: { url: '/masters/salesmen' },
  brand: { url: '/masters/brands' },
}

/** Start of the Indian financial year (1 April) that contains the given day. */
export const fyStart = (d: Dayjs = dayjs()) => (d.month() >= 3 ? d.year() : d.year() - 1) + '-04-01'

function initialValue(p: ReportParam): unknown {
  if (p.type === 'bool') return p.default === 'true'
  if (p.type === 'select') return p.default ?? p.options?.[0]?.value
  if (!['date', 'from', 'to'].includes(p.type)) return undefined
  if (p.default === 'lastMonthEnd') return dayjs().subtract(1, 'month').endOf('month')
  if (p.default === 'today' || p.type === 'date' || p.type === 'to') return dayjs()
  if (p.default === 'month') return dayjs().startOf('month')
  if (p.default === 'lastMonth') return dayjs().subtract(1, 'month').startOf('month')
  return dayjs(fyStart())
}

function toQuery(values: Record<string, unknown>): Params {
  const q: Params = {}
  for (const [k, v] of Object.entries(values)) {
    if (v === undefined || v === null || v === '') continue
    q[k] = dayjs.isDayjs(v) ? v.format('YYYY-MM-DD') : (v as string | number | boolean)
  }
  return q
}

export function formatCell(type: ColType, v: unknown) {
  if (v === null || v === undefined || v === '') return ''
  if (typeof v === 'string' && type !== 'Date') return v
  switch (type) {
    case 'Money': return money(Number(v))
    case 'Qty': return qty(Number(v))
    case 'Int': return String(v)
    case 'Percent': return `${Number(v).toFixed(2)}%`
    case 'Date': return date(String(v))
    default: return String(v)
  }
}

const docPath = (d: { type: string; id: number }) => (d.type === 'Voucher' ? `/accounts/vouchers?id=${d.id}` : `/docs/${d.type}/${d.id}`)

/**
 * Runs one server report: asks for its parameters, shows the result as a table, and offers Excel and print.
 * The report list (and each report's parameters) comes from GET /reports.
 */
export function ReportView({ reportKey, initial, autoRun }: { reportKey: string; initial?: Record<string, unknown>; autoRun?: boolean }) {
  const { message } = App.useApp()
  const nav = useNavigate()
  const [form] = Form.useForm()
  const [query, setQuery] = useState<Params | null>(null)
  const [printing, setPrinting] = useState(false)
  const [downloading, setDownloading] = useState(false)

  const { data: reports } = useQuery({ queryKey: ['reports'], queryFn: () => api.get<ReportInfo[]>('/reports'), staleTime: 10 * 60_000 })
  const info = reports?.find((r) => r.key === reportKey)

  const initialValues = useMemo(() => {
    if (!info) return undefined
    const v: Record<string, unknown> = Object.fromEntries(info.params.map((p) => [p.name, initialValue(p)]))
    const merged = { ...v, ...initial }
    if (autoRun && query === null) queueMicrotask(() => setQuery(toQuery(merged)))
    return merged
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [info])

  const { data, isFetching, error } = useQuery({
    queryKey: ['report', reportKey, query],
    queryFn: () => api.get<ReportResult>(`/reports/${reportKey}`, query ?? {}),
    enabled: query !== null,
  })

  const run = async () => setQuery(toQuery(await form.validateFields()))

  const excel = async () => {
    setDownloading(true)
    try {
      await api.download(`/reports/${reportKey}/excel`, `${info?.title ?? reportKey}.xlsx`, toQuery(form.getFieldsValue()))
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setDownloading(false)
    }
  }

  const print = () => {
    setPrinting(true)
    setTimeout(() => {
      window.print()
      setPrinting(false)
    }, 100)
  }

  const columns: ColumnsType<ReportRow> = (data?.columns ?? []).map((c, i) => ({
    key: c.key,
    title: c.title,
    dataIndex: c.key,
    align: c.type === 'Text' || c.type === 'Date' ? 'left' : 'right',
    width: c.type === 'Date' ? 105 : undefined,
    render: (v: unknown, r: ReportRow) => {
      const text = formatCell(c.type, v)
      const indent = i === 0 && r._indent ? { paddingLeft: r._indent * 18 } : undefined
      const content = r._doc && c.key === 'docNo' ? <a onClick={() => nav(docPath(r._doc!))}>{text}</a> : text
      return <span style={indent}>{content}</span>
    },
  }))

  const keyedRows = useMemo(() => (data?.rows ?? []).map((r, i) => ({ ...r, _key: i })), [data])

  const totals = useMemo(() => {
    if (!data?.showTotals || !data.columns.some((c) => c.total) || data.rows.length === 0) return null
    const plain = data.rows.filter((r) => !r._style || r._style === 'muted')
    return Object.fromEntries(data.columns.filter((c) => c.total).map((c) => [c.key, plain.reduce((s, r) => s + (Number(r[c.key]) || 0), 0)]))
  }, [data])

  if (reports && !info) return <Card><Empty description="This report is not available to you." /></Card>

  return (
    <Card title={info?.title ?? 'Report'} loading={!info}>
      {info && (
        <>
          <Typography.Paragraph type="secondary" style={{ marginTop: -8 }}>{info.description}</Typography.Paragraph>
          <Form form={form} layout="inline" initialValues={initialValues} onFinish={run} style={{ rowGap: 8, marginBottom: 12 }}>
            {info.params.map((p) => (
              <Form.Item key={p.name} name={p.name} label={p.label} valuePropName={p.type === 'bool' ? 'checked' : 'value'}
                rules={p.required ? [{ required: true, message: `Choose ${p.label.toLowerCase()}` }] : undefined}>
                {['date', 'from', 'to'].includes(p.type) ? <DatePicker format="DD-MM-YYYY" allowClear={false} style={{ width: 140 }} />
                  : p.type === 'select' ? <Select options={p.options} style={{ minWidth: 160 }} />
                  : p.type === 'bool' ? <Checkbox />
                  : entityUrl[p.type] ? <EntitySelect url={entityUrl[p.type].url} params={entityUrl[p.type].params} style={{ width: 240 }} placeholder={p.label} />
                  : null}
              </Form.Item>
            ))}
            <Space>
              <Button type="primary" htmlType="submit" icon={<PlayCircleOutlined />} loading={isFetching}>Show</Button>
              <Button icon={<FileExcelOutlined />} onClick={excel} loading={downloading} disabled={!data}>Excel</Button>
              <Button icon={<PrinterOutlined />} onClick={print} disabled={!data}>Print</Button>
            </Space>
          </Form>
          {error && <Typography.Text type="danger">{errorText(error)}</Typography.Text>}
          {data && (
            <>
              <Flex justify="space-between" style={{ marginBottom: 6 }}>
                <Typography.Text strong>{data.subtitle}</Typography.Text>
                <Typography.Text type="secondary">{data.rows.filter((r) => !r._style).length} rows</Typography.Text>
              </Flex>
              <Table<ReportRow>
                className="report-table" size="small" bordered columns={columns} dataSource={keyedRows} rowKey="_key"
                pagination={data.rows.length > 200 ? { pageSize: 200, showSizeChanger: false } : false}
                scroll={{ x: 'max-content' }}
                rowClassName={(r) => (r._style ? `rpt-${r._style}` : '')}
                summary={() => totals && (
                  <Table.Summary fixed>
                    <Table.Summary.Row className="rpt-total">
                      {data.columns.map((c, i) => (
                        <Table.Summary.Cell key={c.key} index={i} align={c.type === 'Text' || c.type === 'Date' ? 'left' : 'right'}>
                          {i === 0 ? 'Total' : c.key in totals ? formatCell(c.type, totals[c.key]) : ''}
                        </Table.Summary.Cell>
                      ))}
                    </Table.Summary.Row>
                  </Table.Summary>
                )}
              />
            </>
          )}
          {printing && data && <ReportPrint result={data} totals={totals} />}
        </>
      )}
    </Card>
  )
}

function ReportPrint({ result, totals }: { result: ReportResult; totals: Record<string, number> | null }) {
  const right = (c: ReportColumn) => c.type !== 'Text' && c.type !== 'Date'
  return (
    <PrintPortal page={result.columns.length > 7 ? 'A4 landscape' : 'A4'}>
      <div className="inv a4 report-print">
        <h3 style={{ margin: 0 }}>{result.title}</h3>
        {result.subtitle && <div style={{ marginBottom: 8 }}>{result.subtitle}</div>}
        <table>
          <thead>
            <tr>{result.columns.map((c) => <th key={c.key} className={right(c) ? 'r' : ''}>{c.title}</th>)}</tr>
          </thead>
          <tbody>
            {result.rows.map((r, i) => (
              <tr key={i} className={r._style ? `rpt-${r._style}` : ''}>
                {result.columns.map((c, j) => (
                  <td key={c.key} className={right(c) ? 'r' : ''} style={j === 0 && r._indent ? { paddingLeft: 6 + r._indent * 12 } : undefined}>
                    {formatCell(c.type, r[c.key])}
                  </td>
                ))}
              </tr>
            ))}
            {totals && (
              <tr className="rpt-total">
                {result.columns.map((c, i) => <td key={c.key} className={right(c) ? 'r' : ''}>{i === 0 ? 'Total' : c.key in totals ? formatCell(c.type, totals[c.key]) : ''}</td>)}
              </tr>
            )}
          </tbody>
        </table>
      </div>
    </PrintPortal>
  )
}
