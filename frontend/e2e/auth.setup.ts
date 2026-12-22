import { test as setup, expect } from '@playwright/test'
import { Api, password, user } from './api'

setup('sign in once for all tests', async ({ page, request }) => {
  await (await Api.signIn(request)).ensureCompany()

  await page.goto('/login')
  await page.getByLabel('Username').fill(user)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()

  const home = page.getByText(/^Welcome, /)
  const forced = page.getByText(/change your password/i)
  await expect(home.or(forced)).toBeVisible()
  expect(await forced.isVisible(), `${user} must change the password first: sign in once by hand, then set E2E_PASSWORD`).toBeFalsy()

  // No print dialogs during the tests.
  await page.evaluate(() => localStorage.setItem('textile-erp-autoprint', 'off'))
  await page.context().storageState({ path: 'e2e/.auth/admin.json' })
})
