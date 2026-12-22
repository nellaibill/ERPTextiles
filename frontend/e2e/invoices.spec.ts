import { test, expect } from '@playwright/test'
import { Api } from './api'

test('a wholesale invoice with a ₹0 line is flagged and will not post until priced', async ({ page, request }) => {
  const api = await Api.signIn(request)
  const item = await api.stockedItem(0, 3)
  const customer = await api.customer()

  await page.goto('/docs/SalesInvoice/new')
  const party = page.getByRole('combobox').first()
  await party.click()
  await page.keyboard.type(customer.name)
  await page.locator('.ant-select-item-option', { hasText: customer.name }).click()
  const scan = page.getByPlaceholder('Scan barcode and press Enter')
  await scan.fill(item.sku)
  await scan.press('Enter')

  const warning = page.locator('main .ant-alert', { hasText: 'comes to ₹0' })
  await expect(warning).toContainText(`Line 1 (${item.name}`)
  const rate = page.getByRole('spinbutton', { name: 'Rate' })
  const post = async () => {
    await page.locator('main').getByRole('button', { name: 'Post', exact: true }).click()
    const confirm = page.getByRole('dialog', { name: 'Post this sales invoice?' })
    await confirm.getByRole('button', { name: 'Post' }).click()
    await expect(confirm).toBeHidden()
  }
  await expect(rate.locator('xpath=ancestor::*[contains(@class,"ant-input-number")][1]')).toHaveClass(/status-error/)

  // Posting anyway is refused by the server, with the same reason.
  await post()
  await expect(page.locator('.ant-message', { hasText: 'comes to ₹0' })).toBeVisible()
  expect(await api.stock(item)).toBe(3)

  await rate.fill('800')
  await expect(warning).toHaveCount(0)
  await post()
  await expect(page.locator('.ant-message', { hasText: /Posted SI\// })).toBeVisible()
  expect(await api.stock(item)).toBe(2)
})
