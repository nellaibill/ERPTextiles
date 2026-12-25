import { useState } from 'react'
import { App, Button, Form, Modal, Space, Typography } from 'antd'
import { PlusOutlined } from '@ant-design/icons'
import { useQueryClient } from '@tanstack/react-query'
import { api, ApiError } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { errorText, FieldGrid, showFieldErrors } from '../../components/forms'
import type { VariantInfo } from '../../components/VariantPicker'
import { useCompany } from '../admin/CompanyPage'
import { blankVariant, fillFromCategory, itemFields, type Item, type Variant } from './ItemsPage'

/** One size/colour of an item just added, with how many were typed against it. */
export type NewItemLine = { variant: VariantInfo; qty: number }

const key = (size?: string | null, color?: string | null) => `${(size ?? '').trim().toUpperCase()}|${(color ?? '').trim().toUpperCase()}`

/**
 * "New item" on stock and purchase screens: add an item that is not in the list yet, with its sizes, colours and
 * how many are in hand, without leaving the entry. A new shop counting its shelves types each item once.
 * Hands back the sizes that got a quantity (all of them if none did) so the screen can add them as lines.
 */
export function NewItemButton({ qtyLabel = 'Qty', onAdded }: { qtyLabel?: string; onAdded: (lines: NewItemLine[]) => void }) {
  const { message } = App.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const { data: company } = useCompany()
  const [form] = Form.useForm()
  const [open, setOpen] = useState(false)
  const [saving, setSaving] = useState(false)
  const [added, setAdded] = useState(0)

  if (!can(P.MastersEdit)) return null

  const start = () => {
    form.resetFields()
    form.setFieldsValue({ isActive: true, kind: 'Piece', trackLots: false, reorderLevel: 0, variants: [blankVariant()] })
    setAdded(0)
    setOpen(true)
  }

  const save = async (another: boolean) => {
    const values = await form.validateFields()
    const typed: Variant[] = values.variants ?? []
    const qtyOf = new Map(typed.map((v) => [key(v.size, v.color), v.qty ?? 0]))
    setSaving(true)
    try {
      const item = await api.post<Item>('/masters/items', {
        ...values, id: 0, version: 0, variants: typed.map(({ qty: _qty, ...v }) => ({ ...v, id: 0 })),
      })
      const ids = item.variants.filter((v) => v.isActive).map((v) => v.id)
      const infos = await api.get<VariantInfo[]>('/masters/variants/by-ids', { ids: ids.join(',') })
      const order = new Map(ids.map((id, i) => [id, i]))
      const lines = infos
        .sort((a, b) => (order.get(a.variantId) ?? 0) - (order.get(b.variantId) ?? 0))
        .map((variant) => ({ variant, qty: qtyOf.get(key(variant.size, variant.color)) ?? 0 }))
      const counted = lines.filter((l) => l.qty > 0)
      onAdded(counted.length ? counted : lines)
      qc.invalidateQueries({ queryKey: ['/masters/items'] })
      message.success(`${item.name} added`)
      if (!another) return setOpen(false)
      // Next item of the same kind: keep how it is classed and taxed, clear what it is.
      const keep = form.getFieldsValue(['kind', 'categoryId', 'brandId', 'material', 'hsnCode', 'uomId', 'taxGroupId', 'trackLots', 'reorderLevel'])
      form.resetFields()
      form.setFieldsValue({ ...keep, isActive: true, variants: [blankVariant()] })
      setAdded((n) => n + 1)
    } catch (e) {
      // A size's price sits in the grid, which shows no message of its own: say it here as well.
      const inGrid = e instanceof ApiError && Object.keys(e.errors ?? {}).some((k) => k.toLowerCase().startsWith('variants'))
      if (!showFieldErrors(form, e) || inGrid) message.error(errorText(e))
    } finally {
      setSaving(false)
    }
  }

  return (
    <>
      <Button icon={<PlusOutlined />} onClick={start}>New item</Button>
      <Modal
        title="New item"
        open={open}
        width={1100}
        onCancel={() => setOpen(false)}
        // Esc or a stray click outside must not throw away a half-typed item: close with the buttons only.
        keyboard={false}
        mask={{ closable: false }}
        destroyOnHidden
        footer={
          <Space>
            {added > 0 && <Typography.Text type="secondary">{added} added so far</Typography.Text>}
            <Button onClick={() => setOpen(false)}>Close</Button>
            <Button loading={saving} onClick={() => save(true)}>Save and add another</Button>
            <Button type="primary" loading={saving} onClick={() => save(false)}>Save</Button>
          </Space>
        }
      >
        <Typography.Paragraph type="secondary" style={{ marginTop: 0 }}>
          Type the sizes and colours, press Generate, then fill in the {qtyLabel.toLowerCase()} and prices of each. Every size and
          colour gets its own barcode.
        </Typography.Paragraph>
        <Form form={form} layout="vertical" requiredMark="optional" onValuesChange={(changed) => fillFromCategory(changed, form)}>
          <FieldGrid fields={itemFields(company, qtyLabel)} form={form} isNew />
        </Form>
      </Modal>
    </>
  )
}
