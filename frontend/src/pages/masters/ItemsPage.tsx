import { useState } from 'react'
import { Button, Col, Form, Input, InputNumber, Row, Select, Space, Switch, Tag, Typography, type FormInstance } from 'antd'
import { DeleteOutlined, PlusOutlined, ThunderboltOutlined } from '@ant-design/icons'
import { useNavigate } from 'react-router'
import { api, type Paged } from '../../api/client'
import { P } from '../../auth/store'
import { activeTag, CrudPage } from '../../components/CrudPage'
import type { Field } from '../../components/forms'
import { money } from '../../lib/format'
import { useCompany, type Company } from '../admin/CompanyPage'
import { useFeature } from '../../licence'

export type Variant = {
  id: number; sku?: string; barcode?: string; size?: string; color?: string; mrp: number; salePrice: number; wholesalePrice: number; purchasePrice: number; isActive: boolean
  /** Only on the quick "new item" form: how many are in hand now. Not sent to the server. */
  qty?: number
}
export type Item = {
  id: number; code: string; name: string; categoryId: number; categoryName?: string; brandName?: string; hsnCode: string; uomId: number; uomCode?: string
  taxGroupId: number; taxGroupName?: string; kind: string; trackLots: boolean; isActive: boolean; variants: Variant[]
  field1?: string | null; field2?: string | null; field3?: string | null
}

export const blankVariant = (p?: Partial<Variant>): Variant => ({ id: 0, mrp: 0, salePrice: 0, wholesalePrice: 0, purchasePrice: 0, isActive: true, ...p })

/**
 * Choosing a category fills the HSN code, unit and GST from another item of that category, when they are still
 * blank: most items of one category share them, so a new shop types them once, not for every item.
 */
export async function fillFromCategory(changed: Record<string, any>, form: FormInstance) {
  const categoryId = changed.categoryId
  if (!categoryId) return
  const blank = (n: string) => { const v = form.getFieldValue(n); return v == null || v === '' }
  if (!['hsnCode', 'uomId', 'taxGroupId'].some(blank)) return
  const like = (await api.get<Paged<Item>>('/masters/items', { type: categoryId, pageSize: 1, active: true })).items[0]
  if (!like || form.getFieldValue('categoryId') !== categoryId) return
  const patch: Record<string, unknown> = {}
  if (blank('hsnCode')) patch.hsnCode = like.hsnCode
  if (blank('uomId')) patch.uomId = like.uomId
  if (blank('taxGroupId')) patch.taxGroupId = like.taxGroupId
  if (!form.isFieldTouched('kind')) { patch.kind = like.kind; patch.trackLots = like.trackLots }
  form.setFieldsValue(patch)
}

export function VariantsEditor({ form, qtyLabel }: { form: FormInstance; qtyLabel?: string }) {
  const kind = Form.useWatch('kind', form)
  const [sizes, setSizes] = useState<string[]>([])
  const [colors, setColors] = useState<string[]>([])

  const generate = () => {
    const current: Variant[] = form.getFieldValue('variants') ?? []
    const template = current[0] ?? blankVariant()
    const s = sizes.length ? sizes : [undefined]
    const c = colors.length ? colors : [undefined]
    const key = (a?: string, b?: string) => `${(a ?? '').toUpperCase()}|${(b ?? '').toUpperCase()}`
    const have = new Set(current.map((v) => key(v.size, v.color)))
    const added: Variant[] = []
    s.forEach((size) => c.forEach((color) => {
      if (!have.has(key(size, color)))
        added.push(blankVariant({ size, color, mrp: template.mrp, salePrice: template.salePrice, wholesalePrice: template.wholesalePrice, purchasePrice: template.purchasePrice }))
    }))
    // Replace a single empty default row instead of keeping it alongside the matrix.
    const keep = current.length === 1 && !current[0].id && !current[0].size && !current[0].color ? [] : current
    form.setFieldValue('variants', [...keep, ...added])
  }

  const num = (name: (string | number)[]) => (
    <Form.Item name={name} noStyle>
      <InputNumber size="small" min={0} precision={2} style={{ width: 92 }} />
    </Form.Item>
  )

  return (
    <div>
      <Space wrap style={{ marginBottom: 8 }}>
        <Select mode="tags" placeholder="Sizes e.g. S, M, L, 40, 42" value={sizes} onChange={setSizes} style={{ minWidth: 240 }} tokenSeparators={[',']} />
        <Select mode="tags" placeholder="Colours e.g. Red, Blue" value={colors} onChange={setColors} style={{ minWidth: 240 }} tokenSeparators={[',']} />
        <Button icon={<ThunderboltOutlined />} onClick={generate} disabled={!sizes.length && !colors.length}>
          Generate variants
        </Button>
      </Space>
      <Form.List name="variants">
        {(fields, { add, remove }) => (
          <div style={{ overflowX: 'auto' }}>
            <table className="variants-grid" style={{ borderCollapse: 'collapse', width: '100%' }}>
              <thead>
                <tr style={{ textAlign: 'left', fontSize: 12, color: '#666' }}>
                  <th>Size</th><th>Colour</th>{qtyLabel && <th>{qtyLabel}</th>}<th>SKU</th><th>Barcode</th><th>MRP</th><th>Sale price</th><th>Wholesale</th><th>Cost</th><th>Active</th><th />
                </tr>
              </thead>
              <tbody>
                {fields.map((f) => (
                  <tr key={f.key}>
                    <td><Form.Item name={[f.name, 'size']} noStyle><Input size="small" style={{ width: 70 }} /></Form.Item></td>
                    <td><Form.Item name={[f.name, 'color']} noStyle><Input size="small" style={{ width: 100 }} /></Form.Item></td>
                    {qtyLabel && (
                      <td><Form.Item name={[f.name, 'qty']} noStyle><InputNumber size="small" min={0} precision={kind === 'Fabric' ? 2 : 0} style={{ width: 80 }} aria-label={qtyLabel} /></Form.Item></td>
                    )}
                    <td><Form.Item name={[f.name, 'sku']} noStyle><Input size="small" placeholder="auto" style={{ width: 150 }} /></Form.Item></td>
                    <td><Form.Item name={[f.name, 'barcode']} noStyle><Input size="small" placeholder="auto" style={{ width: 110 }} /></Form.Item></td>
                    <td>{num([f.name, 'mrp'])}</td>
                    <td>{num([f.name, 'salePrice'])}</td>
                    <td>{num([f.name, 'wholesalePrice'])}</td>
                    <td>{num([f.name, 'purchasePrice'])}</td>
                    <td><Form.Item name={[f.name, 'isActive']} valuePropName="checked" noStyle><Switch size="small" /></Form.Item></td>
                    <td><Button size="small" type="text" danger icon={<DeleteOutlined />} onClick={() => remove(f.name)} aria-label="Remove variant" /></td>
                  </tr>
                ))}
              </tbody>
            </table>
            <Button size="small" icon={<PlusOutlined />} onClick={() => add(blankVariant())} style={{ marginTop: 8 }}>
              Add variant
            </Button>
          </div>
        )}
      </Form.List>
      <Typography.Paragraph type="secondary" style={{ fontSize: 12, marginTop: 8, marginBottom: 0 }}>
        Each size/colour is a separate stock item with its own barcode. Leave SKU and barcode blank to generate them. Removed variants that were
        already used are marked inactive instead of deleted.
      </Typography.Paragraph>
    </div>
  )
}

export function ItemsPage() {
  const nav = useNavigate()
  const { data: company } = useCompany()
  const details = (r: Item) => [[company?.itemField1, r.field1], [company?.itemField2, r.field2], [company?.itemField3, r.field3]]
    .filter(([label, value]) => label && value).map(([label, value]) => `${label}: ${value}`).join(' · ')
  return (
    <CrudPage<Item>
      title="Items"
      url="/masters/items"
      viewPerm={P.MastersView}
      editPerm={P.MastersEdit}
      activeFilter
      modalWidth={1100}
      defaults={{ isActive: true, kind: 'Piece', trackLots: false, reorderLevel: 0, variants: [blankVariant()] }}
      toolbar={<Button onClick={() => nav('/inventory/labels')}>Print labels</Button>}
      columns={[
        { title: 'Code', dataIndex: 'code', width: 100 },
        { title: 'Item', dataIndex: 'name', render: (v: string, r) => <>{v}{details(r) && <div style={{ fontSize: 12, color: '#64748b' }}>{details(r)}</div>}</> },
        { title: 'Category', dataIndex: 'categoryName' },
        { title: 'Brand', dataIndex: 'brandName' },
        { title: 'HSN', dataIndex: 'hsnCode', width: 80 },
        { title: 'Unit', dataIndex: 'uomCode', width: 70 },
        { title: 'GST', dataIndex: 'taxGroupName' },
        {
          title: 'Variants',
          dataIndex: 'variants',
          render: (v: Variant[], r) => (
            <Space size={4} wrap>
              {v.filter((x) => x.isActive).slice(0, 4).map((x) => (
                <Tag key={x.id}>{[x.size, x.color].filter(Boolean).join(' / ') || 'Default'} · ₹{money(x.salePrice)}</Tag>
              ))}
              {v.filter((x) => x.isActive).length > 4 && <Tag>+{v.filter((x) => x.isActive).length - 4}</Tag>}
              {r.trackLots && <Tag color="purple">Lots</Tag>}
            </Space>
          ),
        },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 90 },
      ]}
      fields={itemFields(company)}
      onValuesChange={fillFromCategory}
    />
  )
}

/** The item form's fields; with qtyLabel, the sizes grid also asks how many are in hand (quick entry from stock screens). */
export function itemFields(company: Company | undefined, qtyLabel?: string): Field[] {
  return [
    { name: 'name', label: 'Item name', required: true, span: 12 },
    { name: 'code', label: 'Code', span: 6, extra: 'Blank = automatic' },
    { name: 'kind', label: 'Sold as', type: 'select', span: 6, required: true, options: [
      { value: 'Piece', label: 'Pieces (saree, dhoti, garment)' }, { value: 'Fabric', label: 'Fabric by length' }] },
    { name: 'categoryId', label: 'Category', type: 'entity', url: '/masters/categories', required: true, span: 6 },
    { name: 'brandId', label: 'Brand', type: 'entity', url: '/masters/brands', span: 6 },
    { name: 'material', label: 'Material', span: 6, placeholder: 'Cotton, silk, polyester…' },
    { name: 'hsnCode', label: 'HSN code', required: true, span: 6 },
    { name: 'uomId', label: 'Unit', type: 'entity', url: '/masters/uoms', labelOf: (r) => `${r.code} - ${r.name}`, required: true, span: 6 },
    { name: 'taxGroupId', label: 'GST', type: 'entity', url: '/masters/tax-groups', required: true, span: 6 },
    { name: 'reorderLevel', label: 'Reorder level', type: 'number', min: 0, precision: 3, span: 6 },
    {
      name: 'flags', label: 'Options', type: 'custom', span: 6,
      render: () => <ItemFlags />,
    },
    // The shop's own extra details, named in Company & settings.
    ...(['itemField1', 'itemField2', 'itemField3'] as const).flatMap((k, i) => company?.[k]
      ? [{ name: `field${i + 1}`, label: company[k]!, span: 6, maxLength: 100 }] : []),
    { name: 'description', label: 'Description', type: 'textarea', span: 24 },
    { name: 'variants', label: 'Sizes, colours and prices', type: 'custom', span: 24, render: (form) => <VariantsEditor form={form} qtyLabel={qtyLabel} /> },
  ]
}

/** Item options. Tracking rolls / lots is in the Gold plan, so Silver shops don't see the switch. */
function ItemFlags() {
  const lots = useFeature()('rolls-lots')
  return (
    <Row gutter={8}>
      {lots && <Col><Form.Item name="trackLots" valuePropName="checked" noStyle><Switch size="small" /></Form.Item> <span style={{ marginRight: 12 }}>Track rolls / lots</span></Col>}
      <Col><Form.Item name="isActive" valuePropName="checked" noStyle><Switch size="small" /></Form.Item> Active</Col>
    </Row>
  )
}
