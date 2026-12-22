import { useState } from 'react'
import { Alert, App, Button, Card, Col, Flex, Form, Input, InputNumber, Modal, Radio, Row, Space, Table, Tabs, Tag, Typography } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api, type Paged } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { EntitySelect } from '../../components/EntitySelect'
import { errorText } from '../../components/forms'
import { PrintPortal } from '../../components/PrintPortal'
import { date, dateTime, money } from '../../lib/format'
import { useCompany } from '../admin/CompanyPage'
import { ShiftReportView, TerminalChooser, usePosTerminal, type Shift, type ShiftReport, type Terminal } from './posShared'

export function OpenShiftCard({ terminal, onOpened, onChangeTerminal }: { terminal: Terminal; onOpened: () => void; onChangeTerminal: () => void }) {
  const { message } = App.useApp()
  const [cash, setCash] = useState<number | null>(0)
  const [busy, setBusy] = useState(false)
  const open = async () => {
    setBusy(true)
    try {
      await api.post('/pos/shifts', { terminalId: terminal.id, openingCash: cash ?? 0 })
      message.success('Shift opened')
      onOpened()
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setBusy(false)
    }
  }
  return (
    <Card title={`Open a shift at ${terminal.name}`} style={{ maxWidth: 480 }} extra={<Button type="link" onClick={onChangeTerminal}>Change counter</Button>}>
      <Typography.Paragraph>Count the cash in the drawer before you start billing.</Typography.Paragraph>
      <Flex gap={8}>
        <InputNumber size="large" min={0} precision={2} value={cash} onChange={setCash} style={{ width: 200 }} prefix="₹" autoFocus onPressEnter={open} />
        <Button type="primary" size="large" loading={busy} onClick={open}>Open shift</Button>
      </Flex>
    </Card>
  )
}

export function ShiftsPage() {
  const pos = usePosTerminal()
  const can = useCan()
  if (pos.terminals.isLoading) return <Card loading />
  return (
    <Tabs
      items={[
        {
          key: 'current', label: 'This counter',
          children: !pos.terminal
            ? <TerminalChooser terminals={pos.terminals.data?.items} onChoose={pos.setTerminalId} />
            : pos.shift
              ? <CurrentShift shift={pos.shift} onClosed={() => pos.refetchShift()} />
              : can(P.PosShift)
                ? <OpenShiftCard terminal={pos.terminal} onOpened={() => pos.refetchShift()} onChangeTerminal={() => pos.setTerminalId(undefined)} />
                : <Alert type="info" title="No shift is open at this counter." />,
        },
        { key: 'history', label: 'Shift history', children: <ShiftHistory /> },
        { key: 'vouchers', label: 'Credit vouchers', children: <Vouchers /> },
      ]}
    />
  )
}

function CurrentShift({ shift, onClosed }: { shift: Shift; onClosed: () => void }) {
  const { message, modal } = App.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const { data: company } = useCompany()
  const [cashForm] = Form.useForm()
  const [counted, setCounted] = useState<number | null>(null)
  const [notes, setNotes] = useState('')
  const [z, setZ] = useState<ShiftReport>()
  const report = useQuery({ queryKey: ['pos-report', shift.id], queryFn: () => api.get<ShiftReport>(`/pos/shifts/${shift.id}/report`) })

  const addCash = async (v: { direction: 'in' | 'out'; amount: number; reason: string; accountId?: number }) => {
    try {
      const r = await api.post<ShiftReport>(`/pos/shifts/${shift.id}/cash`, { amount: v.direction === 'in' ? v.amount : -v.amount, reason: v.reason, accountId: v.accountId })
      qc.setQueryData(['pos-report', shift.id], r)
      cashForm.resetFields()
      message.success('Recorded')
    } catch (e) {
      message.error(errorText(e))
    }
  }

  const close = () => {
    const r = report.data
    if (!r || counted === null) return
    const diff = counted - r.expectedCash
    modal.confirm({
      title: 'Close the shift?',
      content: <>Expected ₹{money(r.expectedCash)}, counted ₹{money(counted)}{diff !== 0 && <> — <b style={{ color: '#cf1322' }}>{diff < 0 ? 'short' : 'excess'} ₹{money(Math.abs(diff))}</b></>}. {r.heldBills > 0 && `${r.heldBills} held bill(s) will stay on hold. `}No more bills can be made in this shift.</>,
      okText: 'Close shift',
      onOk: async () => {
        try {
          const zr = await api.post<ShiftReport>(`/pos/shifts/${shift.id}/close`, { countedCash: counted, notes })
          setZ(zr)
        } catch (e) {
          message.error(errorText(e))
          throw e
        }
      },
    })
  }

  return (
    <Row gutter={16}>
      <Col xs={24} md={10}>
        <Card size="small" title={<Space>X report <Tag color="green">Open</Tag></Space>} extra={<Button size="small" onClick={() => window.print()}>Print</Button>} loading={report.isLoading}>
          <div className="receipt-preview">{report.data && <ShiftReportView r={report.data} company={company} />}</div>
          {report.data && !z && <PrintPortal page="80mm auto"><ShiftReportView r={report.data} company={company} /></PrintPortal>}
        </Card>
      </Col>
      <Col xs={24} md={14}>
        {can(P.PosShift) && (
          <Card size="small" title="Cash in / out">
            <Form form={cashForm} layout="vertical" onFinish={addCash} initialValues={{ direction: 'out' }}>
              <Row gutter={8}>
                <Col span={8}><Form.Item name="direction" label=" "><Radio.Group optionType="button" options={[{ value: 'out', label: 'Paid out' }, { value: 'in', label: 'Paid in' }]} /></Form.Item></Col>
                <Col span={6}><Form.Item name="amount" label="Amount" rules={[{ required: true }]}><InputNumber min={0.01} precision={2} style={{ width: '100%' }} /></Form.Item></Col>
                <Col span={10}><Form.Item name="reason" label="Reason" rules={[{ required: true }]}><Input placeholder="Tea, courier, change float…" /></Form.Item></Col>
              </Row>
              <Form.Item name="accountId" label="Account (leave empty if cash only moved to or from the safe)">
                <EntitySelect url="/accounts/ledgers" placeholder="e.g. General Expenses, Bank Account" />
              </Form.Item>
              <Button htmlType="submit">Record</Button>
            </Form>
          </Card>
        )}
        {can(P.PosShift) && (
          <Card size="small" title="Close shift" style={{ marginTop: 12 }}>
            <Space orientation="vertical" style={{ width: '100%' }}>
              <Typography.Text>Count the cash in the drawer. Expected: <b>₹{money(report.data?.expectedCash)}</b></Typography.Text>
              <Flex gap={8}>
                <InputNumber size="large" prefix="₹" min={0} precision={2} value={counted} onChange={setCounted} style={{ width: 200 }} placeholder="Counted cash" />
                <Input placeholder="Note (optional)" value={notes} onChange={(e) => setNotes(e.target.value)} />
              </Flex>
              <Button danger type="primary" disabled={counted === null} onClick={close}>Close shift and print Z report</Button>
            </Space>
          </Card>
        )}
      </Col>
      <Modal open={!!z} title="Z report" okText="Print" onOk={() => window.print()} onCancel={() => { setZ(undefined); onClosed() }} cancelText="Done" width={420}>
        {z && <div className="receipt-preview"><ShiftReportView r={z} company={company} /></div>}
        {z && <PrintPortal page="80mm auto"><ShiftReportView r={z} company={company} /></PrintPortal>}
      </Modal>
    </Row>
  )
}

function ShiftHistory() {
  const [page, setPage] = useState(1)
  const [view, setView] = useState<ShiftReport>()
  const { data: company } = useCompany()
  const { data, isFetching } = useQuery({ queryKey: ['pos-shifts', page], queryFn: () => api.get<Paged<Shift>>('/pos/shifts', { page, pageSize: 20 }) })
  const show = async (s: Shift) => setView(await api.get<ShiftReport>(`/pos/shifts/${s.id}/report`))
  return (
    <Card size="small">
      <Table<Shift> size="small" rowKey="id" loading={isFetching} dataSource={data?.items}
        pagination={{ current: page, pageSize: 20, total: data?.total, onChange: setPage, showSizeChanger: false }}
        columns={[
          { title: 'Shift', dataIndex: 'id', render: (v) => `#${v}` },
          { title: 'Counter', dataIndex: 'terminalName' },
          { title: 'Cashier', dataIndex: 'userName' },
          { title: 'Opened', dataIndex: 'openedAt', render: dateTime },
          { title: 'Closed', dataIndex: 'closedAt', render: dateTime },
          { title: 'Expected', dataIndex: 'expectedCash', align: 'right', render: money },
          { title: 'Counted', dataIndex: 'countedCash', align: 'right', render: money },
          { title: 'Difference', dataIndex: 'difference', align: 'right', render: (v?: number) => v ? <span style={{ color: v < 0 ? '#cf1322' : '#389e0d' }}>{money(v)}</span> : money(v) },
          { title: 'Status', dataIndex: 'status', render: (s: string) => <Tag color={s === 'Open' ? 'green' : undefined}>{s}</Tag> },
          { title: '', render: (_, s) => <Button size="small" type="link" onClick={() => show(s)}>Report</Button> },
        ]}
      />
      <Modal open={!!view} title="Shift report" okText="Print" onOk={() => window.print()} onCancel={() => setView(undefined)} width={420}>
        {view && <div className="receipt-preview"><ShiftReportView r={view} company={company} /></div>}
        {view && <PrintPortal page="80mm auto"><ShiftReportView r={view} company={company} /></PrintPortal>}
      </Modal>
    </Card>
  )
}

type Voucher = { id: number; code: string; issuedOn: string; amount: number; balance: number; customerName?: string; customerPhone?: string; status: string; sourceDocNo?: string }

function Vouchers() {
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [activeOnly, setActiveOnly] = useState(true)
  const { data, isFetching } = useQuery({
    queryKey: ['pos-vouchers', page, search, activeOnly],
    queryFn: () => api.get<Paged<Voucher>>('/pos/vouchers', { page, pageSize: 20, search, active: activeOnly || undefined }),
  })
  return (
    <Card size="small">
      <Flex gap={8} style={{ marginBottom: 12 }}>
        <Input.Search placeholder="Code, name or mobile" allowClear style={{ width: 280 }} onSearch={(s) => { setSearch(s); setPage(1) }} />
        <Radio.Group optionType="button" value={activeOnly} onChange={(e) => { setActiveOnly(e.target.value); setPage(1) }}
          options={[{ value: true, label: 'Unused balance' }, { value: false, label: 'All' }]} />
      </Flex>
      <Table<Voucher> size="small" rowKey="id" loading={isFetching} dataSource={data?.items}
        pagination={{ current: page, pageSize: 20, total: data?.total, onChange: setPage, showSizeChanger: false }}
        columns={[
          { title: 'Code', dataIndex: 'code' },
          { title: 'Issued', dataIndex: 'issuedOn', render: date },
          { title: 'Customer', render: (_, v) => [v.customerName, v.customerPhone].filter(Boolean).join(' · ') },
          { title: 'From return', dataIndex: 'sourceDocNo' },
          { title: 'Amount', dataIndex: 'amount', align: 'right', render: money },
          { title: 'Balance', dataIndex: 'balance', align: 'right', render: (v: number) => <b>{money(v)}</b> },
          { title: 'Status', dataIndex: 'status', render: (s: string) => <Tag color={s === 'Active' ? 'green' : s === 'Cancelled' ? 'red' : undefined}>{s}</Tag> },
        ]}
      />
    </Card>
  )
}
