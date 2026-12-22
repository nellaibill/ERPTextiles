import { test, expect, type Locator, type Page } from '@playwright/test'
import { Api } from './api'

/** Picks an option in a searchable select (party, account) by typing part of its name. */
async function choose(page: Page, select: Locator, text: string) {
  await select.click()
  await page.keyboard.type(text)
  await page.locator('.ant-select-dropdown:visible .ant-select-item-option', { hasText: text }).first().click()
}

async function newVoucher(page: Page, type: 'Receipt' | 'Expense' | 'Journal') {
  await page.goto('/accounts/vouchers')
  await page.getByRole('button', { name: 'New voucher' }).hover()
  await page.getByRole('menuitem', { name: new RegExp(`^${type}`) }).click()
  const form = page.getByRole('dialog', { name: `New ${type.toLowerCase()}` })
  await expect(form).toBeVisible()
  return form
}

test('a customer receipt reduces what they owe, and cancelling it restores the balance', async ({ page, request }) => {
  const api = await Api.signIn(request)
  const customer = await api.customer()
  const item = await api.stockedItem(1000, 2)
  await api.creditSale(customer.id, item, 1, 1000)                     // ₹1,050 with 5% GST
  expect(await api.balance(customer.id)).toBe(1050)

  const form = await newVoucher(page, 'Receipt')
  await choose(page, form.getByLabel('Received into'), 'Cash')
  await choose(page, form.getByLabel('Party', { exact: true }), customer.name)
  await expect(form.getByText('₹ 1,050.00 receivable (Dr)')).toBeVisible()  // what they owe, shown before saving
  await form.getByLabel('Amount', { exact: true }).fill('600')
  await form.getByLabel('Reference', { exact: true }).fill('UPI-E2E-1')
  await form.getByRole('button', { name: 'Save and post' }).click()

  const view = page.getByRole('dialog', { name: 'Voucher' })
  await expect(view.getByRole('heading', { name: /^Receipt \S+/ })).toBeVisible()
  await expect(view.getByRole('row', { name: /Cash.*600\.00/ })).toBeVisible()                              // debit cash
  await expect(view.getByRole('row', { name: new RegExp(`${customer.name}.*600\\.00`) })).toBeVisible()   // credit the customer
  expect(await api.balance(customer.id)).toBe(450)

  await view.getByRole('button', { name: 'Cancel' }).click()
  const confirm = page.getByRole('dialog', { name: /^Cancel / })
  await confirm.getByPlaceholder('Reason').fill('Payment reversed by the bank')
  await confirm.getByRole('button', { name: 'Cancel voucher' }).click()
  await expect(view.getByText('Cancelled: Payment reversed by the bank')).toBeVisible()
  expect(await api.balance(customer.id)).toBe(1050)
})

test('an expense paid in cash is charged to its expense account', async ({ page }) => {
  const form = await newVoucher(page, 'Expense')
  await choose(page, form.getByLabel('Paid from'), 'Cash')
  const line = form.getByRole('row').nth(1)
  await choose(page, line.getByRole('combobox'), 'Electricity')
  await line.getByRole('spinbutton').fill('2340')
  await expect(form.getByText('Total ₹ 2,340.00')).toBeVisible()
  await form.getByLabel('Reference', { exact: true }).fill('EB-E2E')
  await form.getByRole('button', { name: 'Save and post' }).click()

  const view = page.getByRole('dialog', { name: 'Voucher' })
  await expect(view.getByRole('row', { name: /Electricity.*2,340\.00/ })).toBeVisible()
  await expect(view.getByRole('row', { name: /Cash.*2,340\.00/ })).toBeVisible()
})

test('a journal whose debits and credits differ is refused until it balances', async ({ page }) => {
  const form = await newVoucher(page, 'Journal')
  const [first, second] = [form.getByRole('row').nth(1), form.getByRole('row').nth(2)]
  await choose(page, first.getByRole('combobox').nth(1), 'Rent')
  await first.getByRole('spinbutton').first().fill('500')                // debit
  await choose(page, second.getByRole('combobox').nth(1), 'Capital Account')
  await second.getByRole('spinbutton').nth(1).fill('400')                // credit
  await expect(form.getByText('difference 100.00')).toBeVisible()

  await form.getByRole('button', { name: 'Save and post' }).click()
  await expect(page.locator('.ant-message', { hasText: 'must be equal' })).toBeVisible()
  await expect(form).toBeVisible()                                       // nothing saved; the form stays open

  await second.getByRole('spinbutton').nth(1).fill('500')
  await expect(form.getByText('difference')).toHaveCount(0)
  await form.getByRole('button', { name: 'Save and post' }).click()
  const view = page.getByRole('dialog', { name: 'Voucher' })
  await expect(view.getByRole('heading', { name: /^Journal \S+/ })).toBeVisible()
  await expect(view.getByRole('row', { name: /Rent.*500\.00/ })).toBeVisible()
  await expect(view.getByRole('row', { name: /Capital Account.*500\.00/ })).toBeVisible()
})
