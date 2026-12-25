import { useCallback, useEffect, useRef, useState } from 'react'
import {
  Alert, App, Badge, Button, Card, Checkbox, Col, Descriptions, Drawer, Empty, Flex, Input, InputNumber, List, Modal, Row, Select, Space, Table, Tag, Typography,
} from 'antd'
import { DeleteOutlined, MinusOutlined, PauseCircleOutlined, PlusOutlined, PrinterOutlined, UnorderedListOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import dayjs from 'dayjs'
import { Link } from 'react-router'
import { api, type Paged } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { newKey, ScanBox } from '../../components/docs'
import { EntitySelect } from '../../components/EntitySelect'
import { errorText } from '../../components/forms'
import { LotSelect, type LotStock } from '../../components/LotSelect'
import { VariantPicker, type VariantInfo } from '../../components/VariantPicker'
import { money, qty, round2 } from '../../lib/format'
import { useCompany } from '../admin/CompanyPage'
import type { Payment, TradeDoc, TradeLine, TradeListRow } from '../docs/docMeta'
import { lineValue, zeroLines, zeroLinesText } from '../docs/docMeta'
import { WhatsAppBillButton } from '../docs/BillExtras'
import { useFeature } from '../../licence'
import { PaymentModal } from './PaymentModal'
import { OpenShiftCard } from './ShiftsPage'
import { PrintReceipt, TerminalChooser, usePosTerminal, type Terminal } from './posShared'

const autoPrintKey = 'textile-erp-autoprint'

const blankBill = (t: Terminal): TradeDoc => ({
  id: 0, type: 'SalesInvoice', channel: 'Counter', date: dayjs().format('YYYY-MM-DD'), locationId: t.locationId, terminalId: t.id,
  status: 'Draft', isInterState: false, priceIncludesTax: true, agentCommissionPercent: 0, grossAmount: 0, lineDiscount: 0, billDiscount: 0,
  taxableAmount: 0, cgst: 0, sgst: 0, igst: 0, otherCharges: 0, roundOff: 0, netAmount: 0, tendered: 0, changeGiven: 0, lines: [], payments: [], version: 0,
})

export function PosPage() {
  const pos = usePosTerminal()
  const can = useCan()
  if (pos.terminals.isLoading) return <Card loading />
  if (!pos.terminal) return <TerminalChooser terminals={pos.terminals.data?.items} onChoose={pos.setTerminalId} />
  if (pos.shiftLoading) return <Card loading />
  if (!pos.shift)
    return can(P.PosShift)
      ? <OpenShiftCard terminal={pos.terminal} onOpened={() => pos.refetchShift()} onChangeTerminal={() => pos.setTerminalId(undefined)} />
      : <Alert type="warning" title={`No shift is open at ${pos.terminal.name}. Ask a supervisor to open one.`} />
  return <Billing terminal={pos.terminal} />
}

function Billing({ terminal }: { terminal: Terminal }) {
  const { message } = App.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const { data: company } = useCompany()
  const [bill, setBill] = useState<TradeDoc>(() => blankBill(terminal))
  const [preview, setPreview] = useState<string>()
  const [paying, setPaying] = useState(false)
  const [busy, setBusy] = useState(false)
  const [heldOpen, setHeldOpen] = useState(false)
  const [last, setLast] = useState<TradeDoc>()
  const [printing, setPrinting] = useState<TradeDoc>()
  const [autoPrint, setAutoPrint] = useState(() => localStorage.getItem(autoPrintKey) !== 'off')
  const [fabric, setFabric] = useState<VariantInfo>()
  const seq = useRef(0)
  const canDiscount = can(P.PosDiscount)
  // Hold and recall is in the Gold plan.
  const canHold = useFeature()('hold-bills')

  const held = useQuery({ queryKey: ['pos-held', terminal.id], queryFn: () => api.get<TradeListRow[]>('/pos/held', { terminalId: terminal.id }) })
  // Salesmen for the EMP column: each item can carry the salesman who sold it.
  const salesmen = useQuery({
    queryKey: ['pos-salesmen'], staleTime: 300_000,
    queryFn: () => api.get<Paged<{ id: number; code: string; name: string }>>('/masters/salesmen', { pageSize: 200, active: true }),
  })
  const empOptions = (salesmen.data?.items ?? []).map((s) => ({ value: s.id, label: s.code, title: s.name, search: `${s.code} ${s.name}`.toLowerCase() }))
  const billEmp = empOptions.find((o) => o.value === bill.salesmanId)?.label

  // Server recalculation (tax, round off). The screen shows an estimate until it answers.
  const inputs = JSON.stringify([bill.partyId, bill.billDiscount, bill.lines.map((l) => [l.variantId, l.lotId, l.qty, l.rate, l.discountPercent])])
  useEffect(() => {
    if (bill.lines.length === 0 || bill.lines.some((l) => !(l.qty > 0))) return
    const mine = ++seq.current
    const t = setTimeout(() => {
      api.post<TradeDoc>('/docs/calculate', bill)
        .then((c) => {
          if (mine !== seq.current) return
          setPreview(undefined)
          setBill((cur) => cur.lines.length !== c.lines.length ? cur : {
            ...cur, grossAmount: c.grossAmount, lineDiscount: c.lineDiscount, taxableAmount: c.taxableAmount, cgst: c.cgst, sgst: c.sgst,
            igst: c.igst, roundOff: c.roundOff, netAmount: c.netAmount, priceIncludesTax: c.priceIncludesTax,
            lines: cur.lines.map((l, i) => ({ ...l, taxableAmount: c.lines[i].taxableAmount, taxRate: c.lines[i].taxRate, cgst: c.lines[i].cgst,
              sgst: c.lines[i].sgst, igst: c.lines[i].igst, lineTotal: c.lines[i].lineTotal, discountAmount: c.lines[i].discountAmount, hsnCode: c.lines[i].hsnCode })),
          })
        })
        .catch((e) => mine === seq.current && setPreview(errorText(e)))
    }, 250)
    return () => clearTimeout(t)
  }, [inputs]) // eslint-disable-line react-hooks/exhaustive-deps

  const estimate = round2(bill.lines.reduce((s, l) => s + l.qty * l.rate * (1 - (l.discountPercent || 0) / 100), 0) - bill.billDiscount)
  const fresh = bill.lines.every((l) => l.lineTotal > 0) && Math.abs(bill.lines.reduce((s, l) => s + l.lineTotal, 0) - (bill.netAmount - bill.roundOff)) < 1

  const addLine = (v: VariantInfo, quantity: number, lot?: { lotId: number; lotNo: string; stock?: number }) => {
    setBill((cur) => {
      const same = !v.trackLots && cur.lines.find((l) => l.variantId === v.variantId && !l.sourceLineId && !l.salesmanId)
      if (same) return { ...cur, lines: cur.lines.map((l) => (l === same ? { ...l, qty: l.qty + quantity } : l)) }
      const line: TradeLine = {
        key: newKey(), id: 0, variantId: v.variantId, description: v.name, sku: v.sku, hsnCode: v.hsnCode, uom: v.uom, trackLots: v.trackLots,
        lotId: lot?.lotId, lotNo: lot?.lotNo, qty: quantity, rate: v.salePrice, discountPercent: 0, discountAmount: 0, taxableAmount: 0,
        taxRate: 0, cgst: 0, sgst: 0, igst: 0, lineTotal: 0, stock: lot?.stock ?? v.stock, mrp: v.mrp,
      }
      return { ...cur, lines: [line, ...cur.lines] }
    })
  }

  const onScan = (v: VariantInfo) => {
    if (v.trackLots) setFabric(v) // ask metres (and roll)
    else {
      if (v.stock !== undefined && v.stock !== null && v.stock <= 0) message.warning(`${v.name}: no stock at ${terminal.locationName}`)
      addLine(v, 1)
    }
  }

  const setLine = (key: string, patch: Partial<TradeLine>) => setBill((cur) => ({ ...cur, lines: cur.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) }))
  const removeLine = (key: string) => setBill((cur) => ({ ...cur, lines: cur.lines.filter((l) => l.key !== key) }))
  const clear = () => setBill(blankBill(terminal))

  // A ₹0 line (no price, or a 100% discount) cannot be billed: say so at once rather than at payment.
  const zero = zeroLines(bill.lines)
  const blocker = zeroLinesText(zero, canDiscount ? undefined : zero.length === 1
    ? 'remove it, and ask for its price to be set under Items.'
    : 'remove them, and ask for their prices to be set under Items.') ?? preview

  // Pay pressed while the totals are being recalculated (right after a scan) opens payment once they arrive.
  const [payWhenReady, setPayWhenReady] = useState(false)
  const openPay = useCallback(() => {
    if (bill.lines.length === 0) return
    if (blocker) return message.error(blocker)
    if (!fresh) return setPayWhenReady(true)
    setPaying(true)
  }, [bill.lines.length, fresh, blocker, message])
  useEffect(() => {
    if (!payWhenReady) return
    if (blocker || bill.lines.length === 0) {
      setPayWhenReady(false)
      if (blocker) message.error(blocker)
    } else if (fresh) {
      setPayWhenReady(false)
      setPaying(true)
    }
  }, [payWhenReady, fresh, blocker, bill.lines.length, message])

  const hold = useCallback(async () => {
    if (bill.lines.length === 0) return
    try {
      await api.post('/pos/hold', bill)
      message.success('Bill put on hold')
      clear()
      held.refetch()
    } catch (e) {
      message.error(errorText(e))
    }
  }, [bill]) // eslint-disable-line react-hooks/exhaustive-deps

  const recall = async (row: TradeListRow) => {
    if (bill.lines.length > 0) return message.warning('Finish or hold the current bill first')
    const d = await api.get<TradeDoc>(`/docs/${row.id}`)
    setBill({ ...d, terminalId: terminal.id, lines: d.lines.map((l) => ({ ...l, key: newKey() })) })
    setHeldOpen(false)
  }

  const checkout = async (payments: Payment[], tendered: number) => {
    setBusy(true)
    try {
      const done = await api.post<TradeDoc>('/pos/checkout', { ...bill, payments, tendered })
      setPaying(false)
      setLast(done)
      clear()
      held.refetch()
      qc.invalidateQueries({ queryKey: ['pos-report'] })
      if (autoPrint) printBill(done)
      message.success(done.changeGiven > 0 ? `Bill ${done.docNo} saved. Change ₹${money(done.changeGiven)}` : `Bill ${done.docNo} saved`)
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  const printBill = (d: TradeDoc) => {
    setPrinting(d)
    setTimeout(() => {
      window.print()
      setPrinting(undefined)
    }, 150)
  }

  // Keyboard: F2 scan, F4 hold, F8 pay, F9 held bills.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (paying || fabric) return
      if (e.key === 'F8') { e.preventDefault(); openPay() }
      if (e.key === 'F4' && canHold) { e.preventDefault(); hold() }
      if (e.key === 'F9' && canHold) { e.preventDefault(); setHeldOpen(true) }
      if (e.key === 'F2') { e.preventDefault(); document.querySelector<HTMLInputElement>('.pos-scan input')?.focus() }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [paying, fabric, openPay, hold, canHold])

  const totalQty = bill.lines.reduce((s, l) => s + l.qty, 0)
  const net = fresh ? bill.netAmount : estimate

  return (
    <Row gutter={12}>
      <Col xs={24} lg={16}>
        <Card size="small"
          title={<Space>{terminal.name} <Tag>{terminal.locationName}</Tag>{bill.id > 0 && <Tag color="gold">Recalled held bill</Tag>}</Space>}
          extra={
            <Space>
              {(canHold || (held.data?.length ?? 0) > 0) && (
                <Badge count={held.data?.length ?? 0} size="small"><Button icon={<UnorderedListOutlined />} onClick={() => setHeldOpen(true)}>Held (F9)</Button></Badge>
              )}
              {can(P.PosReturn) && <Link to="/pos/returns"><Button>Returns</Button></Link>}
              <Link to="/pos/shifts"><Button>Shift</Button></Link>
            </Space>
          }
        >
          <Flex gap={8} style={{ marginBottom: 8 }}>
            <div className="pos-scan" style={{ flex: '0 0 300px' }}>
              <ScanBox locationId={terminal.locationId} onScan={onScan} autoFocus placeholder="Scan barcode (F2)" style={{ height: 40 }} />
            </div>
            <VariantPicker locationId={terminal.locationId} onSelect={onScan} style={{ flex: 1, height: 40 }} placeholder="Or search item by name / code" />
          </Flex>
          <Table<TradeLine>
            className="pos-lines" size="small" rowKey="key" dataSource={bill.lines} pagination={false} scroll={{ x: 760, y: 'calc(100vh - 330px)' }}
            locale={{ emptyText: <Empty description="Scan an item to start the bill" image={Empty.PRESENTED_IMAGE_SIMPLE} /> }}
            columns={[
              { title: '#', width: 36, render: (_, __, i) => bill.lines.length - i },
              {
                title: 'Item', render: (_, l) => (
                  <>
                    <div>{l.description} {l.lotNo && <Tag>Roll {l.lotNo}</Tag>}</div>
                    <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                      {l.sku}{l.mrp ? ` · MRP ${money(l.mrp)}` : ''}{l.taxRate ? ` · GST ${l.taxRate}%` : ''}
                      {l.stock !== undefined && l.stock !== null && <span style={{ color: l.qty > l.stock ? '#cf1322' : undefined }}> · stock {qty(l.stock)}</span>}
                    </Typography.Text>
                  </>
                ),
              },
              {
                title: 'Qty', width: 150, render: (_, l) => (
                  <Space.Compact size="small">
                    {!l.trackLots && <Button icon={<MinusOutlined />} aria-label="Less" onClick={() => l.qty > 1 ? setLine(l.key, { qty: l.qty - 1 }) : removeLine(l.key)} />}
                    <InputNumber value={l.qty} min={0} precision={l.trackLots ? 2 : 0} style={{ width: 70 }} onChange={(v) => setLine(l.key, { qty: v ?? 0 })} />
                    {!l.trackLots && <Button icon={<PlusOutlined />} aria-label="More" onClick={() => setLine(l.key, { qty: l.qty + 1 })} />}
                    {l.uom && l.uom !== 'PCS' && <Button disabled tabIndex={-1}>{l.uom}</Button>}
                  </Space.Compact>
                ),
              },
              ...(empOptions.length > 0 ? [{
                title: 'EMP', width: 84, render: (_: unknown, l: TradeLine) => (
                  <Select size="small" style={{ width: 72 }} allowClear value={l.salesmanId ?? undefined} placeholder={billEmp ?? 'EMP'}
                    aria-label="Salesman for this item" options={empOptions} popupMatchSelectWidth={180}
                    optionRender={(o) => `${o.label} · ${o.data.title}`}
                    showSearch={{ filterOption: (input, o) => !!o?.search.includes(input.toLowerCase()) }}
                    onChange={(v) => setLine(l.key, { salesmanId: v ?? null })} />
                ),
              }] : []),
              {
                title: 'Rate', width: 105, align: 'right', render: (_, l) => canDiscount
                  ? <InputNumber size="small" value={l.rate} min={0} precision={2} style={{ width: 92 }} status={lineValue(l) <= 0 ? 'error' : undefined} aria-label="Rate" onChange={(v) => setLine(l.key, { rate: v ?? 0 })} />
                  : <Typography.Text type={lineValue(l) <= 0 ? 'danger' : undefined}>{money(l.rate)}</Typography.Text>,
              },
              ...(canDiscount ? [{
                title: 'Disc %', width: 75, render: (_: unknown, l: TradeLine) => (
                  <InputNumber size="small" value={l.discountPercent} min={0} max={100} precision={1} style={{ width: 62 }} onChange={(v) => setLine(l.key, { discountPercent: v ?? 0 })} />
                ),
              }] : []),
              { title: 'Amount', width: 100, align: 'right', render: (_, l) => <b>{money(l.lineTotal || round2(l.qty * l.rate * (1 - (l.discountPercent || 0) / 100)))}</b> },
              { title: '', width: 36, render: (_, l) => <Button size="small" type="text" danger icon={<DeleteOutlined />} aria-label="Remove" onClick={() => removeLine(l.key)} /> },
            ]}
          />
        </Card>
      </Col>

      <Col xs={24} lg={8}>
        <Card size="small" title="Customer">
          <Space orientation="vertical" style={{ width: '100%' }}>
            <Flex gap={8}>
              <Input placeholder="Mobile" value={bill.partyPhone} onChange={(e) => setBill({ ...bill, partyPhone: e.target.value })} style={{ width: 150 }} maxLength={15} />
              <Input placeholder="Name (optional)" value={bill.partyId ? undefined : bill.partyName} disabled={!!bill.partyId} onChange={(e) => setBill({ ...bill, partyName: e.target.value })} />
            </Flex>
            <EntitySelect url="/masters/parties" params={{ type: 'Customer' }} value={bill.partyId} placeholder="Registered customer (for credit / GST bill)"
              onChange={(v) => setBill({ ...bill, partyId: v })} />
            <EntitySelect url="/masters/salesmen" value={bill.salesmanId} placeholder="Salesman" onChange={(v) => setBill({ ...bill, salesmanId: v })} />
          </Space>
        </Card>

        <Card size="small" style={{ marginTop: 12 }}>
          <Descriptions size="small" column={1} styles={{ content: { justifyContent: 'flex-end' } }}
            items={[
              { label: 'Items / qty', children: `${bill.lines.length} / ${qty(totalQty)}` },
              { label: 'Gross', children: money(fresh ? bill.grossAmount : round2(bill.lines.reduce((s, l) => s + l.qty * l.rate, 0))) },
              ...(bill.lineDiscount > 0 ? [{ label: 'Item discounts', children: `− ${money(bill.lineDiscount)}` }] : []),
              ...(canDiscount ? [{
                label: 'Bill discount', children: <InputNumber size="small" min={0} precision={2} value={bill.billDiscount} style={{ width: 110 }} onChange={(v) => setBill({ ...bill, billDiscount: v ?? 0 })} />,
              }] : []),
              { label: 'Taxable value', children: fresh ? money(bill.taxableAmount) : '…' },
              { label: 'GST', children: fresh ? money(bill.cgst + bill.sgst + bill.igst) : '…' },
              ...(bill.roundOff ? [{ label: 'Round off', children: money(bill.roundOff) }] : []),
            ]}
          />
          <div className="pos-net" style={{ margin: '8px 0', opacity: fresh ? 1 : 0.5 }}>₹ {money(net)}</div>
          {blocker && bill.lines.length > 0 && <Alert type="error" title={blocker} style={{ marginBottom: 8 }} />}
          <Button type="primary" size="large" block disabled={bill.lines.length === 0} loading={payWhenReady} onClick={openPay} style={{ height: 56, fontSize: 20 }}>Pay (F8)</Button>
          <Flex gap={8} style={{ marginTop: 8 }}>
            {canHold && <Button block icon={<PauseCircleOutlined />} disabled={bill.lines.length === 0} onClick={hold}>Hold (F4)</Button>}
            <Button block danger disabled={bill.lines.length === 0} onClick={() => Modal.confirm({ title: 'Clear this bill?', onOk: clear })}>Clear</Button>
          </Flex>
          <Flex justify="space-between" align="center" style={{ marginTop: 12 }}>
            <Checkbox checked={autoPrint} onChange={(e) => { setAutoPrint(e.target.checked); localStorage.setItem(autoPrintKey, e.target.checked ? 'on' : 'off') }}>Print receipt</Checkbox>
            {last && <Space size={4}>
              <Button size="small" icon={<PrinterOutlined />} onClick={() => printBill(last)}>Reprint {last.docNo}</Button>
              <WhatsAppBillButton doc={last} shopName={company?.name} small />
            </Space>}
          </Flex>
        </Card>
      </Col>

      <PaymentModal open={paying} net={bill.netAmount} allowCredit={!!bill.partyId} phone={bill.partyPhone} busy={busy} onCancel={() => setPaying(false)} onConfirm={checkout} />
      <FabricModal variant={fabric} locationId={terminal.locationId} onCancel={() => setFabric(undefined)}
        onOk={(v, q, lot) => { addLine(v, q, lot); setFabric(undefined) }} />
      <Drawer title="Held bills" open={heldOpen} onClose={() => setHeldOpen(false)} size={420}>
        <List dataSource={held.data ?? []} locale={{ emptyText: 'No held bills' }}
          renderItem={(r) => (
            <List.Item actions={[<Button key="r" type="link" onClick={() => recall(r)}>Recall</Button>]}>
              <List.Item.Meta title={`${r.partyName ?? 'Cash customer'} · ₹${money(r.netAmount)}`} description={`${r.lines} items`} />
            </List.Item>
          )} />
      </Drawer>
      {printing && <PrintReceipt doc={printing} company={company} terminalName={terminal.name} />}
    </Row>
  )
}

/** Fabric is sold by length from a roll: ask which roll (if a plain item code was scanned) and how much. */
function FabricModal({ variant, locationId, onOk, onCancel }: {
  variant?: VariantInfo; locationId: number
  onOk: (v: VariantInfo, qty: number, lot: { lotId: number; lotNo: string; stock?: number }) => void
  onCancel: () => void
}) {
  const [q, setQ] = useState<number | null>(null)
  const [lot, setLot] = useState<LotStock>()
  useEffect(() => {
    setQ(null)
    setLot(undefined)
  }, [variant])
  const lotId = variant?.lotId ?? lot?.lotId
  const stock = variant?.lotId ? variant.stock : lot?.quantity
  const ok = !!variant && !!lotId && !!q && q > 0
  const submit = () => ok && onOk(variant!, q!, { lotId: lotId!, lotNo: variant!.lotNo ?? lot!.lotNo, stock: stock ?? undefined })
  return (
    <Modal open={!!variant} title={variant?.name} onCancel={onCancel} onOk={submit} okButtonProps={{ disabled: !ok }} okText="Add" destroyOnHidden width={420}>
      {variant && (
        <Space orientation="vertical" style={{ width: '100%' }}>
          {variant.lotId
            ? <Typography.Text>Roll {variant.lotNo}{variant.shade ? ` (${variant.shade})` : ''} · {qty(variant.stock)} {variant.uom} left</Typography.Text>
            : <LotSelect variantId={variant.variantId} locationId={locationId} value={lot?.lotId} uom={variant.uom} onChange={(_, l) => setLot(l)} style={{ width: '100%' }} />}
          <Flex gap={8} align="center">
            <InputNumber autoFocus size="large" min={0} precision={2} value={q} onChange={setQ} onPressEnter={submit} style={{ width: 160 }} placeholder="Length" />
            <span>{variant.uom} × ₹{money(variant.salePrice)} = <b>₹{money(round2((q ?? 0) * variant.salePrice))}</b></span>
          </Flex>
          {stock !== undefined && stock !== null && q !== null && q > stock && <Typography.Text type="danger">More than the roll has left ({qty(stock)})</Typography.Text>}
        </Space>
      )}
    </Modal>
  )
}
