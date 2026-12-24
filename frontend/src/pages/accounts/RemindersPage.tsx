import { useState } from 'react'
import { App, Button, Card, Col, Row, Space, Statistic, Switch, Table, Tag, Tooltip, Typography } from 'antd'
import { WhatsAppOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../../api/client'
import { errorText } from '../../components/forms'
import { date, dateTime, rupees } from '../../lib/format'
import { canWhatsApp, whatsAppLink } from '../../lib/whatsapp'
import { useCompany } from '../admin/CompanyPage'

type Row = {
  partyId: number; name: string; phone?: string | null; city?: string | null; balance: number; overdue: number
  oldestDue?: string | null; daysOverdue: number; lastReminded?: string | null; timesReminded: number
}

/** The WhatsApp text for one customer: what is overdue, what is owed in all, and who it's from. */
const reminderText = (r: Row, shop?: string) => [
  `Dear ${r.name},`,
  r.overdue > 0
    ? `A gentle reminder from ${shop ?? 'us'}: ${rupees(r.overdue)} is overdue${r.oldestDue ? ` (due since ${date(r.oldestDue)})` : ''}.`
    : `A gentle reminder from ${shop ?? 'us'}: your account shows ${rupees(r.balance)} outstanding.`,
  ...(r.overdue > 0 && r.balance > r.overdue ? [`Total outstanding: ${rupees(r.balance)}.`] : []),
  'Please arrange the payment at the earliest. If already paid, kindly ignore this message. Thank you.',
].join('\n')

/** Customers who owe money, most overdue first, with a one-click WhatsApp reminder that is noted when sent. */
export function RemindersPage() {
  const { message } = App.useApp()
  const qc = useQueryClient()
  const { data: company } = useCompany()
  const [overdueOnly, setOverdueOnly] = useState(true)
  const { data = [], isLoading } = useQuery({ queryKey: ['reminders-payments'], queryFn: () => api.get<Row[]>('/reminders/payments') })
  const rows = overdueOnly ? data.filter((r) => r.overdue > 0) : data

  const send = (r: Row) => {
    window.open(whatsAppLink(r.phone, reminderText(r, company?.name)), '_blank', 'noopener')
    api.post('/reminders/log', { kind: 'Payment', partyId: r.partyId, amount: r.overdue || r.balance })
      .then(() => qc.invalidateQueries({ queryKey: ['reminders-payments'] }))
      .catch((e) => message.error(errorText(e)))
  }

  return (
    <Card title="Payment reminders" extra={<Space><Switch checked={overdueOnly} onChange={setOverdueOnly} /> Overdue only</Space>}>
      <Row gutter={16} style={{ marginBottom: 16 }}>
        <Col xs={12} md={6}><Statistic title="Customers owing" value={data.length} /></Col>
        <Col xs={12} md={6}><Statistic title="Outstanding" value={rupees(data.reduce((s, r) => s + r.balance, 0))} /></Col>
        <Col xs={12} md={6}><Statistic title="Overdue" value={rupees(data.reduce((s, r) => s + r.overdue, 0))} styles={{ content: { color: '#cf1322' } }} /></Col>
        <Col xs={12} md={6}><Statistic title="Overdue customers" value={data.filter((r) => r.overdue > 0).length} /></Col>
      </Row>
      <Typography.Paragraph type="secondary">
        Remind opens WhatsApp with the message typed in; press send there. Overdue means past the bill's due date (bill date plus the customer's credit days).
      </Typography.Paragraph>
      <Table<Row> rowKey="partyId" size="small" loading={isLoading} dataSource={rows} pagination={{ pageSize: 50, hideOnSinglePage: true }} scroll={{ x: 900 }}
        columns={[
          { title: 'Customer', dataIndex: 'name', render: (v, r) => <><b>{v}</b>{r.city && <div style={{ fontSize: 12, color: '#64748b' }}>{r.city}</div>}</> },
          { title: 'Phone', dataIndex: 'phone' },
          { title: 'Outstanding', dataIndex: 'balance', align: 'right', render: rupees, sorter: (a, b) => a.balance - b.balance },
          { title: 'Overdue', dataIndex: 'overdue', align: 'right', render: (v) => v > 0 ? <Typography.Text type="danger">{rupees(v)}</Typography.Text> : '—', sorter: (a, b) => a.overdue - b.overdue },
          { title: 'Days late', dataIndex: 'daysOverdue', align: 'right', render: (v) => v > 0 ? <Tag color={v > 60 ? 'red' : v > 30 ? 'orange' : 'gold'}>{v}</Tag> : '', sorter: (a, b) => a.daysOverdue - b.daysOverdue },
          { title: 'Last reminded', dataIndex: 'lastReminded', render: (v, r) => v ? <Tooltip title={`${r.timesReminded} reminder${r.timesReminded > 1 ? 's' : ''} sent`}>{dateTime(v)}</Tooltip> : <Typography.Text type="secondary">never</Typography.Text> },
          {
            title: '', fixed: 'right', width: 110, render: (_, r) => canWhatsApp(r.phone)
              ? <Button size="small" icon={<WhatsAppOutlined />} onClick={() => send(r)}>Remind</Button>
              : <Tooltip title="Add a 10-digit mobile number in Masters → Customers & suppliers"><Typography.Text type="secondary">no mobile</Typography.Text></Tooltip>,
          },
        ]} />
    </Card>
  )
}
