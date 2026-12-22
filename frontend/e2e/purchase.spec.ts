import { test, expect } from '@playwright/test'
import { Api } from './api'
import { countPrints } from './counter'
import { chooseParty, lineCell, main, nextStep, post, scanItem, tryPost } from './documents'

test('fabric ordered by the metre arrives in rolls, is billed with freight, and part of it goes back', async ({ page, request }) => {
  const prints = await countPrints(page)
  const api = await Api.signIn(request)
  const fabric = await api.fabric(200)
  const supplier = await api.supplier()

  // Order, entered by hand: the item's purchase price comes in by itself.
  await page.goto('/docs/PurchaseOrder/new')
  await chooseParty(page, supplier.name)
  await scanItem(page, fabric.sku)
  await expect(page.getByRole('spinbutton', { name: 'Rate' })).toHaveValue('200.00')
  await page.getByRole('spinbutton', { name: 'Qty' }).fill('100')
  await expect(main(page).getByText('₹ 21,000.00')).toBeVisible()          // 100 m × 200 + 5% GST
  const order = await post(page, 'purchase order', 'PO')
  const orderUrl = page.url()
  expect(await api.stock(fabric)).toBe(0)                                   // an order moves no stock

  // Goods receipt: 60 m arrive as one maroon roll, which gets a number and a barcode label.
  await nextStep(page, 'goods receipt')
  await expect(await lineCell(page, 'Item')).toContainText(order)
  await page.getByRole('spinbutton', { name: 'Qty' }).fill('60')
  await expect(page.getByPlaceholder('Roll no (auto)')).toBeVisible()
  await page.getByPlaceholder('Shade').fill('Maroon')
  const receipt = await post(page, 'goods receipt', 'GRN')
  const receiptUrl = page.url()
  expect(await api.stock(fabric)).toBe(60)
  const roll = await lineCell(page, 'Roll / lot')
  await expect(roll).toContainText('Maroon')
  await expect(roll.locator('.ant-tag')).toHaveText(/\S+/)                  // the roll's barcode
  await main(page).getByRole('button', { name: 'Roll labels' }).click()
  const labels = page.getByRole('dialog', { name: 'Roll labels' })
  await expect(labels).toContainText('1 roll label ready')
  await labels.getByRole('button', { name: 'Print' }).click()
  await expect.poll(prints).toBe(1)
  await labels.getByRole('button', { name: 'Close' }).click()

  // The order now shows 40 m still to come.
  await page.goto(orderUrl)
  await expect(await lineCell(page, 'Pending')).toHaveText('40')

  // The supplier's bill for the receipt, with ₹600 freight: stock does not move a second time.
  await page.goto(receiptUrl)
  await nextStep(page, 'purchase invoice')
  await expect(await lineCell(page, 'Item')).toContainText(receipt)
  await expect(page.getByRole('spinbutton', { name: 'Qty' })).toHaveValue('60.000')
  await page.getByRole('spinbutton', { name: 'Freight / other charges' }).fill('600')
  await expect(main(page).getByText('₹ 13,200.00')).toBeVisible()          // 12,000 + 600 GST + 600 freight
  await post(page, 'purchase invoice', 'PI')
  expect(await api.stock(fabric)).toBe(60)
  expect(await api.balance(supplier.id)).toBe(-13200)                      // owed to the supplier

  // 10 m of the roll go back on a debit note.
  await nextStep(page, 'purchase return')
  await expect(main(page).getByText('Balance: ₹13,200.00 payable')).toBeVisible()
  await expect(await lineCell(page, 'Roll / lot')).toContainText('Maroon')  // the same roll
  await page.getByRole('spinbutton', { name: 'Qty' }).fill('10')
  await expect(main(page).getByText('₹ 2,100.00')).toBeVisible()
  await post(page, 'purchase return', 'PR')
  expect(await api.stock(fabric)).toBe(50)
  expect(await api.balance(supplier.id)).toBe(-11100)

  // The freight is part of what the fabric cost: the next order starts at ₹210 a metre.
  await page.goto('/docs/PurchaseOrder/new')
  await chooseParty(page, supplier.name)
  await scanItem(page, fabric.sku)
  await expect(page.getByRole('spinbutton', { name: 'Rate' })).toHaveValue('210.00')
})

test('an order billed without a goods receipt brings the rolls in, and a return cannot send back more than was bought', async ({ page, request }) => {
  const api = await Api.signIn(request)
  const fabric = await api.fabric(150)
  const supplier = await api.supplier()
  const order = await api.purchaseOrder(supplier.id, fabric, 30, 150)
  const rollNo = `R${Date.now().toString(36).toUpperCase()}`

  await page.goto(`/docs/PurchaseOrder/${order.id}`)
  await nextStep(page, 'purchase invoice')
  await page.getByPlaceholder('Roll no (auto)').fill(rollNo)
  await page.getByPlaceholder('Shade').fill('Navy')
  await post(page, 'purchase invoice', 'PI')
  expect(await api.stock(fabric)).toBe(30)                                  // no receipt, so the invoice brings the stock in
  await expect(await lineCell(page, 'Roll / lot')).toContainText(`${rollNo} Navy`)

  await nextStep(page, 'purchase return')
  await expect(page.getByRole('spinbutton', { name: 'Qty' })).toHaveValue('30.000')
  await page.getByRole('spinbutton', { name: 'Qty' }).fill('35')
  await tryPost(page, 'purchase return')
  await expect(page.locator('.ant-message-notice', { hasText: 'only 30 is pending' })).toBeVisible()
  expect(await api.stock(fabric)).toBe(30)

  await page.getByRole('spinbutton', { name: 'Qty' }).fill('5')
  await post(page, 'purchase return', 'PR')
  expect(await api.stock(fabric)).toBe(25)
})
