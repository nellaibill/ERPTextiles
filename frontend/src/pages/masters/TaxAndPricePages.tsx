import { Button, DatePicker, Form, InputNumber, Space, Tag, Typography } from 'antd'
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import dayjs, { type Dayjs } from 'dayjs'
import { P } from '../../auth/store'
import { activeTag, CrudPage } from '../../components/CrudPage'
import { VariantPicker } from '../../components/VariantPicker'
import { date, money } from '../../lib/format'

type Slab = { effectiveFrom: string; maxUnitValue?: number | null; ratePercent: number }
type TaxGroup = { id: number; name: string; isActive: boolean; slabs: Slab[] }

export function TaxGroupsPage() {
  return (
    <CrudPage<TaxGroup>
      title="Tax groups"
      url="/masters/tax-groups"
      viewPerm={P.MastersView}
      editPerm={P.MastersEdit}
      modalWidth={760}
      defaults={{ isActive: true, slabs: [{ effectiveFrom: dayjs('2017-07-01'), ratePercent: 5 }] }}
      toForm={(r) => ({ ...r, slabs: r.slabs.map((s) => ({ ...s, effectiveFrom: dayjs(s.effectiveFrom) })) })}
      fromForm={(v, row) => ({
        ...row, ...v,
        slabs: (v.slabs ?? []).map((s: { effectiveFrom: Dayjs; maxUnitValue?: number; ratePercent: number }) => ({
          ...s, effectiveFrom: s.effectiveFrom.format('YYYY-MM-DD'), maxUnitValue: s.maxUnitValue ?? null,
        })),
      })}
      columns={[
        { title: 'Tax group', dataIndex: 'name' },
        {
          title: 'Rates',
          dataIndex: 'slabs',
          render: (slabs: Slab[]) => {
            const latest = slabs.reduce((m, s) => (s.effectiveFrom > m ? s.effectiveFrom : m), '')
            return (
              <Space size={4} wrap>
                {slabs.filter((s) => s.effectiveFrom === latest).map((s, i) => (
                  <Tag key={i} color="blue">{s.ratePercent}%{s.maxUnitValue ? ` up to ₹${money(s.maxUnitValue)}` : i > 0 ? ' above' : ''}</Tag>
                ))}
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>from {date(latest)}</Typography.Text>
              </Space>
            )
          },
        },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 90 },
      ]}
      fields={[
        { name: 'name', label: 'Name', required: true },
        { name: 'isActive', label: 'Active', type: 'switch' },
        {
          name: 'slabs', label: 'Rates', type: 'custom', span: 24,
          extra: 'For value-based rates add one row per slab with the same date: the first row whose limit covers the per-piece taxable value applies. Leave the limit empty for "no limit". Add rows with a later date when the law changes.',
          render: () => (
            <Form.List name="slabs">
              {(fields, { add, remove }) => (
                <>
                  {fields.map((f) => (
                    <Space key={f.key} style={{ display: 'flex', marginBottom: 6 }}>
                      <Form.Item name={[f.name, 'effectiveFrom']} noStyle rules={[{ required: true }]}>
                        <DatePicker format="DD-MM-YYYY" placeholder="Effective from" />
                      </Form.Item>
                      <Form.Item name={[f.name, 'maxUnitValue']} noStyle>
                        <InputNumber min={0} precision={2} prefix="≤ ₹" placeholder="No limit" style={{ width: 160 }} />
                      </Form.Item>
                      <Form.Item name={[f.name, 'ratePercent']} noStyle rules={[{ required: true }]}>
                        <InputNumber min={0} max={100} precision={2} suffix="%" style={{ width: 110 }} />
                      </Form.Item>
                      <Button type="text" danger icon={<DeleteOutlined />} onClick={() => remove(f.name)} aria-label="Remove rate" />
                    </Space>
                  ))}
                  <Button size="small" icon={<PlusOutlined />} onClick={() => add({ effectiveFrom: dayjs(), ratePercent: 5 })}>Add rate</Button>
                </>
              )}
            </Form.List>
          ),
        },
      ]}
    />
  )
}

type PriceItem = { variantId: number; variantName?: string; sku?: string; price: number }
type PriceList = { id: number; name: string; isActive: boolean; items: PriceItem[] }

export function PriceListsPage() {
  return (
    <CrudPage<PriceList>
      title="Price lists"
      url="/masters/price-lists"
      viewPerm={P.MastersView}
      editPerm={P.MastersEdit}
      modalWidth={820}
      defaults={{ isActive: true, items: [] }}
      columns={[
        { title: 'Price list', dataIndex: 'name' },
        { title: 'Items', dataIndex: 'items', render: (i: PriceItem[]) => `${i.length} items` },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 90 },
      ]}
      fields={[
        { name: 'name', label: 'Name', required: true, extra: 'Assign a price list to a customer to bill them at these prices.' },
        { name: 'isActive', label: 'Active', type: 'switch' },
        {
          name: 'items', label: 'Prices', type: 'custom', span: 24,
          render: (form) => (
            <Form.List name="items">
              {(fields, { add, remove }) => (
                <>
                  {fields.map((f) => (
                    <Space key={f.key} style={{ display: 'flex', marginBottom: 6 }}>
                      <Form.Item name={[f.name, 'variantId']} noStyle rules={[{ required: true }]}>
                        <VariantPicker
                          style={{ width: 460 }}
                          initialLabel={form.getFieldValue(['items', f.name, 'variantName'])}
                          onSelect={(v) => {
                            form.setFieldValue(['items', f.name, 'variantId'], v.variantId)
                            form.setFieldValue(['items', f.name, 'variantName'], v.name)
                            if (!form.getFieldValue(['items', f.name, 'price'])) form.setFieldValue(['items', f.name, 'price'], v.wholesalePrice)
                          }}
                        />
                      </Form.Item>
                      <Form.Item name={[f.name, 'price']} noStyle rules={[{ required: true }]}>
                        <InputNumber min={0} precision={2} prefix="₹" style={{ width: 140 }} />
                      </Form.Item>
                      <Button type="text" danger icon={<DeleteOutlined />} onClick={() => remove(f.name)} aria-label="Remove price" />
                    </Space>
                  ))}
                  <Button size="small" icon={<PlusOutlined />} onClick={() => add({ price: 0 })}>Add item</Button>
                </>
              )}
            </Form.List>
          ),
        },
      ]}
    />
  )
}
