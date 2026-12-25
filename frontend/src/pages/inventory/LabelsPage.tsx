import { useEffect, useRef, useState } from 'react'
import { Alert, App, Button, Card, Col, InputNumber, Radio, Row, Space, Table, Typography } from 'antd'
import { DeleteOutlined, PrinterOutlined } from '@ant-design/icons'
import { useLocation, useNavigate } from 'react-router'
import { api } from '../../api/client'
import { errorText } from '../../components/forms'
import { Barcode } from '../../components/Barcode'
import { VariantPicker, type VariantInfo } from '../../components/VariantPicker'
import { money } from '../../lib/format'
import { useCompany } from '../admin/CompanyPage'

export type LabelRow = { key: string; code: string; title: string; detail?: string; mrp?: number; copies: number }

/** Most copies of one label in one go (the copies box allows this many). */
const maxCopies = 500

/** What a stock or purchase entry hands the labels page: one price tag per piece on each line. */
export type PriceTagsState = { priceTags: { variantId: number; qty: number }[]; source: string }

/** Opens the labels page with a price tag for every piece of these lines, e.g. `nav('/inventory/labels', { state: priceTags(lines, 'GRN/26-27/00004') })`. */
export const priceTags = (lines: { variantId: number; qty: number }[], source: string): PriceTagsState =>
  ({ priceTags: lines.filter((l) => l.variantId && l.qty > 0).map((l) => ({ variantId: l.variantId, qty: l.qty })), source })

/** Turns lines into label rows: pieces get one tag each; fabric sold by length gets none (its rolls have roll labels). */
async function tagsFor(state: PriceTagsState) {
  const ids = [...new Set(state.priceTags.map((t) => t.variantId))]
  const infos = new Map((await api.get<VariantInfo[]>('/masters/variants/by-ids', { ids: ids.join(',') })).map((v) => [v.variantId, v]))
  const rows: LabelRow[] = []
  let fabric = 0
  state.priceTags.forEach((t, i) => {
    const v = infos.get(t.variantId)
    if (!v) return
    if (v.kind !== 'Piece') { fabric++; return }
    rows.push({ key: `${v.variantId}-${i}`, code: v.barcode, title: v.name, detail: v.sku, mrp: v.mrp || v.salePrice, copies: Math.min(maxCopies, Math.max(1, Math.ceil(t.qty))) })
  })
  return { rows, fabric }
}

/** Prints barcode price labels for items (and, from inventory screens, for fabric rolls). */
export function LabelsPage() {
  const { message } = App.useApp()
  const { data: company } = useCompany()
  const [rows, setRows] = useState<LabelRow[]>([])
  const [layout, setLayout] = useState<'roll' | 'sheet'>('roll')
  const [from, setFrom] = useState<{ source: string; fabric: number }>()
  const location = useLocation()
  const nav = useNavigate()
  const loaded = useRef(false)

  // Price tags for a whole entry, handed over by opening stock or a purchase. Loaded once, then forgotten, so a
  // refresh does not add them again.
  useEffect(() => {
    const state = location.state as PriceTagsState | null
    if (loaded.current || !state?.priceTags?.length) return
    loaded.current = true
    tagsFor(state).then(({ rows: tags, fabric }) => {
      setRows((r) => [...r, ...tags])
      setFrom({ source: state.source, fabric })
    }).catch((e) => message.error(errorText(e)))
    nav(location.pathname, { replace: true, state: null })
  }, [location, nav, message])

  const addVariant = (v: VariantInfo) =>
    setRows((r) => [...r, { key: `${v.variantId}-${Date.now()}`, code: v.barcode, title: v.name, detail: v.sku, mrp: v.mrp || v.salePrice, copies: 1 }])

  const labels = rows.flatMap((r) => Array.from({ length: r.copies }, (_, i) => ({ ...r, key: `${r.key}-${i}` })))

  return (
    <Card title="Barcode labels" extra={<Button type="primary" icon={<PrinterOutlined />} disabled={!labels.length} onClick={() => window.print()}>Print {labels.length} labels</Button>}>
      {from && (
        <Alert className="no-print" type="info" showIcon closable style={{ marginBottom: 12 }} onClose={() => setFrom(undefined)}
          title={`Price tags for ${from.source}: one for each piece`}
          description={`Change the copies if some pieces already have tags.${from.fabric ? ` ${from.fabric} fabric ${from.fabric === 1 ? 'line is' : 'lines are'} left out: fabric sold by length is priced per metre (rolls have roll labels).` : ''}`} />
      )}
      <Row gutter={16} className="no-print">
        <Col span={14}>
          <VariantPicker onSelect={addVariant} placeholder="Scan or search items to add" />
          <Table<LabelRow>
            style={{ marginTop: 12 }}
            size="small"
            rowKey="key"
            pagination={false}
            dataSource={rows}
            columns={[
              { title: 'Item', dataIndex: 'title' },
              { title: 'Barcode', dataIndex: 'code' },
              { title: 'MRP', dataIndex: 'mrp', render: money, align: 'right' },
              {
                title: 'Copies', dataIndex: 'copies', width: 100,
                render: (c: number, r) => <InputNumber size="small" min={1} max={maxCopies} value={c} onChange={(v) => setRows((all) => all.map((x) => (x.key === r.key ? { ...x, copies: v ?? 1 } : x)))} />,
              },
              { title: '', width: 40, render: (_, r) => <Button size="small" type="text" danger icon={<DeleteOutlined />} onClick={() => setRows((all) => all.filter((x) => x.key !== r.key))} aria-label="Remove" /> },
            ]}
          />
        </Col>
        <Col span={10}>
          <Space orientation="vertical">
            <Typography.Text strong>Layout</Typography.Text>
            <Radio.Group value={layout} onChange={(e) => setLayout(e.target.value)}>
              <Radio value="roll">Label printer (one 50 × 25 mm label per page)</Radio>
              <Radio value="sheet">A4 sticker sheet (3 × 8)</Radio>
            </Radio.Group>
            <Typography.Paragraph type="secondary" style={{ fontSize: 12 }}>
              For a label printer, set the paper size to 50 × 25 mm and margins to none in the print dialog.
            </Typography.Paragraph>
          </Space>
        </Col>
      </Row>
      <LabelSheet labels={labels} layout={layout} shopName={company?.name} />
    </Card>
  )
}

export function LabelSheet({ labels, layout, shopName }: { labels: LabelRow[]; layout: 'roll' | 'sheet'; shopName?: string }) {
  return (
    <div className={`print-area label-${layout}`}>
      <style>{layout === 'roll' ? '@media print { @page { size: 50mm 25mm; margin: 0 } }' : '@media print { @page { size: A4; margin: 8mm } }'}</style>
      {labels.map((l) => (
        <div key={l.key} className="label">
          <div className="label-shop">{shopName}</div>
          <div className="label-title">{l.title}</div>
          <Barcode value={l.code} height={26} width={1.3} fontSize={10} />
          <div className="label-foot">
            <span>{l.detail}</span>
            {l.mrp ? <b>MRP ₹{money(l.mrp)}</b> : null}
          </div>
        </div>
      ))}
    </div>
  )
}
