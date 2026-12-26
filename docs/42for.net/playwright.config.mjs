// The browser tests of the recording player (test/browser/): npm run test:browser. Chromium only: the page's other
// ways, such as a browser without WebCodecs, are tried by taking the feature away in a test.
import { defineConfig, devices } from '@playwright/test'

export default defineConfig({
  testDir: 'test/browser',
  outputDir: 'test-results',
  fullyParallel: true,
  forbidOnly: Boolean(process.env.CI),
  reporter: process.env.CI ? [['list'], ['github']] : 'list',
  timeout: 20_000,
  expect: { timeout: 5_000 },
  use: { trace: 'retain-on-failure', actionTimeout: 5_000 },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } }],
})
