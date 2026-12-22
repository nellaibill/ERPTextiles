import { test, expect } from '@playwright/test'
import { Api } from './api'
import { chooseParty, lineCell, main, nextStep, post, scanItem, tryPost } from './documents'

test('a quotation becomes an order, a part delivery, its invoice and a return, with stock and the customer account following', async ({ page, request }) => {
  const api = await Api.signIn(request)
  const item = await api.stockedItem(500, 10)
  const customer = await api.customer()

  // Quotation, entered by hand: the customer's wholesale rate comes in by itself.
  await page.goto('/docs/Quotation/new')
  await chooseParty(page, customer.name)
  await scanItem(page, item.sku)
  await expect(page.getByRole('spinbutton', { name: 'Rate' })).toHaveValue('500.00')
  await page.getByRole('spinbutton', { name: 'Qty' }).fill('6')
  await expect(main(page).getByText('₹ 3,150.00')).toBeVisible()           // 6 × 500 + 5% GST
  const quotation = await post(page, 'quotation', 'QT')
  expect(await api.stock(item)).toBe(10)

  // Order from the quotation: the line is copied and tagged with where it came from.
  await nextStep(page, 'sales order')
  await expect(await lineCell(page, 'Item')).toContainText(quotation)
  await expect(page.getByRole('spinbutton', { name: 'Qty' })).toHaveValue('6.000')
  await expect(main(page).getByRole('combobox').first()).toBeDisabled()    // the customer stays the quotation's
  const order = await post(page, 'sales order', 'SO')
  const orderUrl = page.url()
  expect(await api.stock(item)).toBe(10)                                     // an order moves no stock

  // Part delivery: 4 of the 6 go out on a challan, which moves the stock.
  await nextStep(page, 'delivery challan')
  await expect(await lineCell(page, 'Item')).toContainText(order)
  await page.getByRole('spinbutton', { name: 'Qty' }).fill('4')
  const challan = await post(page, 'delivery challan', 'DC')
  const challanUrl = page.url()
  expect(await api.stock(item)).toBe(6)

  // The order now shows 2 still to deliver.
  await page.goto(orderUrl)
  await expect(await lineCell(page, 'Pending')).toHaveText('2')

  // Invoice for what was delivered: the customer owes it, and stock does not move a second time.
  await page.goto(challanUrl)
  await nextStep(page, 'sales invoice')
  await expect(await lineCell(page, 'Item')).toContainText(challan)
  await expect(page.getByRole('spinbutton', { name: 'Qty' })).toHaveValue('4.000')
  await expect(main(page).getByText('₹ 2,100.00')).toBeVisible()
  await post(page, 'sales invoice', 'SI')
  expect(await api.stock(item)).toBe(6)
  expect(await api.balance(customer.id)).toBe(2100)

  // One piece comes back on a credit note: back in stock, and off the customer's account.
  await nextStep(page, 'sales return')
  await page.getByRole('spinbutton', { name: 'Qty' }).fill('1')
  await expect(main(page).getByText('₹ 525.00')).toBeVisible()
  await post(page, 'sales return', 'SR')
  expect(await api.stock(item)).toBe(7)
  expect(await api.balance(customer.id)).toBe(1575)
})

test('a challan cannot deliver more than the order has pending, and cancelling it gives the stock back', async ({ page, request }) => {
  const api = await Api.signIn(request)
  const item = await api.stockedItem(800, 9)
  const customer = await api.customer()
  const order = await api.salesOrder(customer.id, item, 5, 800)

  await page.goto(`/docs/SalesOrder/${order.id}`)
  await nextStep(page, 'delivery challan')
  await expect(page.getByRole('spinbutton', { name: 'Qty' })).toHaveValue('5.000')
  await page.getByRole('spinbutton', { name: 'Qty' }).fill('6')
  const reloads: string[] = []
  page.on('request', (r) => { if (r.method() === 'GET' && /\/api\/v1\/docs\/\d+$/.test(new URL(r.url()).pathname)) reloads.push(r.url()) })
  await tryPost(page, 'delivery challan')                                   // saved as a draft first, then refused
  await expect(page.locator('.ant-message-notice', { hasText: 'only 5 is pending' })).toBeVisible()
  expect(await api.stock(item)).toBe(9)

  await page.getByRole('spinbutton', { name: 'Qty' }).fill('5')
  const challan = await post(page, 'delivery challan', 'DC')
  expect(await api.stock(item)).toBe(4)
  // The editor kept what was on screen: it never loaded the draft again from the server, over the correction typed after the refusal.
  expect(reloads, 'the editor reloaded the draft it had just saved').toEqual([])

  await main(page).getByRole('button', { name: 'Cancel', exact: true }).click()
  const confirm = page.getByRole('dialog', { name: `Cancel ${challan}?` })
  await confirm.getByPlaceholder('Reason').fill('Customer postponed the delivery')
  await confirm.getByRole('button', { name: 'Cancel document' }).click()
  await expect(main(page).getByText('Cancelled: Customer postponed the delivery')).toBeVisible()
  expect(await api.stock(item)).toBe(9)

  // The order is open again for the full quantity.
  await page.goto(`/docs/SalesOrder/${order.id}`)
  await expect(await lineCell(page, 'Pending')).toHaveText('5')
})
