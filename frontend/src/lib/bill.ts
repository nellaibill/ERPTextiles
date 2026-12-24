import type { Company } from '../pages/admin/CompanyPage'
import type { TradeDoc } from '../pages/docs/docMeta'

/** Bill switches with the defaults a shop gets before it changes anything. */
export function billOptions(c?: Company) {
  return {
    width: c?.receiptWidthMm === 58 ? 58 : 80,
    biller: c?.billShowBiller !== false,
    salesman: c?.billShowSalesman !== false,
    itemCode: c?.billShowItemCode === true,
    hsn: c?.billShowHsn !== false,
    lineTax: c?.billShowLineTax === true,
    hsnSummary: c?.billHsnSummary !== false,
    inclusiveNote: c?.billShowInclusiveNote !== false,
  }
}

/** What the customer still owes on a sales bill: the total less everything paid except "on account". */
export function amountDue(doc: TradeDoc) {
  if (doc.type !== 'SalesInvoice' || doc.status === 'Cancelled') return 0
  // A posted bill to a customer: what is still owed on it today, so a reprint asks only for the rest.
  if (doc.balanceDue !== null && doc.balanceDue !== undefined) return doc.balanceDue
  const paid = doc.payments.filter((p) => p.mode !== 'Credit').reduce((s, p) => s + p.amount, 0)
  return Math.max(0, Math.round((doc.netAmount - paid) * 100) / 100)
}

/**
 * A UPI payment link any UPI app opens with the amount filled in. The UPI ID goes in as it is (the server
 * only accepts letters, digits, dot, dash, underscore and one @); names are %20-encoded, as UPI apps expect.
 */
export function upiLink(upiId: string, payee: string, amount: number, note?: string) {
  const parts = [`pa=${upiId.trim()}`, `pn=${encodeURIComponent(payee)}`, `am=${amount.toFixed(2)}`, 'cu=INR']
  if (note) parts.push(`tn=${encodeURIComponent(note)}`)
  return `upi://pay?${parts.join('&')}`
}

export type GstRow = { key: string; hsn?: string; rate: number; taxable: number; cgst: number; sgst: number; igst: number }

/** GST summary rows: by HSN and rate, or by rate alone. */
export function gstSummary(doc: TradeDoc, byHsn: boolean): GstRow[] {
  const rows = new Map<string, GstRow>()
  for (const l of doc.lines) {
    const key = byHsn ? `${l.hsnCode ?? ''}|${l.taxRate}` : String(l.taxRate)
    const r = rows.get(key) ?? { key, hsn: byHsn ? l.hsnCode : undefined, rate: l.taxRate, taxable: 0, cgst: 0, sgst: 0, igst: 0 }
    r.taxable += l.taxableAmount
    r.cgst += l.cgst
    r.sgst += l.sgst
    r.igst += l.igst
    rows.set(key, r)
  }
  return [...rows.values()]
}

/** Roll pages print with no margin; the receipt sets its own width. */
export const rollPage = (widthMm: number) => `${widthMm}mm auto`

export const logoTypes = ['image/png', 'image/jpeg', 'image/webp']
/** The server refuses logos over 400,000 characters; base64 grows a file by a third. */
export const maxLogoBytes = 290_000
