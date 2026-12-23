// Fills a FRESH, empty Textile ERP database with a believable Tamil Nadu textile shop: masters plus about 11 weeks of history,
// so the dashboard and reports have something to show. Shop, company and people names are invented; product names are
// ordinary product types (no brand names).
//
//   node demo/seed.mjs                 (DEMO_URL defaults to http://localhost:5090)
//
// Never point this at a real company's database: it changes the company details and posts documents.

const BASE = (process.env.DEMO_URL ?? 'http://localhost:5090') + '/api/v1'
const ADMIN = { username: 'admin', password: 'Admin@123' }       // the first-run admin of a fresh install
const STAFF_PASSWORD = 'Demo@2026'                                 // demo staff accounts only (they must change it at first sign-in)

let token = ''
async function call(method, url, data) {
  const r = await fetch(BASE + url, {
    method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: data === undefined ? undefined : JSON.stringify(data),
  })
  const text = await r.text()
  if (!r.ok) throw new Error(`${method} ${url}: ${r.status} ${text.slice(0, 400)}`)
  return text ? JSON.parse(text) : null
}
const list = async (url) => { const d = await call('GET', url + (url.includes('?') ? '&' : '?') + 'pageSize=500'); return d.items ?? d }

// Repeatable "random" choices, so every run builds the same shop.
let seed = 20261222
const rnd = () => { seed = (seed + 0x6d2b79f5) | 0; let t = Math.imul(seed ^ (seed >>> 15), 1 | seed); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296 }
const pick = (a) => a[Math.floor(rnd() * a.length)]
const between = (lo, hi) => lo + Math.floor(rnd() * (hi - lo + 1))

const GSTIN_CHARS = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
function gstin(state, pan) {                      // a made-up GSTIN with a valid check character
  const first = `${state}${pan}1Z`
  let sum = 0
  for (let i = 0; i < 14; i++) { const p = GSTIN_CHARS.indexOf(first[i]) * (i % 2 === 0 ? 1 : 2); sum += Math.floor(p / 36) + (p % 36) }
  return first + GSTIN_CHARS[(36 - (sum % 36)) % 36]
}

const iso = (d) => d.toLocaleDateString('en-CA')
const today = new Date(); today.setHours(12, 0, 0, 0)
const daysAgo = (n) => { const d = new Date(today); d.setDate(d.getDate() - n); return d }
const r2 = (v) => Math.round(v * 100) / 100

async function main() {
  const login = await call('POST', '/auth/login', ADMIN)
  token = login.accessToken
  if ((await list('/masters/items')).length) throw new Error('This database already has items: the demo seed only runs on a fresh install.')
  if (login.user.mustChangePassword) await call('POST', '/auth/change-password', { currentPassword: ADMIN.password, newPassword: ADMIN.password })

  // ------------------------------------------------------------ company and set-up
  const company = await call('GET', '/admin/company')
  await call('PUT', '/admin/company', {
    ...company, name: 'Sri Thangam Silks & Textiles', legalName: 'Sri Thangam Silks & Textiles Pvt Ltd', gstin: gstin('33', 'AABCD1234E'), stateCode: '33',
    address: '14, Big Bazaar Street, Town Hall', city: 'Coimbatore', pincode: '641001', phone: '0422 400 0000', email: 'accounts@thangamsilks.example',
    invoiceFooter: 'Goods once sold can be exchanged within 7 days with the bill. Nandri, meendum varuga! (Thank you, visit again!)',
  })
  const showroom = (await list('/masters/locations')).find((l) => l.code === 'SHOWROOM').id
  const C2 = await call('POST', '/pos/terminals', { id: 0, code: 'C2', name: 'Counter 2', locationId: showroom, isActive: true, version: 0 })
  const C1 = (await list('/pos/terminals')).find((t) => t.code === 'C1')

  const roles = Object.fromEntries((await list('/admin/roles')).map((r) => [r.name, r.id]))
  for (const [username, fullName, role] of [['revathi', 'Revathi S (Cashier)', 'Cashier'], ['bala', 'Balamurugan K (Cashier)', 'Cashier'],
    ['senthil', 'Senthil Kumar R (Store manager)', 'Manager'], ['malathi', 'Malathi V (Accounts)', 'Accountant'], ['muthu', 'Muthusamy P (Godown)', 'Storekeeper']])
    await call('POST', '/admin/users', { id: 0, username, fullName, roleId: roles[role], branchIds: [1], defaultBranchId: 1, isActive: true, password: STAFF_PASSWORD, version: 0 })

  const ids = async (url, key = 'name') => Object.fromEntries((await list(url)).map((x) => [x[key], x.id]))
  const cat = await ids('/masters/categories')
  const uom = await ids('/masters/uoms', 'code')
  const tax = await ids('/masters/tax-groups')
  const brand = {}
  for (const name of ['Thangam Exclusive', 'Kanchi Heritage', 'Kovai Fit', 'Kutty Stars']) brand[name] = (await call('POST', '/masters/brands', { id: 0, name, isActive: true, version: 0 })).id
  const agentRavi = await call('POST', '/masters/agents', { id: 0, name: 'Karthikeyan Agencies', phone: null, commissionPercent: 2, isActive: true, version: 0 })
  await call('POST', '/masters/agents', { id: 0, name: 'Selvaraj & Co (broker)', phone: null, commissionPercent: 1.5, isActive: true, version: 0 })
  const salesmen = []
  for (const [code, name] of [['S01', 'Selvi'], ['S02', 'Meenakshi'], ['S03', 'Murugesan']])
    salesmen.push((await call('POST', '/masters/salesmen', { id: 0, code, name, phone: null, incentivePercent: 1, isActive: true, version: 0 })).id)

  // ------------------------------------------------------------ items
  const V = (size, color, mrp, sale, wholesale, cost) => ({ id: 0, size, color, mrp, salePrice: sale, wholesalePrice: wholesale, purchasePrice: cost, isActive: true })
  const catalogue = [
    ['SAR-KAN', 'Kanchipuram Pure Silk Saree', 'Sarees', 'Kanchi Heritage', 'Pure silk, zari', '5007', 'PCS', 'GST 5% (fabrics)', 10, false,
      [V(null, 'Maroon', 14500, 12999, 10800, 8900), V(null, 'Peacock Green', 14500, 12999, 10800, 8900), V(null, 'Mustard', 14500, 12999, 10800, 8900)]],
    ['SAR-ARN', 'Arani Silk Saree', 'Sarees', 'Kanchi Heritage', 'Silk', '5007', 'PCS', 'GST 5% (fabrics)', 8, false,
      [V(null, 'Rani Pink', 6200, 5799, 4800, 3900), V(null, 'Navy Blue', 6200, 5799, 4800, 3900)]],
    ['SAR-CHT', 'Chettinad Cotton Saree', 'Sarees', 'Thangam Exclusive', 'Cotton', '5208', 'PCS', 'GST 5% (fabrics)', 12, false,
      [V(null, 'Red', 1650, 1499, 1180, 920), V(null, 'Mustard', 1650, 1499, 1180, 920), V(null, 'Indigo', 1650, 1499, 1180, 920)]],
    ['SAR-SUN', 'Madurai Sungudi Cotton Saree', 'Sarees', 'Thangam Exclusive', 'Cotton', '5208', 'PCS', 'GST 5% (fabrics)', 10, false,
      [V(null, 'Red', 1299, 1149, 880, 690), V(null, 'Green', 1299, 1149, 880, 690)]],
    ['DHT-GLD', 'Cotton Veshti 4 m (Gold Jari Border)', 'Dhotis', 'Thangam Exclusive', 'Cotton', '5208', 'PCS', 'GST 5% (fabrics)', 20, false,
      [V(null, 'White', 650, 599, 470, 360)]],
    ['DHT-SLK', 'Pattu Veshti with Angavastram', 'Dhotis', 'Kanchi Heritage', 'Silk', '5007', 'PCS', 'GST 5% (fabrics)', 6, false,
      [V(null, 'Cream', 2450, 2199, 1800, 1420)]],
    ['FAB-SHT', 'Cotton Shirting 58"', 'Fabrics - Shirting', 'Thangam Exclusive', 'Cotton', '5208', 'MTR', 'GST 5% (fabrics)', 60, true,
      [V(null, 'Sky Blue', 260, 240, 190, 150), V(null, 'White', 260, 240, 190, 150)]],
    ['FAB-SUT', 'Poly-Viscose Suiting', 'Fabrics - Suiting', 'Thangam Exclusive', 'Poly-viscose', '5515', 'MTR', 'GST 5% (fabrics)', 40, true,
      [V(null, 'Charcoal', 520, 480, 390, 310), V(null, 'Navy', 520, 480, 390, 310)]],
    ['DRM-KOV', 'Kovai Cotton Churidar Material (3 pc)', 'Dress Materials', 'Kovai Fit', 'Cotton', '5208', 'PCS', 'GST 5% (fabrics)', 8, false,
      [V(null, 'Peach', 1850, 1690, 1350, 1050), V(null, 'Teal', 1850, 1690, 1350, 1050)]],
    ['MEN-SHR', "Men's Cotton Formal Shirt", 'Readymade - Men', 'Kovai Fit', 'Cotton', '6205', 'PCS', 'Apparel & made-ups (value based)', 10, false,
      [V('38', 'White', 1299, 1199, 920, 690), V('40', 'White', 1299, 1199, 920, 690), V('42', 'White', 1299, 1199, 920, 690),
        V('40', 'Light Blue', 1299, 1199, 920, 690), V('42', 'Light Blue', 1299, 1199, 920, 690)]],
    ['MEN-JIB', "Men's Cotton Jibba", 'Readymade - Men', 'Kovai Fit', 'Cotton', '6205', 'PCS', 'Apparel & made-ups (value based)', 6, false,
      [V('M', 'Beige', 1899, 1749, 1380, 1040), V('L', 'Beige', 1899, 1749, 1380, 1040), V('XL', 'Beige', 1899, 1749, 1380, 1040)]],
    ['MEN-SHW', 'Wedding Sherwani', 'Readymade - Men', 'Kanchi Heritage', 'Silk blend', '6203', 'PCS', 'Apparel & made-ups (value based)', 4, false,
      [V('40', 'Ivory', 12999, 11999, 9800, 7600), V('42', 'Ivory', 12999, 11999, 9800, 7600)]],
    ['WOM-KRT', "Women's Cotton Kurti", 'Readymade - Women', 'Kovai Fit', 'Cotton', '6204', 'PCS', 'Apparel & made-ups (value based)', 12, false,
      [V('S', 'Mustard', 899, 799, 620, 460), V('M', 'Mustard', 899, 799, 620, 460), V('L', 'Teal', 899, 799, 620, 460), V('M', 'Teal', 899, 799, 620, 460)]],
    ['KID-PAV', "Kids' Pattu Pavadai Set", 'Readymade - Kids', 'Kutty Stars', 'Art silk', '6209', 'PCS', 'Apparel & made-ups (value based)', 6, false,
      [V('2-3 Y', 'Magenta', 1450, 1299, 1020, 780), V('4-5 Y', 'Magenta', 1450, 1299, 1020, 780)]],
    ['HOM-BED', 'Erode Cotton Bedsheet Double (2 pillow covers)', 'Home Linen', 'Thangam Exclusive', 'Cotton', '6304', 'PCS', 'Apparel & made-ups (value based)', 10, false,
      [V(null, 'Floral Blue', 1199, 1049, 820, 610), V(null, 'Checks Grey', 1199, 1049, 820, 610)]],
  ]
  const variants = []   // { id, sku, item, name, sale, wholesale, cost, lots, code }
  for (const [code, name, category, br, material, hsn, unit, taxGroup, reorder, lots, vs] of catalogue) {
    const it = await call('POST', '/masters/items', {
      id: 0, code, name, categoryId: cat[category], brandId: brand[br], material, hsnCode: hsn, uomId: uom[unit], taxGroupId: tax[taxGroup],
      kind: lots ? 'Fabric' : 'Piece', trackLots: lots, reorderLevel: reorder, isActive: true, variants: vs, version: 0,
    })
    it.variants.forEach((v, i) => variants.push({ id: v.id, sku: v.sku, code, name: `${name} ${[vs[i].size, vs[i].color].filter(Boolean).join(' ')}`,
      sale: vs[i].salePrice, wholesale: vs[i].wholesalePrice, cost: vs[i].purchasePrice, lots }))
  }
  const byCode = (code) => variants.filter((v) => v.code === code)

  // ------------------------------------------------------------ parties
  const party = (type, name, state, pan, city, extra = {}) => call('POST', '/masters/parties', {
    id: 0, name, type, gstin: pan ? gstin(state, pan) : null, stateCode: state, city, address: extra.address ?? null, pincode: null, phone: null, email: null,
    contactPerson: extra.contact ?? null, creditLimit: extra.limit ?? 0, creditDays: extra.days ?? 0, agentId: extra.agentId ?? null,
    priceListId: null, openingBalance: 0, isActive: true, version: 0,
  })
  const sup = {
    kaveri: await party('Supplier', 'Kanchi Murugan Silk Weavers', '33', 'AAFFK2231L', 'Kanchipuram', { days: 30, contact: 'Mr. Sundaramoorthy' }),
    palani: await party('Supplier', 'Sri Vinayaga Cotton Mills', '33', 'AACCV4410M', 'Salem', { days: 30, contact: 'Mr. Palanisamy' }),
    surat: await party('Supplier', 'Surat Synthetics Traders', '24', 'AAKFS7718Q', 'Surat', { days: 45 }),
    mumbai: await party('Supplier', 'Tiruppur Knit Garments', '33', 'AADCT5521R', 'Tiruppur', { days: 45, contact: 'Mr. Arumugam' }),
  }
  const cus = {
    lakshmi: await party('Customer', 'Sri Murugan Silks', '33', 'ABBPM3120D', 'Madurai', { limit: 500000, days: 30, agentId: agentRavi.id, contact: 'Mr. Shanmugam' }),
    ganesh: await party('Customer', 'Velavan Textiles', '33', 'AAJFV6672H', 'Tirunelveli', { limit: 300000, days: 30, contact: 'Mr. Velmurugan' }),
    blr: await party('Customer', 'Kaveri Silk House', '29', 'AAGCK9031K', 'Bengaluru', { limit: 400000, days: 45, contact: 'Mr. Rajasekar' }),
    kerala: await party('Customer', 'Kochi Pattu Kendram', '32', 'AAEFK1187P', 'Kochi', { limit: 300000, days: 30 }),
    annai: await party('Customer', 'Annai Tex', '33', 'BCHPA4402F', 'Erode', { limit: 200000, days: 21, contact: 'Mrs. Meenakshi' }),
  }
  // A price list for the best wholesale customer: a little under the normal wholesale price.
  const gold = await call('POST', '/masters/price-lists', {
    id: 0, name: 'Gold wholesale customers', isActive: true, version: 0,
    items: [...byCode('SAR-KAN'), ...byCode('SAR-CHT'), ...byCode('DHT-GLD')].map((v) => ({ variantId: v.id, price: Math.round(v.wholesale * 0.96) })),
  })
  const lak = await call('GET', `/masters/parties/${cus.lakshmi.id}`)
  await call('PUT', `/masters/parties/${lak.id}`, { ...lak, priceListId: gold.id })

  // ------------------------------------------------------------ documents
  const doc = (type, partyId, date, lines, extra = {}) => ({
    id: 0, type, channel: 'Wholesale', date: iso(date), locationId: showroom, partyId, status: 'Draft', isInterState: false, priceIncludesTax: false,
    agentCommissionPercent: 0, grossAmount: 0, lineDiscount: 0, billDiscount: 0, taxableAmount: 0, cgst: 0, sgst: 0, igst: 0, otherCharges: 0, roundOff: 0,
    netAmount: 0, tendered: 0, changeGiven: 0, payments: [], version: 0,
    lines: lines.map((l) => ({ id: 0, discountPercent: 0, discountAmount: 0, trackLots: false, taxableAmount: 0, taxRate: 0, cgst: 0, sgst: 0, igst: 0, lineTotal: 0, ...l })),
    ...extra,
  })
  const post = async (body) => call('POST', `/docs/${(await call('POST', '/docs', body)).id}/post`)

  // Purchases: the opening buy on 1 October, restocks in November and December. Fabric arrives in rolls.
  const stock = new Map()          // variantId -> pieces (non-roll items)
  const rolls = new Map()          // variantId -> [{ lotId, left }]
  const buy = (v, qty) => v.lots
    ? Array.from({ length: Math.ceil(qty / 150) }, (_, i) => ({ variantId: v.id, qty: Math.min(150, qty - i * 150), rate: v.cost, shade: v.name.split(' ').slice(-2).join(' ') }))
    : [{ variantId: v.id, qty, rate: v.cost }]
  const purchases = [
    [80, sup.kaveri, ['SAR-KAN', 'SAR-ARN', 'DHT-SLK'], { 'SAR-KAN': 6, 'SAR-ARN': 30, 'DHT-SLK': 40 }, 1800],
    [80, sup.palani, ['SAR-CHT', 'DHT-GLD', 'FAB-SHT', 'HOM-BED'], { 'SAR-CHT': 60, 'DHT-GLD': 160, 'FAB-SHT': 600, 'HOM-BED': 80 }, 2400],
    [79, sup.surat, ['SAR-SUN', 'FAB-SUT', 'DRM-KOV'], { 'SAR-SUN': 60, 'FAB-SUT': 450, 'DRM-KOV': 50 }, 3500],
    [78, sup.mumbai, ['MEN-SHR', 'MEN-JIB', 'MEN-SHW', 'WOM-KRT', 'KID-PAV'], { 'MEN-SHR': 35, 'MEN-JIB': 30, 'MEN-SHW': 3, 'WOM-KRT': 40, 'KID-PAV': 25 }, 4200],
    [42, sup.kaveri, ['SAR-KAN', 'SAR-ARN'], { 'SAR-KAN': 4, 'SAR-ARN': 15 }, 900],
    [40, sup.palani, ['SAR-CHT', 'DHT-GLD', 'FAB-SHT', 'HOM-BED'], { 'SAR-CHT': 40, 'DHT-GLD': 100, 'FAB-SHT': 450, 'HOM-BED': 40 }, 1500],
    [17, sup.mumbai, ['MEN-SHR', 'WOM-KRT', 'KID-PAV', 'MEN-JIB'], { 'MEN-SHR': 20, 'WOM-KRT': 25, 'KID-PAV': 12, 'MEN-JIB': 15 }, 2500],
  ]
  const purchaseInvoices = []
  for (const [ago, s, codes, qty, freight] of purchases) {
    const lines = codes.flatMap((c) => byCode(c).flatMap((v) => buy(v, qty[c])))
    const pi = await post(doc('PurchaseInvoice', s.id, daysAgo(ago), lines, {
      reference: `INV/${between(1000, 9999)}`, referenceDate: iso(daysAgo(ago + 2)), otherCharges: freight, transport: pick(['KPN Parcel Service', 'VRL Logistics', 'Own vehicle']),
    }))
    purchaseInvoices.push({ ago, supplier: s, pi })
    for (const l of pi.lines) {
      if (l.trackLots) (rolls.get(l.variantId) ?? rolls.set(l.variantId, []).get(l.variantId)).push({ lotId: l.lotId, left: l.qty })
      else stock.set(l.variantId, (stock.get(l.variantId) ?? 0) + l.qty)
    }
  }
  console.log(`purchases: ${purchaseInvoices.length} invoices`)

  // A sale line that stock allows (rolls: cut from a roll with enough left), or null.
  const take = (v, qty) => {
    if (v.lots) {
      const roll = (rolls.get(v.id) ?? []).find((r) => r.left >= qty)
      if (!roll) return null
      roll.left = r2(roll.left - qty)
      return { variantId: v.id, qty, lotId: roll.lotId, trackLots: true }
    }
    if ((stock.get(v.id) ?? 0) < qty) return null
    stock.set(v.id, stock.get(v.id) - qty)
    return { variantId: v.id, qty }
  }

  // Wholesale invoices over the period; a few with transport details.
  const buyers = [cus.lakshmi, cus.lakshmi, cus.ganesh, cus.blr, cus.kerala, cus.annai, cus.ganesh, cus.blr]
  const wholesaleCodes = ['SAR-CHT', 'SAR-SUN', 'SAR-ARN', 'DHT-GLD', 'FAB-SHT', 'FAB-SUT', 'MEN-SHR', 'WOM-KRT', 'HOM-BED', 'DRM-KOV']
  const invoices = []
  for (let ago = 76; ago >= 2; ago -= between(2, 5)) {
    const buyer = pick(buyers)
    const lines = []
    for (const c of new Set(Array.from({ length: between(2, 4) }, () => pick(wholesaleCodes)))) {
      const v = pick(byCode(c))
      const l = take(v, v.lots ? between(4, 9) * 10 : between(4, 12))
      if (l) lines.push({ ...l, rate: v.wholesale })
    }
    if (!lines.length) continue
    const inv = await post(doc('SalesInvoice', buyer.id, daysAgo(ago), lines, {
      agentId: buyer.id === cus.lakshmi.id ? agentRavi.id : null, salesmanId: pick(salesmen),
      transport: pick([null, 'KPN Parcel Service', 'ST Courier']), lrNo: rnd() < 0.5 ? null : `LR${between(10000, 99999)}`,
    }))
    invoices.push({ ago, buyer, inv })
  }
  console.log(`wholesale invoices: ${invoices.length}`)

  // One wholesale return: two cotton sarees came back damaged.
  const back = invoices.find((x) => x.ago < 60 && x.inv.lines.some((l) => !l.trackLots && l.qty >= 4))
  if (back) {
    const conv = await call('GET', `/docs/${back.inv.id}/convert?to=SalesReturn`)
    const first = conv.lines.find((l) => !l.trackLots)
    await post({ ...conv, date: iso(daysAgo(back.ago - 3)), reference: 'Damaged in transit', lines: [{ ...first, qty: 2 }] })
    stock.set(first.variantId, stock.get(first.variantId) + 2)
  }

  // ------------------------------------------------------------ counter sales, last 45 days, at Counter 2
  const shift = await call('POST', '/pos/shifts', { terminalId: C2.id, openingCash: 5000 })
  const counterCodes = ['SAR-CHT', 'SAR-CHT', 'SAR-SUN', 'SAR-ARN', 'DHT-GLD', 'DHT-GLD', 'DHT-SLK', 'FAB-SHT', 'FAB-SUT', 'DRM-KOV', 'MEN-SHR', 'MEN-SHR',
    'MEN-JIB', 'WOM-KRT', 'WOM-KRT', 'KID-PAV', 'HOM-BED', 'SAR-KAN', 'MEN-SHW']
  const WALK_IN = ['Selvi', 'Karthikeyan', 'Meenakshi', 'Saravanan', 'Lakshmi Narayanan', 'Kalaiselvi', 'Murugan', 'Anitha', 'Ganesan', 'Vasanthi',
    'Senthil', 'Jayanthi', 'Prakash', 'Deepa', 'Ramasamy', 'Thenmozhi']
  let bills = 0
  for (let ago = 45; ago >= 0; ago--) {
    const day = daysAgo(ago)
    const weekend = day.getDay() === 0 || day.getDay() === 6
    for (let b = 0, n = ago === 0 ? 4 : between(3, 6) + (weekend ? 3 : 0); b < n; b++) {
      const lines = []
      for (const c of new Set(Array.from({ length: between(1, 3) }, () => pick(counterCodes)))) {
        if ((c === 'SAR-KAN' || c === 'MEN-SHW') && rnd() < 0.7) continue        // the expensive pieces sell now and then
        const v = pick(byCode(c))
        const l = take(v, v.lots ? pick([1.5, 2, 2.25, 2.5, 3, 3.25]) : 1)
        if (l) lines.push({ ...l, rate: v.sale, salesmanId: pick(salesmen) })
      }
      if (!lines.length) continue
      const walkIn = rnd() < 0.35 ? pick(WALK_IN) : null           // some customers give their name at the counter
      const bill = doc('SalesInvoice', null, day, lines, { channel: 'Counter', terminalId: C2.id, priceIncludesTax: true, partyName: walkIn })
      const { netAmount } = await call('POST', '/docs/calculate', bill)
      const mode = pick(['Cash', 'Cash', 'Cash', 'Upi', 'Upi', 'Card'])
      const payments = rnd() < 0.12 && netAmount > 1000
        ? [{ mode: 'Cash', amount: 500 }, { mode: 'Upi', amount: r2(netAmount - 500) }]
        : [{ mode, amount: netAmount, reference: mode === 'Cash' ? null : `${mode === 'Upi' ? 'UPI' : 'CARD'}${between(100000, 999999)}` }]
      // The counter's checkout always dates a bill today, as it should; past days are saved through the document route instead.
      if (ago === 0) await call('POST', '/pos/checkout', { ...bill, payments })
      else await post({ ...bill, payments, tendered: payments.filter((x) => x.mode === 'Cash').reduce((t, x) => t + x.amount, 0) })
      bills++
    }
  }
  const report = await call('GET', `/pos/shifts/${shift.id}/report`)
  await call('POST', `/pos/shifts/${shift.id}/close`, { countedCash: report.expectedCash ?? 0, notes: 'Demo history' })
  console.log(`counter bills: ${bills}`)

  // Restock what the counters and wholesale ran down, so the live demo has stock to sell. The sherwani is kept below its
  // reorder level on purpose, so the dashboard shows a low-stock alert.
  const supplierOf = new Map(purchases.flatMap(([, s, codes]) => codes.map((c) => [c, s])))
  const restock = new Map()
  for (const v of variants.filter((x) => !x.lots)) {
    const need = v.code === 'MEN-SHW' ? 1 - (stock.get(v.id) ?? 0) : 15 - (stock.get(v.id) ?? 0)
    if ((stock.get(v.id) ?? 0) >= 8 && v.code !== 'MEN-SHW') continue
    if (need > 0) (restock.get(supplierOf.get(v.code)) ?? restock.set(supplierOf.get(v.code), []).get(supplierOf.get(v.code))).push({ variantId: v.id, qty: need, rate: v.cost })
  }
  for (const [s, lines] of restock) {
    const pi = await post(doc('PurchaseInvoice', s.id, daysAgo(3), lines, { reference: `INV/${between(1000, 9999)}`, referenceDate: iso(daysAgo(4)) }))
    for (const l of pi.lines) stock.set(l.variantId, (stock.get(l.variantId) ?? 0) + l.qty)
    purchaseInvoices.push({ ago: 3, supplier: s, pi })
  }
  console.log(`restocked: ${[...restock.values()].reduce((n, l) => n + l.length, 0)} sizes/colours`)

  // ------------------------------------------------------------ money: capital, receipts, supplier payments, expenses
  const led = Object.fromEntries((await list('/accounts/ledgers')).map((l) => [l.code, l.id]))
  const voucher = (type, date, body) => call('POST', '/accounts/vouchers', {
    id: 0, type, date: iso(date), status: 'Draft', amount: 0, lines: [], version: 0, ...body,
  })
  await voucher('Receipt', daysAgo(82), { cashBankAccountId: led.BANK, accountId: led.CAPITAL, amount: 3000000, mode: 'Bank', reference: 'Capital introduced', narration: 'Partners\u2019 capital for the season' })
  // Customers pay most bills older than five weeks; Kerala Silk Palace is behind.
  for (const { ago, buyer, inv } of invoices) {
    if (ago < 35 || buyer.id === cus.kerala.id) continue
    const full = rnd() < 0.8
    await voucher('Receipt', daysAgo(ago - between(15, 28)), {
      cashBankAccountId: led.BANK, partyId: buyer.id, amount: full ? inv.netAmount : Math.round(inv.netAmount * 0.5), mode: 'Bank',
      reference: `NEFT ${between(100000, 999999)}`, narration: `Against ${inv.docNo}`,
    })
  }
  for (const { ago, supplier, pi } of purchaseInvoices) {
    if (ago < 30) continue
    await voucher('Payment', daysAgo(ago - 28), { cashBankAccountId: led.BANK, partyId: supplier.id, amount: pi.netAmount, mode: 'Bank', reference: `NEFT ${between(100000, 999999)}`, narration: `Against ${pi.reference}` })
  }
  for (const ago of [81, 51, 21]) {
    await voucher('Expense', daysAgo(ago), { cashBankAccountId: led.BANK, mode: 'Bank', reference: 'Rent', narration: 'Showroom rent', lines: [{ accountId: led.RENT, debit: 38000, credit: 0, narration: 'Showroom rent' }] })
    await voucher('Expense', daysAgo(ago - 5), { cashBankAccountId: led.CASH, mode: 'Cash', reference: 'EB bill', narration: 'Electricity', lines: [{ accountId: led.ELECTRICITY, debit: between(7800, 9400), credit: 0, narration: 'Electricity bill' }] })
  }
  for (const ago of [52, 22]) {
    await voucher('Expense', daysAgo(ago), { cashBankAccountId: led.BANK, mode: 'Bank', reference: 'Salaries', narration: 'Staff salaries', lines: [{ accountId: led.SALARY, debit: 68000, credit: 0, narration: 'Staff salaries' }] })
  }
  // Cash from the counters goes to the bank every week.
  for (let ago = 42; ago > 0; ago -= 7)
    await voucher('Contra', daysAgo(ago), { cashBankAccountId: led.CASH, accountId: led.BANK, amount: 30000, mode: 'Cash', reference: 'Cash deposit', narration: 'Counter cash deposited' })

  console.log('demo shop ready:', { items: catalogue.length, variants: variants.length, terminals: [C1.code, C2.code] })
}

main().catch((e) => { console.error(e.message); process.exit(1) })
