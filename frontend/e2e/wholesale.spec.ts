import { test, expect, type Page } from '@playwright/test'
import { Api } from './api'

const main = (page: Page) => page.locator('main')

/** Posts the document on screen and returns the number it was given, e.g. SO/26-27/00004. */
async function post(page: Page, title: string, code: string) {
  await main(page).getByRole('button', { name: 'Post', exact: true }).click()
  const confirm = page.getByRole('dialog', { name: `Post this ${title}?` })
  await confirm.getByRole('button', { name: 'Post' }).click()
  await expect(confirm).toBeHidden()
  const posted = page.locator('.ant-message-notice', { hasText: `Posted ${code}/` })
  await expect(posted).toBeVisible()
  return (await posted.textContent())!.match(new RegExp(`${code}/[\\d-]+/\\d+`))![0]
}

/** Opens the "Next step" menu of a posted document and makes the named document from it. */
async function nextStep(page: Page, make: string) {
  await main(page).getByRole('button', { name: /Next step/ }).hover()
  await page.getByRole('menuitem', { name: `Make ${make}` }).click()
  await expect(page).toHaveURL(/\/new\?from=\d+$/)
  await expect(page.getByRole('spinbutton', { name: 'Qty' }).first()).toBeVisible()   // a draft, pre-filled
}

/** The text in one column of the document's only line. */
async function lineCell(page: Page, column: string) {
  const row = main(page).locator('tbody tr.ant-table-row').first()
  await expect(row).toBeVisible()                                          // the page has loaded the document
  const headers = await main(page).locator('thead th').allTextContents()
  const i = headers.findIndex((h) => h.trim() === column)
  expect(i, `no "${column}" column; columns are ${headers.join(' | ')}`).toBeGreaterThanOrEqual(0)
  return row.locator('td').nth(i)
}

test('a quotation becomes an order, a part delivery, its invoice and a return, with stock and the customer account following', async ({ page, request }) => {
  const api = await Api.signIn(request)
  const item = await api.stockedItem(500, 10)
  const customer = await api.customer()

  // Quotation, entered by hand: the customer's wholesale rate comes in by itself.
  await page.goto('/docs/Quotation/new')
  await main(page).getByRole('combobox').first().click()
  await page.keyboard.type(customer.name)
  await page.locator('.ant-select-item-option', { hasText: customer.name }).click()
  const scan = page.getByPlaceholder('Scan barcode and press Enter')
  await scan.fill(item.sku)
  await scan.press('Enter')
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
  await main(page).getByRole('button', { name: 'Post', exact: true }).click()
  await page.getByRole('dialog', { name: 'Post this delivery challan?' }).getByRole('button', { name: 'Post' }).click()
  await expect(page.locator('.ant-message-notice', { hasText: 'only 5 is pending' })).toBeVisible()
  expect(await api.stock(item)).toBe(9)

  await page.getByRole('spinbutton', { name: 'Qty' }).fill('5')
  const challan = await post(page, 'delivery challan', 'DC')
  expect(await api.stock(item)).toBe(4)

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
