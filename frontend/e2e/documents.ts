import { expect, type Page } from '@playwright/test'

/** Steps shared by the tests of the purchase and sales document screens. */

export const main = (page: Page) => page.locator('main')

/** Picks the customer or supplier on a new document by typing part of the name. */
export async function chooseParty(page: Page, name: string) {
  await main(page).getByRole('combobox').first().click()
  await page.keyboard.type(name)
  await page.locator('.ant-select-item-option', { hasText: name }).click()
}

/** Adds an item line by scanning its barcode or SKU. */
export async function scanItem(page: Page, code: string) {
  const scan = page.getByPlaceholder('Scan barcode and press Enter')
  await scan.fill(code)
  await scan.press('Enter')
}

/** Posts the document on screen and returns the number it was given, e.g. SO/26-27/00004. */
export async function post(page: Page, title: string, code: string) {
  await main(page).getByRole('button', { name: 'Post', exact: true }).click()
  const confirm = page.getByRole('dialog', { name: `Post this ${title}?` })
  await confirm.getByRole('button', { name: 'Post' }).click()
  await expect(confirm).toBeHidden()
  const posted = page.locator('.ant-message-notice', { hasText: `Posted ${code}/` })
  await expect(posted).toBeVisible()
  return (await posted.textContent())!.match(new RegExp(`${code}/[\\d-]+/\\d+`))![0]
}

/** Tries to post, for a document the server should refuse; the refusal shows as a message. */
export async function tryPost(page: Page, title: string) {
  await main(page).getByRole('button', { name: 'Post', exact: true }).click()
  await page.getByRole('dialog', { name: `Post this ${title}?` }).getByRole('button', { name: 'Post' }).click()
}

/** Opens the "Next step" menu of a posted document and makes the named document from it. */
export async function nextStep(page: Page, make: string) {
  await main(page).getByRole('button', { name: /Next step/ }).hover()
  await page.getByRole('menuitem', { name: `Make ${make}` }).click()
  await expect(page).toHaveURL(/\/new\?from=\d+$/)
  await expect(page.getByRole('spinbutton', { name: 'Qty' }).first()).toBeVisible()   // a draft, pre-filled
}

/** The text in one column of the document's first line. */
export async function lineCell(page: Page, column: string) {
  const row = main(page).locator('tbody tr.ant-table-row').first()
  await expect(row).toBeVisible()                                          // the page has loaded the document
  const headers = await main(page).locator('thead th').allTextContents()
  const i = headers.findIndex((h) => h.trim() === column)
  expect(i, `no "${column}" column; columns are ${headers.join(' | ')}`).toBeGreaterThanOrEqual(0)
  return row.locator('td').nth(i)
}
