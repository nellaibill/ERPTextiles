import { test, expect } from '@playwright/test'
import { Api } from './api'
import { atCounter, countPrints } from './counter'

test('part of a bill comes back as a credit voucher, which then pays towards the next bill', async ({ page, request }) => {
  const prints = await countPrints(page)
  const api = await Api.signIn(request)
  const item = await api.stockedItem(649, 5)
  const find = await atCounter(page, '/pos/returns')                 // opens the shift if needed
  const bill = await api.counterBill(item, 2, 649)                    // ₹1,298, paid in cash
  expect(await api.stock(item)).toBe(3)

  await find.fill(bill.docNo)
  await find.press('Enter')
  const row = page.getByRole('row', { name: new RegExp(item.name) })
  await expect(row).toContainText('2 PCS')                            // can return
  await row.getByRole('checkbox').check()
  await row.getByRole('spinbutton').fill('1')
  await page.getByRole('button', { name: /^Refund/ }).click()
  const refund = page.getByRole('dialog', { name: 'Refund' })
  await expect(refund.locator('.pos-net')).toHaveText('₹ 649.00')
  await refund.getByRole('button', { name: /Complete return/ }).click()

  const done = page.locator('main .ant-alert-success')
  await expect(done).toContainText(/Return CR\/\S+ completed: ₹649\.00 as credit voucher \S+/)
  const code = (await done.textContent())!.match(/as credit voucher ([A-Z]+\/[\d-]+\/\d+)/)![1]   // e.g. CV/26-27/00003
  await expect.poll(prints).toBe(1)                                   // the voucher slip is printed
  expect(await api.stock(item)).toBe(4)
  expect(await api.creditVoucher(code)).toMatchObject({ balance: 649, status: 'Active' })

  // The same bill now offers only what is left to return.
  await find.fill(bill.docNo)
  await find.press('Enter')
  await expect(page.getByRole('row', { name: new RegExp(item.name) })).toContainText('1 PCS')

  // Exchange: the voucher pays ₹649 of a new ₹1,298 bill, UPI the rest.
  const scan = await atCounter(page, '/pos')
  for (let i = 0; i < 2; i++) {
    await scan.fill(item.sku)
    await scan.press('Enter')
  }
  await expect(page.locator('main .pos-net')).toHaveText('₹ 1,298.00')
  await page.keyboard.press('F8')
  const pay = page.getByRole('dialog', { name: 'Payment' })
  await pay.locator('.ant-select').first().click()
  await page.locator('.ant-select-item-option', { hasText: 'Credit voucher' }).click()
  await pay.getByPlaceholder('Voucher code').fill(code)
  await pay.getByRole('button', { name: 'Check' }).click()
  await expect(pay.getByText('bal. 649.00')).toBeVisible()
  await pay.getByRole('button', { name: /Add another payment \(649\.00 left\)/ }).click()
  await pay.getByRole('button', { name: /Complete bill/ }).click()
  await expect(page.getByText(/Bill \S+ saved/)).toBeVisible()
  expect(await api.creditVoucher(code)).toMatchObject({ balance: 0, status: 'Used' })
  expect(await api.stock(item)).toBe(2)
})

test('a bill refunded in full in cash cannot be returned again', async ({ page, request }) => {
  await countPrints(page)
  const api = await Api.signIn(request)
  const item = await api.stockedItem(1200, 3)
  const find = await atCounter(page, '/pos/returns')
  const bill = await api.counterBill(item, 1, 1200)

  await find.fill('CS/00-00/99999')
  await find.press('Enter')
  await expect(page.getByText('Bill CS/00-00/99999 was not found')).toBeVisible()

  await find.fill(bill.docNo)
  await find.press('Enter')
  await page.getByRole('row', { name: new RegExp(item.name) }).getByRole('checkbox').check()
  await page.getByRole('button', { name: /^Refund/ }).click()
  const refund = page.getByRole('dialog', { name: 'Refund' })
  await refund.locator('.ant-select').click()
  await page.locator('.ant-select-item-option', { hasText: /^Cash$/ }).click()
  await refund.getByRole('button', { name: /Complete return/ }).click()
  await expect(page.locator('main .ant-alert-success')).toContainText('₹1,200.00 refunded by cash')
  expect(await api.stock(item)).toBe(3)

  await find.fill(bill.docNo)
  await find.press('Enter')
  // The bill is shown with the reason, which stays on screen.
  await expect(page.locator('main .ant-alert-info')).toHaveText(`Everything on ${bill.docNo} has already been returned.`)
  await expect(page.locator('main .ant-descriptions')).toContainText(bill.docNo)
  await expect(page.getByRole('button', { name: /^Refund/ })).toHaveCount(0)
})
