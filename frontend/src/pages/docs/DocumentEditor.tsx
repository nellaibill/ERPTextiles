import { useEffect, useRef, useState } from 'react'
import {
  Alert, App, Button, Card, Col, DatePicker, Descriptions, Dropdown, Flex, Input, InputNumber, Modal, Popconfirm, Row, Space,
  Switch, Table, Tag, Tooltip, Typography,
} from 'antd'
import { DeleteOutlined, DownOutlined, PrinterOutlined, TagsOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import dayjs, { type Dayjs } from 'dayjs'
import { useNavigate } from 'react-router'
import { api, type Paged } from '../../api/client'
import { useCan } from '../../auth/store'
import { newKey, ScanBox, StatusTag } from '../../components/docs'
import { EntitySelect } from '../../components/EntitySelect'
import { errorText } from '../../components/forms'
import { LotSelect } from '../../components/LotSelect'
import { VariantPicker, type VariantInfo } from '../../components/VariantPicker'
import { date, dateTime, money, qty } from '../../lib/format'
import { stateName } from '../../lib/states'
import { useCompany } from '../admin/CompanyPage'
import { LabelSheet, priceTags, type LabelRow } from '../inventory/LabelsPage'
import { NewItemButton, type NewItemLine } from '../masters/NewItemModal'
import { docMeta, editorKey, lineValue, refusesZeroLines, zeroLines, zeroLinesText, type DocType, type TradeDoc, type TradeLine } from './docMeta'
import { PrintModal } from './DocumentPrint'
import { EwayBillButton, EwayBillWarning, ProfitLine, WhatsAppBillButton } from './BillExtras'
import { useFeature } from '../../licence'
import { dialogOpen, isSaveKey } from '../../lib/keys'

const withKeys = (d: TradeDoc): TradeDoc => ({ ...d, lines: d.lines.map((l) => ({ ...l, key: newKey() })) })
const d2 = (d: Dayjs | null) => (d ? d.format('YYYY-MM-DD') : null)

/** Inputs the server needs to recalculate; computed fields are left out so a preview never loops. */
const inputsOf = (d: TradeDoc) => JSON.stringify([
  d.partyId, d.date, d.locationId, d.priceIncludesTax, d.billDiscount, d.otherCharges,
  d.lines.map((l) => [l.variantId, l.qty, l.rate, l.discountPercent, l.discountAmount]),
])

export function DocumentEditor({ type, id, fromId }: { type: DocType; id: number; fromId?: number }) {
  const meta = docMeta[type]
  const { message, modal } = App.useApp()
  const nav = useNavigate()
  const can = useCan()
  const has = useFeature()
  const qc = useQueryClient()
  const { data: company } = useCompany()
  const [doc, setDoc] = useState<TradeDoc>()
  const [loadError, setLoadError] = useState<string>()
  const [busy, setBusy] = useState(false)
  const [printOpen, setPrintOpen] = useState(false)
  const [labelsOpen, setLabelsOpen] = useState(false)
  const [previewError, setPreviewError] = useState<string>()
  const seq = useRef(0)
  /** The document just saved for the first time: the editor stays, and its new address must not reload it over what is being typed. */
  const justSaved = useRef<number>(undefined)

  const partyId = doc?.partyId
  const { data: standing } = useQuery({
    queryKey: ['party-standing', partyId],
    queryFn: () => api.get<{ balance: number; creditLimit: number; creditDays: number; overdue: number; oldestDue?: string }>('/docs/party-standing', { partyId }),
    staleTime: 0,   // bills, receipts and returns elsewhere change it: look again each time a document opens
    enabled: !!partyId && doc?.status === 'Draft',
  })

  const { data: locations } = useQuery({
    queryKey: ['locations-all'],
    queryFn: () => api.get<Paged<{ id: number; type: string }>>('/masters/locations', { pageSize: 50 }),
  })

  // Load the document, a conversion template, or a blank draft.
  useEffect(() => {
    if (id && justSaved.current === id) return
    const load = id
      ? api.get<TradeDoc>(`/docs/${id}`)
      : fromId
        ? api.get<TradeDoc>(`/docs/${fromId}/convert`, { to: type })
        : null
    if (load) load.then((d) => setDoc(withKeys(d))).catch((e) => setLoadError(errorText(e)))
    else if (locations)
      setDoc({
        id: 0, type, channel: 'Wholesale', date: dayjs().format('YYYY-MM-DD'), status: 'Draft', isInterState: false,
        locationId: (locations.items.find((l) => l.type === 'Showroom') ?? locations.items[0])?.id,
        priceIncludesTax: false, agentCommissionPercent: 0, grossAmount: 0, lineDiscount: 0, billDiscount: 0, taxableAmount: 0,
        cgst: 0, sgst: 0, igst: 0, otherCharges: 0, roundOff: 0, netAmount: 0, tendered: 0, changeGiven: 0, lines: [], payments: [], version: 0,
      })
  }, [id, fromId, type, locations])

  const editable = doc?.status === 'Draft' && can(meta.perms.edit)
  const inputs = doc ? inputsOf(doc) : ''

  // Live recalculation on the server (tax slabs, CGST/SGST vs IGST, round off).
  useEffect(() => {
    if (!doc || !editable) return
    if (!doc.partyId || doc.lines.length === 0 || doc.lines.some((l) => !(l.qty > 0))) return
    const mine = ++seq.current
    const t = setTimeout(() => {
      api.post<TradeDoc>('/docs/calculate', doc)
        .then((c) => {
          if (mine !== seq.current) return
          setPreviewError(undefined)
          setDoc((cur) => cur && cur.lines.length === c.lines.length ? {
            ...cur,
            grossAmount: c.grossAmount, lineDiscount: c.lineDiscount, billDiscount: c.billDiscount, taxableAmount: c.taxableAmount,
            cgst: c.cgst, sgst: c.sgst, igst: c.igst, otherCharges: c.otherCharges, roundOff: c.roundOff, netAmount: c.netAmount,
            isInterState: c.isInterState, placeOfSupply: c.placeOfSupply, partyGstin: c.partyGstin, partyAddress: c.partyAddress,
            dueDate: cur.dueDate ?? c.dueDate, agentId: cur.agentId ?? c.agentId, agentCommissionPercent: c.agentCommissionPercent,
            lines: cur.lines.map((l, i) => ({
              ...l, taxableAmount: c.lines[i].taxableAmount, taxRate: c.lines[i].taxRate, cgst: c.lines[i].cgst,
              sgst: c.lines[i].sgst, igst: c.lines[i].igst, lineTotal: c.lines[i].lineTotal, discountAmount: c.lines[i].discountAmount,
              hsnCode: c.lines[i].hsnCode, uom: c.lines[i].uom,
            })),
          } : cur)
        })
        .catch((e) => mine === seq.current && setPreviewError(errorText(e)))
    }, 350)
    return () => clearTimeout(t)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [inputs, editable])

  if (loadError) return <Alert type="error" title={loadError} action={<Button onClick={() => nav(`/docs/${type}`)}>Back</Button>} />
  if (!doc) return <Card loading />

  const set = (patch: Partial<TradeDoc>) => setDoc({ ...doc, ...patch })
  const setLine = (key: string, patch: Partial<TradeLine>) => set({ lines: doc.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) })
  const outgoing = meta.stock < 0
  const partyType = meta.purchase ? 'Supplier' : 'Customer'

  const addVariant = async (v: VariantInfo) => {
    const same = doc.lines.find((l) => l.variantId === v.variantId && !v.trackLots && !l.sourceLineId)
    if (same) return setLine(same.key, { qty: same.qty + 1 })
    let rate = meta.purchase ? v.purchasePrice : v.wholesalePrice || v.salePrice
    try {
      rate = await api.get<number>('/docs/rate', { type, channel: 'Wholesale', partyId: doc.partyId, variantId: v.variantId })
    } catch { /* keep the default */ }
    const fullRoll = outgoing && v.lotId && v.stock ? v.stock : undefined
    setDoc((cur) => cur && {
      ...cur,
      lines: [...cur.lines, {
        key: newKey(), id: 0, variantId: v.variantId, description: v.name, sku: v.sku, hsnCode: v.hsnCode, uom: v.uom, trackLots: v.trackLots,
        lotId: outgoing ? v.lotId : undefined, lotNo: outgoing ? v.lotNo : undefined, qty: fullRoll ?? 1, rate, discountPercent: 0, discountAmount: 0,
        taxableAmount: 0, taxRate: 0, cgst: 0, sgst: 0, igst: 0, lineTotal: 0,
      }],
    })
  }

  /** Items added from a purchase, with the quantity of each size received: one line per size at the cost typed. */
  const addNewItem = (added: NewItemLine[]) =>
    setDoc((cur) => cur && {
      ...cur,
      lines: [...cur.lines, ...added.map(({ variant: v, qty: q }) => ({
        key: newKey(), id: 0, variantId: v.variantId, description: v.name, sku: v.sku, hsnCode: v.hsnCode, uom: v.uom, trackLots: v.trackLots,
        qty: q, rate: v.purchasePrice, discountPercent: 0, discountAmount: 0, taxableAmount: 0, taxRate: 0, cgst: 0, sgst: 0, igst: 0, lineTotal: 0,
      }))],
    })

  const afterChange = (d: TradeDoc) => {
    setDoc(withKeys(d))
    qc.invalidateQueries({ queryKey: ['docs'] })
    qc.invalidateQueries({ queryKey: ['party-standing'] })   // posting or cancelling changes what the party owes
  }

  const save = async (): Promise<TradeDoc | undefined> => {
    setBusy(true)
    try {
      const saved = await api.post<TradeDoc>('/docs', doc)
      afterChange(saved)
      if (!id) {
        justSaved.current = saved.id
        nav(`/docs/${type}/${saved.id}`, { replace: true, state: { editorKey: editorKey(type, 'new', fromId) } })
      }
      message.success('Saved')
      return saved
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  const post = () =>
    modal.confirm({
      title: `Post this ${meta.title.toLowerCase()}?`,
      content: <>A number is assigned{meta.stock !== 0 ? ', stock is updated' : ''}{['PurchaseInvoice', 'PurchaseReturn', 'SalesInvoice', 'SalesReturn'].includes(type) ? ' and accounts are posted' : ''}. Posted documents cannot be edited, only cancelled.</>,
      okText: 'Post',
      onOk: async () => {
        const saved = await save()
        if (!saved) return
        try {
          const posted = await api.post<TradeDoc>(`/docs/${saved.id}/post`)
          afterChange(posted)
          qc.invalidateQueries({ queryKey: ['stock'] })
          message.success(`Posted ${posted.docNo}`)
        } catch (e) {
          message.error(errorText(e))
        }
      },
    })

  const cancel = () => {
    let reason = ''
    modal.confirm({
      title: `Cancel ${doc.docNo}?`,
      content: (
        <Space orientation="vertical" style={{ width: '100%' }}>
          <span>{meta.stock !== 0 ? 'Stock movements are reversed. ' : ''}The number stays used and the document stays on record as cancelled.</span>
          <Input placeholder="Reason" onChange={(e) => { reason = e.target.value }} />
        </Space>
      ),
      okText: 'Cancel document',
      okButtonProps: { danger: true },
      cancelText: 'Keep',
      onOk: async () => {
        try {
          afterChange(await api.post<TradeDoc>(`/docs/${doc.id}/cancel`, { reason }))
          message.success('Cancelled')
        } catch (e) {
          message.error(errorText(e))
          throw e
        }
      },
    })
  }

  const remove = async () => {
    try {
      await api.del(`/docs/${doc.id}`)
      qc.invalidateQueries({ queryKey: ['docs'] })
      nav(`/docs/${type}`)
    } catch (e) {
      message.error(errorText(e))
    }
  }

  const rollLabels: LabelRow[] = doc.lines.filter((l) => l.lotBarcode && meta.stock > 0).map((l) => ({
    key: l.key, code: l.lotBarcode!, title: l.description ?? '', detail: `Lot ${l.lotNo}${l.shade ? ' ' + l.shade : ''} · ${qty(l.qty)} ${l.uom}`, copies: 1,
  }))
  const canConvert = doc.status === 'Posted' && meta.next.some((t) => can(docMeta[t].perms.edit))
  const pending = doc.status === 'Posted' && meta.next.length > 0

  return (
    <Card
      // Many actions on a posted bill: let them wrap below the title rather than squeeze it.
      styles={{ header: { flexWrap: 'wrap', rowGap: 8, paddingBlock: 8 }, title: { flex: '1 0 auto', overflow: 'visible' } }}
      title={<Space>{meta.title} {doc.docNo && <b>{doc.docNo}</b>} <StatusTag status={doc.status} /></Space>}
      extra={
        <Space wrap>
          <Button onClick={() => nav(`/docs/${type}`)}>Back</Button>
          {doc.status === 'Draft' && doc.id > 0 && can(meta.perms.edit) && <Popconfirm title="Delete this draft?" onConfirm={remove}><Button danger>Delete</Button></Popconfirm>}
          <Button icon={<PrinterOutlined />} onClick={() => setPrintOpen(true)} disabled={!doc.lines.length}>Print</Button>
          {meta.purchase && meta.stock > 0 && doc.status !== 'Cancelled' && doc.lines.some((l) => l.qty > 0) && (
            // A draft is saved first, so nothing typed is lost on the way to the labels page.
            <Button icon={<TagsOutlined />} title="A barcode price tag for every piece received" loading={busy}
              onClick={async () => {
                const d = editable ? await save() : doc
                if (d) nav('/inventory/labels', { state: priceTags(d.lines, d.docNo ?? `this ${meta.title.toLowerCase()}`) })
              }}>Price tags</Button>
          )}
          {rollLabels.length > 0 && doc.status === 'Posted' && <Button icon={<TagsOutlined />} onClick={() => setLabelsOpen(true)}>Roll labels</Button>}
          <WhatsAppBillButton doc={doc} shopName={company?.name} />
          {has('eway-bill') && <EwayBillButton doc={doc} onChanged={() => api.get<TradeDoc>(`/docs/${doc.id}`).then((d) => setDoc(withKeys(d)))} />}
          {canConvert && (
            <Dropdown menu={{
              items: meta.next.filter((t) => can(docMeta[t].perms.edit)).map((t) => ({ key: t, label: `Make ${docMeta[t].title.toLowerCase()}` })),
              onClick: ({ key }) => nav(`/docs/${key}/new?from=${doc.id}`),
            }}>
              <Button>Next step <DownOutlined /></Button>
            </Dropdown>
          )}
          {doc.status === 'Posted' && can(meta.perms.cancel) && <Button danger onClick={cancel}>Cancel</Button>}
          {editable && <Button onClick={save} loading={busy} title="Ctrl+S">Save draft</Button>}
          {editable && can(meta.perms.post) && <Button type="primary" onClick={post} disabled={!doc.lines.length || !doc.partyId} title="F8">Post</Button>}
          {editable && <EditorKeys onSave={busy ? undefined : save}
            onPost={can(meta.perms.post) && doc.lines.length > 0 && doc.partyId && !busy ? post : undefined} />}
        </Space>
      }
    >
      {doc.status === 'Cancelled' && <Alert type="error" style={{ marginBottom: 12 }} title={`Cancelled: ${doc.cancelReason ?? ''}`} />}
      {has('eway-bill') && <EwayBillWarning doc={doc} />}

      <Row gutter={[12, 8]}>
        <Col xs={24} md={8}>
          <Typography.Text type="secondary">{partyType}</Typography.Text>
          <EntitySelect url="/masters/parties" params={{ type: partyType }} value={doc.partyId} disabled={!editable || doc.lines.some((l) => l.sourceLineId)}
            onChange={(v) => set({ partyId: v, dueDate: null, agentId: null })} autoFocus={!doc.partyId} />
          {doc.partyId && (
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {[doc.partyAddress, doc.partyGstin && `GSTIN ${doc.partyGstin}`, doc.placeOfSupply && `${stateName(doc.placeOfSupply)}`].filter(Boolean).join(' · ')}
              {doc.isInterState && <Tag color="blue" style={{ marginLeft: 6 }}>Inter-state: IGST</Tag>}
            </Typography.Text>
          )}
          {standing && doc.status === 'Draft' && standing.balance !== 0 && (
            <div style={{ fontSize: 12 }}>
              {meta.purchase || standing.balance < 0
                ? <Typography.Text type="secondary">Balance: ₹{money(Math.abs(standing.balance))} {standing.balance < 0 ? 'payable' : 'receivable'}</Typography.Text>
                : <Typography.Text type={standing.overdue > 0 || (standing.creditLimit > 0 && standing.balance + doc.netAmount > standing.creditLimit) ? 'danger' : 'secondary'}>
                    Outstanding ₹{money(standing.balance)}{standing.creditLimit > 0 && ` of ₹${money(standing.creditLimit)} limit`}
                    {standing.overdue > 0 && ` · ₹${money(standing.overdue)} overdue since ${date(standing.oldestDue)}`}
                    {standing.creditLimit > 0 && standing.balance + doc.netAmount > standing.creditLimit && ' · this bill exceeds the limit'}
                  </Typography.Text>}
            </div>
          )}
        </Col>
        <Col xs={12} md={4}>
          <Typography.Text type="secondary">Date</Typography.Text>
          <DatePicker value={dayjs(doc.date)} format="DD-MM-YYYY" allowClear={false} disabled={!editable} style={{ width: '100%' }}
            onChange={(d) => d && set({ date: d.format('YYYY-MM-DD') })} />
        </Col>
        <Col xs={12} md={4}>
          <Typography.Text type="secondary">Location</Typography.Text>
          <EntitySelect url="/masters/locations" value={doc.locationId} allowClear={false} disabled={!editable || doc.lines.some((l) => l.lotId && outgoing)}
            onChange={(v) => set({ locationId: v })} />
        </Col>
        <Col xs={12} md={5}>
          <Typography.Text type="secondary">{meta.referenceLabel ?? 'Reference'}</Typography.Text>
          <Input value={doc.reference} disabled={!editable} onChange={(e) => set({ reference: e.target.value })} />
        </Col>
        <Col xs={12} md={3}>
          <Typography.Text type="secondary">Ref. date</Typography.Text>
          <DatePicker value={doc.referenceDate ? dayjs(doc.referenceDate) : null} format="DD-MM-YYYY" disabled={!editable} style={{ width: '100%' }}
            onChange={(d) => set({ referenceDate: d2(d) })} />
        </Col>
        {meta.dueDate && (
          <Col xs={12} md={4}>
            <Typography.Text type="secondary">Due date</Typography.Text>
            <DatePicker value={doc.dueDate ? dayjs(doc.dueDate) : null} format="DD-MM-YYYY" disabled={!editable} style={{ width: '100%' }}
              onChange={(d) => set({ dueDate: d2(d) })} />
          </Col>
        )}
        {!meta.purchase && (
          <>
            <Col xs={12} md={4}>
              <Typography.Text type="secondary">Agent</Typography.Text>
              <EntitySelect url="/masters/agents" value={doc.agentId} disabled={!editable} onChange={(v) => set({ agentId: v })} />
            </Col>
            <Col xs={12} md={4}>
              <Typography.Text type="secondary">Salesman</Typography.Text>
              <EntitySelect url="/masters/salesmen" value={doc.salesmanId} disabled={!editable} onChange={(v) => set({ salesmanId: v })} />
            </Col>
          </>
        )}
        {meta.transport && (
          <>
            <Col xs={12} md={4}>
              <Typography.Text type="secondary">Transport</Typography.Text>
              <Input value={doc.transport} disabled={!editable} onChange={(e) => set({ transport: e.target.value })} />
            </Col>
            <Col xs={12} md={3}>
              <Typography.Text type="secondary">Vehicle no.</Typography.Text>
              <Input value={doc.vehicleNo} disabled={!editable} onChange={(e) => set({ vehicleNo: e.target.value })} />
            </Col>
            <Col xs={12} md={3}>
              <Typography.Text type="secondary">LR no.</Typography.Text>
              <Input value={doc.lrNo} disabled={!editable} onChange={(e) => set({ lrNo: e.target.value })} />
            </Col>
          </>
        )}
        <Col xs={12} md={3}>
          <Typography.Text type="secondary">Rates include GST</Typography.Text>
          <div><Switch checked={doc.priceIncludesTax} disabled={!editable} onChange={(v) => set({ priceIncludesTax: v })} /></div>
        </Col>
      </Row>

      {editable && (
        <Flex gap={8} style={{ margin: '12px 0 8px' }} wrap>
          <span className="doc-scan">
            <ScanBox locationId={outgoing ? doc.locationId : undefined} onScan={addVariant} style={{ width: 280 }} autoFocus={!!doc.partyId}
              placeholder="Scan barcode and press Enter (F2)" />
          </span>
          <VariantPicker locationId={outgoing ? doc.locationId : undefined} onSelect={addVariant} style={{ width: 440 }} placeholder="Search item by name, code or SKU" />
          {meta.purchase && meta.stock >= 0 && <NewItemButton qtyLabel={type === 'PurchaseOrder' ? 'Qty ordered' : 'Qty received'} onAdded={addNewItem} />}
          {previewError && doc.lines.length > 0 && <Typography.Text type="warning">{previewError}</Typography.Text>}
        </Flex>
      )}
      {editable && refusesZeroLines(type) && zeroLines(doc.lines).length > 0 && (
        <Alert type="warning" showIcon style={{ marginBottom: 8 }} title={zeroLinesText(zeroLines(doc.lines))} />
      )}

      <Table<TradeLine>
        size="small" rowKey="key" dataSource={doc.lines} pagination={false} style={{ marginTop: editable ? 0 : 12 }} scroll={{ x: 1000 }}
        columns={[
          { title: '#', width: 36, render: (_, __, i) => i + 1 },
          {
            title: 'Item', render: (_, r) => (
              <>
                {r.description} <Typography.Text type="secondary" style={{ fontSize: 12 }}>{r.sku}</Typography.Text>
                {r.sourceDocNo && <Tag style={{ marginLeft: 6 }}>{r.sourceDocNo}</Tag>}
              </>
            ),
          },
          ...(meta.stock !== 0 && doc.lines.some((l) => l.trackLots) ? [{
            title: 'Roll / lot', width: 230,
            render: (_: unknown, r: TradeLine) => {
              if (!r.trackLots) return null
              if (!editable) return <>{r.lotNo ?? r.newLotNo} {r.shade && <Typography.Text type="secondary">{r.shade}</Typography.Text>} {r.lotBarcode && <Tag>{r.lotBarcode}</Tag>}</>
              if (outgoing) return <LotSelect variantId={r.variantId} locationId={doc.locationId} value={r.lotId} uom={r.uom} onChange={(lotId, lot) => setLine(r.key, { lotId, lotNo: lot?.lotNo })} />
              if (r.lotId) return <>{r.lotNo}</>
              return (
                <Space size={4}>
                  <Input size="small" placeholder="Roll no (auto)" value={r.newLotNo} style={{ width: 110 }} onChange={(e) => setLine(r.key, { newLotNo: e.target.value })} />
                  <Input size="small" placeholder="Shade" value={r.shade} style={{ width: 80 }} onChange={(e) => setLine(r.key, { shade: e.target.value })} />
                </Space>
              )
            },
          }] : []),
          {
            title: 'Qty', width: 130, align: 'right',
            render: (_, r) => editable
              ? <Space size={4}><InputNumber size="small" value={r.qty} min={0} precision={3} style={{ width: 90 }} aria-label="Qty" onChange={(v) => setLine(r.key, { qty: v ?? 0 })} /><span>{r.uom}</span></Space>
              : <>{qty(r.qty)} {r.uom}</>,
          },
          ...(pending ? [{
            title: 'Pending', width: 90, align: 'right' as const,
            render: (_: unknown, r: TradeLine) => r.pendingQty ? <Typography.Text type="warning">{qty(r.pendingQty)}</Typography.Text> : <Typography.Text type="secondary">—</Typography.Text>,
          }] : []),
          {
            title: 'Rate', width: 120, align: 'right',
            render: (_, r) => editable
              ? <InputNumber size="small" value={r.rate} min={0} precision={2} style={{ width: 100 }} aria-label="Rate"
                  status={refusesZeroLines(type) && r.qty > 0 && lineValue(r) <= 0 ? 'error' : undefined} onChange={(v) => setLine(r.key, { rate: v ?? 0 })} />
              : money(r.rate),
          },
          {
            title: 'Disc %', width: 80, align: 'right',
            render: (_, r) => editable
              ? <InputNumber size="small" value={r.discountPercent} min={0} max={100} precision={2} style={{ width: 64 }} aria-label="Discount %" onChange={(v) => setLine(r.key, { discountPercent: v ?? 0, discountAmount: 0 })} />
              : r.discountPercent ? `${r.discountPercent}%` : r.discountAmount ? money(r.discountAmount) : '',
          },
          { title: 'Taxable', width: 110, align: 'right', render: (_, r) => money(r.taxableAmount) },
          { title: 'GST', width: 60, align: 'right', render: (_, r) => `${r.taxRate}%` },
          { title: 'Amount', width: 110, align: 'right', render: (_, r) => <b>{money(r.lineTotal)}</b> },
          {
            title: '', width: 36,
            render: (_, r) => editable && <Button size="small" type="text" danger icon={<DeleteOutlined />} aria-label="Remove line" onClick={() => set({ lines: doc.lines.filter((l) => l.key !== r.key) })} />,
          },
        ]}
      />

      <Row gutter={16} style={{ marginTop: 16 }}>
        <Col xs={24} md={14}>
          <Typography.Text type="secondary">Remarks</Typography.Text>
          <Input.TextArea rows={3} value={doc.remarks} disabled={!editable} onChange={(e) => set({ remarks: e.target.value })} />
          {doc.postedAt && <Typography.Paragraph type="secondary" style={{ marginTop: 8 }}>Posted {dateTime(doc.postedAt)}</Typography.Paragraph>}
          {doc.agentId && doc.agentCommissionPercent > 0 && (
            <Typography.Paragraph type="secondary">Agent commission {doc.agentCommissionPercent}% = ₹{money(doc.taxableAmount * doc.agentCommissionPercent / 100)}</Typography.Paragraph>
          )}
        </Col>
        <Col xs={24} md={10}>
          <Descriptions size="small" column={1} bordered styles={{ content: { textAlign: 'right' } }}
            items={[
              { label: 'Gross', children: money(doc.grossAmount) },
              ...(doc.lineDiscount ? [{ label: 'Line discounts', children: `− ${money(doc.lineDiscount)}` }] : []),
              {
                label: 'Bill discount', children: editable
                  ? <InputNumber size="small" min={0} precision={2} value={doc.billDiscount} aria-label="Bill discount" onChange={(v) => set({ billDiscount: v ?? 0 })} style={{ width: 120 }} />
                  : `− ${money(doc.billDiscount)}`,
              },
              { label: 'Taxable value', children: money(doc.taxableAmount) },
              ...(doc.isInterState
                ? [{ label: 'IGST', children: money(doc.igst) }]
                : [{ label: 'CGST', children: money(doc.cgst) }, { label: 'SGST', children: money(doc.sgst) }]),
              {
                label: <Tooltip title={meta.purchase ? 'Freight and other charges are added to the landed cost of the goods.' : undefined}>Freight / other charges</Tooltip>,
                children: editable
                  ? <InputNumber size="small" precision={2} value={doc.otherCharges} aria-label="Freight / other charges" onChange={(v) => set({ otherCharges: v ?? 0 })} style={{ width: 120 }} />
                  : money(doc.otherCharges),
              },
              ...(doc.roundOff ? [{ label: 'Round off', children: money(doc.roundOff) }] : []),
              { label: <b>Total</b>, children: <b style={{ fontSize: 18 }}>₹ {money(doc.netAmount)}</b> },
              ...(doc.dueDate && meta.dueDate && doc.status === 'Posted' ? [{ label: 'Due', children: date(doc.dueDate) }] : []),
            ]}
          />
          {has('bill-profit') && <ProfitLine doc={doc} inputs={inputs} />}
        </Col>
      </Row>

      <PrintModal doc={doc} open={printOpen} onClose={() => setPrintOpen(false)} />
      <Modal title="Roll labels" open={labelsOpen} onCancel={() => setLabelsOpen(false)} onOk={() => window.print()} okText="Print" width={600}>
        <Typography.Paragraph>{rollLabels.length} roll {rollLabels.length === 1 ? 'label' : 'labels'} ready for the 50 × 25 mm label printer.</Typography.Paragraph>
        {labelsOpen && <LabelSheet labels={rollLabels} layout="roll" shopName={company?.name} />}
      </Modal>
    </Card>
  )
}

/** Keyboard on a draft, as on the counter: F2 scan, Ctrl+S save draft, F8 post. Quiet while a dialog is open. */
function EditorKeys({ onSave, onPost }: { onSave?: () => void; onPost?: () => void }) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (dialogOpen()) return
      if (isSaveKey(e)) { e.preventDefault(); onSave?.() }
      else if (e.key === 'F8') { e.preventDefault(); onPost?.() }
      else if (e.key === 'F2') { e.preventDefault(); document.querySelector<HTMLInputElement>('.doc-scan input')?.focus() }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onSave, onPost])
  return null
}
