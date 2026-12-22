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
    const supplier = await this.call<{ id: number }>('POST', '/masters/parties', {
      id: 0, name: `E2E supplier ${tag}`, type: 'Supplier', stateCode: '33', creditLimit: 0, creditDays: 0, openingBalance: 0, isActive: true, version: 0,
    })
    const today = new Date().toLocaleDateString('en-CA')
    const draft = await this.call<{ id: number }>('POST', '/docs', {
      id: 0, type: 'PurchaseInvoice', channel: 'Wholesale', date: today, locationId: await this.showroom(), partyId: supplier.id,
      reference: tag, referenceDate: today, status: 'Draft', isInterState: false, priceIncludesTax: false, agentCommissionPercent: 0,
      grossAmount: 0, lineDiscount: 0, billDiscount: 0, taxableAmount: 0, cgst: 0, sgst: 0, igst: 0, otherCharges: 0, roundOff: 0, netAmount: 0,
      tendered: 0, changeGiven: 0, payments: [], version: 0,
      lines: [{ id: 0, variantId: item.variants[0].id, qty, rate: Math.round(salePrice * 0.6), discountPercent: 0, discountAmount: 0, trackLots: false,
        taxableAmount: 0, taxRate: 0, cgst: 0, sgst: 0, igst: 0, lineTotal: 0 }],
    })
    await this.call('POST', `/docs/${draft.id}/post`)
    return { sku: item.variants[0].sku, name: item.name, variantId: item.variants[0].id }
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
