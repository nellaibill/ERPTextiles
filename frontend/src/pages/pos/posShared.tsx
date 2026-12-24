import { useState } from 'react'
import { Button, Card, Result, Select, Space } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { api, type Paged } from '../../api/client'
import { Barcode } from '../../components/Barcode'
import { PrintPortal } from '../../components/PrintPortal'
import { UpiQr } from '../../components/UpiQr'
import { amountDue, billOptions, gstSummary, rollPage } from '../../lib/bill'
import { dateTime, money, qty } from '../../lib/format'
import type { Company } from '../admin/CompanyPage'
import { paymentModes, type TradeDoc } from '../docs/docMeta'

export type Terminal = { id: number; code: string; name: string; locationId: number; locationName?: string; isActive: boolean }
export type Shift = {
  id: number; terminalId: number; terminalName?: string; userName: string; openedAt: string; closedAt?: string
  openingCash: number; expectedCash?: number; countedCash?: number; difference?: number; status: 'Open' | 'Closed'; notes?: string
}
export type ShiftReport = {
  shift: Shift; bills: number; returns: number; cancelledBills: number; heldBills: number
  salesAmount: number; returnsAmount: number; netSales: number; tax: number; discounts: number
  payments: { mode: string; sales: number; refunds: number; net: number }[]
  movements: { at: string; amount: number; reason: string; userName: string }[]
  cashSales: number; cashRefunds: number; cashIn: number; cashOut: number; expectedCash: number
}

const terminalKey = 'textile-erp-terminal'

/** The terminal this browser bills as (kept in this browser only) and its open shift. */
export function usePosTerminal() {
  const [terminalId, setTerminalIdState] = useState<number | undefined>(() => Number(localStorage.getItem(terminalKey)) || undefined)
  const setTerminalId = (id?: number) => {
    if (id) localStorage.setItem(terminalKey, String(id))
    else localStorage.removeItem(terminalKey)
    setTerminalIdState(id)
  }
  const terminals = useQuery({ queryKey: ['pos-terminals'], queryFn: () => api.get<Paged<Terminal>>('/pos/terminals', { pageSize: 100, active: true }) })
  const terminal = terminals.data?.items.find((t) => t.id === terminalId)
  const shift = useQuery({
    queryKey: ['pos-shift', terminalId],
    queryFn: () => api.get<Shift | null>('/pos/shift', { terminalId }),
    enabled: !!terminal,
  })
  return { terminalId, terminal, terminals, setTerminalId, shift: shift.data ?? undefined, shiftLoading: shift.isLoading, refetchShift: shift.refetch }
}

export function TerminalChooser({ terminals, onChoose }: { terminals?: Terminal[]; onChoose: (id: number) => void }) {
  const [id, setId] = useState<number>()
  return (
    <Card>
      <Result
        status="info"
        title="Which counter is this?"
        subTitle="This browser will remember the choice. Ask an administrator to add counters under Administration → Counters."
        extra={
          <Space>
            <Select style={{ width: 260 }} placeholder="Choose counter" value={id} onChange={setId}
              options={(terminals ?? []).map((t) => ({ value: t.id, label: `${t.name} (${t.code}) · ${t.locationName}` }))} />
            <Button type="primary" disabled={!id} onClick={() => id && onChoose(id)}>Use this counter</Button>
          </Space>
        }
      />
    </Card>
  )
}

const modeLabel = (m: string) => paymentModes.find((p) => p.value === m)?.label ?? m

/** Thermal receipt (80 or 58 mm roll) for a counter bill or return, laid out as the shop's bill settings say. */
export function Receipt({ doc, company, terminalName }: { doc: TradeDoc; company?: Company; terminalName?: string }) {
  const isReturn = doc.type === 'SalesReturn'
  const o = billOptions(company)
  const gst = gstSummary(doc, o.hsnSummary)
  const voucher = isReturn ? doc.payments.find((p) => p.mode === 'CreditVoucher') : undefined
  const itemsQty = doc.lines.reduce((s, l) => s + l.qty, 0)
  const due = amountDue(doc)
  const narrow = o.width === 58
  const customer = doc.partyName && doc.partyName !== 'Cash customer' ? doc.partyName : undefined
  return (
    <div className={`receipt${narrow ? ' w58' : ''}`}>
      {company?.logoDataUrl && <div className="rc-c"><img className="rc-logo" src={company.logoDataUrl} alt="" /></div>}
      <div className="rc-c rc-b rc-big">{company?.name}</div>
      {company?.tagline && <div className="rc-c rc-b">{company.tagline}</div>}
      <div className="rc-c">{[company?.address, company?.city].filter(Boolean).join(', ')}</div>
      {company?.phone && <div className="rc-c">Ph: {company.phone}</div>}
      {company?.gstin && <div className="rc-c">GSTIN: {company.gstin}</div>}
      <div className="rc-c rc-b" style={{ marginTop: 4 }}>{isReturn ? 'CREDIT NOTE' : 'TAX INVOICE'}</div>
      {company?.billCopyLabel && <div className="rc-c rc-small">{company.billCopyLabel}</div>}
      {narrow
        ? <><div>{isReturn ? 'Return' : 'Bill'}: <b>{doc.docNo}</b></div><div>{dateTime(doc.postedAt ?? doc.date)}</div></>
        : <div className="rc-row"><span>{isReturn ? 'Return' : 'Bill'}: <b>{doc.docNo}</b></span><span>{dateTime(doc.postedAt ?? doc.date)}</span></div>}
      <div>{[terminalName, o.biller && doc.billedBy && `Billed by: ${doc.billedBy}`].filter(Boolean).join(' · ')}</div>
      {o.salesman && doc.salesmanName && <div>Salesman: {doc.salesmanName}</div>}
      {customer && <div>Customer: {customer}</div>}
      {doc.partyPhone && <div>Ph: {doc.partyPhone}</div>}
      {doc.partyGstin && <div>GSTIN: {doc.partyGstin}</div>}
      <hr />
      <div className="rc-row rc-b"><span>Item</span><span>Qty × Rate = Amount</span></div>
      <hr />
      {doc.lines.map((l, i) => {
        const codes = [
          o.itemCode && l.sku,
          o.hsn && l.hsnCode && `HSN ${l.hsnCode}`,
          o.salesman && l.salesmanCode && `EMP ${l.salesmanCode}`,
        ].filter(Boolean).join(' · ')
        return (
          <div key={i} className="rc-line">
            <div>{l.description}{l.lotNo ? ` (${l.lotNo})` : ''}</div>
            {codes && <div className="rc-small">{codes}</div>}
            <div className="rc-row">
              <span>{l.taxRate ? `GST ${l.taxRate}%` : ''}</span>
              <span>{qty(l.qty)}{unitOf(l.uom)} × {money(l.rate)}{l.discountAmount ? ` −${money(l.discountAmount)}` : ''} = {money(l.lineTotal)}</span>
            </div>
            {o.lineTax && l.taxRate > 0 && (
              <div className="rc-small">
                Taxable {money(l.taxableAmount)} · {doc.isInterState ? `IGST ${money(l.igst)}` : `CGST ${money(l.cgst)} · SGST ${money(l.sgst)}`}
              </div>
            )}
          </div>
        )
      })}
      <hr />
      <div className="rc-row"><span>Items {doc.lines.length} · Qty {qty(itemsQty)}</span><span>{money(doc.grossAmount)}</span></div>
      {doc.lineDiscount + doc.billDiscount > 0 && <div className="rc-row"><span>Discount</span><span>− {money(doc.lineDiscount + doc.billDiscount)}</span></div>}
      {doc.roundOff !== 0 && <div className="rc-row"><span>Round off</span><span>{money(doc.roundOff)}</span></div>}
      <div className="rc-row rc-b rc-big"><span>{isReturn ? 'REFUND' : 'NET'}</span><span>₹ {money(doc.netAmount)}</span></div>
      {o.inclusiveNote && doc.priceIncludesTax && <div className="rc-c rc-small">(Prices include GST)</div>}
      {gst.some((g) => g.rate > 0) && (
        <>
          <hr />
          <div className="rc-row rc-small rc-b"><span>{o.hsnSummary ? 'HSN @ GST' : 'GST rate'}</span><span>Taxable value</span></div>
          {gst.map((g) => (
            <div key={g.key} className="rc-small">
              <div className="rc-row"><span>{g.hsn ? `${g.hsn} @ ` : ''}{g.rate}%</span><span>{money(g.taxable)}</span></div>
              <div style={{ textAlign: 'right' }}>
                {doc.isInterState ? `IGST ${money(g.igst)}` : `CGST ${money(g.cgst)} + SGST ${money(g.sgst)}`}
              </div>
            </div>
          ))}
        </>
      )}
      <hr />
      {doc.payments.map((p, i) => (
        <div key={i} className="rc-row"><span>{modeLabel(p.mode)}{p.reference ? ` ${p.reference}` : ''}</span><span>{money(p.amount)}</span></div>
      ))}
      {doc.changeGiven > 0 && <>
        <div className="rc-row"><span>Received</span><span>{money(doc.tendered)}</span></div>
        <div className="rc-row rc-b"><span>Balance returned</span><span>{money(doc.changeGiven)}</span></div>
      </>}
      {voucher?.reference && (
        <div className="rc-c" style={{ marginTop: 6 }}>
          <div className="rc-b">Credit voucher ₹ {money(voucher.amount)}</div>
          <Barcode value={voucher.reference} height={34} width={1.2} fontSize={10} />
          <div className="rc-small">Show this slip on your next purchase.</div>
        </div>
      )}
      {doc.loyaltyBalance !== null && doc.loyaltyBalance !== undefined && (
        <div className="rc-c" style={{ marginTop: 4 }}>
          <div className="rc-b">Loyalty points</div>
          <div>
            {[doc.loyaltyEarned ? `Earned ${doc.loyaltyEarned}` : '', doc.loyaltyRedeemed ? `Used ${doc.loyaltyRedeemed}` : '', `Balance ${doc.loyaltyBalance}`]
              .filter(Boolean).join(' · ')}
          </div>
        </div>
      )}
      {company?.upiId && due > 0 && (
        <div className="rc-c" style={{ marginTop: 6 }}>
          <div className="rc-b">Scan to pay ₹ {money(due)}</div>
          <UpiQr upiId={company.upiId} payee={company.name} amount={due} note={doc.docNo} size={narrow ? 110 : 130} />
          <div className="rc-small">{company.upiId}</div>
        </div>
      )}
      <hr />
      <div className="rc-c rc-small" style={{ whiteSpace: 'pre-line' }}>{company?.invoiceFooter || 'Thank you! Please visit again.'}</div>
      {!isReturn && doc.docNo && <div className="rc-c" style={{ marginTop: 4 }}><Barcode value={doc.docNo} height={30} width={narrow ? 0.9 : 1.1} fontSize={9} /></div>}
    </div>
  )
}

/** " MTR" after a quantity in metres (or any unit other than pieces). */
const unitOf = (uom?: string) => (uom && uom !== 'PCS' && uom !== 'NOS' ? ` ${uom}` : '')

export function PrintReceipt(props: { doc: TradeDoc; company?: Company; terminalName?: string }) {
  return <PrintPortal page={rollPage(billOptions(props.company).width)}><Receipt {...props} /></PrintPortal>
}

/** Shift summary (X while open, Z once closed), screen and 80 mm print. */
export function ShiftReportView({ r, company }: { r: ShiftReport; company?: Company }) {
  const s = r.shift
  return (
    <div className="receipt">
      <div className="rc-c rc-b rc-big">{company?.name}</div>
      <div className="rc-c rc-b">{s.status === 'Open' ? 'X REPORT (shift open)' : 'Z REPORT (shift closed)'}</div>
      <div className="rc-row"><span>{s.terminalName} · Shift #{s.id}</span><span>{s.userName}</span></div>
      <div className="rc-row"><span>Opened</span><span>{dateTime(s.openedAt)}</span></div>
      {s.closedAt && <div className="rc-row"><span>Closed</span><span>{dateTime(s.closedAt)}</span></div>}
      <hr />
      <div className="rc-row"><span>Bills</span><span>{r.bills}</span></div>
      <div className="rc-row"><span>Returns</span><span>{r.returns}</span></div>
      <div className="rc-row"><span>Cancelled bills</span><span>{r.cancelledBills}</span></div>
      {r.heldBills > 0 && <div className="rc-row"><span>Held (unfinished) bills</span><span>{r.heldBills}</span></div>}
      <div className="rc-row"><span>Sales</span><span>{money(r.salesAmount)}</span></div>
      <div className="rc-row"><span>Returns</span><span>− {money(r.returnsAmount)}</span></div>
      <div className="rc-row rc-b"><span>Net sales</span><span>{money(r.netSales)}</span></div>
      <div className="rc-row rc-small"><span>of which GST</span><span>{money(r.tax)}</span></div>
      <div className="rc-row rc-small"><span>Discounts given</span><span>{money(r.discounts)}</span></div>
      <hr />
      <div className="rc-b">Payments</div>
      {r.payments.map((p) => (
        <div key={p.mode} className="rc-row"><span>{modeLabel(p.mode)}</span><span>{money(p.sales)}{p.refunds ? ` − ${money(p.refunds)}` : ''} = {money(p.net)}</span></div>
      ))}
      <hr />
      <div className="rc-b">Cash drawer</div>
      <div className="rc-row"><span>Opening cash</span><span>{money(s.openingCash)}</span></div>
      <div className="rc-row"><span>+ Cash sales</span><span>{money(r.cashSales)}</span></div>
      <div className="rc-row"><span>− Cash refunds</span><span>{money(r.cashRefunds)}</span></div>
      <div className="rc-row"><span>+ Cash in</span><span>{money(r.cashIn)}</span></div>
      <div className="rc-row"><span>− Cash out</span><span>{money(r.cashOut)}</span></div>
      <div className="rc-row rc-b"><span>Expected in drawer</span><span>{money(r.expectedCash)}</span></div>
      {s.countedCash !== undefined && s.countedCash !== null && (
        <>
          <div className="rc-row"><span>Counted</span><span>{money(s.countedCash)}</span></div>
          <div className="rc-row rc-b"><span>{(s.difference ?? 0) < 0 ? 'Short' : (s.difference ?? 0) > 0 ? 'Excess' : 'Difference'}</span><span>{money(s.difference)}</span></div>
        </>
      )}
      {r.movements.length > 0 && (
        <>
          <hr />
          <div className="rc-b">Cash in / out</div>
          {r.movements.map((m, i) => <div key={i} className="rc-row rc-small"><span>{dateTime(m.at)} {m.reason}</span><span>{money(m.amount)}</span></div>)}
        </>
      )}
      {s.notes && <div className="rc-small" style={{ marginTop: 4 }}>Note: {s.notes}</div>}
    </div>
  )
}
