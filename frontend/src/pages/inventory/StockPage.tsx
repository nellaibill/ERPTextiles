import { useState } from 'react'
import { Card, DatePicker, Drawer, Flex, Input, Switch, Table, Tag, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import dayjs, { type Dayjs } from 'dayjs'
import { api, type Paged } from '../../api/client'
import { EntitySelect } from '../../components/EntitySelect'
import { date, money, qty } from '../../lib/format'

type StockRow = {
  variantId: number; itemCode: string; name: string; sku: string; barcode: string; category: string; uom: string; locationId: number
  location: string; lotId?: number; lotNo?: string; shade?: string; lotBarcode?: string; quantity: number; cost: number; value: number
  salePrice: number; reorderLevel: number
}
type LedgerRow = { date: string; docType: string; docNo: string; location: string; lotNo?: string; qtyIn: number; qtyOut: number; balance: number; rate: number; isReversal: boolean }

export const docTypeLabel = (t: string) =>
  ({
    StockOpening: 'Opening stock', StockAdjustment: 'Adjustment', StockTransfer: 'Transfer', StockStockCount: 'Stock count',
    GoodsReceipt: 'Goods receipt', PurchaseInvoice: 'Purchase invoice', PurchaseReturn: 'Purchase return',
    DeliveryChallan: 'Delivery challan', SalesInvoice: 'Sales invoice', SalesReturn: 'Sales return', Opening: 'Opening balance',
  })[t] ?? t

export function StockPage() {
  const [locationId, setLocationId] = useState<number | null>(null)
  const [categoryId, setCategoryId] = useState<number | null>(null)
  const [search, setSearch] = useState('')
  const [inStockOnly, setInStockOnly] = useState(true)
  const [belowReorder, setBelowReorder] = useState(false)
  const [page, setPage] = useState(1)
  const [ledgerFor, setLedgerFor] = useState<StockRow>()

  const params = { locationId, categoryId, search, inStockOnly, belowReorder, page, pageSize: 50 }
  const { data, isFetching } = useQuery({ queryKey: ['stock', params], queryFn: () => api.get<Paged<StockRow>>('/inventory/stock', params) })
  const pageValue = (data?.items ?? []).reduce((s, r) => s + r.value, 0)

  return (
    <Card title="Stock enquiry">
      <Flex gap={8} wrap style={{ marginBottom: 12 }}>
        <Input.Search placeholder="Scan barcode or search item" allowClear style={{ width: 280 }} onSearch={(s) => { setSearch(s); setPage(1) }} />
        <EntitySelect url="/masters/locations" value={locationId} onChange={(v) => { setLocationId(v); setPage(1) }} placeholder="All locations" style={{ width: 180 }} />
        <EntitySelect url="/masters/categories" value={categoryId} onChange={(v) => { setCategoryId(v); setPage(1) }} placeholder="All categories" style={{ width: 200 }} />
        <span><Switch size="small" checked={inStockOnly} onChange={setInStockOnly} /> In stock only</span>
        <span><Switch size="small" checked={belowReorder} onChange={setBelowReorder} /> At or below reorder level</span>
      </Flex>
      <Table<StockRow>
        size="small"
        rowKey={(r) => `${r.variantId}-${r.locationId}-${r.lotId ?? 0}`}
        loading={isFetching}
        dataSource={data?.items}
        onRow={(r) => ({ onClick: () => setLedgerFor(r), style: { cursor: 'pointer' } })}
        pagination={{ current: page, pageSize: 50, total: data?.total, onChange: setPage, showSizeChanger: false, showTotal: (t) => `${t} rows` }}
        columns={[
          { title: 'Item', dataIndex: 'name', render: (n: string, r) => <>{n} <Typography.Text type="secondary" style={{ fontSize: 12 }}>{r.sku}</Typography.Text></> },
          { title: 'Category', dataIndex: 'category' },
          { title: 'Location', dataIndex: 'location' },
          { title: 'Roll / lot', render: (_, r) => r.lotNo && <Tag>{r.lotNo}{r.shade ? ` · ${r.shade}` : ''}</Tag> },
          {
            title: 'Stock', dataIndex: 'quantity', align: 'right',
            render: (q: number, r) => <span style={{ color: q < 0 ? '#cf1322' : r.reorderLevel > 0 && q <= r.reorderLevel ? '#d46b08' : undefined }}>{qty(q)} {r.uom}</span>,
          },
          { title: 'Avg cost', dataIndex: 'cost', align: 'right', render: money },
          { title: 'Value', dataIndex: 'value', align: 'right', render: money },
          { title: 'Sale price', dataIndex: 'salePrice', align: 'right', render: money },
        ]}
        summary={() => (
          <Table.Summary.Row>
            <Table.Summary.Cell index={0} colSpan={6}>Value of rows on this page</Table.Summary.Cell>
            <Table.Summary.Cell index={6} align="right"><b>{money(pageValue)}</b></Table.Summary.Cell>
            <Table.Summary.Cell index={7} />
          </Table.Summary.Row>
        )}
      />
      <Drawer title={ledgerFor ? `Stock ledger: ${ledgerFor.name}` : ''} size={820} open={!!ledgerFor} onClose={() => setLedgerFor(undefined)} destroyOnHidden>
        {ledgerFor && <StockLedger variantId={ledgerFor.variantId} locationId={locationId ?? undefined} uom={ledgerFor.uom} />}
      </Drawer>
    </Card>
  )
}

function StockLedger({ variantId, locationId, uom }: { variantId: number; locationId?: number; uom: string }) {
  const [range, setRange] = useState<[Dayjs, Dayjs]>([dayjs().startOf('month').subtract(2, 'month'), dayjs()])
  const params = { variantId, locationId, from: range[0].format('YYYY-MM-DD'), to: range[1].format('YYYY-MM-DD') }
  const { data, isFetching } = useQuery({ queryKey: ['ledger', params], queryFn: () => api.get<LedgerRow[]>('/inventory/ledger', params) })
  return (
    <>
      <DatePicker.RangePicker value={range} format="DD-MM-YYYY" allowClear={false} onChange={(v) => v && setRange([v[0]!, v[1]!])} style={{ marginBottom: 12 }} />
      <Table<LedgerRow & { rowNo: number }>
        size="small"
        rowKey="rowNo"
        loading={isFetching}
        dataSource={data?.map((r, i) => ({ ...r, rowNo: i }))}
        pagination={false}
        columns={[
          { title: 'Date', dataIndex: 'date', render: date, width: 100 },
          { title: 'Document', render: (_, r) => <>{docTypeLabel(r.docType)} {r.docNo}{r.isReversal && <Tag color="red" style={{ marginLeft: 4 }}>Cancelled</Tag>}</> },
          { title: 'Location', dataIndex: 'location' },
          { title: 'Lot', dataIndex: 'lotNo' },
          { title: 'In', dataIndex: 'qtyIn', align: 'right', render: (v: number) => (v ? qty(v) : '') },
          { title: 'Out', dataIndex: 'qtyOut', align: 'right', render: (v: number) => (v ? qty(v) : '') },
          { title: `Balance (${uom})`, dataIndex: 'balance', align: 'right', render: (v: number) => <b>{qty(v)}</b> },
        ]}
      />
    </>
  )
}
