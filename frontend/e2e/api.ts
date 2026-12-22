import { expect, type APIRequestContext } from '@playwright/test'

/** Test data through the API, so each browser test starts from a known state. */

export const user = process.env.E2E_USER ?? 'admin'
export const password = process.env.E2E_PASSWORD ?? 'Admin@123'

type Paged<T> = { items: T[] }

export class Api {
  private constructor(private request: APIRequestContext, private token: string) {}

  static async signIn(request: APIRequestContext) {
    const r = await request.post('/api/v1/auth/login', { data: { username: user, password } })
    expect(r.ok(), `API sign-in as ${user}: ${r.status()} ${await r.text()}`).toBeTruthy()
    return new Api(request, (await r.json()).accessToken)
  }

  async call<T>(method: 'GET' | 'POST' | 'PUT', url: string, data?: unknown): Promise<T> {
    const r = await this.request.fetch(`/api/v1${url}`, { method, data, headers: { Authorization: `Bearer ${this.token}` } })
    expect(r.ok(), `${method} ${url}: ${r.status()} ${await r.text()}`).toBeTruthy()
    return (await r.json()) as T
  }

  /** A fresh database has no company state yet, and invoices cannot be posted without it. */
  async ensureCompany() {
    const c = await this.call<Record<string, unknown>>('GET', '/admin/company')
    if (!c.stateCode) await this.call('PUT', '/admin/company', { ...c, name: c.name || 'E2E Textiles', stateCode: '33' })
  }

  private async idOf(url: string, match: (x: Record<string, unknown>) => boolean) {
    const found = (await this.call<Paged<Record<string, unknown>>>('GET', `${url}?pageSize=200`)).items.find(match)
    expect(found, `nothing in ${url} matched`).toBeTruthy()
    return found!.id as number
  }

  showroom() { return this.idOf('/masters/locations', (l) => l.code === 'SHOWROOM') }

  /** A new piece item with the given shelf price (0 = no price yet), with stock bought into the showroom. */
  async stockedItem(salePrice: number, qty: number) {
    const tag = `E2E${Date.now().toString(36).toUpperCase()}`
    const item = await this.call<{ variants: { id: number; sku: string }[]; name: string }>('POST', '/masters/items', {
      id: 0, code: tag, name: `E2E kurta ${tag}`, categoryId: await this.idOf('/masters/categories', (c) => c.name === 'Others'),
      hsnCode: '6211', uomId: await this.idOf('/masters/uoms', (u) => u.code === 'PCS'),
      taxGroupId: await this.idOf('/masters/tax-groups', (t) => t.name === 'Apparel & made-ups (value based)'),
      kind: 'Piece', trackLots: false, reorderLevel: 0, isActive: true, version: 0,
      variants: [{ id: 0, mrp: salePrice, salePrice, wholesalePrice: salePrice, purchasePrice: Math.round(salePrice * 0.6), isActive: true }],
    })
    const supplier = await this.supplier()
    await this.postDoc(this.doc('PurchaseInvoice', supplier.id, [{ variantId: item.variants[0].id, qty, rate: Math.round(salePrice * 0.6) }], { reference: tag }))
    return { sku: item.variants[0].sku, name: item.name, variantId: item.variants[0].id }
  }

  private doc(type: string, partyId: number | null, lines: { variantId: number; qty: number; rate: number }[], extra: Record<string, unknown> = {}) {
    const today = new Date().toLocaleDateString('en-CA')
    return {
      id: 0, type, channel: 'Wholesale', date: today, partyId, referenceDate: type === 'PurchaseInvoice' ? today : null, status: 'Draft',
      isInterState: false, priceIncludesTax: false, agentCommissionPercent: 0, grossAmount: 0, lineDiscount: 0, billDiscount: 0, taxableAmount: 0,
      cgst: 0, sgst: 0, igst: 0, otherCharges: 0, roundOff: 0, netAmount: 0, tendered: 0, changeGiven: 0, payments: [], version: 0,
      lines: lines.map((l) => ({ id: 0, ...l, discountPercent: 0, discountAmount: 0, trackLots: false, taxableAmount: 0, taxRate: 0, cgst: 0, sgst: 0, igst: 0, lineTotal: 0 })),
      ...extra,
    }
  }

  private async postDoc(body: Record<string, unknown>) {
    const draft = await this.call<{ id: number }>('POST', '/docs', { ...body, locationId: await this.showroom() })
    return this.call<{ id: number; docNo: string; netAmount: number }>('POST', `/docs/${draft.id}/post`)
  }

  /** A posted sales order, ready to be delivered against. */
  salesOrder(customerId: number, item: { variantId: number }, qty: number, rate: number) {
    return this.postDoc(this.doc('SalesOrder', customerId, [{ variantId: item.variantId, qty, rate }]))
  }

  /** A wholesale invoice on credit, so the customer owes its amount. */
  creditSale(customerId: number, item: { variantId: number }, qty: number, rate: number) {
    return this.postDoc(this.doc('SalesInvoice', customerId, [{ variantId: item.variantId, qty, rate }]))
  }

  /** A paid counter bill at Counter 1, at the item's shelf price (GST included). Needs the counter's shift open. */
  async counterBill(item: { variantId: number }, qty: number, rate: number) {
    const terminalId = await this.idOf('/pos/terminals', (t) => t.code === 'C1')
    const bill = { ...this.doc('SalesInvoice', null, [{ variantId: item.variantId, qty, rate }], { channel: 'Counter', terminalId, priceIncludesTax: true }), locationId: await this.showroom() }
    const { netAmount } = await this.call<{ netAmount: number }>('POST', '/docs/calculate', bill)
    return this.call<{ docNo: string; netAmount: number }>('POST', '/pos/checkout', { ...bill, payments: [{ mode: 'Cash', amount: netAmount }] })
  }

  /** What a customer owes (positive) or is owed (negative). */
  async balance(partyId: number) {
    return (await this.call<{ balance: number }>('GET', `/docs/party-standing?partyId=${partyId}`)).balance
  }

  creditVoucher(code: string) {
    return this.call<{ code: string; balance: number; status: string }>('GET', `/pos/vouchers/lookup?code=${encodeURIComponent(code)}`)
  }

  supplier() {
    return this.call<{ id: number; name: string }>('POST', '/masters/parties', {
      id: 0, name: `E2E supplier ${Date.now().toString(36).toUpperCase()}`, type: 'Supplier', stateCode: '33',
      creditLimit: 0, creditDays: 0, openingBalance: 0, isActive: true, version: 0,
    })
  }

  /** A new shirting fabric sold by the metre and kept in rolls, with no stock yet. */
  async fabric(purchasePrice: number) {
    const tag = `E2EF${Date.now().toString(36).toUpperCase()}`
    const item = await this.call<{ variants: { id: number; sku: string }[]; name: string }>('POST', '/masters/items', {
      id: 0, code: tag, name: `E2E shirting ${tag}`, categoryId: await this.idOf('/masters/categories', (c) => c.name === 'Fabrics - Shirting'),
      hsnCode: '5208', uomId: await this.idOf('/masters/uoms', (u) => u.code === 'MTR'),
      taxGroupId: await this.idOf('/masters/tax-groups', (t) => t.name === 'GST 5% (fabrics)'),
      kind: 'Fabric', trackLots: true, reorderLevel: 0, isActive: true, version: 0,
      variants: [{ id: 0, mrp: purchasePrice * 2, salePrice: purchasePrice * 2, wholesalePrice: purchasePrice * 1.5, purchasePrice, isActive: true }],
    })
    return { sku: item.variants[0].sku, name: item.name, variantId: item.variants[0].id }
  }

  /** A posted purchase order, ready to be received or billed against. */
  purchaseOrder(supplierId: number, item: { variantId: number }, qty: number, rate: number) {
    return this.postDoc(this.doc('PurchaseOrder', supplierId, [{ variantId: item.variantId, qty, rate }]))
  }

  async customer() {
    return this.call<{ id: number; name: string }>('POST', '/masters/parties', {
      id: 0, name: `E2E customer ${Date.now().toString(36).toUpperCase()}`, type: 'Customer', stateCode: '33',
      creditLimit: 0, creditDays: 0, openingBalance: 0, isActive: true, version: 0,
    })
  }

  async stock(item: { sku: string; variantId: number }) {
    const rows = (await this.call<Paged<{ variantId: number; quantity: number }>>('GET', `/inventory/stock?search=${encodeURIComponent(item.sku)}&inStockOnly=false&pageSize=50`)).items
    const variantId = item.variantId
    return rows.filter((r) => r.variantId === variantId).reduce((s, r) => s + r.quantity, 0)
  }
}
