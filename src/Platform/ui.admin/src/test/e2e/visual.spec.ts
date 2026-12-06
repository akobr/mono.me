import { expect, test, type Page } from '@playwright/test'
import { deleteAccessPoint, goto, openApp, type MockScenario } from './support'

// Key screens in both themes and both viewports (spec section 18), compared with a 0.2 % tolerance. Fonts render
// differently per platform, so the baselines are made and compared in the Playwright Linux container only:
//   npm run test:visual:docker              compare
//   npm run test:visual:docker -- --update  write new baselines
/** Moves an annotation to Deleted through the mock API, then shows `path` again. */
const deleted = (key: string) => async (page: Page, path: string) => {
  await page.waitForFunction(() => !!navigator.serviceWorker?.controller)
  await page.evaluate(
    (target) => fetch(`/api/v1/acme/billing/default/annotations/${target}`, { method: 'DELETE' }),
    key,
  )
  await goto(page, path)
}

/** Registers the view `empty` in acme/billing through the mock API, then shows `path` again. */
const emptyView = async (page: Page, path: string) => {
  await page.waitForFunction(() => !!navigator.serviceWorker?.controller)
  await page.evaluate(() =>
    fetch('/api/v1/acme/billing/views', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ Name: 'empty' }),
    }),
  )
  await goto(page, path)
}

/** Deletes an organization or a project through the mock API (424-390), then shows `path` again. */
const deletedPoint = (key: string) => async (page: Page, path: string) => {
  await deleteAccessPoint(page, key)
  await goto(page, path)
}

/** Opens the deletion dialog of the organization acme, with what it deletes and the list of its projects. */
const organizationDeletion = async (page: Page) => {
  await page.getByRole('button', { name: 'Delete organization', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'Delete acme?', exact: true })
  await expect(dialog.getByText('It deletes', { exact: true })).toBeVisible()
  await expect(dialog.getByText('Every project of the organization goes with it (2)', { exact: true })).toBeVisible()
}

const screens: {
  name: string
  path: string
  scenario?: MockScenario
  prepare?: (page: Page, path: string) => Promise<void>
}[] = [
  { name: 'organizations', path: '/orgs' },
  { name: 'annotations', path: '/acme/billing/default/annotations' },
  { name: 'annotation-detail', path: '/acme/billing/default/annotations/exe.northwind.invoicing.prod' },
  {
    name: 'annotation-history',
    path: '/acme/billing/default/annotations/exe.northwind.invoicing.prod/history',
  },
  { name: 'configurations', path: '/acme/billing/default/configurations' },
  { name: 'graph-empty', path: '/acme/billing/empty/graph', prepare: emptyView },
  { name: 'deleted', path: '/acme/billing/default/modeling/deleted', prepare: deleted('sbt.contoso') },
  { name: 'template', path: '/acme/billing/default/modeling/templates/exe' },
  { name: 'schemas', path: '/acme/billing/default/modeling/schemas' },
  { name: 'export-import', path: '/acme/billing/default/modeling/export-import' },
  { name: 'members', path: '/acme/billing/members' },
  { name: 'machines', path: '/acme/billing/machines' },
  { name: 'key-values', path: '/acme/billing/default/key-values' },
  { name: 'settings', path: '/acme/billing/settings#secrets' },
  { name: 'monitor', path: '/acme/billing/monitor' },
  { name: 'monitor-audit', path: '/acme/billing/monitor?tab=audit' },
  { name: 'organization-audit', path: '/acme/audit' },
  // The deletion of organizations, projects and views (424-390): the Danger zone at the end of a project's Settings,
  // the settings of an organization with a deleted project in Recently deleted, the deletion dialog of an organization
  // and the page of a deleted project.
  { name: 'settings-danger-zone', path: '/acme/billing/settings#danger-zone' },
  { name: 'organization-settings', path: '/acme/settings', prepare: deletedPoint('acme.shipping') },
  { name: 'organization-deletion', path: '/acme/settings', prepare: organizationDeletion },
  { name: 'deleted-project', path: '/acme/shipping/default/annotations', prepare: deletedPoint('acme.shipping') },
  // The steps of the onboarding wizard (424-267) by their addresses; `onboarding` is its first step.
  { name: 'onboarding', path: '/onboarding', scenario: 'new-user' },
  { name: 'onboarding-residency', path: '/onboarding?step=residency', scenario: 'new-user' },
  { name: 'onboarding-security', path: '/onboarding?step=security', scenario: 'new-user' },
  { name: 'onboarding-exhibition', path: '/onboarding?step=exhibition', scenario: 'new-user' },
  { name: 'onboarding-organization', path: '/onboarding?step=organization', scenario: 'new-user' },
]

const viewports = {
  desktop: { viewport: { width: 1440, height: 900 } },
  mobile: { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true },
} as const

for (const [device, options] of Object.entries(viewports)) {
  for (const colorScheme of ['light', 'dark'] as const) {
    test.describe(`${device} ${colorScheme}`, () => {
      test.use({ ...options, colorScheme, deviceScaleFactor: 1, reducedMotion: 'reduce' })

      for (const screen of screens) {
        test(screen.name, async ({ page }) => {
          // The mock data is relative to "now": a fixed clock keeps dates and expiries stable.
          await page.clock.setFixedTime(new Date('2026-10-10T08:00:00Z'))
          await openApp(page, screen.path, screen.scenario)
          await screen.prepare?.(page, screen.path)
          await page.evaluate(() => document.fonts.ready)
          await expect(page).toHaveScreenshot(`${screen.name}-${device}-${colorScheme}.png`)
        })
      }
    })
  }
}
