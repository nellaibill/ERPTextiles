import { test, expect, type Page } from '@playwright/test'
import { Api } from './api'

/** Gets the counter screen to the point of billing: picks the counter and opens a shift when asked. */
async function readyToBill(page: Page) {
  await page.goto('/pos')
  const chooser = page.getByText('Which counter is this?')
  const openShift = page.getByRole('button', { name: 'Open shift' })
  const scan = page.getByPlaceholder('Scan barcode (F2)')
  await expect(chooser.or(openShift).or(scan)).toBeVisible()
  if (await chooser.isVisible()) {
    await page.locator('.ant-select', { hasText: 'Choose counter' }).click()
    await page.locator('.ant-select-item-option', { hasText: 'Counter 1' }).click()
    await page.getByRole('button', { name: 'Use this counter' }).click()
    await expect(openShift.or(scan)).toBeVisible()
  }
  if (await openShift.isVisible()) {
    await page.getByRole('spinbutton').fill('1000')   // opening cash
    await openShift.click()
  }
  await expect(scan).toBeVisible()
  return scan
}

test('a counter bill from barcode scan to change, by keyboard', async ({ page, request }) => {
  const api = await Api.signIn(request)
  const item = await api.stockedItem(649, 5)
  const scan = await readyToBill(page)

  // Two scans of the same barcode make one line with quantity 2.
  await scan.fill(item.sku)
  await scan.press('Enter')
  await expect(page.getByText(item.name)).toBeVisible()
  await scan.fill(item.sku)
  await scan.press('Enter')
  await expect(page.locator('main .pos-net')).toHaveText('₹ 1,298.00')   // shelf price includes GST

  await page.keyboard.press('F8')
  const pay = page.getByRole('dialog', { name: 'Payment' })
  await expect(pay).toBeVisible()
  await page.keyboard.type('2000')   // cash tendered (the field has focus)
  await page.keyboard.press('Enter')

  await expect(page.getByText(/Bill .+ saved\. Change ₹702\.00/)).toBeVisible()
  await expect(page.locator('main .pos-net')).toHaveText('₹ 0.00')         // ready for the next customer
  expect(await api.stock(item)).toBe(3)
})

test('a short payment cannot complete the bill', async ({ page, request }) => {
  const api = await Api.signIn(request)
  const item = await api.stockedItem(1450, 2)
  const scan = await readyToBill(page)
  await scan.fill(item.sku)
  await scan.press('Enter')
  await expect(page.locator('main .pos-net')).toHaveText('₹ 1,450.00')

  await page.keyboard.press('F8')
  const pay = page.getByRole('dialog', { name: 'Payment' })
  await pay.getByRole('spinbutton').first().fill('1000')               // only part of the amount
  await expect(pay.getByText('₹ 450.00 still to collect')).toBeVisible()
  await expect(pay.getByRole('button', { name: /Complete bill/ })).toBeDisabled()

  await pay.getByRole('button', { name: /Back/ }).click()
  await page.getByRole('button', { name: 'Clear' }).click()
  await page.getByRole('button', { name: 'OK' }).click()
  expect(await api.stock(item)).toBe(2)
})

test('an item with no price cannot be billed until a price is entered', async ({ page, request }) => {
  const api = await Api.signIn(request)
  const item = await api.stockedItem(0, 2)
  const scan = await readyToBill(page)
  await scan.fill(item.sku)
  await scan.press('Enter')

  const warning = page.locator('main .ant-alert', { hasText: 'comes to ₹0' })
  await expect(warning).toContainText(`Line 1 (${item.name}`)
  await page.keyboard.press('F8')
  await page.waitForTimeout(800)                                         // longer than a recalculation
  await expect(page.getByRole('dialog', { name: 'Payment' })).toHaveCount(0)

  await page.getByRole('spinbutton', { name: 'Rate' }).fill('450')        // the admin may price it at the counter
  await expect(warning).toHaveCount(0)
  await expect(page.locator('main .pos-net')).toHaveText('₹ 450.00')
  await page.getByRole('button', { name: 'Pay (F8)' }).click()
  await expect(page.getByRole('dialog', { name: 'Payment' })).toBeVisible()
  await page.keyboard.press('Enter')
  await expect(page.getByText(/Bill .+ saved/)).toBeVisible()
  expect(await api.stock(item)).toBe(1)
})
