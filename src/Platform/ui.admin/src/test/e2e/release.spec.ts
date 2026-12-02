import { expect, test, type Page } from '@playwright/test'
import { expectAccessible, isMobile, openApp } from './support'

// The version of the admin UI, its release notes and the notice of a newer build (424-367).

declare global {
  interface Window {
    /** The next index.html the page fetches is that of a newer build, as after a deployment. */
    deployNewerBuild?: boolean
    /** The index.html answers the page has read. */
    indexChecks?: number
  }
}

const annotations = '/acme/billing/default/annotations'
/** The version of a newer build; never the running one. */
const newerVersion = '99.0.0'

/**
 * Answers the app's requests through the page's fetch: page.route does not see the requests that the mock's service
 * worker passes through. /app-config.json names the environment; /index.html is that of a newer build on request.
 */
async function serve(page: Page, options: { environmentName?: string } = {}) {
  await page.addInitScript(
    ({ environmentName, newer }) => {
      const send = window.fetch
      window.fetch = async (...request) => {
        const [input] = request
        const url = new URL(input instanceof Request ? input.url : String(input), location.href)
        if (environmentName && url.pathname === '/app-config.json') {
          return new Response(JSON.stringify({ environmentName }), { headers: { 'Content-Type': 'application/json' } })
        }
        if (url.pathname === '/index.html') {
          const response = await send(...request)
          const html = await response.text()
          const answer = window.deployNewerBuild
            ? html
                .replace(/\/assets\/index-[\w-]+\.js/, '/assets/index-Newer123.js')
                .replace(/(<meta name="2s-admin-version" content=")[^"]*/, `$1${newer}`)
            : html
          window.indexChecks = (window.indexChecks ?? 0) + 1
          return new Response(answer, { headers: { 'Content-Type': response.headers.get('Content-Type') ?? '' } })
        }
        return send(...request)
      }
    },
    { environmentName: options.environmentName, newer: newerVersion },
  )
}

/** The version of the running build, from its index.html. */
async function runningVersion(page: Page): Promise<string> {
  const version = await page.locator('meta[name="2s-admin-version"]').getAttribute('content')
  expect(version).toMatch(/^\d+\.\d+\.\d+/)
  return version!
}

/** Reload to update in the command palette, looked up by "reload". */
async function paletteReload(page: Page) {
  await page.getByRole('button', { name: 'Search…' }).click()
  await page.getByPlaceholder('Search annotations, pages, projects and actions…').fill('reload')
  return page.getByRole('option', { name: /Reload to update/ })
}

async function expectReleaseNotes(page: Page, version: string) {
  const dialog = page.getByRole('dialog', { name: `What's new in ${version}` })
  await expect(dialog).toBeVisible()
  await expect(dialog.getByText(/^Released on /)).toBeVisible()
  await expect(dialog.getByRole('listitem').first()).toBeVisible()
  const link = dialog.getByRole('link', { name: 'All release notes' })
  await expect(link).toHaveAttribute('href', 'https://42for.net/platform/release-notes')
  await expect(link).toHaveAttribute('target', '_blank')
  return dialog
}

test('shows the version instead of the environment in production, and it opens what is new', async ({
  page,
}, testInfo) => {
  test.skip(isMobile(testInfo), 'A phone has no docked sidebar')
  await serve(page, { environmentName: 'production' })
  await openApp(page, annotations)
  const version = await runningVersion(page)

  const button = page.getByRole('button', { name: `v${version}, what's new` })
  await expect(button).toHaveText(`v${version}`)
  await expect(page.getByText('production', { exact: true })).toHaveCount(0)

  await button.click()
  const dialog = await expectReleaseNotes(page, version)
  await expectAccessible(page)

  await page.keyboard.press('Escape')
  await expect(dialog).toBeHidden()
})

test('shows the version as an icon in the icon rail of production', async ({ page }, testInfo) => {
  test.skip(isMobile(testInfo), 'A phone has no docked sidebar')
  await page.setViewportSize({ width: 1100, height: 900 })
  await serve(page, { environmentName: 'production' })
  await openApp(page, annotations)
  const version = await runningVersion(page)
  await expect(page.getByRole('button', { name: 'Expand sidebar', exact: true })).toBeVisible()

  await page.getByRole('button', { name: `Version ${version}, what's new` }).click()
  await expectReleaseNotes(page, version)
})

test('shows the version at the bottom of the navigation of a phone in production', async ({ page }, testInfo) => {
  test.skip(!isMobile(testInfo), 'The navigation of a phone')
  await serve(page, { environmentName: 'production' })
  await openApp(page, annotations)
  const version = await runningVersion(page)

  await page.getByRole('button', { name: 'Open navigation' }).click()
  await page
    .getByRole('dialog')
    .getByRole('button', { name: `v${version}, what's new` })
    .click()
  await expectReleaseNotes(page, version)
})

test('keeps the name of another environment, and opens what is new from the palette and the user menu', async ({
  page,
}, testInfo) => {
  await openApp(page, annotations)
  const version = await runningVersion(page)

  if (!isMobile(testInfo)) {
    await expect(page.getByText('mock', { exact: true })).toBeVisible()
  }
  await expect(page.getByRole('button', { name: `v${version}, what's new` })).toHaveCount(0)

  await page.getByRole('button', { name: 'Search…' }).click()
  // "version" finds it as well as "release notes".
  await page.getByPlaceholder('Search annotations, pages, projects and actions…').fill('version')
  await expect(page.getByRole('option', { name: /What's new/ })).toBeVisible()
  await page.getByPlaceholder('Search annotations, pages, projects and actions…').fill('release notes')
  await page.getByRole('option', { name: /What's new/ }).click()
  let dialog = await expectReleaseNotes(page, version)
  await page.keyboard.press('Escape')
  await expect(dialog).toBeHidden()

  await page.getByRole('button', { name: /^User menu for/ }).click()
  await page.getByRole('menuitem', { name: "What's new" }).click()
  dialog = await expectReleaseNotes(page, version)
})

// Reload of the notice, or Reload to update of the command palette (which Escape would not do: it closes the notice).
for (const via of ['notice', 'command palette'] as const) {
  test(`tells an open tab that a newer build is deployed, and Reload of the ${via} loads it`, async ({
    page,
  }, testInfo) => {
    await page.clock.install()
    await serve(page, { environmentName: 'production' })
    await openApp(page, annotations)

    // exact: the toaster's live region repeats the title and the description in one text.
    const notice = page.getByText('A new version of 2S Admin is available', { exact: true })
    const footerReload = page.getByRole('button', { name: 'Reload to update' })
    // The shell has mounted, and with it the checks of App.vue.
    await expect(page.getByRole('button', { name: 'Search…' })).toBeVisible()

    // Nothing at the start, nor at a check of the same build, the real index.html of the e2e build.
    await page.clock.fastForward('05:00')
    await expect.poll(() => page.evaluate(() => window.indexChecks)).toBe(1)
    await expect(notice).toHaveCount(0)
    await expect(footerReload).toHaveCount(0)
    if (via === 'command palette') {
      await expect(await paletteReload(page)).toHaveCount(0)
      await page.keyboard.press('Escape')
    }

    await page.evaluate(() => (window.deployNewerBuild = true))
    await page.clock.fastForward('05:00')
    await expect(notice).toBeVisible()
    await expect(page.getByText(`Reload to update to ${newerVersion}.`, { exact: true })).toBeVisible()
    if (!isMobile(testInfo)) {
      await expect(footerReload).toBeVisible()
    }

    // The newer build loads with the reload: the page of the next start has no notice.
    const reload =
      via === 'notice' ? page.getByRole('button', { name: 'Reload', exact: true }) : await paletteReload(page)
    await Promise.all([page.waitForEvent('load'), reload.click()])
    await page.waitForLoadState('networkidle')
    await expect(page.getByRole('button', { name: 'Search…' })).toBeVisible()
    await expect(notice).toHaveCount(0)
    await expect(footerReload).toHaveCount(0)
  })
}
