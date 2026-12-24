import { useState } from 'react'
import { Alert, App, Button, Col, DatePicker, Divider, Form, Input, InputNumber, Modal, Radio, Row, Select, Space, Tag, Tooltip, Typography } from 'antd'
import { CarOutlined, DownloadOutlined, WhatsAppOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import dayjs from 'dayjs'
import { api } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { errorText } from '../../components/forms'
import { date, money, rupees } from '../../lib/format'
import { canWhatsApp, whatsAppLink } from '../../lib/whatsapp'
import { docMeta, type TradeDoc } from './docMeta'

const EWAY_THRESHOLD = 50000
const PORTAL = 'https://ewaybillgst.gov.in'
const SALES_TYPES = ['Quotation', 'SalesOrder', 'DeliveryChallan', 'SalesInvoice', 'SalesReturn']

type Profit = { taxable: number; cost: number; profit: number; marginPercent: number | null; estimated: boolean }

/**
 * Gross profit of the bill on screen: taxable value less the cost of the goods. Drafts use today's purchase prices;
 * posted bills the cost recorded when posted. Only for those who may see reports (the counter doesn't see costs).
 */
export function ProfitLine({ doc, inputs }: { doc: TradeDoc; inputs: string }) {
  const can = useCan()
  const show = can(P.ReportsView) && SALES_TYPES.includes(doc.type) && doc.lines.length > 0 && doc.lines.every((l) => l.qty > 0)
  const { data: p } = useQuery({
    queryKey: ['doc-profit', doc.id, doc.status, inputs, doc.taxableAmount],
    queryFn: () => api.post<Profit>('/docs/profit', doc),
    enabled: show,
    staleTime: 60_000,
  })
  if (!show || !p) return null
  const low = p.marginPercent !== null && p.marginPercent < 5
  return (
    <Tooltip title={`Cost of goods ${rupees(p.cost)} ${p.estimated ? "at today's purchase prices" : 'as recorded when posted'}. Only staff who can see reports see this.`}>
      <Typography.Paragraph style={{ marginTop: 8, textAlign: 'right' }} type={p.profit < 0 ? 'danger' : low ? 'warning' : 'secondary'}>
        {p.profit < 0 ? 'Loss' : 'Gross profit'} {rupees(Math.abs(p.profit))}
        {p.marginPercent !== null && ` (${p.marginPercent}%)`}{p.estimated && ' · estimate'}
      </Typography.Paragraph>
    </Tooltip>
  )
}

/** Sends the bill's summary to the customer on WhatsApp and notes it was sent. */
export function WhatsAppBillButton({ doc, shopName, small }: { doc: TradeDoc; shopName?: string; small?: boolean }) {
  const { message } = App.useApp()
  if (doc.status !== 'Posted' || !SALES_TYPES.includes(doc.type)) return null
  const ok = canWhatsApp(doc.partyPhone)
  const send = () => {
    const meta = docMeta[doc.type]
    const lines = doc.lines.slice(0, 8).map((l) => `• ${l.description ?? l.sku} × ${l.qty}${l.uom ? ' ' + l.uom : ''} = ${rupees(l.lineTotal)}`)
    if (doc.lines.length > 8) lines.push(`• …and ${doc.lines.length - 8} more`)
    const text = [
      `Dear ${doc.partyName ?? 'customer'},`,
      `${meta.title} ${doc.docNo} dated ${date(doc.date)} from ${shopName ?? 'us'}:`,
      ...lines,
      `Total: ${rupees(doc.netAmount)}${doc.dueDate && doc.type === 'SalesInvoice' && doc.channel === 'Wholesale' ? ` · due by ${date(doc.dueDate)}` : ''}`,
      ...(doc.lrNo ? [`Sent by ${doc.transport ?? 'transport'}, LR no. ${doc.lrNo}`] : []),
      'Thank you for your business.',
    ].join('\n')
    window.open(whatsAppLink(doc.partyPhone, text), '_blank', 'noopener')
    if (doc.partyId) api.post('/reminders/log', { kind: 'Bill', partyId: doc.partyId, documentId: doc.id, amount: doc.netAmount }).catch(() => undefined)
    else message.info('Opened in WhatsApp. Press send there.')
  }
  return (
    <Tooltip title={ok ? `Send to ${doc.partyPhone}` : 'Add a 10-digit mobile number for this customer to send on WhatsApp.'}>
      <Button size={small ? 'small' : undefined} icon={<WhatsAppOutlined />} disabled={!ok} onClick={send}>WhatsApp</Button>
    </Tooltip>
  )
}

/** Posted wholesale invoices and delivery challans can carry an e-way bill. */
const ewayDoc = (doc: TradeDoc) =>
  doc.status === 'Posted' && ((doc.type === 'SalesInvoice' && doc.channel === 'Wholesale') || doc.type === 'DeliveryChallan')

/** Why goods leave on a challan: the e-way bill portal's outward sub-supply types. */
const challanPurposes = [
  { value: 'Others', label: 'Sent on approval / ahead of the invoice (others)' },
  { value: 'JobWork', label: 'Job work (dyeing, printing, stitching…)' },
  { value: 'OwnUse', label: 'Own use (to our other shop or godown)' },
  { value: 'Exhibition', label: 'Exhibition or fair' },
  { value: 'LineSales', label: 'Line sales' },
  { value: 'RecipientNotKnown', label: 'Buyer not known yet' },
]

/** E-way bill on a posted wholesale invoice or delivery challan: needed when goods over ₹50,000 move. */
export function EwayBillButton({ doc, onChanged }: { doc: TradeDoc; onChanged: () => void }) {
  const can = useCan()
  const [open, setOpen] = useState(false)
  if (!ewayDoc(doc)) return null
  return <>
    <Button icon={<CarOutlined />} onClick={() => setOpen(true)} disabled={!can(P.SalesEdit)}>
      E-way bill {doc.ewayBillNo ? <Tag color="green" style={{ marginInlineEnd: 0 }}>{doc.ewayBillNo}</Tag> : doc.netAmount > EWAY_THRESHOLD && <Tag color="orange" style={{ marginInlineEnd: 0 }}>needed</Tag>}
    </Button>
    <EwayBillModal doc={doc} open={open} onClose={() => setOpen(false)} onChanged={onChanged} />
  </>
}

/** Shown on a posted invoice over ₹50,000 that has no e-way bill number yet. */
export function EwayBillWarning({ doc }: { doc: TradeDoc }) {
  if (!ewayDoc(doc) || doc.ewayBillNo || doc.netAmount <= EWAY_THRESHOLD) return null
  return <Alert type="warning" showIcon style={{ marginBottom: 12 }}
    title={`This bill is over ${rupees(EWAY_THRESHOLD)}: the goods need an e-way bill before they leave. Use the E-way bill button.`} />
}

function EwayBillModal({ doc, open, onClose, onChanged }: { doc: TradeDoc; open: boolean; onClose: () => void; onChanged: () => void }) {
  const { message } = App.useApp()
  const [form] = Form.useForm()
  const [numberForm] = Form.useForm()
  const [busy, setBusy] = useState(false)
  const mode = Form.useWatch('mode', form)
  const purpose = Form.useWatch('purpose', form)
  const challan = doc.type === 'DeliveryChallan'

  const download = async () => {
    const v = await form.validateFields()
    setBusy(true)
    try {
      const r = await api.post<{ fileName: string; json: object; belowThreshold: boolean }>(`/docs/${doc.id}/eway-bill/file`, {
        ...v, transportDocDate: v.transportDocDate ? v.transportDocDate.format('YYYY-MM-DD') : null,
      })
      const blob = new Blob([JSON.stringify(r.json, null, 2)], { type: 'application/json' })
      const a = document.createElement('a')
      a.href = URL.createObjectURL(blob)
      a.download = r.fileName
      a.click()
      setTimeout(() => URL.revokeObjectURL(a.href), 1000)
      message.success(r.belowThreshold
        ? `File saved. This bill is not over ${rupees(EWAY_THRESHOLD)}, so the e-way bill is optional.`
        : 'File saved. Upload it on the e-way bill portal, then enter the number it gives below.')
      onChanged()
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  const record = async () => {
    const v = await numberForm.validateFields()
    setBusy(true)
    try {
      await api.put(`/docs/${doc.id}/eway-bill`, { ewayBillNo: v.ewayBillNo, ewayBillDate: v.ewayBillDate.format('YYYY-MM-DD') })
      message.success(`E-way bill number saved. It prints on the ${challan ? 'challan' : 'invoice'}.`)
      onChanged()
      onClose()
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  return (
    <Modal open={open} onCancel={onClose} title={`E-way bill for ${doc.docNo}`} footer={null} width={640} destroyOnHidden
      afterOpenChange={(o) => {
        if (!o) return
        form.resetFields()
        numberForm.resetFields()
        form.setFieldsValue({ mode: 'Road', distanceKm: 0, vehicleNo: doc.vehicleNo, transporterName: doc.transport, transportDocNo: doc.lrNo,
          ...(challan ? { purpose: 'Others', purposeNote: 'Sale on approval' } : {}) })
        numberForm.setFieldsValue({ ewayBillNo: doc.ewayBillNo, ewayBillDate: doc.ewayBillDate ? dayjs(doc.ewayBillDate) : dayjs() })
      }}>
      <Typography.Paragraph type="secondary">
        1. Fill in how the goods travel and download the file. 2. On <a href={PORTAL} target="_blank" rel="noopener noreferrer">ewaybillgst.gov.in</a>,
        choose e-Waybill → Generate Bulk and upload it (or type the same details there). 3. Enter the e-way bill number below.
      </Typography.Paragraph>
      <Typography.Paragraph>Bill value <b>{rupees(doc.netAmount)}</b>{doc.netAmount > EWAY_THRESHOLD ? ': e-way bill needed.' : `: not needed up to ${money(EWAY_THRESHOLD)}.`}</Typography.Paragraph>
      <Form form={form} layout="vertical">
        <Row gutter={12}>
          {challan && <>
            <Col span={purpose === 'Others' ? 14 : 24}>
              <Form.Item name="purpose" label="Why the goods are going" rules={[{ required: true }]}>
                <Select options={challanPurposes} />
              </Form.Item>
            </Col>
            {purpose === 'Others' && (
              <Col span={10}>
                <Form.Item name="purposeNote" label="In a few words" rules={[{ required: true, whitespace: true }]} extra="Up to 20 letters on the portal.">
                  <Input maxLength={20} />
                </Form.Item>
              </Col>
            )}
          </>}
          <Col span={24}>
            <Form.Item name="mode" label="Transport">
              <Radio.Group optionType="button" options={[{ value: 'Road', label: 'Road' }, { value: 'Rail', label: 'Rail' }, { value: 'Air', label: 'Air' }, { value: 'Ship', label: 'Ship' }]} />
            </Form.Item>
          </Col>
          <Col span={12}><Form.Item name="vehicleNo" label="Vehicle number" extra="e.g. TN39AB1234"><Input style={{ textTransform: 'uppercase' }} /></Form.Item></Col>
          <Col span={12}><Form.Item name="distanceKm" label="Distance (km)" extra="0 = portal works it out from PIN codes"><InputNumber min={0} max={4000} style={{ width: '100%' }} /></Form.Item></Col>
          <Col span={12}><Form.Item name="transporterName" label="Transporter / lorry service"><Input /></Form.Item></Col>
          <Col span={12}><Form.Item name="transporterId" label="Transporter GSTIN / id (optional)"><Input maxLength={15} style={{ textTransform: 'uppercase' }} /></Form.Item></Col>
          <Col span={12}><Form.Item name="transportDocNo" label={mode && mode !== 'Road' ? 'RR / airway bill / B/L no.' : 'LR no. (optional)'} rules={[{ required: !!mode && mode !== 'Road' }]}><Input /></Form.Item></Col>
          <Col span={12}><Form.Item name="transportDocDate" label="Its date"><DatePicker format="DD-MM-YYYY" style={{ width: '100%' }} /></Form.Item></Col>
        </Row>
        <Button type="primary" icon={<DownloadOutlined />} loading={busy} onClick={download}>Download file for the portal</Button>
      </Form>
      <Divider />
      <Form form={numberForm} layout="vertical">
        <Row gutter={12}>
          <Col span={12}>
            <Form.Item name="ewayBillNo" label="E-way bill number" rules={[{ required: true, pattern: /^\d{12}$/, message: '12 digits' }]}>
              <Input maxLength={12} inputMode="numeric" placeholder="12 digits from the portal" />
            </Form.Item>
          </Col>
          <Col span={12}><Form.Item name="ewayBillDate" label="Generated on" rules={[{ required: true }]}><DatePicker format="DD-MM-YYYY" style={{ width: '100%' }} /></Form.Item></Col>
        </Row>
        <Space>
          <Button loading={busy} onClick={record}>Save e-way bill number</Button>
          {doc.ewayBillNo && <Button danger type="text" disabled={busy} onClick={async () => {
            try { await api.del(`/docs/${doc.id}/eway-bill`); message.success('E-way bill number removed'); onChanged(); onClose() } catch (e) { message.error(errorText(e)) }
          }}>Remove</Button>}
        </Space>
      </Form>
    </Modal>
  )
}
