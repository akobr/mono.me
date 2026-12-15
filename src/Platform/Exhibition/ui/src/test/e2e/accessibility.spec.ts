import { expect, test, type Page } from '@playwright/test'
import {
  answerSignUp,
  arriveWhilePlatformIsDown,
  expectAccessible,
  headerMenu,
  isMobile,
  joinAs,
  joinButton,
  openApp,
  signUpAnswer,
  signUpLine,
  type MockState,
} from './support'

// Accessibility of every screen (spec 5.7): no serious or critical axe violations (WCAG 2.1 AA), in the light and
// the dark theme, on a desktop and on a phone. The table is every screen as a visitor first meets it; the tests
// under it are the screens that something has to happen for. Each application and the player have more of these in
// their own specs: every action, every mark, and the brand color of rebrand-acme.
const screens: [name: string, path: string, state: MockState, visible: string][] = [
  ['the welcome step', '/', 'signed-out', 'Welcome to the exhibition'],
  ['the account step of a visitor', '/?step=account', 'signed-out', 'Create an account'],
  ['the account step of a signed-in person', '/?step=account', 'signed-in', 'You are signed in as Wile E. Visitor.'],
  ['the exhibition step of a visitor', '/?step=exhibition', 'signed-out', 'Joining needs an account.'],
  ['the exhibition step with the offer', '/?step=exhibition', 'signed-in', 'Join the exhibition'],
  ['the exhibition step of a member', '/?step=exhibition', 'member', 'You are in'],
  ['the exhibition step of a closed exhibition', '/?step=exhibition', 'closed', 'The exhibition is closed for now'],
  ['the applications step', '/?step=apps', 'signed-out', 'Meet the applications'],
  ['the scenarios step', '/?step=scenarios', 'signed-out', 'Change a value, see what happens'],
  ['the applications', '/apps', 'signed-out', 'The applications'],
  ['the CAD application', '/apps/cad', 'member', 'LooneyCAD for Anvil Logistics'],
  ['the CRM application', '/apps/crm', 'member', 'BoomDesk for Rocket Skates'],
  ['the HR application', '/apps/hr', 'member', 'ToonDayHR for Anvil Logistics'],
  ['the social application', '/apps/social', 'member', 'ScorpioSlack for Doomsday Device UX'],
  ['an application that does not exist', '/apps/director', 'signed-out', 'No such application'],
  ['the scenarios', '/scenarios', 'signed-out', 'The scenarios'],
  ['a scenario', '/scenarios/kaboom', 'member', 'Rename the tickets'],
  ['a scenario that does not exist', '/scenarios/no-such-scenario', 'member', 'No such scenario'],
  ['the page that is not found', '/nowhere/at/all', 'signed-out', 'Page not found'],
]

/** A change of the mock's stage reaches the page with the next poll: ten seconds at most, three while it is live. */
const afterAPoll = { timeout: 20_000 }

const player = (page: Page) => page.locator('[data-test="scenario-stage"]')
const start = (page: Page) => page.locator('[data-test="start"]')

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(colorScheme, () => {
    test.use({ colorScheme })

    for (const [name, path, state, visible] of screens) {
      test(`${name} has no serious accessibility violations`, async ({ page }) => {
        await openApp(page, path, state)
        await expect(page.getByText(visible, { exact: true }).first()).toBeVisible()
        await expectAccessible(page)
      })
    }

    test('a scenario has no serious accessibility violations while its run is applied', async ({ page }, testInfo) => {
      test.setTimeout(60_000)
      await openApp(page, '/scenarios/kaboom', 'member')
      await expect(start(page)).toBeEnabled()
      await start(page).click()

      // Start opens the effect on a phone; a desktop shows it beside the script.
      await expect(player(page)).toHaveAttribute('data-phase', 'applied')
      await expect(page.locator('[data-test="tenant-effect"][data-mark="noticed"]')).toHaveCount(2, afterAPoll)
      await expectAccessible(page)

      if (isMobile(testInfo)) {
        await page.getByRole('tab', { name: 'The script' }).click()
      }
      await expect(page.locator('[data-test="scenario-step"] [data-test="step-mark"]')).toHaveText('Done')
      await expectAccessible(page)
    })

    test('the last step of the wizard has no serious accessibility violations while its scenario plays', async ({
      page,
    }) => {
      test.setTimeout(60_000)
      await openApp(page, '/?step=scenarios', 'member')
      await expect(start(page)).toBeEnabled()
      await start(page).click()

      await expect(player(page)).toHaveAttribute('data-phase', 'applied')
      await expect(page.locator('[data-test="tenant-effect"][data-mark="noticed"]')).toHaveCount(2, afterAPoll)
      await expectAccessible(page)
    })

    test('a busy stage has no serious accessibility violations, in the catalog and in the player', async ({ page }) => {
      test.setTimeout(60_000)
      await openApp(page, '/scenarios', 'member')
      await expect(page.locator('[data-test="stage-now"]')).toHaveAttribute('data-state', 'Free')
      await page.evaluate(() => window.exhibitionMock!.startRunAsOther('more-leave'))
      await expect(page.locator('[data-test="stage-now"]')).toHaveAttribute('data-state', 'Busy', afterAPoll)
      await expectAccessible(page)

      // Another scenario's player: Start is closed, and says why.
      await page.locator('[data-test="scenario-card"][data-scenario="kaboom"]').getByRole('link').first().click()
      await expect(player(page)).toHaveAttribute('data-phase', 'busy', afterAPoll)
      await expect(page.locator('[data-test="start-hint"]')).toHaveText('Start opens when the stage is free.')
      await expectAccessible(page)
    })

    test('an application that asked for a breath has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/apps/social', 'member')
      await expect(page.getByText('ScorpioSlack for Doomsday Device UX', { exact: true }).first()).toBeVisible()
      await page.evaluate(() => window.exhibitionMock!.appLimited('social', 30))

      await expect(page.locator('[data-test="global-banner"]')).toContainText('asked for a breath', afterAPoll)
      await expectAccessible(page)
    })

    // Axe looks at a page at rest. These two states of a control are set in the theme (vite.config.ts, main.css) and
    // show only in a browser with the built stylesheet.
    test('a solid button shows the focus of a keyboard and the pointer on it, and stays readable', async ({
      page,
    }, testInfo) => {
      await openApp(page, '/')
      const next = page.getByRole('button', { name: 'Next', exact: true })
      const look = (property: 'backgroundColor' | 'outlineColor' | 'outlineStyle' | 'outlineOffset') =>
        next.evaluate((element, name) => getComputedStyle(element)[name], property)
      const fill = await look('backgroundColor')

      for (let stop = 0; stop < 40 && !(await next.evaluate((element) => element === document.activeElement)); stop++) {
        await page.keyboard.press('Tab')
      }
      await expect(next).toBeFocused()
      // The ring has the accent at full strength, which is the fill of this button, with a gap between the two.
      await expect.poll(() => look('outlineColor')).toBe(fill)
      expect(await look('outlineStyle')).toBe('solid')
      expect(await look('outlineOffset')).toBe('2px')

      // A phone has no pointer that rests on a button.
      if (isMobile(testInfo)) {
        return
      }
      await next.hover()
      await expect.poll(() => look('backgroundColor')).not.toBe(fill)
      await expectAccessible(page)
    })

    // The links of the header draw their ring on a pseudo-element (Nuxt UI's navigation menu), at a quarter of the
    // accent by default: about 1.5:1 against the page. main.css gives it the accent at full strength.
    test('a link of the header shows the focus of a keyboard at full strength', async ({ page }, testInfo) => {
      await openApp(page, '/apps')
      const menu = await headerMenu(page, testInfo)
      const link = menu.getByRole('link', { name: 'Scenarios' })

      for (let stop = 0; stop < 40 && !(await link.evaluate((element) => element === document.activeElement)); stop++) {
        await page.keyboard.press('Tab')
      }
      await expect(link).toBeFocused()

      // The accent as the browser writes a color, read from an element that has it.
      const accent = await page.evaluate(() => {
        const probe = document.createElement('span')
        probe.style.color = 'var(--ui-primary)'
        document.body.append(probe)
        const color = getComputedStyle(probe).color
        probe.remove()
        return color
      })
      const ring = () =>
        link.evaluate((element) => {
          const style = getComputedStyle(element, '::before')
          return `${style.outlineStyle} ${style.outlineColor}`
        })
      await expect.poll(ring).toBe(`solid ${accent}`)
    })

    test('a failed join has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/?step=exhibition', 'signed-in')
      await page.evaluate(() => window.exhibitionMock!.failNextJoin(409))
      await joinAs(page)
      await expect(page.getByRole('button', { name: 'Try again' })).toBeVisible()
      await expectAccessible(page)
    })

    // The table above has the question as a person first meets it; these are its other states.
    test('the question of the exhibition step has no serious accessibility violations with its two errors', async ({
      page,
    }) => {
      await openApp(page, '/?step=exhibition', 'signed-in')
      await joinButton(page).click()
      await expect(page.getByText('Choose how you sign up.')).toBeVisible()
      await expect(page.getByText('Confirm that you are at least 18.')).toBeVisible()
      await expectAccessible(page)
    })

    for (const as of ['As a business', 'As a private person'] as const) {
      test(`the question answered ${as.toLowerCase()} has no serious accessibility violations`, async ({ page }) => {
        await openApp(page, '/?step=exhibition', 'signed-in')
        await answerSignUp(page, as)
        await expect(signUpAnswer(page, as)).toBeChecked()
        await expect(signUpLine(page)).toContainText(
          as === 'As a business' ? 'Data Processing Agreement' : 'Privacy Policy',
        )
        await expectAccessible(page)
      })
    }

    test('agreements that changed have no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/?step=exhibition', 'signed-in')
      await page.evaluate(() => window.exhibitionMock!.changeAgreements())
      await joinAs(page)
      await expect(page.locator('[data-test="agreements-changed"]')).toBeVisible()
      await expectAccessible(page)
    })

    test('a failed sign-in has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/?step=account&error=The%20sign-in%20was%20cancelled.')
      await expect(page.getByRole('alert').filter({ hasText: 'The sign-in did not complete' })).toBeVisible()
      await expectAccessible(page)
    })

    test('an unavailable sign-in has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/?step=account')
      await arriveWhilePlatformIsDown(page)
      await expect(page.getByRole('alert').filter({ hasText: 'Sign-in is not available right now' })).toBeVisible()
      await expectAccessible(page)
    })

    test('the menu of a phone has no serious accessibility violations', async ({ page }, testInfo) => {
      test.skip(!isMobile(testInfo), 'The header shows its links itself on a desktop.')
      await openApp(page, '/apps', 'member')
      const menu = await headerMenu(page, testInfo)
      await expect(menu.getByRole('button', { name: 'Sign out' })).toBeVisible()
      await expectAccessible(page)
    })
  })
}
