import { useEffect, useState } from 'react'
import { App, Button, Card, Col, DatePicker, Flex, Input, InputNumber, Modal, Popconfirm, Row, Space, Table, Typography } from 'antd'
import { DeleteOutlined, PlusOutlined, PrinterOutlined, TagsOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import dayjs, { type Dayjs } from 'dayjs'
import { useNavigate, useParams } from 'react-router'
import { api, type Paged } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { newKey, ScanBox, StatusTag, type DocStatus } from '../../components/docs'
import { EntitySelect } from '../../components/EntitySelect'
import { errorText } from '../../components/forms'
import { LotSelect } from '../../components/LotSelect'
import { VariantPicker, type VariantInfo } from '../../components/VariantPicker'
import { date, money, qty } from '../../lib/format'
import { useCompany } from '../admin/CompanyPage'
import { NewItemButton, type NewItemLine } from '../masters/NewItemModal'
import { LabelSheet, priceTags, type LabelRow } from './LabelsPage'

type Kind = 'Opening' | 'Adjustment' | 'Transfer' | 'StockCount'
const titles: Record<Kind, string> = { Opening: 'Opening stock', Adjustment: 'Stock adjustments', Transfer: 'Stock transfers', StockCount: 'Physical stock counts' }

type Row = {
  key: string; id: number; variantId: number; variantName?: string; sku?: string; uom?: string; trackLots: boolean
  lotId?: number | null; lotNo?: string; lotBarcode?: string; qty: number; systemQty?: number; rate: number; reason?: string; newLotNo?: string; shade?: string
}
type Journal = {
  id: number; kind: Kind; docNo?: string; date: string; locationId: number; locationName?: string; toLocationId?: number | null
  status: DocStatus; remarks?: string; lines: Row[]; version: number
}
type ListRow = { id: number; docNo?: string; date: string; location: string; toLocation?: string; status: DocStatus; lines: number; totalQty: number; remarks?: string }

export function JournalsPage() {
  const { kind = 'Opening', id } = useParams()
  return id ? <JournalEditor kind={kind as Kind} id={id === 'new' ? 0 : Number(id)} /> : <JournalList kind={kind as Kind} />
}

function JournalList({ kind }: { kind: Kind }) {
  const nav = useNavigate()
  const can = useCan()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const { data, isFetching } = useQuery({
    queryKey: ['journals', kind, page, search],
    queryFn: () => api.get<Paged<ListRow>>('/inventory/journals', { kind, page, pageSize: 25, search }),
  })
  return (
    <Card title={titles[kind]} extra={can(P.InventoryEdit) && <Button type="primary" icon={<PlusOutlined />} onClick={() => nav(`/inventory/journals/${kind}/new`)}>New</Button>}>
      <Input.Search placeholder="Search number or remarks" allowClear style={{ width: 300, marginBottom: 12 }} onSearch={(s) => { setSearch(s); setPage(1) }} />
      <Table<ListRow>
        size="small" rowKey="id" loading={isFetching} dataSource={data?.items}
        onRow={(r) => ({ onClick: () => nav(`/inventory/journals/${kind}/${r.id}`), style: { cursor: 'pointer' } })}
        pagination={{ current: page, pageSize: 25, total: data?.total, onChange: setPage, showSizeChanger: false }}
        columns={[
          { title: 'Number', dataIndex: 'docNo', render: (n?: string) => n ?? <Typography.Text type="secondary">Draft</Typography.Text> },
          { title: 'Date', dataIndex: 'date', render: date },
          { title: kind === 'Transfer' ? 'From' : 'Location', dataIndex: 'location' },
          ...(kind === 'Transfer' ? [{ title: 'To', dataIndex: 'toLocation' }] : []),
          { title: 'Lines', dataIndex: 'lines', align: 'right' as const },
          { title: 'Total qty', dataIndex: 'totalQty', align: 'right' as const, render: qty },
          { title: 'Remarks', dataIndex: 'remarks' },
          { title: 'Status', dataIndex: 'status', render: (s: DocStatus) => <StatusTag status={s} /> },
        ]}
      />
    </Card>
  )
}

function JournalEditor({ kind, id }: { kind: Kind; id: number }) {
  const { message, modal } = App.useApp()
  const nav = useNavigate()
  const can = useCan()
  const qc = useQueryClient()
  const { data: company } = useCompany()
  const [doc, setDoc] = useState<Journal>()
  const [busy, setBusy] = useState(false)
  const [labelsOpen, setLabelsOpen] = useState(false)

  const { data: locations } = useQuery({ queryKey: ['locations-all'], queryFn: () => api.get<Paged<{ id: number; type: string }>>('/masters/locations', { pageSize: 50 }) })

  useEffect(() => {
    if (id) api.get<Journal>(`/inventory/journals/${id}`).then((d) => setDoc({ ...d, lines: d.lines.map((l) => ({ ...l, key: newKey() })) }))
    else if (locations)
      setDoc({ id: 0, kind, date: dayjs().format('YYYY-MM-DD'), locationId: locations.items[0]?.id, status: 'Draft', lines: [], version: 0,
        toLocationId: kind === 'Transfer' ? locations.items.find((l) => l.type === 'Showroom')?.id : undefined })
  }, [id, kind, locations])

  if (!doc) return <Card loading />
  const editable = doc.status === 'Draft' && can(P.InventoryEdit)
  const set = (patch: Partial<Journal>) => setDoc({ ...doc, ...patch })
  const setLine = (key: string, patch: Partial<Row>) => set({ lines: doc.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) })

  const addVariant = (v: VariantInfo) => {
    // Scanning the same item (or roll) again adds one more instead of a new line.
    const same = doc.lines.find((l) => l.variantId === v.variantId && (l.lotId ?? null) === (v.lotId ?? null) && kind !== 'Opening')
    if (same) return setLine(same.key, { qty: same.qty + 1 })
    set({
      lines: [...doc.lines, {
        key: newKey(), id: 0, variantId: v.variantId, variantName: v.name, sku: v.sku, uom: v.uom, trackLots: v.trackLots,
        lotId: v.lotId, lotNo: v.lotNo, qty: kind === 'Opening' && v.trackLots ? 0 : 1, rate: v.purchasePrice,
      }],
    })
  }

  /** An item added from here, with the quantity counted of each size: one line per size, at its cost. */
  const addNewItem = (added: NewItemLine[]) =>
    setDoc((cur) => cur && {
      ...cur,
      lines: [...cur.lines, ...added.map(({ variant: v, qty: q }) => ({
        key: newKey(), id: 0, variantId: v.variantId, variantName: v.name, sku: v.sku, uom: v.uom, trackLots: v.trackLots, qty: q, rate: v.purchasePrice,
      }))],
    })

  const save = async (): Promise<Journal | undefined> => {
    setBusy(true)
    try {
      const saved = await api.post<Journal>('/inventory/journals', { ...doc, kind })
      setDoc({ ...saved, lines: saved.lines.map((l) => ({ ...l, key: newKey() })) })
      qc.invalidateQueries({ queryKey: ['journals'] })
      if (!id) nav(`/inventory/journals/${kind}/${saved.id}`, { replace: true })
      return saved
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  const post = () =>
    modal.confirm({
      title: 'Post this entry?',
      content: 'Stock will be updated. A posted entry cannot be edited, only cancelled.',
      onOk: async () => {
        const saved = await save()
        if (!saved) return
        try {
          const posted = await api.post<Journal>(`/inventory/journals/${saved.id}/post`)
          setDoc({ ...posted, lines: posted.lines.map((l) => ({ ...l, key: newKey() })) })
          qc.invalidateQueries({ queryKey: ['journals'] })
          qc.invalidateQueries({ queryKey: ['stock'] })
          message.success(`Posted ${posted.docNo}`)
        } catch (e) {
          message.error(errorText(e))
        }
      },
    })

  const cancel = async () => {
    try {
      const d = await api.post<Journal>(`/inventory/journals/${doc.id}/cancel`)
      setDoc({ ...d, lines: d.lines.map((l) => ({ ...l, key: newKey() })) })
      message.success('Cancelled; stock reversed')
    } catch (e) {
      message.error(errorText(e))
    }
  }

  const remove = async () => {
    await api.del(`/inventory/journals/${doc.id}`)
    nav(`/inventory/journals/${kind}`)
  }

  const rollLabels: LabelRow[] = doc.lines.filter((l) => l.lotBarcode).map((l) => ({
    key: l.key, code: l.lotBarcode!, title: l.variantName ?? '', detail: `Lot ${l.lotNo}${l.shade ? ' ' + l.shade : ''} · ${qty(l.qty)} ${l.uom}`, copies: 1,
  }))

  return (
    <Card
      title={<Space>{titles[kind].replace(/s$/, '')} {doc.docNo && <b>{doc.docNo}</b>} <StatusTag status={doc.status} /></Space>}
      extra={
        <Space>
          <Button onClick={() => nav(`/inventory/journals/${kind}`)}>Back</Button>
          {doc.status === 'Draft' && doc.id > 0 && can(P.InventoryEdit) && <Popconfirm title="Delete this draft?" onConfirm={remove}><Button danger>Delete</Button></Popconfirm>}
          {editable && <Button onClick={save} loading={busy}>Save draft</Button>}
          {editable && can(P.InventoryPost) && <Button type="primary" onClick={post} disabled={!doc.lines.length}>Post</Button>}
          {kind === 'Opening' && doc.lines.some((l) => l.qty > 0) && (
            // A draft is saved first, so nothing typed is lost on the way to the labels page.
            <Button icon={<TagsOutlined />} title="A barcode price tag for every piece" loading={busy}
              onClick={async () => {
                const d = editable ? await save() : doc
                if (d) nav('/inventory/labels', { state: priceTags(d.lines, d.docNo ?? 'this opening stock') })
              }}>Price tags</Button>
          )}
          {doc.status === 'Posted' && rollLabels.length > 0 && <Button icon={<PrinterOutlined />} onClick={() => setLabelsOpen(true)}>Roll labels</Button>}
          {doc.status === 'Posted' && can(P.InventoryPost) && <Popconfirm title="Cancel and reverse the stock?" onConfirm={cancel}><Button danger>Cancel entry</Button></Popconfirm>}
        </Space>
      }
    >
      <Row gutter={12} style={{ marginBottom: 12 }}>
        <Col span={4}>
          <Typography.Text type="secondary">Date</Typography.Text>
          <DatePicker value={dayjs(doc.date)} format="DD-MM-YYYY" allowClear={false} disabled={!editable} style={{ width: '100%' }}
            onChange={(d: Dayjs | null) => d && set({ date: d.format('YYYY-MM-DD') })} />
        </Col>
        <Col span={5}>
          <Typography.Text type="secondary">{kind === 'Transfer' ? 'From location' : 'Location'}</Typography.Text>
          <EntitySelect url="/masters/locations" value={doc.locationId} allowClear={false} disabled={!editable || doc.lines.some((l) => l.lotId)} onChange={(v) => set({ locationId: v })} />
        </Col>
        {kind === 'Transfer' && (
          <Col span={5}>
            <Typography.Text type="secondary">To location</Typography.Text>
            <EntitySelect url="/masters/locations" value={doc.toLocationId} allowClear={false} disabled={!editable} onChange={(v) => set({ toLocationId: v })} />
          </Col>
        )}
        <Col span={kind === 'Transfer' ? 10 : 15}>
          <Typography.Text type="secondary">Remarks</Typography.Text>
          <Input value={doc.remarks} disabled={!editable} onChange={(e) => set({ remarks: e.target.value })} />
        </Col>
      </Row>

      {editable && (
        <Flex gap={8} style={{ marginBottom: 8 }}>
          <ScanBox locationId={kind === 'Opening' ? undefined : doc.locationId} onScan={addVariant} style={{ width: 300 }} autoFocus />
          <VariantPicker locationId={kind === 'Opening' ? undefined : doc.locationId} onSelect={addVariant} style={{ width: 460 }} />
          {kind === 'Opening' && <NewItemButton qtyLabel="Qty in hand" onAdded={addNewItem} />}
        </Flex>
      )}

      <Table<Row>
        size="small" rowKey="key" dataSource={doc.lines} pagination={false}
        columns={[
          { title: '#', width: 40, render: (_, __, i) => i + 1 },
          { title: 'Item', render: (_, r) => <>{r.variantName} <Typography.Text type="secondary" style={{ fontSize: 12 }}>{r.sku}</Typography.Text></> },
          {
            title: 'Roll / lot', width: 230,
            render: (_, r) => !r.trackLots ? null
              : kind === 'Opening'
                ? editable
                  ? <Space size={4}><Input size="small" placeholder="Lot no (auto)" value={r.newLotNo} style={{ width: 110 }} onChange={(e) => setLine(r.key, { newLotNo: e.target.value })} />
                      <Input size="small" placeholder="Shade" value={r.shade} style={{ width: 80 }} onChange={(e) => setLine(r.key, { shade: e.target.value })} /></Space>
                  : <>{r.lotNo} {r.shade}</>
                : editable
                  ? <LotSelect variantId={r.variantId} locationId={doc.locationId} value={r.lotId} uom={r.uom} onChange={(lotId, lot) => setLine(r.key, { lotId, lotNo: lot?.lotNo })} />
                  : r.lotNo,
          },
          ...(kind === 'StockCount' && doc.status !== 'Draft' ? [
            { title: 'System qty', dataIndex: 'systemQty', align: 'right' as const, render: qty },
            { title: 'Variance', align: 'right' as const, render: (_: unknown, r: Row) => { const v = r.qty - (r.systemQty ?? 0); return <span style={{ color: v < 0 ? '#cf1322' : v > 0 ? '#389e0d' : undefined }}>{qty(v)}</span> } },
          ] : []),
          {
            title: kind === 'StockCount' ? 'Counted' : kind === 'Adjustment' ? 'Qty (+ / −)' : 'Qty', width: 140, align: 'right',
            render: (_, r) => editable
              ? <InputNumber size="small" value={r.qty} precision={3} min={kind === 'Adjustment' ? undefined : 0} style={{ width: 100 }} onChange={(v) => setLine(r.key, { qty: v ?? 0 })} />
              : <>{qty(r.qty)} {r.uom}</>,
          },
          ...(kind === 'Opening' ? [{
            title: 'Cost rate', width: 130, align: 'right' as const,
            render: (_: unknown, r: Row) => editable
              ? <InputNumber size="small" value={r.rate} precision={2} min={0} style={{ width: 100 }} onChange={(v) => setLine(r.key, { rate: v ?? 0 })} />
              : money(r.rate),
          }] : []),
          ...(kind === 'Adjustment' ? [{
            title: 'Reason', width: 200,
            render: (_: unknown, r: Row) => editable ? <Input size="small" value={r.reason} placeholder="Damage, shortage…" onChange={(e) => setLine(r.key, { reason: e.target.value })} /> : r.reason,
          }] : []),
          {
            title: '', width: 40,
            render: (_, r) => editable && <Button size="small" type="text" danger icon={<DeleteOutlined />} aria-label="Remove line" onClick={() => set({ lines: doc.lines.filter((l) => l.key !== r.key) })} />,
          },
        ]}
      />
      {kind === 'StockCount' && editable && (
        <Typography.Paragraph type="secondary" style={{ marginTop: 8 }}>
          Scan every piece on the shelf: each scan adds one. On posting, the difference between the counted and system quantity is adjusted.
        </Typography.Paragraph>
      )}
      <Modal title="Roll labels" open={labelsOpen} onCancel={() => setLabelsOpen(false)} onOk={() => window.print()} okText="Print" width={600}>
        <Typography.Paragraph>{rollLabels.length} roll {rollLabels.length === 1 ? 'label' : 'labels'} ready. Use a 50 × 25 mm label printer.</Typography.Paragraph>
        {labelsOpen && <LabelSheet labels={rollLabels} layout="roll" shopName={company?.name} />}
      </Modal>
    </Card>
  )
}
