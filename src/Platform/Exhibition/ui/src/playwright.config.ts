import { defineConfig, devices } from '@playwright/test'

// The end-to-end suite against the e2e build: MSW answers the 2S API, the Director and the applications in the
// browser, and a fake visitor signs in, so no backend is needed.
//   npm run test:e2e      flows and accessibility, desktop (1440×900) and mobile (390×844)
//   E2E_BASE_URL=http://localhost:5184 npx playwright test test/e2e/crm.spec.ts
//                         one spec against a server that runs already (npm run dev:mock): nothing is built or started
const port = 4184
const ci = !!process.env.CI
// PLAYWRIGHT_CHANNEL=chrome runs the suite in the installed Chrome instead of Playwright's Chromium download.
const channel = process.env.PLAYWRIGHT_CHANNEL || undefined
// The address of a running app in the mock mode. With it the suite builds nothing and starts no server, so several
// people can run their specs at once: the build and the preview all share dist/ and port 4184.
const externalUrl = process.env.E2E_BASE_URL?.replace(/\/+$/, '') || undefined

export default defineConfig({
  testDir: './test/e2e',
  fullyParallel: true,
  forbidOnly: ci,
  retries: ci ? 1 : 0,
  workers: ci ? 2 : undefined,
  reporter: ci ? [['github'], ['html', { open: 'never' }]] : [['list']],
  expect: { timeout: 10_000 },
  use: {
    baseURL: externalUrl ?? `http://localhost:${port}`,
    locale: 'en-US',
    timezoneId: 'Europe/Prague',
    trace: 'retain-on-failure',
    channel,
  },
  projects: [
    {
      name: 'desktop',
      use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 }, channel },
    },
    {
      name: 'mobile',
      use: { ...devices['Pixel 7'], viewport: { width: 390, height: 844 }, channel },
    },
  ],
  webServer: externalUrl
    ? undefined
    : {
        command: `npm run build:e2e && npx vite preview --port ${port} --strictPort`,
        url: `http://localhost:${port}`,
        reuseExistingServer: !ci,
        timeout: 240_000,
      },
})
