import { useEffect, useState } from 'react'
import { Alert, App, Button, Card, Col, Divider, Form, Input, InputNumber, Radio, Row, Select, Switch } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { errorText, showFieldErrors } from '../../components/forms'
import { LogoInput } from '../../components/LogoInput'
import { stateName, stateOptions } from '../../lib/states'
import { useFeature } from '../../licence'

export type Company = {
  name: string; legalName?: string; gstin?: string; stateCode: string; stateName: string; address?: string; city?: string
  pincode?: string; phone?: string; email?: string; allowNegativeStock: boolean; roundOffTotals: boolean
  posPriceIncludesTax: boolean; invoiceFooter?: string; bankDetails?: string
  itemField1?: string | null; itemField2?: string | null; itemField3?: string | null; showItemFieldsOnBill?: boolean
  // How bills print
  tagline?: string | null; logoDataUrl?: string | null; upiId?: string | null; receiptWidthMm?: number
  billShowBiller?: boolean; billShowSalesman?: boolean; billShowItemCode?: boolean; billShowHsn?: boolean
  billShowLineTax?: boolean; billHsnSummary?: boolean; billShowInclusiveNote?: boolean; billCopyLabel?: string | null
  // Loyalty points on counter bills
  loyaltyEnabled?: boolean; loyaltyPointsPer100?: number; loyaltyPointValue?: number; loyaltyMinRedeem?: number
  /** The owner's WhatsApp number: the day summary goes there in one click. */
  ownerPhone?: string | null
}

const billSwitches: { name: keyof Company; label: string; extra?: string }[] = [
  { name: 'billShowBiller', label: 'Who made the bill', extra: 'The user who billed it, as "Billed by".' },
  { name: 'billShowSalesman', label: 'Salesman', extra: "Each item's salesman code (EMP) and the bill's salesman." },
  { name: 'billShowItemCode', label: 'Item code', extra: 'The barcode / SKU under each item.' },
  { name: 'billShowHsn', label: 'HSN code', extra: 'Next to each item.' },
  { name: 'billShowLineTax', label: 'GST under each item', extra: 'Taxable value, CGST and SGST for each line.' },
  { name: 'billHsnSummary', label: 'GST summary by HSN', extra: 'Off: one row per GST rate.' },
  { name: 'billShowInclusiveNote', label: '"Prices include GST" line', extra: 'When counter prices include GST.' },
]

export const useCompany = () => useQuery({ queryKey: ['company'], queryFn: () => api.get<Company>('/admin/company'), staleTime: 300_000 })

export function CompanyPage() {
  const { message } = App.useApp()
  const can = useCan()
  const loyalty = useFeature()('loyalty')
  const qc = useQueryClient()
  const [form] = Form.useForm()
  const [saving, setSaving] = useState(false)
  const { data } = useCompany()

  useEffect(() => {
    if (data) form.setFieldsValue(data)
  }, [data, form])

  const save = async (v: Company) => {
    setSaving(true)
    try {
      const saved = await api.put<Company>('/admin/company', { ...v, stateName: stateName(v.stateCode) })
      qc.setQueryData(['company'], saved)
      message.success('Company settings saved')
    } catch (e) {
      if (!showFieldErrors(form, e)) message.error(errorText(e))
    } finally {
      setSaving(false)
    }
  }

  return (
    <Card title="Company & settings">
      {data && !data.stateCode && (
        <Alert type="warning" showIcon style={{ marginBottom: 16 }} title="Set your GSTIN and state. The state decides whether bills charge CGST + SGST or IGST." />
      )}
      <Form form={form} layout="vertical" onFinish={save} disabled={!can(P.AdminSettings)}>
        <Row gutter={16}>
          <Col span={12}><Form.Item name="name" label="Shop / trade name" rules={[{ required: true }]}><Input /></Form.Item></Col>
          <Col span={12}><Form.Item name="legalName" label="Legal name (as in GST registration)"><Input /></Form.Item></Col>
          <Col span={8}><Form.Item name="gstin" label="GSTIN"><Input maxLength={15} style={{ textTransform: 'uppercase' }} /></Form.Item></Col>
          <Col span={8}><Form.Item name="stateCode" label="State"><Select options={stateOptions} showSearch={{ optionFilterProp: 'label' }} /></Form.Item></Col>
          <Col span={8}><Form.Item name="phone" label="Phone"><Input /></Form.Item></Col>
          <Col span={12}><Form.Item name="address" label="Address"><Input.TextArea rows={2} /></Form.Item></Col>
          <Col span={6}><Form.Item name="city" label="City"><Input /></Form.Item></Col>
          <Col span={6}><Form.Item name="pincode" label="PIN code"><Input /></Form.Item></Col>
          <Col span={6}><Form.Item name="email" label="Email"><Input /></Form.Item></Col>
          <Col span={6}>
            <Form.Item name="ownerPhone" label="Owner's WhatsApp" extra="The day summary goes here in one click."
              rules={[{ pattern: /^(\+?91[\s-]?|0)?[6-9]\d{4}[\s-]?\d{5}$/, message: '10-digit mobile number' }]}>
              <Input inputMode="tel" placeholder="98765 43210" />
            </Form.Item>
          </Col>
          <Col span={12}><Form.Item name="bankDetails" label="Bank details (printed on wholesale invoices)"><Input.TextArea rows={2} /></Form.Item></Col>
          <Col span={24}><Form.Item name="invoiceFooter" label="Bill footer / terms"><Input.TextArea rows={2} placeholder="Goods once sold will not be taken back without the bill…" /></Form.Item></Col>
          <Col span={8}><Form.Item name="posPriceIncludesTax" label="Counter prices include GST" valuePropName="checked"><Switch /></Form.Item></Col>
          <Col span={8}><Form.Item name="roundOffTotals" label="Round bill totals to the rupee" valuePropName="checked"><Switch /></Form.Item></Col>
          <Col span={8}><Form.Item name="allowNegativeStock" label="Allow billing with no stock" valuePropName="checked" extra="Off: billing is blocked when stock would go below zero."><Switch /></Form.Item></Col>
          <Col span={24}>
            <Form.Item label="Extra item details" style={{ marginBottom: 4 }}
              extra="Name up to three details you keep for each item, e.g. Design no., GSM, Fit, Sleeve. They appear on the item form, can be searched at the counter, and can be printed on bills.">
              <Row gutter={8}>
                <Col span={6}><Form.Item name="itemField1" noStyle><Input maxLength={30} placeholder="e.g. Design no." /></Form.Item></Col>
                <Col span={6}><Form.Item name="itemField2" noStyle><Input maxLength={30} placeholder="e.g. GSM" /></Form.Item></Col>
                <Col span={6}><Form.Item name="itemField3" noStyle><Input maxLength={30} placeholder="e.g. Fit" /></Form.Item></Col>
                <Col span={6}><Form.Item name="showItemFieldsOnBill" valuePropName="checked" noStyle><Switch /></Form.Item> Print on bills</Col>
              </Row>
            </Form.Item>
          </Col>
        </Row>

        <Divider titlePlacement="start">Bills and printing</Divider>
        <Row gutter={16}>
          <Col span={12}><Form.Item name="logoDataUrl" label="Logo" extra="Printed at the top of every bill. PNG, JPEG or WebP, under 280 KB."><LogoInput /></Form.Item></Col>
          <Col span={12}><Form.Item name="tagline" label="Second line under the name" extra="For example the shop name or a slogan in Tamil."><Input maxLength={120} placeholder="e.g. தரத்தின் தாயகம்" /></Form.Item></Col>
          <Col span={8}>
            <Form.Item name="receiptWidthMm" label="Counter receipt paper">
              <Radio.Group optionType="button" options={[{ value: 80, label: '80 mm roll' }, { value: 58, label: '58 mm roll' }]} />
            </Form.Item>
          </Col>
          <Col span={8}><Form.Item name="billCopyLabel" label="Copy label" extra='Printed under the title, e.g. "Customer Copy".'><Input maxLength={40} /></Form.Item></Col>
          <Col span={8}>
            <Form.Item name="upiId" label="Shop UPI ID" extra="Bills with money still to pay print a UPI QR for that amount.">
              <Input maxLength={60} placeholder="e.g. myshop@okaxis" />
            </Form.Item>
          </Col>
          {billSwitches.map((s) => (
            <Col key={s.name} xs={12} md={6}>
              <Form.Item name={s.name} label={s.label} valuePropName="checked" extra={s.extra}><Switch /></Form.Item>
            </Col>
          ))}
        </Row>

        <Divider titlePlacement="start">Loyalty points</Divider>
        <Row gutter={16}>
          <Col xs={24} md={6}>
            <Form.Item name="loyaltyEnabled" label="Give loyalty points" valuePropName="checked"
              extra={loyalty ? "On counter bills, kept by the customer's mobile number." : 'Loyalty points are in the Gold plan (Administration → Licence).'}>
              <Switch disabled={!loyalty} />
            </Form.Item>
          </Col>
          <Col xs={8} md={6}>
            <Form.Item name="loyaltyPointsPer100" label="Points per ₹100" extra="On what is paid other than by points.">
              <InputNumber min={0.01} max={100} step={0.5} style={{ width: '100%' }} />
            </Form.Item>
          </Col>
          <Col xs={8} md={6}>
            <Form.Item name="loyaltyPointValue" label="One point is worth" extra="When the customer pays with points.">
              <InputNumber min={0.01} max={100} precision={2} prefix="₹" style={{ width: '100%' }} />
            </Form.Item>
          </Col>
          <Col xs={8} md={6}>
            <Form.Item name="loyaltyMinRedeem" label="Use from (points)" extra="Points a customer needs before using them.">
              <InputNumber min={0} max={100000} precision={0} style={{ width: '100%' }} />
            </Form.Item>
          </Col>
        </Row>
        <Button type="primary" htmlType="submit" loading={saving}>Save settings</Button>
      </Form>
    </Card>
  )
}
