import { expect, test } from '@playwright/test'
import {
  appMain,
  appShell,
  configurationPanel,
  expectAccessible,
  goto,
  openApp,
  openTenant,
  settingRow,
  settingsPanel,
  tenantBand,
  tenantLink,
  tenantSwitcher,
} from './support'

// The shell that every application's page is wrapped in (spec 5.5), on the mock: the tenant switcher, the band, the
// updates, what the platform says, the configuration as read, and what it shows when the application sleeps, when a
// value changes and when a tenant takes no work. The application's own part belongs to its own spec.

const rocketSkates = 'exe.acme.crm.rocket-skates'
const tunnelPainting = 'exe.acme.crm.tunnel-painting'
const lairForce = 'exe.globex.crm.talent-acquisition'

/** A change of the mock's stage reaches the page with the next poll: ten seconds at most, three while it is live. */
const afterAPoll = { timeout: 20_000 }

// A test that waits for a poll or two and then asks axe has little left of the default thirty seconds on a busy
// machine.
test.describe.configure({ timeout: 60_000 })

test('an application shows its tenants, the band of the open one, and its own part', async ({ page }) => {
  await openTenant(page, 'crm', { state: 'signed-out', title: 'BoomDesk for Rocket Skates' })

  await expect(tenantSwitcher(page).getByRole('link')).toHaveCount(3)
  await expect(tenantLink(page, rocketSkates)).toHaveAttribute('aria-current', 'true')
  await expect(tenantLink(page, lairForce)).toContainText('Talent Acquisition')
  await expect(tenantLink(page, lairForce)).toContainText('Globex · LairForce CRM')

  await expect(tenantBand(page)).toContainText('Acme Corp · Rocket Skates')
  await expect(tenantBand(page)).toContainText('BoomDesk, version 3.14.0')
  await expect(tenantBand(page).locator('[data-test="tenant-status"]')).toHaveText('Active')
  await expect(tenantBand(page)).toHaveAttribute('data-brand', '#e8412c')
  // Black on scorch-mark red: the color is a fill, and the text on it is the one that contrasts more.
  await expect(tenantBand(page)).toHaveCSS('color', 'rgb(0, 0, 0)')

  await expect(page.locator('[data-test="read-ago"]')).toHaveText(/Read (just now|\d+ s ago)/)
  await expect(appMain(page)).toBeVisible()
  // Nobody signed in: an application takes no token.
  await expect(page.getByRole('banner').getByText('Wile E. Visitor')).toHaveCount(0)
})

test('the tenant is in the address: a click, a reload and the back button all follow it', async ({ page }) => {
  await openTenant(page, 'crm')

  await tenantLink(page, lairForce).click()
  await expect(page).toHaveURL(new RegExp(`/apps/crm\\?tenant=${lairForce}$`))
  await expect(tenantBand(page).getByRole('heading')).toHaveText('LairForce CRM for Talent Acquisition')
  await expect(tenantBand(page)).toHaveAttribute('data-brand', '#7a2bd1')
  await expect(tenantBand(page)).toHaveCSS('color', 'rgb(255, 255, 255)')
  await expect(tenantLink(page, lairForce)).toHaveAttribute('aria-current', 'true')

  await page.reload()
  await expect(tenantBand(page).getByRole('heading')).toHaveText('LairForce CRM for Talent Acquisition')

  await tenantLink(page, tunnelPainting).click()
  await expect(tenantBand(page).getByRole('heading')).toHaveText('BoomDesk for Tunnel Painting R&D')
  await expect(page).toHaveURL(new RegExp(`tenant=${tunnelPainting}$`))

  // Each tenant is an address of its own, so Back returns to the one before.
  await page.goBack()
  await expect(tenantBand(page).getByRole('heading')).toHaveText('LairForce CRM for Talent Acquisition')
  await expect(tenantLink(page, lairForce)).toHaveAttribute('aria-current', 'true')
})

test('a tenant that does not exist falls back to the first one, with a notice', async ({ page }) => {
  await openApp(page, '/apps/crm?tenant=exe.acme.crm.nowhere', 'member')

  const notice = page.locator('[data-test="unknown-tenant"]')
  await expect(notice).toContainText('No tenant "exe.acme.crm.nowhere" here. Showing the first one.')
  await expect(tenantBand(page).getByRole('heading')).toHaveText('BoomDesk for Rocket Skates')

  await notice.getByRole('button', { name: 'Dismiss' }).click()
  await expect(notice).toHaveCount(0)
  await expect(page).toHaveURL(/\/apps\/crm$/)
})

test('what the platform says lists the settings by path, and opens the rest on demand', async ({ page }) => {
  await openTenant(page, 'crm')
  const panel = settingsPanel(page)

  await expect(panel.getByRole('heading', { name: 'What the platform says', level: 3 })).toBeVisible()
  await expect(settingRow(page, 'status').locator('[data-test="value"]')).toHaveText('Active')
  await expect(settingRow(page, 'tickets.prefix').locator('[data-test="value"]')).toHaveText('BOOM')
  await expect(settingRow(page, 'tickets.numberFormat').locator('[data-test="value"]')).toHaveText('BOOM-000000')
  await expect(settingRow(page, 'branding.primaryColor')).toHaveCount(0)

  const all = panel.getByRole('button', { name: 'Show all 21 values' })
  await expect(all).toHaveAttribute('aria-expanded', 'false')
  await all.click()

  await expect(settingRow(page, 'branding.primaryColor').locator('[data-test="value"]')).toHaveText('#E8412C')
  await expect(panel.locator('[data-path]')).toHaveCount(21)
  await expect(panel.getByRole('button', { name: 'Show fewer values' })).toHaveAttribute('aria-expanded', 'true')
})

test('the configuration as read comes on demand, as a document that the keyboard reaches', async ({ page }) => {
  const asked: string[] = []
  page.on('request', (request) => {
    if (request.url().includes('/mock/crm/') && request.url().endsWith('/configuration')) {
      asked.push(new URL(request.url()).pathname)
    }
  })
  await openTenant(page, 'crm')
  const panel = configurationPanel(page)

  await expect(panel.getByRole('heading', { name: 'The configuration as read', level: 3 })).toBeVisible()
  expect(asked).toEqual([])

  const toggle = panel.getByRole('button', { name: 'Show the document' })
  await toggle.focus()
  await page.keyboard.press('Enter')

  const document = panel.getByRole('region', { name: 'The resolved configuration, as JSON' })
  await expect(document).toContainText('"prefix": "BOOM"')
  await expect(panel).toContainText('Version')
  await expect(panel).toContainText('ETag')
  expect(asked).toEqual([`/mock/crm/api/tenants/${rocketSkates}/configuration`])

  // It scrolls inside itself, so it takes the focus.
  await page.keyboard.press('Tab')
  await page.keyboard.press('Tab')
  await expect(document).toBeFocused()

  // The open panel follows the tenant: another tenant, its own document, and never the one of before under its name.
  await tenantLink(page, lairForce).click()
  await expect(tenantBand(page).getByRole('heading')).toHaveText('LairForce CRM for Talent Acquisition')
  await expect(configurationPanel(page).getByRole('region')).toContainText('"prefix": "HIRE"')
  await expect(configurationPanel(page).getByRole('region')).not.toContainText('"prefix": "BOOM"')
  expect(asked).toEqual([
    `/mock/crm/api/tenants/${rocketSkates}/configuration`,
    `/mock/crm/api/tenants/${lairForce}/configuration`,
  ])

  await configurationPanel(page).getByRole('button', { name: 'Hide the document' }).click()
  await expect(configurationPanel(page).getByRole('region')).toHaveCount(0)
})

test('the links to the admin UI lead to the tenant on the stage', async ({ page }) => {
  await openTenant(page, 'crm')
  const links = page.locator('[data-test="tenant-admin-links"]')

  await expect(links.getByRole('link', { name: 'Its annotation' })).toHaveAttribute(
    'href',
    new RegExp(`/mock/admin/fourth-wall/toons-and-tyrants/stage/annotations/${rocketSkates}$`),
  )
  await expect(links.getByRole('link', { name: 'Its configuration, with the composition' })).toHaveAttribute(
    'href',
    new RegExp(`/stage/configurations/${rocketSkates}/effective\\?show=composition$`),
  )
})

test('Pause updates stops the polling with a banner, and Resume starts it again', async ({ page }) => {
  await openTenant(page, 'crm')
  let polls = 0
  page.on('request', (request) => {
    if (request.url().endsWith('/mock/crm/api/tenants')) {
      polls++
    }
  })

  await page.getByRole('button', { name: 'Pause updates' }).click()

  const banner = page.locator('[data-test="global-banner"]')
  await expect(banner).toContainText('Updates are paused')
  await expect(banner).toContainText('The exhibition asks for nothing while paused, so the applications get to sleep.')
  await expect(page.locator('[data-test="read-ago"]')).toContainText('Paused')

  // Longer than a poll takes to come round.
  await page.waitForTimeout(11_000)
  expect(polls).toBe(0)

  await banner.getByRole('button', { name: 'Resume' }).click()
  await expect(banner).not.toContainText('Updates are paused')
  await expect(page.getByRole('button', { name: 'Pause updates' })).toBeVisible()
  await expect.poll(() => polls).toBeGreaterThan(0)
})

test('three quiet minutes pause the updates with a banner, and Resume starts them again', async ({ page }) => {
  // The clock is in the hands of the test from the first script on, so the three minutes take no time.
  await page.clock.install()
  await openTenant(page, 'crm')
  let polls = 0
  page.on('request', (request) => {
    if (request.url().endsWith('/mock/crm/api/tenants')) {
      polls++
    }
  })
  const banner = page.locator('[data-test="global-banner"]')

  await page.clock.fastForward('02:50')
  await expect(page.locator('[data-test="read-ago"]')).not.toContainText('Paused')
  await expect(banner).not.toContainText('The exhibition paused')

  await page.clock.fastForward('00:15')
  await expect(banner).toContainText('The exhibition paused')
  await expect(banner).toContainText(
    'Nothing moved for three minutes, so it stopped asking for updates and lets the applications sleep.',
  )
  await expect(page.locator('[data-test="read-ago"]')).toContainText('Paused')
  await expectAccessible(page)

  // A minute is six polls of an application that is asked.
  polls = 0
  await page.clock.fastForward('01:00')
  await page.waitForTimeout(500)
  expect(polls).toBe(0)

  await banner.getByRole('button', { name: 'Resume' }).click()
  await expect(banner).not.toContainText('The exhibition paused')
  await page.clock.fastForward('00:11')
  await expect.poll(() => polls).toBeGreaterThan(0)
})

test('an application that asks for a breath says so in a banner, and the updates go on after it', async ({ page }) => {
  await openTenant(page, 'crm')
  await page.evaluate(() => window.exhibitionMock!.appLimited('crm', 4))

  const banner = page.locator('[data-test="global-banner"]')
  await expect(banner).toContainText('BoomDesk and LairForce CRM asked for a breath', afterAPoll)
  await expect(banner).toContainText(/That was a lot of requests\. The next update comes in \d+ seconds?\./)
  // What the application said last stays on the page while it waits.
  await expect(tenantBand(page).getByRole('heading')).toHaveText('BoomDesk for Rocket Skates')

  await expect(banner).not.toContainText('asked for a breath', afterAPoll)
  await expect(tenantBand(page).getByRole('heading')).toHaveText('BoomDesk for Rocket Skates')
})

test('an application that sleeps says that it is waking up, and then shows its tenants', async ({ page }) => {
  await openTenant(page, 'crm')
  await page.evaluate(() => window.exhibitionMock!.appAsleep('crm', 5))

  await page.reload()

  await expect(page.getByRole('heading', { name: 'BoomDesk and LairForce CRM is waking up', level: 2 })).toBeVisible()
  await expect(page.getByText('It was asleep, as nobody had asked for it in a while.')).toBeVisible()
  await expect(tenantBand(page).getByRole('heading')).toHaveText('BoomDesk for Rocket Skates', afterAPoll)
})

test('an application whose platform is away says so, and shows its tenants once it is back', async ({ page }) => {
  await openTenant(page, 'crm')
  await page.evaluate(() => window.exhibitionMock!.appDown('crm'))
  await page.reload()

  await expect(
    page.getByRole('heading', { name: 'BoomDesk and LairForce CRM has nothing to show yet', level: 2 }),
  ).toBeVisible()
  await expect(page.getByText('The platform did not answer. The application keeps asking.')).toBeVisible()

  await page.evaluate(() => window.exhibitionMock!.appDown('crm', false))
  await page.getByRole('button', { name: 'Try now' }).click()
  await expect(tenantBand(page).getByRole('heading')).toHaveText('BoomDesk for Rocket Skates')
})

test('a value that changes is marked with its old value, and announced once', async ({ page }) => {
  await openTenant(page, 'crm')
  await expect(settingRow(page, 'tickets.prefix').locator('[data-test="value"]')).toHaveText('BOOM')

  // Another visitor plays kaboom: the prefix of both BoomDesk Departments changes on the stage.
  expect(await page.evaluate(() => window.exhibitionMock!.startRunAsOther('kaboom'))).toBe(true)

  const row = settingRow(page, 'tickets.prefix')
  await expect(row.locator('[data-test="value"]')).toHaveText('KABOOM', afterAPoll)
  await expect(row).toHaveAttribute('data-marked', 'true')
  await expect(row.locator('[data-test="mark"]')).toHaveText('changed, was BOOM')
  await expect(settingRow(page, 'tickets.numberFormat').locator('[data-test="mark"]')).toHaveText(
    'changed, was BOOM-000000',
  )
  // One sentence for the poll, in the polite live region; the time since the last read is not in it.
  const announcer = page.locator('[data-test="change-announcer"]')
  await expect(announcer).toHaveAttribute('aria-live', 'polite')
  await expect(announcer).toHaveText('4 values changed in BoomDesk.')
  await expect(page.getByText('The stage is live: reads the platform every 3 seconds')).toBeVisible()

  // The mark goes after ten seconds; the value stays.
  await expect(row.locator('[data-test="mark"]')).toHaveCount(0, { timeout: 15_000 })
  await expect(row.locator('[data-test="value"]')).toHaveText('KABOOM')
})

test('a tenant that was disabled shows its status in place of its actions', async ({ page }) => {
  await openTenant(page, 'crm')

  await page.evaluate(() => window.exhibitionMock!.startRunAsOther('contract-over'))

  const notice = page.locator('[data-test="tenant-inactive"]')
  await expect(notice).toContainText('This tenant is disabled', afterAPoll)
  await expect(notice).toContainText('BoomDesk takes no work for this Department')
  await expect(tenantBand(page).locator('[data-test="tenant-status"]')).toHaveText('Disabled')
  await expect(tenantLink(page, rocketSkates)).toContainText('(Disabled)')
  // The other Department of the same Application works on.
  await tenantLink(page, tunnelPainting).click()
  await expect(tenantBand(page).locator('[data-test="tenant-status"]')).toHaveText('Active')
  await expect(page.locator('[data-test="tenant-inactive"]')).toHaveCount(0)
})

test('the session of the visitor is one per tab, sent with every call of an application', async ({ page }) => {
  const sessions = new Set<string | undefined>()
  page.on('request', (request) => {
    if (request.url().includes('/mock/crm')) {
      sessions.add(request.headers()['x-exhibition-session'])
    }
  })

  await openTenant(page, 'crm')
  await goto(page, '/apps/crm?tenant=' + lairForce)
  await expect(tenantBand(page).getByRole('heading')).toHaveText('LairForce CRM for Talent Acquisition')

  expect(sessions.size).toBe(1)
  expect([...sessions][0]).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/)
  expect(await page.evaluate(() => sessionStorage.getItem('2s-exhibition:app-session'))).toBe([...sessions][0])
})

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(`${colorScheme}: the shell`, () => {
    test.use({ colorScheme })

    test('has no serious accessibility violations, with everything open', async ({ page }) => {
      await openTenant(page, 'crm')
      await settingsPanel(page)
        .getByRole('button', { name: /^Show all/ })
        .click()
      await configurationPanel(page).getByRole('button', { name: 'Show the document' }).click()
      await expect(configurationPanel(page).getByRole('region')).toBeVisible()

      await expectAccessible(page)
    })

    test('has no serious accessibility violations on the band of every Company', async ({ page }) => {
      for (const [app, title] of [
        ['crm', 'LairForce CRM for Talent Acquisition'],
        ['hr', 'ToonDayHR for Anvil Logistics'],
        ['social', 'ScorpioSlack for Doomsday Device UX'],
        ['cad', 'LooneyCAD for Anvil Logistics'],
      ] as const) {
        await openTenant(page, app, app === 'crm' ? { tenant: lairForce, title } : { title })
        await expect(appShell(page, app)).toBeVisible()
        await expectAccessible(page)
      }
    })

    test('has no serious accessibility violations while it waits, is paused, marks a value and is rebranded', async ({
      page,
    }) => {
      await openTenant(page, 'crm')

      await page.getByRole('button', { name: 'Pause updates' }).click()
      await expect(page.locator('[data-test="global-banner"]')).toContainText('Updates are paused')
      await expectAccessible(page)
      await page.getByRole('button', { name: 'Resume updates' }).click()

      // rebrand-acme turns the band of Acme teal: any brand color must still carry its text.
      await page.evaluate(() => window.exhibitionMock!.startRunAsOther('rebrand-acme'))
      await expect(tenantBand(page)).toHaveAttribute('data-brand', '#0e8a7d', afterAPoll)
      await settingsPanel(page)
        .getByRole('button', { name: /^Show all/ })
        .click()
      await expect(settingRow(page, 'branding.primaryColor').locator('[data-test="mark"]')).toHaveText(
        'changed, was #E8412C',
      )
      await expectAccessible(page)

      await page.evaluate(() => window.exhibitionMock!.appAsleep('crm', 6))
      await page.reload()
      await expect(page.getByRole('heading', { name: /is waking up$/, level: 2 })).toBeVisible()
      await expectAccessible(page)
    })
  })
}
