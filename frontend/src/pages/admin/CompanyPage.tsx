import { useEffect, useState } from 'react'
import { Alert, App, Button, Card, Col, Form, Input, Row, Select, Switch } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { errorText, showFieldErrors } from '../../components/forms'
import { stateName, stateOptions } from '../../lib/states'

export type Company = {
  name: string; legalName?: string; gstin?: string; stateCode: string; stateName: string; address?: string; city?: string
  pincode?: string; phone?: string; email?: string; allowNegativeStock: boolean; roundOffTotals: boolean
  posPriceIncludesTax: boolean; invoiceFooter?: string; bankDetails?: string
  itemField1?: string | null; itemField2?: string | null; itemField3?: string | null; showItemFieldsOnBill?: boolean
}

export const useCompany = () => useQuery({ queryKey: ['company'], queryFn: () => api.get<Company>('/admin/company'), staleTime: 300_000 })

export function CompanyPage() {
  const { message } = App.useApp()
  const can = useCan()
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
          <Col span={12}><Form.Item name="email" label="Email"><Input /></Form.Item></Col>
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
        <Button type="primary" htmlType="submit" loading={saving}>Save settings</Button>
      </Form>
    </Card>
  )
}
