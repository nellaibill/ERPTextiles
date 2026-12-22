import { expect, type Page } from '@playwright/test'

/**
 * Opens a counter screen ready for work: picks Counter 1 and opens a shift when asked.
 * Returns the box the cashier types into: the barcode box on /pos, the bill-number box on /pos/returns.
 */
export async function atCounter(page: Page, path: '/pos' | '/pos/returns' = '/pos') {
  await page.goto(path)
  const chooser = page.getByText('Which counter is this?')
  const openShift = page.getByRole('button', { name: 'Open shift' })
  const ready = path === '/pos' ? page.getByPlaceholder('Scan barcode (F2)') : page.getByPlaceholder(/^Scan or type the bill number/)
  await expect(chooser.or(openShift).or(ready)).toBeVisible()
  if (await chooser.isVisible()) {
    await page.locator('.ant-select', { hasText: 'Choose counter' }).click()
    await page.locator('.ant-select-item-option', { hasText: 'Counter 1' }).click()
    await page.getByRole('button', { name: 'Use this counter' }).click()
    await expect(openShift.or(ready)).toBeVisible()
  }
  if (await openShift.isVisible()) {
    await page.getByRole('spinbutton').fill('1000')   // opening cash
    await openShift.click()
  }
  await expect(ready).toBeVisible()
  return ready
}

/** Replaces the print dialog with a counter, so receipts can be checked without a printer. */
export async function countPrints(page: Page) {
  await page.addInitScript(() => {
    const w = window as unknown as { __prints: number; print: () => void }
    w.__prints = 0
    w.print = () => { w.__prints++ }
  })
  return () => page.evaluate(() => (window as unknown as { __prints: number }).__prints)
}
