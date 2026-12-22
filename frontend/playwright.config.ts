import { defineConfig } from '@playwright/test'

/**
 * Browser tests. They drive the Microsoft Edge installed on Windows (no browser download) against a running app:
 * the API on its test database, and the web app (started here if it is not already running).
 * The tests create items, parties and bills, so run them only against a development or test database.
 *
 *   npm run e2e                      # http://localhost:5173, user admin / Admin@123
 *   $env:E2E_BASE_URL = "http://localhost:5080"; npm run e2e      # a packaged build instead
 *   $env:E2E_USER / $env:E2E_PASSWORD                             # other test credentials
 */
const baseURL = process.env.E2E_BASE_URL ?? 'http://localhost:5173'

export default defineConfig({
  testDir: './e2e',
  timeout: 60_000,
  expect: { timeout: 10_000 },
  // One worker: the tests share the counter, its shift and the database.
  workers: 1,
  fullyParallel: false,
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'playwright-report' }]],
  use: {
    baseURL,
    channel: 'msedge',
    headless: true,
    viewport: { width: 1366, height: 768 },
    locale: 'en-IN',
    timezoneId: 'Asia/Kolkata',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [
    { name: 'setup', testMatch: /auth\.setup\.ts/ },
    { name: 'edge', testMatch: /\.spec\.ts/, dependencies: ['setup'], use: { storageState: 'e2e/.auth/admin.json' } },
  ],
  webServer: process.env.E2E_BASE_URL ? undefined : {
    command: 'npm run dev', url: baseURL, reuseExistingServer: true, timeout: 60_000,
  },
})
