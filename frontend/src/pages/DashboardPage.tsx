import { useState } from 'react'
import { Alert, Button, Card, Col, Empty, Flex, Row, Segmented, Space, Table, Tag, Typography } from 'antd'
import { ReloadOutlined, WarningFilled } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import dayjs from 'dayjs'
import { Link, useNavigate } from 'react-router'
import { api } from '../api/client'
import { P, useAuth, useCan } from '../auth/store'
import { change, inrCompact, Legend, RankedBars, StackedColumns, StatTile, viz, type Series } from '../components/charts'
import { money, qty } from '../lib/format'
import { DaySummaryButton } from './DaySummary'
import { GettingStarted } from './GettingStarted'
import { BackupStatusCard } from './BackupStatusCard'
import { useFeature } from '../licence'

type NameAmount = { name: string; amount: number; qty: number; count: number }
type Dashboard = {
  kpis?: {
    todaySales: number; todayBills: number; todayCounter: number; todayWholesale: number; todayReturns: number
    yesterdaySales: number; monthSales: number; lastMonthSameDaySales: number; monthTaxable: number; monthMargin: number
  }
  trend?: { date: string; counter: number; wholesale: number }[]
  collections?: NameAmount[]
  counters?: NameAmount[]
  topItems?: NameAmount[]
  topCategories?: NameAmount[]
  lowStock?: { code: string; item: string; stock: number; reorder: number; uom: string }[]
  lowStockCount: number
  outstanding?: { receivable: number; receivableOverdue: number; payable: number; cash: number; bank: number }
}

const trendSeries: Series[] = [
  { name: 'Counter', color: viz.series[0] },
  { name: 'Wholesale', color: viz.series[1] },
]
const rupee = (v: number) => `₹${money(v)}`

export function DashboardPage() {
  const user = useAuth((s) => s.user)
  const can = useCan()
  const has = useFeature()
  const nav = useNavigate()
  const [trendView, setTrendView] = useState<'Chart' | 'Table'>('Chart')
  const { data, isFetching, refetch, dataUpdatedAt } = useQuery({
    queryKey: ['dashboard'],
    queryFn: () => api.get<Dashboard>('/dashboard'),
    refetchInterval: 60_000,
    placeholderData: (prev) => prev,
  })
  const k = data?.kpis
  const o = data?.outstanding
  const nothing = data && !k && !o && !data.lowStock

  return (
    <div style={{ opacity: isFetching && data ? 0.7 : 1, transition: 'opacity .2s' }}>
      <Flex justify="space-between" align="center" wrap gap={8} style={{ marginBottom: 16 }}>
        <div>
          <Typography.Title level={4} style={{ margin: 0 }}>Welcome, {user?.fullName}</Typography.Title>
          <Typography.Text type="secondary">{dayjs().format('dddd, D MMMM YYYY')}</Typography.Text>
        </div>
        <Space wrap>
          {can(P.PosBill) && <Button onClick={() => nav('/pos')}>Counter billing</Button>}
          {can(P.SalesEdit) && <Button onClick={() => nav('/docs/SalesInvoice/new')}>New invoice</Button>}
          {/* Goods receipts are in the Gold plan; Silver shops bring stock in with a purchase invoice. */}
          {can(P.PurchaseEdit) && (has('purchase-orders')
            ? <Button onClick={() => nav('/docs/GoodsReceipt/new')}>Receive goods</Button>
            : <Button onClick={() => nav('/docs/PurchaseInvoice/new')}>New purchase</Button>)}
          {can(P.AccountsPost) && <Button onClick={() => nav('/accounts/vouchers')}>Receipt / payment</Button>}
          {can(P.ReportsView) && <DaySummaryButton />}
          <Button icon={<ReloadOutlined spin={isFetching} />} onClick={() => refetch()} aria-label="Refresh"
            title={dataUpdatedAt ? `Updated ${dayjs(dataUpdatedAt).format('hh:mm A')}` : undefined} />
        </Space>
      </Flex>

      <BackupStatusCard />
      <GettingStarted fallback={<SetupReminder />} />

      {nothing && <Card><Empty description="Nothing to show for your role yet." /></Card>}

      {k && (
        <Row gutter={[16, 16]}>
          <Col xs={24} lg={8}>
            <Card style={{ height: '100%' }}>
              <div className="stat-label">Sales today</div>
              <div className="hero-figure">{inrCompact(k.todaySales)}</div>
              <div className="stat-note">
                {k.todayBills} bills · counter {rupee(k.todayCounter)} · wholesale {rupee(k.todayWholesale)}
                {k.todayReturns > 0 && <> · returns {rupee(k.todayReturns)}</>}
              </div>
              {(() => {
                const d = change(k.todaySales, k.yesterdaySales, 'yesterday')
                return d && <div className="stat-delta" style={{ color: d.good ? viz.good : viz.critical }}>{d.up ? '▲' : '▼'} {d.text}</div>
              })()}
            </Card>
          </Col>
          <Col xs={24} lg={16}>
            <Card style={{ height: '100%' }}>
              <div className="stat-grid">
                <StatTile label="Sales this month" value={inrCompact(k.monthSales)}
                  delta={change(k.monthSales, k.lastMonthSameDaySales, 'same days last month')} />
                <StatTile label="Gross margin this month" value={inrCompact(k.monthMargin)}
                  note={k.monthTaxable ? `${((k.monthMargin / k.monthTaxable) * 100).toFixed(1)}% of sales before GST` : undefined} />
                {o && (
                  <StatTile label="Customers owe you" value={inrCompact(o.receivable)}
                    note={o.receivableOverdue > 0
                      ? <span style={{ color: viz.ink }}><WarningFilled style={{ color: '#fbb315' }} /> Overdue {rupee(o.receivableOverdue)}</span>
                      : 'Nothing overdue'} />
                )}
                {o && <StatTile label="Cash and bank" value={inrCompact(o.cash + o.bank)} note={`Cash ${rupee(o.cash)} · bank ${rupee(o.bank)}`} />}
              </div>
            </Card>
          </Col>

          <Col xs={24} xl={16}>
            <Card
              title="Sales, last 30 days"
              extra={<Segmented size="small" value={trendView} onChange={(v) => setTrendView(v as 'Chart' | 'Table')} options={['Chart', 'Table']} />}
            >
              {trendView === 'Chart' ? (
                <>
                  <Flex justify="space-between" style={{ marginBottom: 8 }}>
                    <Legend series={trendSeries} />
                    <Typography.Text type="secondary" style={{ fontSize: 12 }}>Net of returns, incl. GST</Typography.Text>
                  </Flex>
                  <StackedColumns
                    ariaLabel="Daily sales for the last 30 days, counter and wholesale. Use the arrow keys to read each day."
                    series={trendSeries} format={rupee}
                    points={(data?.trend ?? []).map((p) => ({
                      key: p.date, label: dayjs(p.date).format('D MMM'), longLabel: dayjs(p.date).format('ddd, D MMM'), values: [p.counter, p.wholesale],
                    }))}
                  />
                </>
              ) : (
                <Table size="small" rowKey="date" pagination={false} scroll={{ y: 260 }}
                  dataSource={[...(data?.trend ?? [])].reverse()}
                  columns={[
                    { title: 'Date', dataIndex: 'date', render: (d: string) => dayjs(d).format('ddd, DD-MM-YYYY') },
                    { title: 'Counter', dataIndex: 'counter', align: 'right', render: money },
                    { title: 'Wholesale', dataIndex: 'wholesale', align: 'right', render: money },
                    { title: 'Total', align: 'right', render: (_, r) => <b>{money(r.counter + r.wholesale)}</b> },
                  ]}
                />
              )}
            </Card>
          </Col>

          <Col xs={24} xl={8}>
            <Card title="Counter collection today" extra={<Link to="/reports/daily-sales">Daily report</Link>} style={{ height: '100%' }}>
              {data?.collections?.length ? (
                <RankedBars format={rupee}
                  rows={[...data.collections].sort((a, b) => b.amount - a.amount).map((c) => ({ key: c.name, name: c.name, value: c.amount }))} />
              ) : <Typography.Text type="secondary">No counter bills yet today.</Typography.Text>}
              {!!data?.counters?.length && (
                <Table size="small" rowKey="name" pagination={false} style={{ marginTop: 16 }} dataSource={data.counters}
                  columns={[
                    { title: 'Counter', dataIndex: 'name' },
                    { title: 'Bills', dataIndex: 'count', align: 'right' },
                    { title: 'Amount', dataIndex: 'amount', align: 'right', render: money },
                  ]}
                />
              )}
            </Card>
          </Col>

          <Col xs={24} lg={12}>
            <Card title="Top items, last 30 days" extra={<Link to="/reports/sales-analysis">Sales analysis</Link>} style={{ height: '100%' }}>
              {data?.topItems?.length
                ? <RankedBars format={inrCompact}
                    rows={data.topItems.map((t) => ({ key: t.name, name: t.name, value: t.amount, note: `Qty ${qty(t.qty)} · taxable value` }))} />
                : <Typography.Text type="secondary">No sales in the last 30 days.</Typography.Text>}
              {!!data?.topCategories?.length && (
                <>
                  <Typography.Text type="secondary" style={{ display: 'block', margin: '16px 0 6px', fontSize: 12 }}>By category</Typography.Text>
                  <RankedBars format={inrCompact} rows={data.topCategories.map((t) => ({ key: t.name, name: t.name, value: t.amount }))} />
                </>
              )}
            </Card>
          </Col>
          {data?.lowStock && <Col xs={24} lg={12}><LowStockCard data={data} /></Col>}
          {o && (
            <Col xs={24} lg={12}>
              <Card title="Outstanding" style={{ height: '100%' }}>
                <div className="stat-grid two">
                  <StatTile label="Receivable from customers" value={rupee(o.receivable)} note={<Link to="/reports/receivables">Aging by customer</Link>} />
                  <StatTile label="Payable to suppliers" value={rupee(o.payable)} note={<Link to="/reports/payables">Aging by supplier</Link>} />
                </div>
              </Card>
            </Col>
          )}
        </Row>
      )}
      {!k && data?.lowStock && <Row gutter={16}><Col xs={24} lg={12}><LowStockCard data={data} /></Col></Row>}
    </div>
  )
}

function LowStockCard({ data }: { data: Dashboard }) {
  return (
    <Card title="Low stock" extra={<Link to="/reports/low-stock">{data.lowStockCount > 8 ? `All ${data.lowStockCount}` : 'Report'}</Link>} style={{ height: '100%' }}>
      {data.lowStock!.length === 0 ? (
        <Typography.Text type="secondary">No item is below its reorder level. Set reorder levels on items to get alerts here.</Typography.Text>
      ) : (
        <Table size="small" rowKey="code" pagination={false} dataSource={data.lowStock}
          columns={[
            { title: 'Item', dataIndex: 'item' },
            { title: 'Stock', align: 'right', render: (_, r) => `${qty(r.stock)} ${r.uom}` },
            { title: 'Reorder at', dataIndex: 'reorder', align: 'right', render: qty },
            {
              title: '', width: 120, render: (_, r) => r.stock <= 0
                ? <Tag icon={<WarningFilled />} color="red">Out of stock</Tag>
                : <Tag icon={<WarningFilled />} color="orange">Reorder</Tag>,
            },
          ]}
        />
      )}
    </Card>
  )
}

/**
 * A new install starts with a placeholder company ("My Textiles", no GSTIN, no state), and bills refuse to post until
 * the GSTIN or state is set. Say so on the first screen, not after the first bill has been typed in.
 */
function SetupReminder() {
  const can = useCan()
  const nav = useNavigate()
  const { data: c } = useQuery({
    queryKey: ['company'],
    queryFn: () => api.get<{ name: string; gstin?: string; stateCode?: string; address?: string }>('/admin/company'),
    staleTime: 300_000,
  })
  if (!c) return null
  const blocksBills = !c.gstin && !c.stateCode
  const missing = [
    (!c.name || c.name.trim() === 'My Textiles') && "the shop's name",
    blocksBills && 'the GSTIN (or the state, if the shop is not GST-registered)',
    !c.address && 'the address',
  ].filter(Boolean) as string[]
  if (missing.length === 0) return null
  const blockNote = blocksBills ? ' Bills cannot be posted until then.' : ''
  const list = missing.join(', ')
  return (
    <Alert
      type="warning"
      showIcon
      style={{ marginBottom: 16 }}
      title={blocksBills ? 'Finish setting up the shop before the first bill' : 'Finish setting up the shop'}
      description={
        can(P.AdminSettings)
          ? `Bills print these. Still to fill in: ${list}.${blockNote}`
          : `Ask the owner to fill in ${list} in Administration → Company & settings.${blockNote}`
      }
      action={can(P.AdminSettings) && <Button type="primary" onClick={() => nav('/admin/company')}>Open company settings</Button>}
    />
  )
}
