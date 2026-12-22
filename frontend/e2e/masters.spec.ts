import { test, expect } from '@playwright/test'

test('a customer with a mistyped GSTIN is refused, and saved once corrected', async ({ page }) => {
  const name = `E2E Customer ${Date.now().toString(36).toUpperCase()}`
  await page.goto('/masters/parties')
  await page.getByRole('button', { name: 'New' }).click()
  const form = page.getByRole('dialog', { name: 'New customer / supplier' })
  await form.getByLabel('Name', { exact: true }).fill(name)
  await form.getByLabel('Type', { exact: true }).click()
  await page.locator('.ant-select-item-option', { hasText: /^Customer$/ }).click()

  await form.getByLabel(/^GSTIN/).fill('33ABCDE1234F1Z5')                 // last character wrong
  await form.getByRole('button', { name: 'Save' }).click()
  await expect(page.getByText(/check digit/)).toBeVisible()

  await form.getByLabel(/^GSTIN/).fill('33ABCDE1234F1Z7')
  await form.getByRole('button', { name: 'Save' }).click()
  await expect(form).toBeHidden()
  await expect(page.getByText('Customer / supplier saved')).toBeVisible()

  await page.getByPlaceholder('Search').fill(name)
  await page.getByPlaceholder('Search').press('Enter')
  const row = page.getByRole('row', { name: new RegExp(name) })
  await expect(row).toBeVisible()
  await expect(row).toContainText('33ABCDE1234F1Z7')
  await expect(row).toContainText('Tamil Nadu')                          // state taken from the GSTIN

  // An edit is kept, and the form shows what was saved.
  await row.dblclick()
  const edit = page.getByRole('dialog', { name: 'Edit customer / supplier' })
  await expect(edit.getByLabel(/^GSTIN/)).toHaveValue('33ABCDE1234F1Z7')
  await edit.getByLabel(/^City/).fill('Tiruppur')
  await edit.getByRole('button', { name: 'Save' }).click()
  await expect(edit).toBeHidden()
  await expect(row).toContainText('Tiruppur')
})

// The master screens share one form. It once dropped what was typed (new records could not be saved, and edits were
// silently lost), so every plain master is saved from its form, then edited.
const masters = [
  { route: '/masters/categories', singular: 'category', fields: { Name: 'name' } },
  { route: '/masters/brands', singular: 'brand', fields: { Name: 'name' } },
  { route: '/masters/uoms', singular: 'unit of measure', fields: { Code: 'code', Name: 'name', 'GST unit code (UQC)': 'NOS' } },
  { route: '/masters/agents', singular: 'agent', fields: { Name: 'name' } },
  { route: '/masters/salesmen', singular: 'salesman', fields: { Code: 'code', Name: 'name' } },
]

for (const m of masters) {
  test(`${m.route}: a new record is saved from the form and can be edited`, async ({ page }) => {
    const tag = Date.now().toString(36).slice(-6).toUpperCase()
    const name = `E2E ${m.singular} ${tag}`
    await page.goto(m.route)
    await page.getByRole('button', { name: 'New' }).click()
    const form = page.getByRole('dialog', { name: `New ${m.singular}` })
    for (const [label, value] of Object.entries(m.fields))
      await form.getByLabel(label, { exact: true }).fill(value === 'name' ? name : value === 'code' ? `E${tag}` : value)
    await form.getByRole('button', { name: 'Save' }).click()
    await expect(form).toBeHidden()
    await expect(page.getByText(`${m.singular[0].toUpperCase()}${m.singular.slice(1)} saved`).first()).toBeVisible()

    const search = page.getByPlaceholder('Search')
    await search.fill(tag)
    await search.press('Enter')
    await page.getByRole('row', { name: new RegExp(name) }).dblclick()
    const edit = page.getByRole('dialog', { name: `Edit ${m.singular}` })
    await expect(edit.getByLabel('Name', { exact: true })).toHaveValue(name)     // the saved values are shown
    await edit.getByLabel('Name', { exact: true }).fill(`${name} edited`)
    await edit.getByRole('button', { name: 'Save' }).click()
    await expect(edit).toBeHidden()
    await expect(page.getByRole('row', { name: new RegExp(`${name} edited`) })).toBeVisible()
  })
}
