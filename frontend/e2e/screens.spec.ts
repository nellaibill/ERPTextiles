import { readFileSync } from 'node:fs'
import { test, expect } from '@playwright/test'

// Every screen in the sidebar, read from the menu itself so new screens are tested automatically.
const menu = readFileSync(new URL('../src/menu.tsx', import.meta.url), 'utf8')
const routes = [...menu.matchAll(/path: '([^']+)'/g)].map((m) => m[1])
const extra = ['/reports/trial-balance', '/reports/balance-sheet', '/reports/gstr3b', '/reports/stock-summary', '/accounts/ledger']

test('the menu lists the expected screens', () => {
  expect(routes.length).toBeGreaterThan(40)
})

for (const route of [...new Set([...routes, ...extra])]) {
  test(`${route} opens without errors`, async ({ page }) => {
    const problems: string[] = []
    page.on('console', (m) => { if (m.type() === 'error') problems.push(`console: ${m.text().slice(0, 200)}`) })
    page.on('pageerror', (e) => problems.push(`page error: ${e.message}`))
    page.on('response', (r) => { if (r.url().includes('/api/') && r.status() >= 400) problems.push(`${r.status()} ${r.url()}`) })

    await page.goto(route)
    await page.waitForLoadState('networkidle')
    const main = page.locator('main')
    await expect(main).toBeVisible()
    await expect(main.locator('.ant-card-head-title, h1, h2, h3, .ant-result-title').first()).toBeVisible()
    await expect(page.getByText(/something went wrong|unexpected application error/i)).toHaveCount(0)
    expect(problems).toEqual([])
  })
}
