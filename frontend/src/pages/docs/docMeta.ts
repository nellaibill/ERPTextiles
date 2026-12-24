import { P } from '../../auth/store'
import type { DocStatus } from '../../components/docs'

export type DocType =
  | 'PurchaseOrder' | 'GoodsReceipt' | 'PurchaseInvoice' | 'PurchaseReturn'
  | 'Quotation' | 'SalesOrder' | 'DeliveryChallan' | 'SalesInvoice' | 'SalesReturn'
export type Channel = 'Wholesale' | 'Counter'
export type PaymentMode = 'Cash' | 'Card' | 'Upi' | 'Bank' | 'CreditVoucher' | 'Credit' | 'Points'

export type TradeLine = {
  key: string
  id: number
  variantId: number
  description?: string
  sku?: string
  hsnCode?: string
  uom?: string
  trackLots: boolean
  lotId?: number | null
  lotNo?: string
  lotBarcode?: string
  newLotNo?: string
  shade?: string
  qty: number
  rate: number
  discountPercent: number
  discountAmount: number
  taxableAmount: number
  taxRate: number
  cgst: number
  sgst: number
  igst: number
  lineTotal: number
  salesmanId?: number | null
  /** The line's salesman code, printed as EMP on the bill. */
  salesmanCode?: string | null
  sourceLineId?: number | null
  pendingQty?: number | null
  sourceDocNo?: string
  /** Counter only: stock at the counter when scanned. */
  stock?: number
  mrp?: number
}

export type Payment = { mode: PaymentMode; amount: number; reference?: string }

export type TradeDoc = {
  id: number
  type: DocType
  channel: Channel
  docNo?: string
  date: string
  locationId: number
  locationName?: string
  partyId?: number | null
  partyName?: string
  partyPhone?: string
  partyGstin?: string
  partyAddress?: string
  placeOfSupply?: string
  isInterState: boolean
  status: DocStatus
  reference?: string
  referenceDate?: string | null
  dueDate?: string | null
  priceIncludesTax: boolean
  agentId?: number | null
  agentCommissionPercent: number
  salesmanId?: number | null
  transport?: string
  vehicleNo?: string
  lrNo?: string
  remarks?: string
  grossAmount: number
  lineDiscount: number
  billDiscount: number
  taxableAmount: number
  cgst: number
  sgst: number
  igst: number
  otherCharges: number
  roundOff: number
  netAmount: number
  terminalId?: number | null
  shiftId?: number | null
  tendered: number
  changeGiven: number
  cancelReason?: string
  postedAt?: string
  ewayBillNo?: string | null
  ewayBillDate?: string | null
  /** Who made the bill, and the bill's salesman (for printing). */
  billedBy?: string | null
  salesmanName?: string | null
  /** Counter bills: loyalty points earned and used on this bill, and the customer's balance now. */
  loyaltyEarned?: number | null
  loyaltyRedeemed?: number | null
  loyaltyBalance?: number | null
  /** Posted sales invoice to a customer: what is still owed on it today. */
  balanceDue?: number | null
  lines: TradeLine[]
  payments: Payment[]
  version: number
}

export type TradeListRow = {
  id: number; type: DocType; channel: Channel; docNo?: string; date: string; partyName?: string; reference?: string
  taxableAmount: number; netAmount: number; status: DocStatus; lines: number; dueDate?: string
}

export type DocMeta = {
  title: string
  plural: string
  printTitle: string
  purchase: boolean
  /** +1 stock in, -1 stock out, 0 none. */
  stock: -1 | 0 | 1
  /** Documents that can be made from this one once posted. */
  next: DocType[]
  referenceLabel?: string
  dueDate?: boolean
  transport?: boolean
  perms: { view: string; edit: string; post: string; cancel: string }
}

const purchasePerms = { view: P.PurchaseView, edit: P.PurchaseEdit, post: P.PurchasePost, cancel: P.PurchaseCancel }
const salesPerms = { view: P.SalesView, edit: P.SalesEdit, post: P.SalesPost, cancel: P.SalesCancel }

export const docMeta: Record<DocType, DocMeta> = {
  PurchaseOrder: { title: 'Purchase order', plural: 'Purchase orders', printTitle: 'Purchase Order', purchase: true, stock: 0, next: ['GoodsReceipt', 'PurchaseInvoice'], referenceLabel: 'Quotation ref.', perms: purchasePerms },
  GoodsReceipt: { title: 'Goods receipt', plural: 'Goods receipts (GRN)', printTitle: 'Goods Receipt Note', purchase: true, stock: 1, next: ['PurchaseInvoice'], referenceLabel: 'Supplier bill / DC no.', transport: true, perms: purchasePerms },
  PurchaseInvoice: { title: 'Purchase invoice', plural: 'Purchase invoices', printTitle: 'Purchase Invoice', purchase: true, stock: 1, next: ['PurchaseReturn'], referenceLabel: 'Supplier bill no.', dueDate: true, transport: true, perms: purchasePerms },
  PurchaseReturn: { title: 'Purchase return', plural: 'Purchase returns', printTitle: 'Debit Note', purchase: true, stock: -1, next: [], referenceLabel: 'Reason / ref.', transport: true, perms: purchasePerms },
  Quotation: { title: 'Quotation', plural: 'Quotations', printTitle: 'Quotation', purchase: false, stock: 0, next: ['SalesOrder'], referenceLabel: 'Enquiry ref.', perms: salesPerms },
  SalesOrder: { title: 'Sales order', plural: 'Sales orders', printTitle: 'Sales Order', purchase: false, stock: 0, next: ['DeliveryChallan', 'SalesInvoice'], referenceLabel: 'Customer PO no.', perms: salesPerms },
  DeliveryChallan: { title: 'Delivery challan', plural: 'Delivery challans', printTitle: 'Delivery Challan', purchase: false, stock: -1, next: ['SalesInvoice'], referenceLabel: 'Customer PO no.', transport: true, perms: salesPerms },
  SalesInvoice: { title: 'Sales invoice', plural: 'Sales invoices (wholesale)', printTitle: 'Tax Invoice', purchase: false, stock: -1, next: ['SalesReturn'], referenceLabel: 'Customer PO no.', dueDate: true, transport: true, perms: salesPerms },
  SalesReturn: { title: 'Sales return', plural: 'Sales returns', printTitle: 'Credit Note', purchase: false, stock: 1, next: [], referenceLabel: 'Reason / ref.', perms: salesPerms },
}

export const isDocType = (t?: string): t is DocType => !!t && t in docMeta

/** Which editor instance shows a document address; a new document keeps its editor when first saved. */
export const editorKey = (type: string, id: string | number, from?: number) => `${type}/${id}/${from ?? ''}`

export const paymentModes: { value: PaymentMode; label: string }[] = [
  { value: 'Cash', label: 'Cash' },
  { value: 'Upi', label: 'UPI' },
  { value: 'Card', label: 'Card' },
  { value: 'Bank', label: 'Bank transfer' },
  { value: 'CreditVoucher', label: 'Credit voucher' },
  { value: 'Credit', label: 'On account (credit)' },
  { value: 'Points', label: 'Loyalty points' },
]

/** Bills to customers may not carry a line worth ₹0 (the server refuses to post one). Purchases may: free goods. */
export const refusesZeroLines = (t: DocType) => t === 'SalesInvoice' || t === 'SalesReturn'

/** A line's value after its own discount, before any bill discount. */
export const lineValue = (l: Pick<TradeLine, 'qty' | 'rate' | 'discountPercent' | 'discountAmount'>) => {
  const gross = Math.round(l.qty * l.rate * 100) / 100
  return gross - (l.discountPercent > 0 ? Math.round(gross * l.discountPercent) / 100 : l.discountAmount || 0)
}

/** Lines with a quantity that come to ₹0, with their line numbers as the server counts them (1 = first sent). */
export const zeroLines = (lines: TradeLine[]) =>
  lines.map((l, i) => ({ line: l, no: i + 1 })).filter(({ line }) => line.qty > 0 && lineValue(line) <= 0)

/** The same wording as the server's refusal. */
export function zeroLinesText(zero: { line: TradeLine; no: number }[], fix?: string) {
  if (zero.length === 0) return undefined
  const named = zero.slice(0, 5).map(({ line, no }) => `line ${no} (${line.description ?? line.sku ?? 'item'})`)
  if (zero.length > 5) named.push(`${zero.length - 5} more`)
  const list = named.length === 1 ? named[0] : `${named.slice(0, -1).join(', ')} and ${named[named.length - 1]}`
  const text = zero.length === 1
    ? `${list} comes to ₹0. A bill cannot carry a ₹0 line: ${fix ?? 'enter its price, or remove it.'}`
    : `${list} come to ₹0. A bill cannot carry ₹0 lines: ${fix ?? 'enter their prices, or remove them.'}`
  return text[0].toUpperCase() + text.slice(1)
}
