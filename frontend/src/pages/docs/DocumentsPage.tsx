import { useState } from 'react'
import { Button, Card, DatePicker, Flex, Input, Select, Table, Typography } from 'antd'
import { PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import type { Dayjs } from 'dayjs'
import { Navigate, useLocation, useNavigate, useParams, useSearchParams } from 'react-router'
import { api, type Paged } from '../../api/client'
import { useCan } from '../../auth/store'
import { StatusTag, type DocStatus } from '../../components/docs'
import { date, money } from '../../lib/format'
import { DocumentEditor } from './DocumentEditor'
import { docMeta, editorKey, isDocType, type DocType, type TradeListRow } from './docMeta'

/** /docs/:type (list) and /docs/:type/:id (editor; id "new", optionally ?from=<source id>). */
export function DocumentsPage() {
  const { type, id } = useParams()
  const [params] = useSearchParams()
  const { state } = useLocation()
  if (!isDocType(type)) return <Navigate to="/" replace />
  if (id) {
    const from = Number(params.get('from')) || undefined
    // A new document that has just been saved moves to its own address but keeps the same editor (see DocumentEditor's save),
    // so nothing typed while the address changes is lost.
    const key = (state as { editorKey?: string } | null)?.editorKey ?? editorKey(type, id, from)
    return <DocumentEditor key={key} type={type} id={id === 'new' ? 0 : Number(id)} fromId={from} />
  }
  return <DocumentList key={type} type={type} />
}

function DocumentList({ type }: { type: DocType }) {
  const meta = docMeta[type]
  const nav = useNavigate()
  const can = useCan()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState<DocStatus>()
  const [range, setRange] = useState<[Dayjs | null, Dayjs | null] | null>(null)

  const { data, isFetching } = useQuery({
    queryKey: ['docs', type, page, search, status, range?.[0]?.valueOf(), range?.[1]?.valueOf()],
    queryFn: () => api.get<Paged<TradeListRow>>('/docs', {
      type, channel: 'Wholesale', page, pageSize: 25, search, status,
      from: range?.[0]?.format('YYYY-MM-DD'), to: range?.[1]?.format('YYYY-MM-DD'),
    }),
  })

  return (
    <Card
      title={meta.plural}
      extra={can(meta.perms.edit) && <Button type="primary" icon={<PlusOutlined />} onClick={() => nav(`/docs/${type}/new`)}>New {meta.title.toLowerCase()}</Button>}
    >
      <Flex gap={8} wrap style={{ marginBottom: 12 }}>
        <Input.Search placeholder={`Search number, ${meta.purchase ? 'supplier' : 'customer'} or reference`} allowClear style={{ width: 320 }}
          onSearch={(s) => { setSearch(s); setPage(1) }} />
        <Select placeholder="Status" allowClear style={{ width: 140 }} value={status} onChange={(v) => { setStatus(v); setPage(1) }}
          options={['Draft', 'Posted', 'Cancelled'].map((s) => ({ value: s, label: s }))} />
        <DatePicker.RangePicker format="DD-MM-YYYY" value={range} onChange={(r) => { setRange(r); setPage(1) }} />
      </Flex>
      <Table<TradeListRow>
        size="small" rowKey="id" loading={isFetching} dataSource={data?.items} scroll={{ x: 'max-content' }} className="nowrap-table"
        onRow={(r) => ({ onClick: () => nav(`/docs/${type}/${r.id}`), style: { cursor: 'pointer' } })}
        pagination={{ current: page, pageSize: 25, total: data?.total, onChange: setPage, showSizeChanger: false, showTotal: (t) => `${t} documents` }}
        columns={[
          { title: 'Number', dataIndex: 'docNo', render: (n?: string) => n ?? <Typography.Text type="secondary">Draft</Typography.Text> },
          { title: 'Date', dataIndex: 'date', render: date, width: 110 },
          { title: meta.purchase ? 'Supplier' : 'Customer', dataIndex: 'partyName' },
          { title: meta.referenceLabel ?? 'Reference', dataIndex: 'reference' },
          { title: 'Items', dataIndex: 'lines', align: 'right', width: 70 },
          { title: 'Taxable', dataIndex: 'taxableAmount', align: 'right', render: money },
          { title: 'Total', dataIndex: 'netAmount', align: 'right', render: (v: number) => <b>{money(v)}</b> },
          ...(meta.dueDate ? [{ title: 'Due', dataIndex: 'dueDate', render: date, width: 110 }] : []),
          { title: 'Status', dataIndex: 'status', render: (s: DocStatus) => <StatusTag status={s} />, width: 100 },
        ]}
      />
    </Card>
  )
}
