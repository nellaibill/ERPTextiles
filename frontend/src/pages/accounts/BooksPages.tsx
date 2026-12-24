import { useState } from 'react'
import { Alert, App, Button, Card, Col, DatePicker, Descriptions, Empty, Flex, InputNumber, Row, Select, Space, Table, Tabs, Tag, Tooltip, Typography } from 'antd'
import { CheckOutlined, UndoOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import dayjs, { type Dayjs } from 'dayjs'
import { Link, useSearchParams } from 'react-router'
import { api, type Paged } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { EntitySelect } from '../../components/EntitySelect'
import { errorText } from '../../components/forms'
import { date, money, rupees } from '../../lib/format'

// ---------------------------------------------------------------- bank reconciliation

type RecoRow = {
  entryId: number; date: string; docNo: string; sourceType: string; sourceId: number; party?: string | null; reference?: string | null
  narration?: string | null; deposit: number; withdrawal: number; clearedOn?: string | null
}
type Reco = {
  accountId: number; accountName: string; asOf: string; bookBalance: number; depositsNotCleared: number; paymentsNotCleared: number
  bankBalance: number; pending: RecoRow[]; recentlyCleared: RecoRow[]
}

/** Opens the voucher or bill an entry came from. */
function SourceLink({ r }: { r: RecoRow }) {
  if (r.sourceType === 'Voucher') return <Link to={`/accounts/vouchers?id=${r.sourceId}`}>{r.docNo}</Link>
  if (r.sourceType === 'PosCash') return <>{r.docNo}</>
  return <Link to={`/docs/${r.sourceType}/${r.sourceId}`}>{r.docNo}</Link>
}

/** A bank balance: a credit balance is an overdraft. */
const balance = (v: number) => (v < 0 ? `${rupees(-v)} Cr (overdrawn)` : rupees(v))

const amountCols = [
  { title: 'Deposit', dataIndex: 'deposit', align: 'right' as const, width: 120, render: (v: number) => (v ? money(v) : '') },
  { title: 'Withdrawal', dataIndex: 'withdrawal', align: 'right' as const, width: 120, render: (v: number) => (v ? money(v) : '') },
]

/**
 * Tick off the entries the bank statement shows. What is left explains why the books and the statement differ:
 * cheques deposited but not yet credited, and cheques issued but not yet presented.
 */
export function BankRecoPage() {
  const { message } = App.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const [params, setParams] = useSearchParams()
  const accountId = Number(params.get('accountId')) || undefined
  const [asOf, setAsOf] = useState<Dayjs>(dayjs())
  const [selected, setSelected] = useState<number[]>([])
  const [bankDate, setBankDate] = useState<Dayjs>(dayjs())
  const [statement, setStatement] = useState<number | null>(null)
  const [busy, setBusy] = useState(false)

  // With one bank account there is nothing to choose: open it straight away.
  useQuery({
    queryKey: ['bank-accounts'], enabled: !accountId,
    queryFn: async () => {
      const r = await api.get<Paged<{ id: number }>>('/accounts/ledgers', { type: 'Bank', active: true, pageSize: 2 })
      if (r.items.length === 1) setParams({ accountId: String(r.items[0].id) }, { replace: true })
      return r.items.length
    },
  })
  const key = ['bank-reco', accountId, asOf.format('YYYY-MM-DD')]
  const { data: reco, isFetching, error } = useQuery({
    queryKey: key, enabled: !!accountId,
    queryFn: () => api.get<Reco>('/accounts/bank-reco', { accountId, asOf: asOf.format('YYYY-MM-DD') }),
  })

  const mark = async (entries: { entryId: number; clearedOn: string | null }[], done: string) => {
    setBusy(true)
    try {
      await api.post('/accounts/bank-reco', { accountId, entries })
      message.success(done)
      setSelected([])
      qc.invalidateQueries({ queryKey: ['bank-reco'] })
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setBusy(false)
    }
  }
  const difference = reco && statement !== null ? Math.round((statement - reco.bankBalance) * 100) / 100 : null

  return (
    <Card title="Bank reconciliation" extra={
      <Space wrap>
        <EntitySelect url="/accounts/ledgers" params={{ type: 'Bank' }} value={accountId} placeholder="Bank account" style={{ width: 240 }}
          onChange={(v) => { setSelected([]); setParams(v ? { accountId: String(v) } : {}) }} />
        <span>As on</span>
        <DatePicker value={asOf} format="DD-MM-YYYY" allowClear={false} onChange={(d) => d && setAsOf(d)} disabledDate={(d) => d.isAfter(dayjs(), 'day')} />
      </Space>
    }>
      {!accountId && <Empty description="Choose the bank account to reconcile. Bank accounts are the ones in the Bank Accounts group of the chart of accounts." />}
      {error && <Alert type="error" title={errorText(error)} />}
      {reco && (
        <>
          <Row gutter={24} style={{ marginBottom: 16 }}>
            <Col xs={24} lg={14}>
              <Descriptions size="small" bordered column={1} styles={{ content: { whiteSpace: 'nowrap', textAlign: 'right' } }}>
                <Descriptions.Item label="Balance as per books">{balance(reco.bookBalance)}</Descriptions.Item>
                <Descriptions.Item label="Less: deposits not yet credited by the bank">{rupees(reco.depositsNotCleared)}</Descriptions.Item>
                <Descriptions.Item label="Add: cheques / payments not yet debited">{rupees(reco.paymentsNotCleared)}</Descriptions.Item>
                <Descriptions.Item label={<b>Balance the bank statement should show</b>}><b>{balance(reco.bankBalance)}</b></Descriptions.Item>
              </Descriptions>
            </Col>
            <Col xs={24} lg={10}>
              <Typography.Text type="secondary">Balance on your bank statement on {asOf.format('DD-MM-YYYY')}</Typography.Text>
              <InputNumber value={statement} onChange={setStatement} precision={2} prefix="₹" style={{ width: '100%', marginTop: 4 }} placeholder="Type it to compare" />
              {difference !== null && (difference === 0
                ? <Alert style={{ marginTop: 8 }} type="success" showIcon title="Reconciled: the books agree with the bank." />
                : <Alert style={{ marginTop: 8 }} type="warning" showIcon title={`Difference ${rupees(Math.abs(difference))}`}
                  description="Look on the statement for entries not in the books (bank charges, interest, direct deposits) and enter them as vouchers, or for entries below that the bank already shows." />)}
            </Col>
          </Row>
          <Tabs items={[
            {
              key: 'pending', label: <>Not yet in the bank <Tag>{reco.pending.length}</Tag></>,
              children: (
                <>
                  {can(P.AccountsPost) && (
                    <Flex gap={8} align="center" wrap style={{ marginBottom: 8 }}>
                      <span>Bank date</span>
                      <DatePicker value={bankDate} format="DD-MM-YYYY" allowClear={false} onChange={(d) => d && setBankDate(d)} disabledDate={(d) => d.isAfter(dayjs(), 'day')} />
                      <Button type="primary" icon={<CheckOutlined />} disabled={!selected.length} loading={busy}
                        onClick={() => mark(selected.map((id) => ({ entryId: id, clearedOn: bankDate.format('YYYY-MM-DD') })), `${selected.length} entr${selected.length > 1 ? 'ies' : 'y'} marked as in the bank`)}>
                        Mark {selected.length || ''} as in the bank statement
                      </Button>
                      <Typography.Text type="secondary">Tick what the statement shows, set the date it shows, then mark.</Typography.Text>
                    </Flex>
                  )}
                  <Table<RecoRow> rowKey="entryId" size="small" loading={isFetching} dataSource={reco.pending} pagination={{ pageSize: 100, hideOnSinglePage: true }}
                    rowSelection={can(P.AccountsPost) ? { selectedRowKeys: selected, onChange: (k) => setSelected(k as number[]) } : undefined}
                    scroll={{ x: 800 }}
                    columns={[
                      { title: 'Date', dataIndex: 'date', width: 105, render: date },
                      { title: 'Entry', width: 150, render: (_, r) => <SourceLink r={r} /> },
                      { title: 'Party', dataIndex: 'party', render: (v, r) => v ?? <Typography.Text type="secondary">{r.narration}</Typography.Text> },
                      { title: 'Cheque / UTR', dataIndex: 'reference' },
                      ...amountCols,
                      { title: 'Days', width: 70, align: 'right', render: (_, r) => {
                        const d = dayjs(reco.asOf).diff(dayjs(r.date), 'day')
                        return d > 15 ? <Tooltip title="Long outstanding: check whether the cheque bounced or was lost"><Tag color="orange">{d}</Tag></Tooltip> : d
                      } },
                    ]} />
                </>
              ),
            },
            {
              key: 'cleared', label: 'Cleared in the last 45 days',
              children: (
                <Table<RecoRow> rowKey="entryId" size="small" dataSource={reco.recentlyCleared} pagination={{ pageSize: 50, hideOnSinglePage: true }} scroll={{ x: 800 }}
                  columns={[
                    { title: 'Bank date', dataIndex: 'clearedOn', width: 105, render: date },
                    { title: 'Date', dataIndex: 'date', width: 105, render: date },
                    { title: 'Entry', width: 150, render: (_, r) => <SourceLink r={r} /> },
                    { title: 'Party', dataIndex: 'party', render: (v, r) => v ?? r.narration },
                    { title: 'Cheque / UTR', dataIndex: 'reference' },
                    ...amountCols,
                    ...(can(P.AccountsPost) ? [{
                      width: 90, render: (_: unknown, r: RecoRow) => (
                        <Button size="small" icon={<UndoOutlined />} disabled={busy} onClick={() => mark([{ entryId: r.entryId, clearedOn: null }], `${r.docNo} is back in the pending list`)}>Undo</Button>
                      ),
                    }] : []),
                  ]} />
              ),
            },
          ]} />
        </>
      )}
    </Card>
  )
}

// ---------------------------------------------------------------- fixed asset register

type AssetRow = {
  accountId: number; name: string; rate?: number | null; opening: number; additions: number; additionsUnder180Days: number; sold: number
  depreciation: number; closing: number; proposed: number
}
type Register = { year: string; start: string; end: string; depreciationVoucherId?: number | null; depreciationVoucherNo?: string | null; proposedTotal: number; rows: AssetRow[] }

const fyStart = (d: Dayjs) => (d.month() >= 3 ? d.year() : d.year() - 1)

/** Fixed assets are accounts in the Fixed Assets group; depreciation is posted once a year as a journal. */
export function FixedAssetsPage() {
  const { message, modal } = App.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const current = fyStart(dayjs())
  const [year, setYear] = useState(current - (dayjs().month() < 6 ? 1 : 0))
  const { data: reg, isFetching } = useQuery({
    queryKey: ['fixed-assets', year], queryFn: () => api.get<Register>('/accounts/fixed-assets', { inYear: `${year}-06-01` }),
  })
  const ended = reg ? !dayjs(reg.end).isAfter(dayjs(), 'day') : false
  const sum = (k: keyof AssetRow) => (reg?.rows ?? []).reduce((s, r) => s + (r[k] as number), 0)

  const post = () => reg && modal.confirm({
    title: `Post depreciation for FY ${reg.year}?`,
    content: <>A journal dated {date(reg.end)}: Depreciation Dr {rupees(reg.proposedTotal)}, each asset account Cr by its share. It can be cancelled from Vouchers if needed.</>,
    okText: 'Post journal',
    onOk: async () => {
      try {
        const v = await api.post<{ docNo: string }>('/accounts/fixed-assets/depreciation', { yearEnd: reg.end })
        message.success(`Depreciation posted: ${v.docNo}`)
        qc.invalidateQueries({ queryKey: ['fixed-assets'] })
      } catch (e) {
        message.error(errorText(e))
      }
    },
  })

  return (
    <Card title="Fixed asset register" extra={
      <Space>
        <Select value={year} onChange={setYear} style={{ width: 140 }}
          options={[0, 1, 2, 3, 4].map((i) => current - i).map((y) => ({ value: y, label: `FY ${y}-${String((y + 1) % 100).padStart(2, '0')}` }))} />
        {can(P.AccountsPost) && reg && !reg.depreciationVoucherNo && (
          <Tooltip title={!ended ? `Depreciation is posted after the year ends (${date(reg.end)}), once all purchases and sales are in.` : reg.proposedTotal <= 0 ? 'Set depreciation rates on your fixed-asset accounts first.' : ''}>
            <Button type="primary" disabled={!ended || reg.proposedTotal <= 0} onClick={post}>Post depreciation {reg.proposedTotal > 0 && rupees(reg.proposedTotal)}</Button>
          </Tooltip>
        )}
      </Space>
    }>
      {reg?.depreciationVoucherNo && (
        <Alert type="success" showIcon style={{ marginBottom: 12 }} title={<>Depreciation for FY {reg.year} is posted in <Link to={`/accounts/vouchers?id=${reg.depreciationVoucherId}`}>{reg.depreciationVoucherNo}</Link>.</>} />
      )}
      <Typography.Paragraph type="secondary">
        To add an asset, create an account in the <Link to="/accounts/chart">chart of accounts</Link> under <b>Fixed Assets</b> with its depreciation rate,
        then record the purchase as a Payment (Other → the asset account) or an Expense voucher. Selling one: a Receipt from the asset account.
        Depreciation uses the written-down value method: full rate on the opening value and on additions used 180 days or more, half rate on later additions.
      </Typography.Paragraph>
      <Table<AssetRow> rowKey="accountId" size="small" loading={isFetching} dataSource={reg?.rows} pagination={false} scroll={{ x: 900 }}
        locale={{ emptyText: <Empty description="No fixed-asset accounts yet." /> }}
        columns={[
          { title: 'Asset account', dataIndex: 'name', render: (v, r) => <Link to={`/accounts/ledger?accountId=${r.accountId}`}>{v}</Link> },
          { title: 'Rate', dataIndex: 'rate', width: 80, align: 'right', render: (v) => (v === null || v === undefined ? <Tooltip title="Set the rate in the chart of accounts"><Tag>none</Tag></Tooltip> : `${v}%`) },
          { title: 'Opening', dataIndex: 'opening', align: 'right', render: money },
          { title: 'Added', dataIndex: 'additions', align: 'right', render: (v, r) => <>{money(v)}{r.additionsUnder180Days > 0 && <Tooltip title={`${money(r.additionsUnder180Days)} used under 180 days: half rate`}> <Tag color="gold">½</Tag></Tooltip>}</> },
          { title: 'Sold', dataIndex: 'sold', align: 'right', render: (v) => (v ? money(v) : '') },
          { title: 'Depreciation', dataIndex: 'depreciation', align: 'right', render: (v) => (v ? money(v) : '') },
          { title: 'Closing', dataIndex: 'closing', align: 'right', render: (v) => <b>{money(v)}</b> },
          ...(!reg?.depreciationVoucherNo ? [{ title: 'Proposed depreciation', dataIndex: 'proposed', align: 'right' as const, render: (v: number) => (v ? money(v) : '') }] : []),
        ]}
        summary={() => reg && reg.rows.length > 1 && (
          <Table.Summary.Row>
            <Table.Summary.Cell index={0} colSpan={2}><b>Total</b></Table.Summary.Cell>
            {(['opening', 'additions', 'sold', 'depreciation', 'closing', ...(!reg.depreciationVoucherNo ? ['proposed'] : [])] as (keyof AssetRow)[]).map((k, i) => (
              <Table.Summary.Cell key={k} index={i + 2} align="right"><b>{money(sum(k))}</b></Table.Summary.Cell>
            ))}
          </Table.Summary.Row>
        )} />
    </Card>
  )
}
