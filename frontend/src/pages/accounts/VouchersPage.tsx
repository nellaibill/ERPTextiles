import { useEffect, useState } from 'react'
import {
  Alert, App, Button, Card, Checkbox, Col, DatePicker, Descriptions, Drawer, Dropdown, Flex, Form, Input, InputNumber, Modal, Radio, Row, Segmented,
  Select, Space, Table, Typography,
} from 'antd'
import { DeleteOutlined, PlusOutlined, PrinterOutlined, StopOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import dayjs, { type Dayjs } from 'dayjs'
import { useSearchParams } from 'react-router'
import { api, type Paged } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { StatusTag, type DocStatus } from '../../components/docs'
import { EntitySelect } from '../../components/EntitySelect'
import { errorText } from '../../components/forms'
import { PrintPortal } from '../../components/PrintPortal'
import { amountInWords, date, dateTime, money, round2 } from '../../lib/format'
import { useCompany } from '../admin/CompanyPage'

export type VoucherType = 'Receipt' | 'Payment' | 'Contra' | 'Expense' | 'Journal'
type VoucherLine = { accountId: number; accountName?: string; partyId?: number | null; partyName?: string; debit: number; credit: number; narration?: string }
type Voucher = {
  id: number; type: VoucherType; docNo?: string; date: string; status: DocStatus; cashBankAccountId?: number | null; cashBankName?: string
  partyId?: number | null; partyName?: string; accountId?: number | null; amount: number; mode?: string | null; reference?: string; narration?: string
  lines: VoucherLine[]; cancelReason?: string; postedAt?: string; version: number
  tdsAmount: number; tdsSection?: string | null; partyPan?: string | null
}
type VoucherRow = { id: number; type: VoucherType; docNo: string; date: string; party?: string; account?: string; amount: number; reference?: string; narration?: string; status: DocStatus }
type Standing = { balance: number; creditLimit: number; overdue: number }

const types: { value: VoucherType; label: string; help: string }[] = [
  { value: 'Receipt', label: 'Receipt', help: 'Money received from a customer or other source' },
  { value: 'Payment', label: 'Payment', help: 'Money paid to a supplier or other party' },
  { value: 'Expense', label: 'Expense', help: 'Rent, salary, electricity and other expenses' },
  { value: 'Contra', label: 'Contra', help: 'Cash deposited to or withdrawn from the bank' },
  { value: 'Journal', label: 'Journal', help: 'Adjustments: discounts, write-offs, corrections' },
]
const modes = [
  { value: 'Cash', label: 'Cash' }, { value: 'Bank', label: 'Bank transfer / cheque' }, { value: 'Upi', label: 'UPI' }, { value: 'Card', label: 'Card' },
]
const cashBank = { type: 'CashBank' }

export function VouchersPage() {
  const can = useCan()
  const [params, setParams] = useSearchParams()
  const [type, setType] = useState<VoucherType | 'All'>('All')
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [range, setRange] = useState<[Dayjs | null, Dayjs | null] | null>(null)
  const [creating, setCreating] = useState<VoucherType>()
  const viewId = Number(params.get('id')) || undefined

  const { data, isFetching } = useQuery({
    queryKey: ['vouchers', type, page, search, range?.[0]?.valueOf(), range?.[1]?.valueOf()],
    queryFn: () => api.get<Paged<VoucherRow>>('/accounts/vouchers', {
      type: type === 'All' ? undefined : type, page, pageSize: 25, search,
      from: range?.[0]?.format('YYYY-MM-DD'), to: range?.[1]?.format('YYYY-MM-DD'),
    }),
  })
  const open = (id?: number) => setParams(id ? { id: String(id) } : {})

  return (
    <Card
      title="Vouchers"
      extra={can(P.AccountsPost) && (
        <Dropdown menu={{ items: types.map((t) => ({ key: t.value, label: <div><b>{t.label}</b><div style={{ fontSize: 12, color: '#888' }}>{t.help}</div></div> })), onClick: (e) => setCreating(e.key as VoucherType) }}>
          <Button type="primary" icon={<PlusOutlined />}>New voucher</Button>
        </Dropdown>
      )}
    >
      <Flex gap={8} wrap style={{ marginBottom: 12 }}>
        <Segmented value={type} onChange={(v) => { setType(v as VoucherType | 'All'); setPage(1) }} options={['All', ...types.map((t) => t.value)]} />
        <Input.Search placeholder="Search number, party, reference" allowClear style={{ width: 280 }} onSearch={(s) => { setSearch(s); setPage(1) }} />
        <DatePicker.RangePicker format="DD-MM-YYYY" value={range} onChange={(r) => { setRange(r); setPage(1) }} />
      </Flex>
      <Table<VoucherRow>
        size="small" rowKey="id" loading={isFetching} dataSource={data?.items} scroll={{ x: 'max-content' }} className="nowrap-table"
        onRow={(r) => ({ onClick: () => open(r.id), style: { cursor: 'pointer' } })}
        pagination={{ current: page, pageSize: 25, total: data?.total, onChange: setPage, showSizeChanger: false, showTotal: (t) => `${t} vouchers` }}
        columns={[
          { title: 'Number', dataIndex: 'docNo', width: 150 },
          { title: 'Date', dataIndex: 'date', render: date, width: 105 },
          { title: 'Type', dataIndex: 'type', width: 90 },
          { title: 'Party', dataIndex: 'party' },
          { title: 'Cash / bank', dataIndex: 'account' },
          { title: 'Reference', dataIndex: 'reference' },
          { title: 'Narration', dataIndex: 'narration', render: (n?: string) => <span className="cell-clip" title={n}>{n}</span> },
          { title: 'Amount', dataIndex: 'amount', align: 'right', render: (v: number) => <b>{money(v)}</b> },
          { title: 'Status', dataIndex: 'status', width: 100, render: (s: DocStatus) => <StatusTag status={s} /> },
        ]}
      />
      {creating && <VoucherForm type={creating} onClose={(id) => { setCreating(undefined); if (id) open(id) }} />}
      <Drawer open={!!viewId} size={720} title="Voucher" onClose={() => open()} destroyOnHidden>
        {viewId && <VoucherView id={viewId} />}
      </Drawer>
    </Card>
  )
}

function VoucherView({ id }: { id: number }) {
  const { message, modal } = App.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const [printing, setPrinting] = useState(false)
  const { data: v, refetch } = useQuery({ queryKey: ['voucher', id], queryFn: () => api.get<Voucher>(`/accounts/vouchers/${id}`) })
  if (!v) return null

  const cancel = () => {
    let reason = ''
    modal.confirm({
      title: `Cancel ${v.docNo}?`,
      content: <><p>The ledger entries are reversed. This cannot be undone.</p><Input placeholder="Reason" onChange={(e) => (reason = e.target.value)} /></>,
      okText: 'Cancel voucher', okButtonProps: { danger: true }, cancelText: 'Keep',
      onOk: async () => {
        try {
          await api.post(`/accounts/vouchers/${id}/cancel`, { reason })
          message.success('Voucher cancelled')
          refetch()
          qc.invalidateQueries({ queryKey: ['vouchers'] })
        } catch (e) {
          message.error(errorText(e))
        }
      },
    })
  }
  const print = () => {
    setPrinting(true)
    setTimeout(() => { window.print(); setPrinting(false) }, 100)
  }

  return (
    <>
      <Flex justify="space-between" align="center" style={{ marginBottom: 12 }}>
        <Typography.Title level={4} style={{ margin: 0 }}>{v.type} {v.docNo} <StatusTag status={v.status} /></Typography.Title>
        <Space>
          <Button icon={<PrinterOutlined />} onClick={print}>Print</Button>
          {v.status === 'Posted' && can(P.AccountsPost) && <Button danger icon={<StopOutlined />} onClick={cancel}>Cancel</Button>}
        </Space>
      </Flex>
      {v.status === 'Cancelled' && <Alert type="error" title={`Cancelled: ${v.cancelReason ?? ''}`} style={{ marginBottom: 12 }} />}
      <Descriptions size="small" bordered column={2}>
        <Descriptions.Item label="Date">{date(v.date)}</Descriptions.Item>
        <Descriptions.Item label="Amount"><b>₹ {money(v.amount)}</b></Descriptions.Item>
        {v.partyName && <Descriptions.Item label="Party">{v.partyName}</Descriptions.Item>}
        {v.cashBankName && <Descriptions.Item label={v.type === 'Contra' ? 'From' : 'Cash / bank'}>{v.cashBankName}</Descriptions.Item>}
        {v.mode && <Descriptions.Item label="Mode">{v.mode}</Descriptions.Item>}
        {v.reference && <Descriptions.Item label="Reference">{v.reference}</Descriptions.Item>}
        {v.tdsAmount > 0 && (
          <Descriptions.Item label="TDS">
            ₹ {money(v.tdsAmount)} u/s {v.tdsSection} {v.type === 'Receipt' ? 'deducted by the customer' : 'deducted by us'}
            {v.partyName && <> · PAN {v.partyPan ?? <Typography.Text type="warning">not entered</Typography.Text>}</>}
          </Descriptions.Item>
        )}
        {v.narration && <Descriptions.Item label="Narration" span={2}>{v.narration}</Descriptions.Item>}
        <Descriptions.Item label="Posted">{dateTime(v.postedAt)}</Descriptions.Item>
      </Descriptions>
      <Typography.Title level={5} style={{ marginTop: 16 }}>Ledger entries</Typography.Title>
      <Table<VoucherLine & { lineKey: number }>
        size="small" rowKey="lineKey" pagination={false} dataSource={v.lines.map((l, i) => ({ ...l, lineKey: i }))}
        columns={[
          { title: 'Account', render: (_, l) => <>{l.accountName}{l.partyName && <> · <b>{l.partyName}</b></>}</> },
          { title: 'Note', dataIndex: 'narration' },
          { title: 'Debit', dataIndex: 'debit', align: 'right', render: (x: number) => (x ? money(x) : '') },
          { title: 'Credit', dataIndex: 'credit', align: 'right', render: (x: number) => (x ? money(x) : '') },
        ]}
      />
      {printing && <VoucherPrint v={v} />}
    </>
  )
}

function VoucherPrint({ v }: { v: Voucher }) {
  const { data: company } = useCompany()
  const title = v.type === 'Receipt' ? 'RECEIPT' : v.type === 'Journal' ? 'JOURNAL VOUCHER' : v.type === 'Contra' ? 'CONTRA VOUCHER' : 'PAYMENT VOUCHER'
  return (
    <PrintPortal page="A5 landscape">
      <div className="inv a5">
        <div style={{ textAlign: 'center' }}>
          <h1>{company?.name}</h1>
          <div className="muted">{[company?.address, company?.city].filter(Boolean).join(', ')}</div>
          <h2 style={{ margin: '6px 0' }}>{title}</h2>
        </div>
        <Flex justify="space-between"><span>No. <b>{v.docNo}</b></span><span>Date: <b>{date(v.date)}</b></span></Flex>
        <table style={{ marginTop: 8 }}>
          <thead><tr><th>Particulars</th><th className="r">Debit</th><th className="r">Credit</th></tr></thead>
          <tbody>
            {v.lines.map((l, i) => (
              <tr key={i}><td>{l.partyName ?? l.accountName}{l.narration ? ` — ${l.narration}` : ''}</td><td className="r">{l.debit ? money(l.debit) : ''}</td><td className="r">{l.credit ? money(l.credit) : ''}</td></tr>
            ))}
          </tbody>
        </table>
        <p>Rupees {amountInWords(v.amount)}{v.mode ? ` by ${v.mode}` : ''}{v.reference ? ` (ref. ${v.reference})` : ''}</p>
        {v.narration && <p>Narration: {v.narration}</p>}
        <Flex justify="space-between" style={{ marginTop: 40 }}>
          <span>Prepared by</span><span>{v.type === 'Receipt' ? 'Received with thanks' : 'Receiver’s signature'}</span><span>Authorised signatory</span>
        </Flex>
      </div>
    </PrintPortal>
  )
}

// ---------------------------------------------------------------- new voucher

type FormLine = { key: number; accountId?: number; partyId?: number; debit?: number; credit?: number; narration?: string; side?: 'account' | 'party' }
let lineKey = 1

function VoucherForm({ type, onClose }: { type: VoucherType; onClose: (id?: number) => void }) {
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [form] = Form.useForm()
  const [saving, setSaving] = useState(false)
  const [target, setTarget] = useState<'party' | 'account'>('party')
  const [standing, setStanding] = useState<Standing>()
  const [lines, setLines] = useState<FormLine[]>(() =>
    type === 'Journal' ? [{ key: lineKey++, side: 'account' }, { key: lineKey++, side: 'account' }] : [{ key: lineKey++ }])
  const partyId = Form.useWatch('partyId', form)
  const tdsOn = Form.useWatch('tdsOn', form) as boolean | undefined
  const tdsAmount = (Form.useWatch('tdsAmount', form) as number | undefined) ?? 0
  const amount = (Form.useWatch('amount', form) as number | undefined) ?? 0
  const { data: sections = [] } = useQuery({
    queryKey: ['tds-sections'], queryFn: () => api.get<{ value: string; label: string }[]>('/accounts/tds-sections'), staleTime: Infinity,
  })
  const tdsAllowed = type === 'Expense' || ((type === 'Receipt' || type === 'Payment') && target === 'party')

  useEffect(() => {
    setStanding(undefined)
    if (partyId) api.get<Standing>('/docs/party-standing', { partyId }).then(setStanding).catch(() => undefined)
  }, [partyId])

  const setLine = (key: number, patch: Partial<FormLine>) => setLines((ls) => ls.map((l) => (l.key === key ? { ...l, ...patch } : l)))
  const dr = round2(lines.reduce((s, l) => s + (l.debit ?? 0), 0))
  const cr = round2(lines.reduce((s, l) => s + (l.credit ?? 0), 0))

  const save = async () => {
    const v = await form.validateFields()
    const body = {
      id: 0, type, date: (v.date as Dayjs).format('YYYY-MM-DD'), status: 'Posted', version: 0,
      cashBankAccountId: v.cashBankAccountId ?? null,
      partyId: (type === 'Receipt' || type === 'Payment') && target === 'party' ? v.partyId : null,
      accountId: type === 'Contra' || target === 'account' ? v.accountId ?? null : null,
      amount: v.amount ?? 0, mode: v.mode ?? null, reference: v.reference, narration: v.narration,
      tdsAmount: tdsAllowed && v.tdsOn ? v.tdsAmount ?? 0 : 0, tdsSection: tdsAllowed && v.tdsOn ? v.tdsSection : null,
      lines: type === 'Expense' || type === 'Journal'
        ? lines.filter((l) => l.accountId || l.partyId).map((l) => ({
          accountId: l.side === 'party' ? 0 : l.accountId ?? 0, partyId: l.side === 'party' ? l.partyId : null,
          debit: l.debit ?? 0, credit: l.credit ?? 0, narration: l.narration,
        }))
        : [],
    }
    setSaving(true)
    try {
      const saved = await api.post<Voucher>('/accounts/vouchers', body)
      message.success(`${saved.docNo} saved`)
      qc.invalidateQueries({ queryKey: ['vouchers'] })
      onClose(saved.id)
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setSaving(false)
    }
  }

  const receiving = type === 'Receipt'
  return (
    <Modal open width={type === 'Journal' || type === 'Expense' ? 860 : 640} title={`New ${type.toLowerCase()}`} okText="Save and post"
      onOk={save} confirmLoading={saving} onCancel={() => onClose()} destroyOnHidden>
      <Form form={form} layout="vertical" initialValues={{ date: dayjs(), mode: 'Cash' }}>
        <Row gutter={12}>
          <Col span={6}><Form.Item name="date" label="Date" rules={[{ required: true }]}><DatePicker format="DD-MM-YYYY" allowClear={false} style={{ width: '100%' }} /></Form.Item></Col>
          {type !== 'Journal' && (
            <Col span={10}>
              <Form.Item name="cashBankAccountId" label={type === 'Receipt' ? 'Received into' : type === 'Contra' ? 'From (money leaves)' : 'Paid from'} rules={[{ required: true, message: 'Choose the cash or bank account' }]}>
                <EntitySelect url="/accounts/ledgers" params={cashBank} placeholder="Cash or bank account" />
              </Form.Item>
            </Col>
          )}
          {type === 'Contra' && (
            <Col span={8}>
              <Form.Item name="accountId" label="To (money goes to)" rules={[{ required: true, message: 'Choose the account' }]}>
                <EntitySelect url="/accounts/ledgers" params={cashBank} />
              </Form.Item>
            </Col>
          )}
          {(type === 'Receipt' || type === 'Payment') && (
            <Col span={8}><Form.Item name="mode" label="Mode"><Select options={modes} /></Form.Item></Col>
          )}
        </Row>

        {(type === 'Receipt' || type === 'Payment') && (
          <>
            <Radio.Group value={target} onChange={(e) => setTarget(e.target.value)} style={{ marginBottom: 8 }}
              options={[{ value: 'party', label: receiving ? 'From a customer / supplier' : 'To a supplier / customer' }, { value: 'account', label: receiving ? 'Other income / loan / capital' : 'Other (loan, drawings, asset)' }]} />
            <Row gutter={12}>
              <Col span={16}>
                {target === 'party' ? (
                  <Form.Item name="partyId" label="Party" rules={[{ required: true, message: 'Choose the party' }]}
                    extra={standing && <span>Balance: <b>₹ {money(Math.abs(standing.balance))} {standing.balance >= 0 ? 'receivable (Dr)' : 'payable (Cr)'}</b>{standing.overdue > 0 && <> · overdue ₹ {money(standing.overdue)}</>}</span>}>
                    <EntitySelect url="/masters/parties" />
                  </Form.Item>
                ) : (
                  <Form.Item name="accountId" label="Account" rules={[{ required: true, message: 'Choose the account' }]}>
                    <EntitySelect url="/accounts/ledgers" params={{ type: 'NotParty' }} />
                  </Form.Item>
                )}
              </Col>
            </Row>
          </>
        )}

        {type !== 'Expense' && type !== 'Journal' && (
          <Row gutter={12}>
            <Col span={8}><Form.Item name="amount" label={tdsOn ? (receiving ? 'Amount received' : 'Amount paid') : 'Amount'} rules={[{ required: true, message: 'Enter the amount' }]}><InputNumber min={0.01} precision={2} prefix="₹" style={{ width: '100%' }} /></Form.Item></Col>
            <Col span={16}><Form.Item name="reference" label="Reference" extra="Cheque no., UTR, bill no."><Input maxLength={100} /></Form.Item></Col>
          </Row>
        )}

        {(type === 'Expense' || type === 'Journal') && (
          <Table<FormLine>
            size="small" rowKey="key" pagination={false} dataSource={lines} style={{ marginBottom: 12 }}
            columns={[
              ...(type === 'Journal'
                ? [{
                  title: 'Account or party', width: 330, render: (_: unknown, l: FormLine) => (
                    <Space.Compact style={{ width: '100%' }}>
                      <Select value={l.side} style={{ width: 95 }} onChange={(s) => setLine(l.key, { side: s, accountId: undefined, partyId: undefined })}
                        options={[{ value: 'account', label: 'Account' }, { value: 'party', label: 'Party' }]} />
                      {l.side === 'party'
                        ? <EntitySelect url="/masters/parties" value={l.partyId} onChange={(v) => setLine(l.key, { partyId: v ?? undefined })} />
                        : <EntitySelect url="/accounts/ledgers" params={{ type: 'NotParty' }} value={l.accountId} onChange={(v) => setLine(l.key, { accountId: v ?? undefined })} />}
                    </Space.Compact>
                  ),
                }]
                : [{
                  title: 'Expense or asset account', width: 260, render: (_: unknown, l: FormLine) => (
                    <EntitySelect url="/accounts/ledgers" params={{ type: 'Expense' }} value={l.accountId} onChange={(v) => setLine(l.key, { accountId: v ?? undefined })} />
                  ),
                }]),
              {
                title: type === 'Journal' ? 'Debit' : 'Amount', width: 130, render: (_: unknown, l: FormLine) => (
                  <InputNumber min={0} precision={2} value={l.debit} style={{ width: '100%' }} onChange={(v) => setLine(l.key, { debit: v ?? undefined, ...(v ? { credit: undefined } : {}) })} />
                ),
              },
              ...(type === 'Journal' ? [{
                title: 'Credit', width: 130, render: (_: unknown, l: FormLine) => (
                  <InputNumber min={0} precision={2} value={l.credit} style={{ width: '100%' }} onChange={(v) => setLine(l.key, { credit: v ?? undefined, ...(v ? { debit: undefined } : {}) })} />
                ),
              }] : []),
              { title: 'Note', render: (_: unknown, l: FormLine) => <Input value={l.narration} maxLength={200} onChange={(e) => setLine(l.key, { narration: e.target.value })} /> },
              {
                width: 40, render: (_: unknown, l: FormLine) => (
                  <Button size="small" type="text" danger icon={<DeleteOutlined />} disabled={lines.length <= (type === 'Journal' ? 2 : 1)}
                    onClick={() => setLines((ls) => ls.filter((x) => x.key !== l.key))} />
                ),
              },
            ]}
            footer={() => (
              <Flex justify="space-between" align="center">
                <Button size="small" icon={<PlusOutlined />} onClick={() => setLines((ls) => [...ls, { key: lineKey++, side: 'account' }])}>Add line</Button>
                {type === 'Journal'
                  ? <span>Debit <b>{money(dr)}</b> · Credit <b>{money(cr)}</b>{dr !== cr && <Typography.Text type="danger"> · difference {money(Math.abs(dr - cr))}</Typography.Text>}</span>
                  : <span>Total <b>₹ {money(dr)}</b></span>}
              </Flex>
            )}
          />
        )}
        {type === 'Expense' && <Form.Item name="reference" label="Reference" extra="Bill or receipt number"><Input maxLength={100} /></Form.Item>}
        {tdsAllowed && (
          <>
            <Form.Item name="tdsOn" valuePropName="checked" style={{ marginBottom: tdsOn ? 8 : 16 }}>
              <Checkbox>{receiving ? 'The customer deducted TDS (paid us less)' : 'TDS deducted by us (pay the party less)'}</Checkbox>
            </Form.Item>
            {tdsOn && (
              <Row gutter={12}>
                <Col span={8}>
                  <Form.Item name="tdsAmount" label="TDS amount" rules={[{ required: true, message: 'Enter the TDS' }]}>
                    <InputNumber min={0.01} precision={2} prefix="₹" style={{ width: '100%' }} />
                  </Form.Item>
                </Col>
                <Col span={16}>
                  <Form.Item name="tdsSection" label="Section" rules={[{ required: true, message: 'Choose the section' }]}
                    extra={tdsAmount > 0 && (type === 'Expense'
                      ? <>Expense ₹ {money(dr)} · paid ₹ {money(round2(dr - tdsAmount))} · {money(round2(tdsAmount / (dr || 1) * 100))}%</>
                      : <>Party settled for ₹ {money(round2(amount + tdsAmount))} · TDS {money(round2(tdsAmount / ((amount + tdsAmount) || 1) * 100))}%{receiving ? ' · claim it against Form 26AS' : ' · deposit by the 7th of next month'}</>)}>
                    <Select options={sections} placeholder="194Q, 194C, 194H…" />
                  </Form.Item>
                </Col>
              </Row>
            )}
          </>
        )}
        <Form.Item name="narration" label="Narration"><Input.TextArea rows={2} maxLength={500} /></Form.Item>
      </Form>
    </Modal>
  )
}
