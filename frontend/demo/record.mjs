// Records the end-to-end demo video of Textile ERP: a captioned walk through every part of the application.
//
//   node demo/record.mjs                          full recording -> dist/demo/textile-erp-demo.webm (then to-mp4.ps1)
//   node demo/record.mjs --fast --only=masters    check chapters quickly, no waiting and no video
//
// Runs against the demo app (DEMO_URL, default http://localhost:5090) on a database restored from the seeded snapshot,
// because the demo creates documents as it goes. To make the video again:
//   1. Start the app on an empty database, then:      node demo/seed.mjs              (a realistic shop, about 3 months of trade)
//   2. Stop the app and keep a copy:                  demo/reset-demo-db.ps1 -Save
//   3. Before each recording, with the app stopped:   demo/reset-demo-db.ps1          then start the app again
//   4. Record (about 30 minutes, real time):          node demo/record.mjs
//   5. Convert for Windows players and phones:        demo/to-mp4.ps1 -In <webm> -Out <mp4>
// The video has captions only (no sound). It is drawn with Playwright's screencast and the ffmpeg that Playwright
// already installed, so nothing extra has to be downloaded.

import { chromium } from 'playwright'
import { mkdirSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { director } from './show.mjs'
import { startRecording } from './recorder.mjs'

const arg = (name) => process.argv.find((a) => a.startsWith(`--${name}`))?.split('=')[1] ?? (process.argv.includes(`--${name}`) ? true : undefined)
const FAST = !!arg('fast')
const ONLY = typeof arg('only') === 'string' ? arg('only').split(',') : null
const DIST = resolve(dirname(fileURLToPath(import.meta.url)), '../../dist/demo')     // dist/ is not committed
const OUT = resolve(typeof arg('out') === 'string' ? arg('out') : `${DIST}/textile-erp-demo.webm`)
const VIDEO = !FAST && !arg('no-video')
const BASE = process.env.DEMO_URL ?? 'http://localhost:5090'
const USER = { username: 'admin', password: 'Admin@123' }   // the demo database's administrator (localhost only)

// ---------------------------------------------------------------- data lookups through the API (to scan real barcodes)
let token = ''
async function api(url) {
  if (!token) token = (await (await fetch(`${BASE}/api/v1/auth/login`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(USER) })).json()).accessToken
  const r = await fetch(`${BASE}/api/v1${url}`, { headers: { Authorization: `Bearer ${token}` } })
  if (!r.ok) throw new Error(`GET ${url}: ${r.status}`)
  return r.json()
}
async function barcode(sku) {
  const items = (await api(`/masters/items?search=${encodeURIComponent(sku.split('-').slice(0, 2).join('-'))}&pageSize=50`)).items
  for (const it of items) for (const v of (await api(`/masters/items/${it.id}`)).variants) if (v.sku === sku) return v.barcode
  throw new Error('No barcode for ' + sku)
}

const GSTIN_CHARS = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
function gstin(state, pan) {                      // a made-up GSTIN with a valid check character
  const first = `${state}${pan}1Z`
  let sum = 0
  for (let i = 0; i < 14; i++) { const v = GSTIN_CHARS.indexOf(first[i]) * (i % 2 === 0 ? 1 : 2); sum += Math.floor(v / 36) + (v % 36) }
  return first + GSTIN_CHARS[(36 - (sum % 36)) % 36]
}


/** Sizes/colours of an item, with barcodes, looked up by part of its name. */
async function variantsOf(name) {
  const it = (await api(`/masters/items?search=${encodeURIComponent(name)}&pageSize=5`)).items[0]
  return (await api(`/masters/items/${it.id}`)).variants
}
async function newestRoll(itemName, color) {
  const v = (await variantsOf(itemName)).find((x) => x.color === color)
  const rolls = await api(`/inventory/lots?variantId=${v.id}&locationId=1`)
  return rolls.sort((a, b) => b.lotId - a.lotId)[0]
}
async function lastDocNo(type, channel) {
  const rows = (await api(`/docs?type=${type}${channel ? `&channel=${channel}` : ''}&pageSize=1`)).items
  return rows[0]?.docNo
}

/** Document screens (orders, receipts, invoices): shared steps. */
const docs = {
  party: async (d, p, name) => d.choose(main(p).getByRole('combobox').first(), name, name),
  // The item search sits next to the scan box (it shows the last item picked, so it is found by position).
  pick: async (d, p, search, option) => d.choose(main(p).locator('.ant-flex', { has: p.getByPlaceholder('Scan barcode and press Enter') }).locator('.ant-select').last(), search, option),
  qty: (p, i) => p.getByRole('spinbutton', { name: 'Qty' }).nth(i),
  field: (p, label) => main(p).locator('.ant-col', { has: p.getByText(label, { exact: true }) }).locator('input').first(),
  async post(d, p, title) {
    await d.click(main(p).getByRole('button', { name: 'Post', exact: true }), { pause: 700 })
    await d.click(p.getByRole('dialog', { name: `Post this ${title}?` }).getByRole('button', { name: 'Post' }), { pause: 1500 })
    await p.locator('.ant-message-notice', { hasText: 'Posted' }).first().waitFor()
  },
  async next(d, p, make) {
    await d.hover(main(p).getByRole('button', { name: /Next step/ }))
    await d.click(p.getByRole('menuitem', { name: `Make ${make}` }), { pause: 1500 })
    await p.getByRole('spinbutton', { name: 'Qty' }).first().waitFor()
  },
}

// ---------------------------------------------------------------- chapters
const main = (p) => p.locator('main')
const modal = (p, title) => p.getByRole('dialog', { name: title })

async function intro(d, p) {
  await p.goto(BASE + '/login')
  await d.card(`<div class="no">Product walkthrough</div><div class="t">Textile ERP</div>
    <div class="s">Billing, wholesale, purchase, stock, accounts and GST for textile shops, shown end to end in a demo shop: Sri Thangam Silks &amp; Textiles, Coimbatore</div>
    <ul><li><b>1</b>Signing in</li><li><b>2</b>The owner's dashboard</li><li><b>3</b>Setting up the shop</li><li><b>4</b>Items, customers, suppliers</li>
    <li><b>5</b>Buying stock</li><li><b>6</b>Stock and barcodes</li><li><b>7</b>Counter billing</li><li><b>8</b>Wholesale</li>
    <li><b>9</b>Accounts</li><li><b>10</b>Reports and GST</li><li><b>11</b>Import and audit</li></ul>`, 11000)
  await d.hideCard()
}

async function signIn(d, p) {
  await d.chapter(1, 'Signing in', 'Every member of staff has their own login and role')
  await d.say('Textile ERP runs on the shop\u2019s own computer and opens in any browser on the shop network: the counters, the office and the godown.')
  await d.type(p.getByLabel('Username'), USER.username)
  await d.type(p.getByLabel('Password'), USER.password, { delay: 90 })
  await d.say('Each person signs in with their own name and password, so every bill and entry records who made it.', { ms: 3500 })
  await d.click(p.getByRole('button', { name: 'Sign in' }), { pause: 1500 })
  await p.waitForURL((u) => !u.pathname.startsWith('/login'))
}

async function dashboard(d, p) {
  await d.chapter(2, 'The owner\u2019s dashboard', 'The whole business at a glance, every morning')
  await p.waitForLoadState('networkidle').catch(() => {})
  await d.say('The dashboard is the owner\u2019s first stop each day. Everything on it is live: it updates as bills are made at the counters.')
  await d.point(main(p).getByText('Sales today').locator('..'), 600)
  await d.say('Today\u2019s sales so far, split between counter and wholesale, and how they compare with yesterday.')
  await d.point(main(p).getByText('Sales this month').locator('..'), 600)
  await d.say('Sales for the month, compared with the same days last month.')
  await d.point(main(p).getByText('Gross margin this month').locator('..'), 600)
  await d.say('Gross margin: what the goods sold cost the shop, against what they sold for, before GST.')
  await d.point(main(p).getByText('Customers owe you').locator('..'), 600)
  await d.say('What wholesale customers owe, with the overdue part flagged, and below it cash in hand and money in the bank.')
  const chart = main(p).locator('.ant-card', { hasText: 'Sales, last 30 days' })
  await d.point(chart, 600)
  await d.say('Sales for the last 30 days: counter sales in blue, wholesale in orange. Each bar is one day.')
  await d.click(chart.getByText('Table', { exact: true }), { pause: 1500 })
  await d.say('The same figures as a table, day by day.', { ms: 2500 })
  await d.click(chart.getByText('Chart', { exact: true }), { pause: 800 })
  await d.point(main(p).locator('.ant-card', { hasText: 'Counter collection today' }), 600)
  await d.say('Today\u2019s counter takings by payment mode, cash, UPI and card, and by counter.')
  await d.scroll(520)
  await d.point(main(p).locator('.ant-card', { hasText: 'Top items' }), 600)
  await d.say('The best-selling items of the last 30 days, and the categories they belong to.')
  await d.point(main(p).locator('.ant-card', { hasText: 'Low stock' }), 600)
  await d.say('Low stock: items that have fallen below their reorder level. Here the wedding sherwani is down to 2 pieces, so it is time to reorder.')
  await d.top()
  await d.point(main(p).getByRole('button', { name: 'Counter billing' }).locator('..'), 600)
  await d.say('Shortcuts to the jobs done most often: counter billing, a new wholesale invoice, receiving goods, and receipts or payments.')
}

async function setup(d, p) {
  await d.chapter(3, 'Setting up the shop', 'Done once: company, GST, locations, counters, staff and permissions')
  await d.menu('Administration', 'Company & settings')
  await d.say('First, the company details. They print on every bill.')
  await d.point(main(p).getByLabel(/GSTIN/).first(), 600)
  await d.say('The GSTIN and the home state decide the tax on every bill: CGST and SGST within Tamil Nadu, IGST for customers in other states.')
  for (const label of [/prices include GST/i, /Round off/i]) {
    const box = main(p).getByText(label).first()
    if (await box.isVisible().catch(() => false)) await d.point(box, 900)
  }
  await d.say('Counter prices include GST, as shoppers expect, and bill totals are rounded to the rupee.')
  await d.scroll(400)
  await d.say('The footer printed on every bill: here, the exchange policy and a thank-you in Tamil.')
  await d.top()

  await d.menu('Administration', 'Locations')
  await d.say('Stock is kept by location. This shop has a showroom and a godown, and stock can be moved between them.')
  await d.menu('Administration', 'POS terminals')
  await d.say('Each billing counter is set up once. Every counter has its own cash drawer, shifts and Z report.')
  await d.menu('Administration', 'Users')
  await d.say('Every member of staff has a login: cashiers, the store manager, the accountant and the godown keeper.')
  await d.menu('Administration', 'Roles & permissions')
  await d.say('Roles decide who can do what. A cashier can bill and take returns, but cannot give discounts, see margins or change prices.')
  const cashier = main(p).getByRole('row', { name: /Cashier/ })
  await d.click(cashier.getByRole('button').first(), { pause: 1200 })
  await d.say('Permissions are ticked area by area: counter, sales, purchase, stock, accounts, reports and administration.')
  await d.scroll(300)
  await d.wait(1200)
  await d.click(p.getByRole('dialog').getByRole('button', { name: /Cancel|Close/ }).first())
  await d.menu('Administration', 'Number series')
  await d.say('Bill numbers run in separate series for each document and financial year: CS for counter bills, SI for wholesale invoices, PO for purchase orders, and so on.')
  await d.menu('Administration', 'Financial years')
  await d.say('Financial years run from April to March, and numbering starts again each year.')
}

async function masters(d, p) {
  await d.chapter(4, 'Items, customers and suppliers', 'Sarees, veshtis, fabric by the metre and readymades, with GST built in')
  await d.menu('Masters', 'Tax groups (GST)')
  await d.say('GST is set up as tax groups. Fabrics are taxed at 5 percent. For garments and made-ups the rate depends on the selling price.')
  const apparel = main(p).getByRole('row', { name: /Apparel/ })
  await d.click(apparel.getByRole('button').first(), { pause: 1200 })
  await d.say('So a garment sold below the price limit is taxed at the lower rate, and above it at the higher rate. Rates carry a start date, so a change in the GST rules is entered once, ahead of time.')
  await d.click(p.getByRole('dialog').getByRole('button', { name: /Cancel|Close/ }).first())

  await d.menu('Masters', 'Items')
  await d.say('The item list. Every size and colour of an item is its own stock line, with its own barcode.')
  await d.say('Let us add a new saree to the range: a Coimbatore Kora cotton saree, in three colours.')
  await d.click(main(p).getByRole('button', { name: 'New' }))
  const f = modal(p, /New item/)
  await d.type(f.getByLabel('Item name'), 'Coimbatore Kora Cotton Saree')
  await d.type(f.getByLabel(/^Code/), 'SAR-KOR')
  await d.choose(f.getByLabel('Category'), 'Sarees', 'Sarees')
  await d.choose(f.getByLabel('Brand'), 'Thangam', 'Thangam Exclusive')
  await d.type(f.getByLabel('Material'), 'Kora cotton')
  await d.type(f.getByLabel('HSN code'), '5208')
  await d.choose(f.getByLabel('Unit'), 'PCS', 'PCS')
  await d.choose(f.getByLabel('GST'), '5%', 'GST 5% (fabrics)')
  await d.type(f.getByLabel('Reorder level'), '6')
  await d.say('Prices are entered once: MRP, the counter price, the wholesale price and the cost.')
  const grid = f.locator('table.variants-grid tbody tr').first().locator('input')
  // Size, colour, SKU, barcode, then MRP, sale, wholesale, cost.
  await d.type(grid.nth(4), '1850'); await d.type(grid.nth(5), '1699'); await d.type(grid.nth(6), '1350'); await d.type(grid.nth(7), '1050')
  await d.say('Then the colours. One click makes a stock line for each colour, with the same prices.')
  const colours = f.locator('.ant-select', { hasText: 'Colours' })
  await d.click(colours, { pause: 200 })
  for (const c of ['Mint Green', 'Rust', 'Off White']) { await p.keyboard.type(c, { delay: FAST ? 0 : 55 }); await d.key('Enter', 300) }
  await d.click(f.getByRole('button', { name: /Generate variants/ }), { pause: 1200 })
  await d.say('Three colours, three stock lines. The SKU and barcode are filled in automatically when the item is saved.')
  await d.click(f.getByRole('button', { name: 'Save' }), { pause: 1500 })
  await d.say('Saved. The new saree is ready to be bought, labelled and sold.')

  await d.menu('Masters', 'Customers & suppliers')
  await d.say('Customers and suppliers. Wholesale customers have a credit limit and credit days, and can be linked to an agent and a price list.')
  await d.click(main(p).getByRole('button', { name: 'New' }))
  const c = modal(p, /New customer/)
  await d.type(c.getByLabel('Name', { exact: true }), 'Sri Andal Silks')
  await d.choose(c.getByLabel('Type'), null, 'Customer')
  await d.say('Typing the GSTIN is enough: the state and the PAN are taken from it, and a mistyped GSTIN is caught at once.')
  await d.type(c.getByLabel(/^GSTIN/), gstin('33', 'ADXPR7788K'))
  await d.type(c.getByLabel('City'), 'Srivilliputhur')
  await d.type(c.getByLabel('Contact person'), 'Mr. Ramanathan')
  for (const [label, value] of [[/Credit limit/, '200000'], [/Credit days/, '30']]) {
    const box = c.getByLabel(label)
    if (await box.count()) await d.type(box.first(), value)
  }
  await d.click(c.getByRole('button', { name: 'Save' }), { pause: 1500 })
  await d.say('Saved, with the state and PAN filled in from the GSTIN.')

  await d.menu('Masters', 'Price lists')
  await d.say('Price lists give chosen customers their own rates. Gold wholesale customers get these sarees and veshtis a little below the normal wholesale price, applied on their bills automatically.')
  await d.menu('Masters', 'Agents / brokers')
  await d.say('Agents and brokers earn a commission on the sales they bring in. It is worked out on every invoice and reported each month.')
}


async function purchase(d, p) {
  await d.chapter(5, 'Buying stock', 'Purchase order, goods receipt with fabric rolls, and the supplier\u2019s bill')
  await d.menu('Purchase', 'Purchase orders')
  await d.say('Buying starts with a purchase order to the supplier. Let us order the new Kora cotton sarees, and shirting fabric, from Sri Vinayaga Cotton Mills in Salem.')
  await d.click(main(p).getByRole('button', { name: /New purchase order/ }), { pause: 1200 })
  await docs.party(d, p, 'Vinayaga')
  for (const colour of ['Mint Green', 'Rust', 'Off White']) await docs.pick(d, p, 'Kora', colour)
  await docs.pick(d, p, 'Shirting', 'Sky Blue')
  await d.say('Items are picked by name or scanned. The cost price comes in by itself.')
  for (let i = 0; i < 3; i++) await d.type(docs.qty(p, i), '10')
  await d.type(docs.qty(p, 3), '150')
  await d.say('Ten sarees in each colour and 150 metres of shirting. GST is worked out line by line: CGST and SGST, because the supplier is in Tamil Nadu.')
  await docs.post(d, p, 'purchase order')
  await d.say('The order is numbered and can be printed or sent to the supplier. Nothing has come into stock yet.')

  await d.say('The goods arrive. From the order, one click makes the goods receipt, with everything ordered already filled in.')
  await docs.next(d, p, 'goods receipt')
  await d.type(docs.field(p, 'Supplier bill / DC no.'), 'DC-4471')
  await d.say('Fabric is received roll by roll. Each roll gets its own number and barcode, and its shade is recorded, so a customer can be sold more from the same dye lot.')
  await d.type(p.getByPlaceholder('Shade'), 'Sky Blue')
  await docs.post(d, p, 'goods receipt')
  await d.say('Received. The sarees and the roll are now in stock in the showroom.')
  await d.printAs('Roll label \u2014 50 \u00d7 25 mm label printer')
  await d.click(main(p).getByRole('button', { name: 'Roll labels' }), { pause: 900 })
  await d.click(p.getByRole('dialog', { name: 'Roll labels' }).getByRole('button', { name: 'Print' }), { pause: 400 })
  await d.say('A barcode label for the roll, to stick on its end. At the counter, scanning it tells the cashier exactly which roll is being cut.', { ms: 6500 })
  await d.click(p.getByRole('dialog', { name: 'Roll labels' }).getByRole('button', { name: /Close|Cancel/ }).first())

  await d.say('Then the supplier\u2019s bill. It is made from the goods receipt, so quantities and rates match what actually arrived.')
  await docs.next(d, p, 'purchase invoice')
  await d.type(docs.field(p, 'Supplier bill no.'), 'SVCM/2231')
  await d.say('Freight on the bill is added to the cost of the goods, spread over the lines by value, so margins are worked out on the true landed cost.')
  await d.type(p.getByRole('spinbutton', { name: 'Freight / other charges' }), '750')
  await docs.post(d, p, 'purchase invoice')
  await d.say('Posted. The supplier\u2019s account now shows what is owed, the purchase and the input GST are in the books, and the due date follows the supplier\u2019s credit days.')
  await d.say('Goods sent back to a supplier are made the same way, from the bill: a purchase return, which prints as a debit note.')
}

async function inventory(d, p) {
  await d.chapter(6, 'Stock and barcodes', 'Live stock by location and roll, labels, transfers, adjustments and stock counts')
  await d.menu('Inventory', 'Stock enquiry')
  await d.say('Stock enquiry shows what is in stock right now, by location and, for fabric, by roll, with its cost and value.')
  await d.type(main(p).getByPlaceholder('Scan barcode or search item'), 'Kora')
  await d.key('Enter', 1200)
  await d.say('The new sarees: ten of each colour in the showroom.')
  await d.type(main(p).getByPlaceholder('Scan barcode or search item'), 'Shirting')
  await d.key('Enter', 1200)
  await d.say('Shirting fabric is listed roll by roll, with each roll\u2019s shade and the metres left on it.')
  const firstRow = main(p).locator('tbody tr.ant-table-row').first()
  await d.click(firstRow, { pause: 1500 })
  await d.say('Clicking a line shows its movements: what came in, what went out, and on which bill.')
  await d.key('Escape', 600)

  await d.menu('Inventory', 'Barcode labels')
  await d.say('Price labels for the new sarees. Scan or search the items, set how many labels of each, and print.')
  for (const colour of ['Mint Green', 'Rust', 'Off White']) await d.choose(main(p).locator('.no-print .ant-select').first(), 'Kora', colour)
  const copies = main(p).locator('tbody').getByRole('spinbutton')
  for (let i = 0; i < 3; i++) await d.type(copies.nth(i), '10')
  await d.say('Labels go to a 50 by 25 millimetre label printer, or onto A4 sticker sheets.')
  await d.printAs('Price labels \u2014 label printer')
  await d.click(main(p).getByRole('button', { name: /Print \d+ labels/ }), { pause: 400 })
  await d.say('Each label carries the shop name, the item, its size and colour, the MRP and the barcode the counter scans.', { ms: 6500 })

  await d.menu('Inventory', 'Stock transfers')
  await d.say('Moving stock between the showroom and the godown is a stock transfer.')
  await d.click(main(p).getByRole('button', { name: 'New' }), { pause: 1200 })
  await d.choose(main(p).locator('.ant-col', { hasText: 'To location' }).locator('.ant-select'), 'Godown', 'Godown')
  await docs.pick(d, p, 'Bedsheet', 'Checks Grey')
  await d.type(main(p).getByRole('spinbutton').first(), '6')
  await d.type(docs.field(p, 'Remarks'), 'Extra stock to godown for the festival rush')
  await d.click(main(p).getByRole('button', { name: 'Post', exact: true }), { pause: 700 })
  await d.click(p.getByRole('dialog').getByRole('button', { name: /^(Post|OK)$/ }).last(), { pause: 1500 })
  await d.say('Posted: six bedsheets moved from the showroom to the godown.')

  await d.menu('Inventory', 'Adjustments')
  await d.say('Damaged or missing goods are written off with an adjustment and a reason, so nothing disappears from stock without a record.')
  await d.menu('Inventory', 'Physical stock count')
  await d.say('And at stock-taking, a physical count compares what is on the shelf with what the system expects, and corrects the difference.')
}

async function counter(d, p) {
  await d.chapter(7, 'Counter billing', 'Barcode billing, fabric by the metre, split payments, returns and closing the shift')
  await d.menu('Sales counter', 'Billing')
  const chooser = p.getByText('Which counter is this?')
  if (await chooser.isVisible().catch(() => false)) {
    await d.say('The first time, each billing computer is told which counter it is.')
    await d.choose(main(p).locator('.ant-select', { hasText: 'Choose counter' }), null, 'Counter 1')
    await d.click(main(p).getByRole('button', { name: 'Use this counter' }), { pause: 1000 })
  }
  if (await main(p).getByRole('button', { name: 'Open shift' }).isVisible().catch(() => false)) {
    await d.say('The cashier opens a shift, counting the cash in the drawer at the start of the day.')
    await d.type(main(p).getByRole('spinbutton').first(), '5000')
    await d.click(main(p).getByRole('button', { name: 'Open shift' }), { pause: 1200 })
  }
  const scan = main(p).getByPlaceholder('Scan barcode (F2)')
  await d.say('Now billing. The barcode scanner types the code and the item appears at once, at its counter price, GST included.')
  const kora = (await variantsOf('Kora')).find((v) => v.color === 'Rust')
  await d.scan(scan, kora.barcode)
  const veshti = (await variantsOf('Veshti 4 m'))[0]
  await d.scan(scan, veshti.barcode)
  await d.scan(scan, veshti.barcode)
  await d.say('Scanning the same item again simply adds to the quantity.', { ms: 3000 })
  await d.scan(scan, (await variantsOf('Formal Shirt')).find((v) => v.size === '40' && v.color === 'White').barcode)
  await d.say('Fabric is sold by length. Scanning the roll\u2019s label picks that exact roll; the cashier types the metres.')
  const roll = await newestRoll('Shirting', 'Sky Blue')
  await d.scan(scan, roll.barcode)
  await d.type(p.getByPlaceholder('Length'), '2.5')
  await d.say('2.5 metres from the roll, priced per metre.', { ms: 3000 })
  await d.click(p.getByRole('dialog').getByRole('button', { name: 'Add' }), { pause: 900 })
  await d.say('The salesperson who helped the customer is noted for their incentive, and the customer can give a name and mobile number.')
  await d.choose(main(p).locator('.ant-select', { hasText: 'Salesman' }), 'Selvi', 'Selvi')
  await d.type(main(p).getByPlaceholder('Name (optional)'), 'Kalaiselvi')
  await d.say('Discounts can be given by line or on the whole bill, but only by staff allowed to. Here, 5 percent off the saree.')
  await d.type(main(p).getByRole('row', { name: /Kora/ }).getByRole('spinbutton').last(), '5')
  await d.wait(1200)
  await d.point(main(p).locator('.pos-net'), 600)
  await d.say('The total, with GST worked out for each item at its own rate. F8 opens payment.')
  await d.key('F8', 1200)
  const pay = p.getByRole('dialog', { name: 'Payment' })
  await d.say('Customers often pay part in cash and part by UPI. The cashier enters the cash; the rest goes to UPI.')
  await d.type(pay.getByRole('spinbutton').first(), '1000')
  await d.click(pay.getByRole('button', { name: /Add another payment/ }), { pause: 900 })
  await d.printAs('Receipt \u2014 80 mm thermal printer', 9000)
  await d.click(pay.getByRole('button', { name: /Complete bill/ }), { pause: 800 })
  await d.say('Done. The receipt prints on the 80 millimetre thermal printer: shop details and GSTIN, items, GST summary, payment, and the exchange policy.', { ms: 7500 })
  await d.say('The bill took seconds, and stock, the cash drawer and the accounts are all updated already.')
  const firstBill = await lastDocNo('SalesInvoice', 'Counter')

  await d.say('A customer still choosing can be put on hold, so the next customer is not kept waiting.')
  await d.scan(scan, (await variantsOf('Kurti'))[0].barcode)
  await d.click(main(p).getByRole('button', { name: /Hold \(F4\)/ }), { pause: 1200 })
  await d.say('The bill is held and the counter is free. The next customer buys a Madurai Sungudi saree and pays by UPI.')
  await d.scan(scan, (await variantsOf('Sungudi'))[0].barcode)
  await d.printAs('Receipt \u2014 80 mm thermal printer', 3500)
  await d.key('F8', 1000)
  await d.click(p.getByRole('dialog', { name: 'Payment' }).getByRole('button', { name: 'All UPI' }), { pause: 500 })
  await d.click(p.getByRole('dialog', { name: 'Payment' }).getByRole('button', { name: /Complete bill/ }), { pause: 2500 })
  await d.say('Paid. Now the held bill is recalled, and the first customer pays by card.')
  await d.click(main(p).getByRole('button', { name: /Held \(F9\)/ }), { pause: 900 })
  await d.click(p.getByRole('button', { name: 'Recall' }).first(), { pause: 1200 })
  await d.key('F8', 1000)
  await d.click(p.getByRole('dialog', { name: 'Payment' }).getByRole('button', { name: 'All card' }), { pause: 500 })
  await d.click(p.getByRole('dialog', { name: 'Payment' }).getByRole('button', { name: /Complete bill/ }), { pause: 3000 })

  await d.menu('Sales counter', 'Returns & exchange')
  await d.say('Returns and exchanges. The cashier scans the bill number from the receipt.')
  const find = main(p).getByPlaceholder(/^Scan or type the bill number/)
  await d.scan(find, firstBill)
  await d.say('The bill comes up with what can still be returned. The customer brings back one of the two veshtis.')
  const vrow = main(p).getByRole('row', { name: /Veshti/ })
  await d.click(vrow.getByRole('checkbox'))
  await d.type(vrow.getByRole('spinbutton'), '1')
  await d.click(main(p).getByRole('button', { name: /^Refund/ }), { pause: 1000 })
  await d.say('The refund can be paid in cash or given as a credit voucher, to spend on something else, as most shops prefer.')
  await d.printAs('Credit voucher slip \u2014 80 mm thermal printer', 7000)
  await d.click(p.getByRole('dialog', { name: 'Refund' }).getByRole('button', { name: /Complete return/ }), { pause: 1500 })
  const done = main(p).locator('.ant-alert-success')
  await d.point(done, 600)
  await d.say('The veshti is back in stock, and a credit voucher is printed with its own code.')
  const code = (await done.textContent()).match(/credit voucher ([A-Z]+\/[\d-]+\/\d+)/)[1]

  await d.menu('Sales counter', 'Billing')
  await d.say('The customer picks a churidar material instead, and pays with the voucher plus cash.')
  await d.scan(scan, (await variantsOf('Churidar'))[0].barcode)
  await d.key('F8', 1000)
  const pay2 = p.getByRole('dialog', { name: 'Payment' })
  await d.choose(pay2.locator('.ant-select').first(), null, 'Credit voucher')
  await d.type(pay2.getByPlaceholder('Voucher code'), code)
  await d.click(pay2.getByRole('button', { name: 'Check' }), { pause: 1200 })
  await d.say('The voucher is checked and its balance is used. Then cash for the rest.')
  await d.click(pay2.getByRole('button', { name: /Add another payment/ }), { pause: 700 })
  await d.choose(pay2.locator('.ant-select').last(), null, 'Cash')
  await d.printAs('Receipt \u2014 80 mm thermal printer', 4000)
  await d.click(pay2.getByRole('button', { name: /Complete bill/ }), { pause: 3500 })

  await d.menu('Sales counter', 'Shifts')
  await d.say('At the end of the day, the cashier closes the shift. The X report shows the shift so far: bills, returns, and takings by payment mode.')
  await d.say('Cash paid out of the drawer is recorded too, so the drawer always adds up.')
  const cash = main(p).locator('.ant-card', { hasText: 'Cash in / out' })
  await d.type(cash.getByRole('spinbutton'), '120')
  await d.type(cash.getByPlaceholder(/^Tea, courier/), 'Tea and snacks for staff')
  await d.choose(cash.locator('.ant-select'), 'General', 'General Expenses')
  const closeCard = main(p).locator('.ant-card', { hasText: 'Count the cash in the drawer' })
  const expectedNow = async () => Number((await closeCard.textContent()).match(/Expected: ₹([\d,.]+)/)[1].replace(/,/g, ''))
  const before = await expectedNow()
  await d.click(cash.getByRole('button', { name: 'Record' }), { pause: 1500 })
  await p.waitForFunction(([b]) => { const m = document.body.innerText.match(/Expected: ₹([\d,.]+)/); return m && Number(m[1].replace(/,/g, '')) !== b }, [before])
  const expected = await expectedNow()
  await d.say('The cashier counts the drawer and enters what is actually there. Any shortage or excess is shown before closing.')
  await d.type(closeCard.getByPlaceholder('Counted cash'), String(expected - 20))
  await d.type(closeCard.getByPlaceholder('Note (optional)'), '₹20 short, change given wrongly')
  await d.click(closeCard.getByRole('button', { name: /Close shift and print Z report/ }), { pause: 1000 })
  await d.wait(2500)
  await d.click(p.getByRole('dialog', { name: 'Close the shift?' }).getByRole('button', { name: 'Close shift' }), { pause: 1500 })
  const zr = p.getByRole('dialog', { name: 'Z report' })
  await zr.waitFor()
  await d.say('Closed. The Z report is the day\u2019s record for the counter: sales, returns, takings by mode, and the cash counted against the cash expected. It prints on the thermal printer.', { ms: 8000 })
  await d.say('Once closed, the shift is locked and cannot be changed.', { ms: 3000 })
  await d.click(zr.getByRole('button', { name: 'Done' }), { pause: 1000 })
}

async function wholesale(d, p) {
  await d.chapter(8, 'Wholesale', 'Quotation, order, delivery challan, GST invoice and credit note')
  await d.menu('Sales', 'Sales invoices')
  await d.say('Wholesale sales to other shops: every invoice with its customer, value, GST, due date and status.')
  await d.menu('Sales', 'Quotations')
  await d.say('Sri Murugan Silks in Madurai, a regular customer, asks for rates for Kanchipuram silk sarees, Chettinad cotton sarees and veshtis. A quotation:')
  await d.click(main(p).getByRole('button', { name: /New quotation/ }), { pause: 1200 })
  await docs.party(d, p, 'Sri Murugan')
  await d.say('The customer\u2019s city, GSTIN and balance show under the name. Their agent, Karthikeyan Agencies, comes in from the customer\u2019s record.')
  await d.choose(main(p).locator('.ant-col', { hasText: 'Salesman' }).locator('.ant-select'), 'Murugesan', 'Murugesan')
  await docs.pick(d, p, 'Kanchipuram', 'Maroon')
  await docs.pick(d, p, 'Chettinad', 'Red')
  await docs.pick(d, p, 'Veshti 4', 'White')
  await d.type(docs.qty(p, 0), '5'); await d.type(docs.qty(p, 1), '10'); await d.type(docs.qty(p, 2), '20')
  await d.point(p.getByRole('spinbutton', { name: 'Rate' }).first(), 600)
  await d.say('Sri Murugan Silks is on the Gold wholesale price list, so their special rates come in by themselves, below the normal wholesale price.')
  await d.point(main(p).getByText(/Agent commission/), 600)
  await d.say('The agent\u2019s commission is worked out on the taxable value.')
  await docs.post(d, p, 'quotation')
  await d.say('The customer agrees. The quotation becomes a sales order with one click, and then a delivery challan when the goods are packed.')
  await docs.next(d, p, 'sales order')
  await d.type(docs.field(p, 'Customer PO no.'), 'SMS/PO/118')
  await docs.post(d, p, 'sales order')
  await docs.next(d, p, 'delivery challan')
  await d.say('The challan carries the transport details: the lorry service, the vehicle number and the LR number.')
  await d.type(docs.field(p, 'Transport'), 'Velan Parcel Service')
  await d.type(docs.field(p, 'Vehicle no.'), 'TN 38 BX 4417')
  await d.type(docs.field(p, 'LR no.'), 'VPS 55821')
  await docs.post(d, p, 'delivery challan')
  await d.say('The goods leave the shop: stock goes down as soon as the challan is posted. Then the tax invoice is made from the challan.')
  await docs.next(d, p, 'sales invoice')
  await d.point(docs.field(p, 'Due date'), 600)
  await d.say('The due date follows the customer\u2019s credit days, and the credit limit is checked before the invoice can be posted.')
  await docs.post(d, p, 'sales invoice')
  await d.say('Posted. The customer\u2019s account, sales, output GST and the agent\u2019s commission are all recorded.')
  await d.click(main(p).getByRole('button', { name: 'Print' }), { pause: 1500 })
  const pr = p.getByRole('dialog', { name: /Print sales invoice/ })
  await d.say('The GST tax invoice on A4: shop and customer GSTIN, HSN codes, CGST and SGST, the amount in words and the transport details.', { ms: 6000 })
  await pr.locator('.ant-modal-body').evaluate((e) => e.scrollBy({ top: 500, behavior: 'smooth' }))
  await d.wait(3500)
  await d.click(pr.getByText('A5', { exact: true }), { pause: 1500 })
  await d.say('It can also be printed on A5, half the paper.', { ms: 3000 })
  await d.click(pr.getByText('A4', { exact: true }), { pause: 500 })
  await d.click(pr.getByRole('button', { name: 'Cancel' }))

  await d.say('A few days later the customer sends back two sarees with a weaving defect. The sales return is made from the invoice and prints as a GST credit note.')
  await docs.next(d, p, 'sales return')
  const remove = main(p).getByRole('button', { name: 'Remove line' })
  await d.click(remove.nth(2)); await d.click(remove.nth(1))
  await d.type(docs.qty(p, 0), '2')
  await d.type(docs.field(p, 'Reason / ref.'), 'Weaving defect in 2 sarees')
  await docs.post(d, p, 'sales return')
  await d.say('The sarees are back in stock, the customer\u2019s balance is reduced, and the GST is reversed in the returns.')
}

async function accounts(d, p) {
  await d.chapter(9, 'Accounts', 'Receipts, payments, expenses and bank, with every bill already in the books')
  await d.menu('Accounts', 'Vouchers')
  await d.say('There is no separate accounting job. Every bill, return and payment at the counter is already in the books. Vouchers are for money that moves outside a bill.')
  const newVoucher = async (type) => {
    await d.hover(main(p).getByRole('button', { name: /New voucher/ }))
    await d.click(p.getByRole('menuitem', { name: new RegExp(`^${type}`) }), { pause: 1000 })
    return p.getByRole('dialog', { name: `New ${type.toLowerCase()}` })
  }
  const save = async (v) => {                  // the saved voucher opens in a side panel: show it, then close it
    await d.click(v.getByRole('button', { name: 'Save and post' }), { pause: 1500 })
    const entries = p.getByText('Ledger entries', { exact: true })
    await entries.waitFor()
    await d.wait(2600)
    await d.key('Escape', 400)               // the "saved" message covers the close button
    await entries.waitFor({ state: 'hidden' })
  }
  const pickIn = async (box, label, search, option) => d.choose(box.locator('.ant-form-item', { hasText: label }).locator('.ant-select'), search, option)

  await d.say('Kochi Pattu Kendram has paid part of its overdue bills by bank transfer. A receipt:')
  let v = await newVoucher('Receipt')
  await pickIn(v, 'Received into', 'Bank', 'Bank Account')
  await pickIn(v, 'Mode', null, 'Bank transfer / cheque')
  await pickIn(v, 'Party', 'Kochi', 'Kochi Pattu Kendram')
  await d.point(v.getByText(/^Balance:/), 600)
  await d.say('Choosing the customer shows what they owe and how much of it is overdue.')
  await d.type(v.getByLabel('Amount'), '75000')
  await d.type(v.getByLabel('Reference'), 'UTR 603411872290')
  await d.type(v.getByLabel('Narration'), 'Part payment against October bills')
  await save(v)

  await d.say('A payment to the silk weavers in Kanchipuram, by cheque.')
  v = await newVoucher('Payment')
  await pickIn(v, 'Paid from', 'Bank', 'Bank Account')
  await pickIn(v, 'Mode', null, 'Bank transfer / cheque')
  await pickIn(v, 'Party', 'Kanchi', 'Kanchi Murugan Silk Weavers')
  await d.type(v.getByLabel('Amount'), '100000')
  await d.type(v.getByLabel('Reference'), 'Cheque 004512')
  await save(v)

  await d.say('Shop expenses, like the electricity bill, paid in cash:')
  v = await newVoucher('Expense')
  await pickIn(v, 'Paid from', 'Cash', 'Cash')
  await d.choose(v.locator('tbody .ant-select').first(), 'Elec', 'Electricity')
  await d.type(v.locator('tbody').getByRole('spinbutton').first(), '6850')
  await d.type(v.getByLabel('Reference'), 'EB bill Dec 2026')
  await save(v)

  await d.say('And cash taken to the bank is a contra entry, from cash to bank.')
  v = await newVoucher('Contra')
  await pickIn(v, 'From (money leaves)', 'Cash', 'Cash')
  await pickIn(v, 'To (money goes to)', 'Bank', 'Bank Account')
  await d.type(v.getByLabel('Amount'), '40000')
  await d.type(v.getByLabel('Narration'), 'Cash deposited at the bank')
  await save(v)
  await d.say('Each voucher is numbered and can be printed. Mistakes are cancelled with a reason, never deleted, so the books keep their history.')

  await d.menu('Accounts', 'Ledger statement')
  await d.say('The ledger statement of any customer, supplier or account, with a running balance.')
  await d.choose(main(p).getByRole('combobox', { name: 'or party :' }), 'Kochi', 'Kochi Pattu Kendram')
  await d.click(main(p).getByRole('button', { name: 'Show' }), { pause: 1800 })
  await d.say('Kochi Pattu Kendram: every invoice and every payment, and what they still owe. It can be printed or sent to the customer as an Excel file.')
  await d.scroll(300)
  await d.wait(1500)
  await d.top()
  await d.menu('Accounts', 'Chart of accounts')
  await d.say('The chart of accounts comes set up for a textile business. Accounts can be added, such as a second bank account or a new expense head.')
}

async function report(d, p, name, caption, { more, scroll = 0 } = {}) {
  await d.clear()
  await d.menu('Reports')
  await d.type(main(p).getByPlaceholder('Find a report'), name.split(' ')[0], { delay: 45 })
  await d.click(main(p).getByRole('link', { name, exact: true }), { pause: 1200 })
  await d.click(main(p).getByRole('button', { name: 'Show' }), { pause: 1800 })
  await d.say(caption)
  if (scroll) { await d.scroll(scroll); await d.wait(1400) }
  if (more) await d.say(more)
}

async function reports(d, p) {
  await d.chapter(10, 'Reports and GST', 'Sales, stock, outstanding, GST returns and the final accounts')
  await d.menu('Reports')
  await d.say('More than 25 reports, grouped by area. Every report can be exported to Excel or printed.')
  await d.scroll(450); await d.wait(1500); await d.top()
  await report(d, p, 'Daily sales and collection', 'Daily sales and collection: counter and wholesale sales for each day, with the counter takings by cash, UPI and card.')
  await report(d, p, 'Sales by item, category or brand', 'Sales by item: quantity, value, cost and gross margin for each item, so the owner knows what really makes money.', { scroll: 300 })
  await report(d, p, 'Salesman performance and incentive', 'Salesman performance: the sales made by each salesperson, for their incentive.')
  await report(d, p, 'Agent / broker commission', 'Agent commission: wholesale sales through each agent, and the commission due to them.')
  await report(d, p, 'Stock summary', 'Stock summary: quantity and value of every item on any date.', { scroll: 300 })
  await report(d, p, 'Stock aging', 'Stock aging: how long the stock has been lying, so old stock can be cleared with a discount before it gets older.')
  await report(d, p, 'Low stock (reorder)', 'Low stock: what to reorder, with how fast each item has been selling.')
  await report(d, p, 'Receivables (customer outstanding)', 'Receivables: what each customer owes, split by how old the bills are. This is the list for following up payments.')
  await report(d, p, 'GSTR-1 B2B invoices', 'GST returns. GSTR-1 B2B: every invoice to a GST-registered customer, rate by rate, as the return needs it.')
  await report(d, p, 'HSN summary', 'HSN summary for GSTR-1: quantity, value and tax by HSN code.')
  await report(d, p, 'GSTR-3B summary', 'GSTR-3B for last month: GST on sales, input tax credit on purchases, and the tax to pay in cash after set-off.', { scroll: 250 })
  await report(d, p, 'Trial balance', 'The final accounts are always up to date. The trial balance: debits equal credits.')
  await report(d, p, 'Profit & loss', 'Profit and loss: gross profit, expenses and net profit for the year so far.', { scroll: 300 })
  await report(d, p, 'Balance sheet', 'And the balance sheet: what the business owns and owes today.')
  await d.menu('Reports')
  await d.click(main(p).getByRole('button', { name: /Export to Tally/ }), { pause: 1200 })
  await d.say('For the auditor: vouchers and bills export to Tally as an XML file, ready to import into the auditor\u2019s Tally.')
  await d.click(p.getByRole('dialog').getByRole('button', { name: 'Cancel' }))
}

async function admin(d, p) {
  await d.chapter(11, 'Import and audit', 'Getting started quickly, and knowing who did what')
  await d.menu('Administration', 'Import from Excel')
  await d.say('Moving from another system or from registers? Items, customers and suppliers, and opening stock are imported from Excel sheets.')
  await d.point(main(p).getByRole('button', { name: /Download template/ }), 600)
  await d.say('Download the template, fill it in, and upload it. The sheet is checked first, and every problem is listed with its row number before anything is imported.')
  await d.menu('Administration', 'Audit log')
  await d.say('The audit log records every change: who made it, when, and what changed. Nothing is changed or deleted without a trace.')
  await d.click(main(p).locator('tbody tr.ant-table-row').first(), { pause: 1500 })
  await d.wait(2000)
  await d.say('Data is backed up to a file every night, and the shop\u2019s data stays on the shop\u2019s own computer.')
}

async function closing(d, p) {
  await d.menu('Dashboard')
  await d.say('Back on the dashboard, today\u2019s counter bills and the new wholesale invoice are already in the figures.', { ms: 6000 })
  await d.clear()
  await d.card(`<div class="no">Textile ERP</div><div class="t">Thank you</div>
    <div class="s">Counter billing with barcodes \u00b7 fabric by the metre and roll \u00b7 wholesale with agents and price lists \u00b7 purchase with landed cost \u00b7 stock by location \u00b7 accounts \u00b7 GST returns \u00b7 Tally export \u00b7 staff roles and audit</div>`, 9000)
}

const CHAPTERS = { intro, signIn, dashboard, setup, masters, purchase, inventory, counter, wholesale, accounts, reports, admin, closing }

// ---------------------------------------------------------------- run
async function run() {
  const browser = await chromium.launch({ channel: 'msedge' })
  const context = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 4 / 3, locale: 'en-IN', timezoneId: 'Asia/Kolkata' })
  context.setDefaultTimeout(15000)
  const page = await context.newPage()
  const d = await director(context, page, { fast: FAST })
  const names = ONLY ?? Object.keys(CHAPTERS)
  if (!names.includes('signIn')) {           // checking later chapters: sign in quietly first
    await page.goto(BASE + '/login')
    await page.getByLabel('Username').fill(USER.username)
    await page.getByLabel('Password').fill(USER.password)
    await page.getByRole('button', { name: 'Sign in' }).click()
    await page.waitForURL((u) => !u.pathname.startsWith('/login'))
  } else await page.goto(BASE + '/login')
  let rec
  if (VIDEO) { mkdirSync(dirname(OUT), { recursive: true }); rec = await startRecording(page, OUT) }
  const t0 = Date.now()
  try {
    for (const n of names) {
      const s = Date.now()
      const was = d.planned()
      await CHAPTERS[n](d, page)
      console.log(`${n}: ${((Date.now() - s) / 1000).toFixed(0)} s${FAST ? ` (about ${((d.planned() - was) / 60000 + (Date.now() - s) / 60000).toFixed(1)} min at real speed)` : ''}`)
    }
  } catch (e) {
    mkdirSync(DIST, { recursive: true }); await page.screenshot({ path: `${DIST}/failed.png` }).catch(() => {})
    throw e
  } finally {
    if (rec) console.log('video seconds:', (await rec.stop()).toFixed(0), '->', OUT)
    console.log('total:', ((Date.now() - t0) / 1000).toFixed(0), 's')
    await browser.close()
  }
}
run().catch((e) => { console.error(e.message.split('\n').slice(0, 12).join('\n')); process.exit(1) })
