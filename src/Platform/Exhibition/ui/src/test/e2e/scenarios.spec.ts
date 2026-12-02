import { expect, test, type Page, type TestInfo } from '@playwright/test'
import { expectAccessible, isMobile, nextTo, openApp, stepHeading } from './support'

// The catalog of scenarios and the scenario player (spec 5.6) on the mock: a run from Start to Put it back with its
// marks, a step that the platform refuses on purpose, a stage that is busy with another visitor's run, the wizard's
// last step, the two tabs of a phone, and axe on all of it.
//
// The mock Director works a run out from the clock (0.6 s per step), and the mock applications read every three
// seconds while the stage is live. So a change shows after one poll or two; the hold is set long or short per test.

const rocketSkates = 'exe.acme.crm.rocket-skates'
const tunnelPainting = 'exe.acme.crm.tunnel-painting'
const lairForce = 'exe.globex.crm.talent-acquisition'

/** A change of the stage reaches the page with the next poll of the stage and of the application. */
const afterAPoll = { timeout: 20_000 }

test.describe.configure({ timeout: 60_000 })

const player = (page: Page) => page.locator('[data-test="scenario-stage"]')
const status = (page: Page) => page.locator('[data-test="stage-status"]')
const start = (page: Page) => page.locator('[data-test="start"]')
const putBack = (page: Page) => page.locator('[data-test="put-back"]')
const step = (page: Page, id: string) => page.locator(`[data-test="scenario-step"][data-step="${id}"]`)
const card = (page: Page, tenant: string) => page.locator(`[data-test="tenant-effect"][data-tenant="${tenant}"]`)
const cards = (page: Page) => page.locator('[data-test="tenant-effect"]')
const tab = (page: Page, name: 'The script' | 'The effect') => page.getByRole('tab', { name })

/** The script and the effect stand side by side on a desktop; a phone shows one of them, behind its tab. */
async function show(page: Page, testInfo: TestInfo, part: 'The script' | 'The effect'): Promise<void> {
  if (isMobile(testInfo)) {
    await tab(page, part).click()
    await expect(tab(page, part)).toHaveAttribute('aria-selected', 'true')
  }
}

/** Opens the player of a scenario and waits until its applications answered. */
async function openScenario(page: Page, id: string, state: Parameters<typeof openApp>[2] = 'member'): Promise<void> {
  await openApp(page, `/scenarios/${id}`, state)
  await expect(player(page)).toHaveAttribute('data-scenario', id)
  await expect(status(page)).toBeVisible()
}

test('the catalog shows the ten scenarios with the stage, and each leads to its player', async ({ page }) => {
  await openApp(page, '/scenarios')

  const catalog = page.locator('[data-test="scenario-catalog"]')
  await expect(catalog.locator('[data-test="stage-now"]')).toHaveAttribute('data-state', 'Free')
  await expect(catalog.getByRole('heading', { name: 'The stage is free', level: 2 })).toBeVisible()

  const entries = catalog.getByRole('list', { name: 'Scenarios' }).getByRole('listitem')
  await expect(entries).toHaveCount(10)
  await expect(entries.first().getByRole('heading', { level: 2 })).toHaveText('Rename the tickets')
  await expect(entries.first().locator('[data-test="scenario-level"]')).toHaveText('Application')
  await expect(entries.first()).toContainText('BOOM is fine. KABOOM is better.')
  await expect(entries.first().locator('[data-test="touches"]')).toContainText('BoomDesk and LairForce CRM')
  await expect(entries.last().getByRole('heading', { level: 2 })).toHaveText('Rebrand Acme Corp')
  await expect(catalog.getByRole('heading', { name: 'The levels', level: 2 })).toBeVisible()

  await catalog.getByRole('link', { name: 'Turn gravity on' }).click()

  await expect(page).toHaveURL(/\/scenarios\/gravity-on$/)
  await expect(player(page).getByRole('heading', { name: 'Turn gravity on', level: 2 })).toBeVisible()
  await expect(step(page, 'gravity').locator('[data-test="call-method"]').first()).toHaveText('PATCH')
})

test('the catalog says what is on stage, and whose run it is', async ({ page }) => {
  await openApp(page, '/scenarios')
  const now = page.locator('[data-test="stage-now"]')
  await expect(now).toHaveAttribute('data-state', 'Free')

  expect(await page.evaluate(() => window.exhibitionMock!.startRunAsOther('gif-freeze'))).toBe(true)

  await expect(now).toHaveAttribute('data-state', 'Busy', afterAPoll)
  await expect(now.getByRole('heading', { level: 2 })).toHaveText('On stage now: Freeze the GIFs')
  await expect(now).toContainText("Another visitor's run.")
  await expect(now).toContainText(/It goes back in \d+ s\./)
  await expect(page.locator('[data-test="scenario-card"][data-scenario="gif-freeze"]')).toContainText('On stage')

  await now.getByRole('link', { name: 'Watch it' }).click()
  await expect(page).toHaveURL(/\/scenarios\/gif-freeze$/)
  await expect(status(page)).toContainText('Another visitor started this scenario.')
})

test('Start sends a visitor without an account to the wizard, which brings them back', async ({ page }) => {
  await openScenario(page, 'kaboom', 'signed-out')

  // The script and the effect are there for everyone; only the start asks for an account.
  await expect(step(page, 'prefix')).toContainText('Change the prefix on the Application')
  await expect(page.locator('[data-test="start-hint"]')).toHaveText(
    'Starting needs an account. Start takes you to step 2 of the wizard, and back here once you are in.',
  )
  await start(page).click()

  await expect(page).toHaveURL(/\/\?step=account&then=\/scenarios\/kaboom$/)
  await expect(stepHeading(page, 'Get an account')).toBeVisible()
  await expect(page.getByText('Once you are in, you go back to where you were.')).toBeVisible()

  await page.getByRole('button', { name: 'I have one' }).click()
  await expect(page.getByText('You are signed in as Wile E. Visitor.')).toBeVisible()
  // Back from the sign-in there is nothing left to do on this step: it points to the join.
  await expect(page.getByText('Next: join the exhibition. Then you go back to where you were.')).toBeVisible()
  await nextTo(page, 'Join the exhibition')
  await page.getByRole('button', { name: 'Join the exhibition' }).click()

  // Back at the scenario, and now Start starts.
  await expect(page).toHaveURL(/\/scenarios\/kaboom$/)
  await expect(player(page).getByRole('heading', { name: 'Rename the tickets', level: 2 })).toBeVisible()
  await expect(page.locator('[data-test="start-hint"]')).toHaveCount(0)
  await expect(start(page)).toBeEnabled()
  await start(page).click()
  await expect(player(page)).toHaveAttribute('data-phase', /applying|applied/)
})

test('Start sends a visitor who is signed in to the join, not to the sign-in, and the join brings them back', async ({
  page,
}) => {
  await openScenario(page, 'kaboom', 'signed-in')

  // The header shows their name: the page does not tell them that they need an account.
  await expect(page.locator('[data-test="start-hint"]')).toHaveText(
    'Starting needs you in the exhibition. Start takes you to step 3 of the wizard, and back here once you are in.',
  )
  await start(page).click()

  await expect(page).toHaveURL(/\/\?step=exhibition&then=\/scenarios\/kaboom$/)
  await expect(stepHeading(page, 'Join the exhibition')).toBeVisible()
  await page.getByRole('button', { name: 'Join the exhibition' }).click()

  await expect(page).toHaveURL(/\/scenarios\/kaboom$/)
  await expect(page.locator('[data-test="start-hint"]')).toHaveCount(0)
  await expect(start(page)).toBeEnabled()
  await start(page).click()
  await expect(player(page)).toHaveAttribute('data-phase', /applying|applied/)
})

test('a member plays kaboom: Start, the applied marks, Put it back, the restored marks', async ({ page }, testInfo) => {
  await openScenario(page, 'kaboom')

  await expect(status(page)).toContainText('The stage is free')
  await show(page, testInfo, 'The effect')
  await expect(cards(page)).toHaveCount(3)
  await expect(card(page, rocketSkates)).toHaveAttribute('data-mark', 'idle')
  await expect(card(page, lairForce)).toHaveAttribute('data-mark', 'untouched')
  await show(page, testInfo, 'The script')

  await expect(start(page)).toBeEnabled()
  await start(page).click()

  // Start opens the effect on a phone; on a desktop it stands beside the script anyway.
  if (isMobile(testInfo)) {
    await expect(tab(page, 'The effect')).toHaveAttribute('aria-selected', 'true')
  }
  await expect(player(page)).toHaveAttribute('data-phase', 'applied')
  await expect(status(page)).toContainText('Applied')
  await expect(page.locator('[data-test="hold-countdown"]')).toHaveText(/It goes back in (\d+ min )?\d+ s\./)
  await expect(start(page)).toBeDisabled()

  // The applications read the platform themselves: the marks come from what they show.
  await expect(card(page, rocketSkates)).toHaveAttribute('data-mark', 'noticed', afterAPoll)
  await expect(card(page, tunnelPainting)).toHaveAttribute('data-mark', 'noticed')
  await expect(card(page, lairForce)).toHaveAttribute('data-mark', 'untouched')
  await expect(card(page, rocketSkates).locator('[data-test="effect-mark"]')).toHaveText(/^Noticed( after \d+ s)?$/)
  const prefix = card(page, rocketSkates).locator('[data-path="tickets.prefix"]')
  await expect(prefix.locator('[data-test="value"]')).toHaveText('KABOOM')
  await expect(prefix.locator('[data-test="was"]')).toHaveText('changed, was BOOM')
  await expect(card(page, lairForce).locator('[data-path="tickets.prefix"] [data-test="value"]')).toHaveText('HIRE')
  await expect(page.locator('[data-test="changed-count"]')).toHaveText(isMobile(testInfo) ? '4' : '4 values changed')

  // What was sent, and what came back.
  await show(page, testInfo, 'The script')
  await expect(step(page, 'prefix').locator('[data-test="step-mark"]')).toHaveText('Done')
  await expect(step(page, 'prefix').locator('[data-test="step-answer"]')).toContainText('Status 200')
  await expect(step(page, 'prefix').locator('[data-test="step-answer"]')).toContainText('New version 2')

  await putBack(page).click()

  await show(page, testInfo, 'The effect')
  await expect(card(page, rocketSkates)).toHaveAttribute('data-mark', 'restored', afterAPoll)
  await expect(card(page, tunnelPainting)).toHaveAttribute('data-mark', 'restored')
  await expect(card(page, rocketSkates).locator('[data-path="tickets.prefix"] [data-test="value"]')).toHaveText('BOOM')
  await expect(player(page)).toHaveAttribute('data-phase', 'restored')
  await expect(status(page)).toContainText('Back at the baseline')
  await expect(status(page)).toContainText('Nothing was deployed and nothing restarted.')
  await expect(putBack(page)).toHaveCount(0)
  await expect(start(page)).toHaveText('Start again')
  await expect(start(page)).toBeEnabled()
  await expect(page.locator('[data-test="next-after"]')).toHaveAttribute('href', '/scenarios/slow-skates')
})

test('a run goes back by itself when its hold is over, and a reload during the hold changes nothing', async ({
  page,
}, testInfo) => {
  await openScenario(page, 'kaboom')
  await page.evaluate(() => window.exhibitionMock!.setHold(14))
  await expect(start(page)).toBeEnabled()
  await start(page).click()
  await show(page, testInfo, 'The effect')
  await expect(card(page, rocketSkates)).toHaveAttribute('data-mark', 'noticed', afterAPoll)

  // The marks come from the tenants and the run, not from having seen the change.
  await page.reload()
  await expect(player(page)).toHaveAttribute('data-phase', 'applied')
  await show(page, testInfo, 'The effect')
  await expect(card(page, rocketSkates)).toHaveAttribute('data-mark', 'noticed')
  await expect(card(page, rocketSkates).locator('[data-test="was"]').first()).toHaveText('changed, was BOOM')
  // The run is still this tab's own.
  await expect(putBack(page)).toBeEnabled()

  await expect(player(page)).toHaveAttribute('data-phase', 'restored', afterAPoll)
  await expect(card(page, rocketSkates)).toHaveAttribute('data-mark', 'restored', afterAPoll)
})

test('the step that the platform refuses is shown as planned, not as a failure', async ({ page }, testInfo) => {
  await openScenario(page, 'nine-lives')

  await expect(step(page, 'ten-lives').locator('[data-test="step-planned"]')).toHaveText('Meant to be refused')
  await expect(step(page, 'ten-lives')).toContainText('Nothing to put back')
  await expect(start(page)).toBeEnabled()
  await start(page).click()
  await show(page, testInfo, 'The script')

  const ten = step(page, 'ten-lives')
  await expect(ten).toHaveAttribute('data-mark', 'refused')
  await expect(ten.locator('[data-test="step-mark"]')).toHaveText('Refused, as planned')
  await expect(ten.locator('[data-test="step-refusal"]')).toContainText('The platform answered 409')
  await expect(ten.locator('[data-test="step-refusal"]')).toContainText(
    '#/hr.survivalTracking.livesPerEmployee: NumberTooBig',
  )
  await expect(ten.locator('[data-test="step-refusal"]')).toContainText('That is the point of this step')

  // The run goes on: the second step is accepted, and nothing here is an error.
  await expect(step(page, 'three-lives').locator('[data-test="step-mark"]')).toHaveText('Done')
  await expect(player(page)).toHaveAttribute('data-phase', 'applied')
  await expect(page.locator('[data-test="scenario-step"][data-mark="failed"]')).toHaveCount(0)
  await expect(page.locator('[data-test="player-problem"]')).toHaveCount(0)
  await expectAccessible(page)

  await show(page, testInfo, 'The effect')
  await expect(card(page, 'exe.acme.hr.anvil-logistics')).toHaveAttribute('data-mark', 'noticed', afterAPoll)
  await expect(
    card(page, 'exe.acme.hr.anvil-logistics').locator('[data-path="survival.livesPerEmployee"] [data-test="value"]'),
  ).toHaveText('3')
  await expect(card(page, 'exe.globex.hr.talent-acquisition')).toHaveAttribute('data-mark', 'untouched')
})

test('a busy stage says what plays, and its effect can be watched on its own page', async ({ page }, testInfo) => {
  await openScenario(page, 'kaboom')
  await expect(start(page)).toBeEnabled()

  expect(await page.evaluate(() => window.exhibitionMock!.startRunAsOther('gravity-on'))).toBe(true)

  await expect(player(page)).toHaveAttribute('data-phase', 'busy', afterAPoll)
  await expect(status(page)).toContainText('On stage now: Turn gravity on')
  await expect(status(page)).toContainText("Another visitor's run.")
  await expect(status(page)).toContainText(/It goes back in \d+ s\./)
  await expect(start(page)).toBeDisabled()
  await expect(page.locator('[data-test="start-hint"]')).toHaveText('Start opens when the stage is free.')
  await expect(putBack(page)).toHaveCount(0)
  await expectAccessible(page)

  await page.getByRole('link', { name: 'Watch its effect' }).click()

  // The other visitor's run, as its owner sees it, but for Put it back.
  await expect(page).toHaveURL(/\/scenarios\/gravity-on$/)
  await expect(player(page)).toHaveAttribute('data-phase', 'applied')
  await expect(status(page)).toContainText('Another visitor started this scenario. You see what they see.')
  await expect(putBack(page)).toHaveCount(0)
  await expect(start(page)).toBeDisabled()
  await show(page, testInfo, 'The effect')
  await expect(card(page, 'exe.acme.cad.anvil-logistics')).toHaveAttribute('data-mark', 'noticed', afterAPoll)
  await expect(
    card(page, 'exe.acme.cad.anvil-logistics').locator('[data-path="simulation.gravity"] [data-test="value"]'),
  ).toHaveText('9.81')
})

test('Start opens again when the other run is over', async ({ page }) => {
  await openScenario(page, 'kaboom')
  await expect(start(page)).toBeEnabled()

  await page.evaluate(() => {
    window.exhibitionMock!.setHold(3)
    window.exhibitionMock!.startRunAsOther('gravity-on')
    // The runs of this tab hold their own time again.
    window.exhibitionMock!.setHold()
  })
  await expect(player(page)).toHaveAttribute('data-phase', 'busy', afterAPoll)
  await expect(start(page)).toBeDisabled()

  await expect(player(page)).toHaveAttribute('data-phase', 'free', afterAPoll)
  await expect(status(page)).toContainText('The stage is free')
  await expect(start(page)).toBeEnabled()

  await start(page).click()
  await expect(player(page)).toHaveAttribute('data-phase', 'applied')
  await expect(putBack(page)).toBeEnabled()
})

test('the Director’s own words show when it refuses a start', async ({ page }) => {
  await openScenario(page, 'kaboom')
  await expect(start(page)).toBeEnabled()

  await page.evaluate(() => window.exhibitionMock!.failNextStart('TooSoon'))
  await start(page).click()

  const problem = page.locator('[data-test="player-problem"]')
  await expect(problem).toHaveAttribute('data-code', 'TooSoon')
  await expect(problem).toContainText('Too soon')
  await expect(problem).toContainText('The stage needs a breath between two runs. The Director asks for 20 seconds.')
  await expect(page.locator('[data-test="start-hint"]')).toHaveText(/Start opens again in \d+ seconds\./)
  await expect(start(page)).toBeDisabled()
  await expectAccessible(page)
})

test('the last step of the wizard plays the first scenario in place', async ({ page }, testInfo) => {
  await openApp(page, '/?step=scenarios', 'member')

  await expect(stepHeading(page, 'Change a value, see what happens')).toBeVisible()
  // The catalog stands above the player, and the scenario that plays below is marked in it.
  const catalog = page.locator('[data-test="scenario-catalog"]')
  await expect(catalog.locator('[data-test="scenario-card"]')).toHaveCount(10)
  await expect(catalog.locator('[data-test="scenario-card"][data-scenario="kaboom"]')).toHaveAttribute(
    'aria-current',
    'true',
  )
  await expect(player(page)).toHaveAttribute('data-scenario', 'kaboom')
  await expect(player(page).getByRole('heading', { name: 'Rename the tickets', level: 3 })).toBeVisible()

  await expect(start(page)).toBeEnabled()
  await start(page).click()

  await show(page, testInfo, 'The effect')
  await expect(card(page, rocketSkates)).toHaveAttribute('data-mark', 'noticed', afterAPoll)
  await expect(catalog.locator('[data-test="scenario-card"][data-scenario="kaboom"]')).toContainText('On stage')
  // The wizard itself played it: the address never left the step.
  await expect(page).toHaveURL(/\/\?step=scenarios$/)

  await putBack(page).click()
  await expect(card(page, rocketSkates)).toHaveAttribute('data-mark', 'restored', afterAPoll)

  // The other scenarios have their own pages.
  await page.locator('[data-test="next-scenario"]').click()
  await expect(page).toHaveURL(/\/scenarios\/slow-skates$/)
  await expect(player(page).getByRole('heading', { name: 'Slow down the skates', level: 2 })).toBeVisible()
})

test('a phone shows the script and the effect as two tabs, a desktop side by side', async ({ page }, testInfo) => {
  await openScenario(page, 'kaboom')
  const panes = page.locator('[data-test="scenario-panes"]')

  if (!isMobile(testInfo)) {
    await expect(panes).toHaveAttribute('data-layout', 'columns')
    await expect(page.getByRole('tablist')).toHaveCount(0)
    await expect(page.getByRole('heading', { name: 'The script', level: 2 })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'The effect', level: 2 })).toBeVisible()
    await expect(step(page, 'prefix')).toBeVisible()
    await expect(card(page, rocketSkates)).toBeVisible()
    return
  }

  await expect(panes).toHaveAttribute('data-layout', 'tabs')
  await expect(page.getByRole('tab')).toHaveText(['The script', 'The effect'])
  await expect(tab(page, 'The script')).toHaveAttribute('aria-selected', 'true')
  await expect(step(page, 'prefix')).toBeVisible()
  await expect(cards(page)).toHaveCount(0)

  // The tabs follow the keyboard.
  await tab(page, 'The script').focus()
  await page.keyboard.press('ArrowRight')
  await expect(tab(page, 'The effect')).toHaveAttribute('aria-selected', 'true')
  await expect(card(page, rocketSkates)).toBeVisible()
  await page.keyboard.press('ArrowLeft')
  await expect(tab(page, 'The script')).toHaveAttribute('aria-selected', 'true')

  // Start opens the effect, and its tab counts the values that changed.
  await expect(start(page)).toBeEnabled()
  await start(page).click()
  await expect(tab(page, 'The effect')).toHaveAttribute('aria-selected', 'true')
  await expect(card(page, rocketSkates)).toHaveAttribute('data-mark', 'noticed', afterAPoll)
  await expect(tab(page, 'The effect').locator('[data-test="changed-count"]')).toHaveText('4')

  // Nothing is wider than the phone.
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
})

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(colorScheme, () => {
    test.use({ colorScheme })

    test('the catalog has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/scenarios', 'member')
      await expect(page.locator('[data-test="scenario-card"]')).toHaveCount(10)
      await expect(page.locator('[data-test="stage-now"]')).toHaveAttribute('data-state', 'Free')
      await expectAccessible(page)

      await page.evaluate(() => window.exhibitionMock!.startRunAsOther('kaboom'))
      await expect(page.locator('[data-test="stage-now"]')).toHaveAttribute('data-state', 'Busy', afterAPoll)
      await expectAccessible(page)
    })

    test('the player has no serious accessibility violations, in both of its parts', async ({ page }, testInfo) => {
      await openScenario(page, 'kaboom')
      await expect(start(page)).toBeEnabled()
      await expectAccessible(page)

      await show(page, testInfo, 'The effect')
      await expect(card(page, rocketSkates)).toBeVisible()
      await expectAccessible(page)

      // The call that puts a step back, unfolded.
      await show(page, testInfo, 'The script')
      await step(page, 'prefix').locator('summary').click()
      await expect(step(page, 'prefix').locator('[data-test="step-restore"] [data-test="call-body"]')).toBeVisible()
      await expectAccessible(page)
    })

    test('the player of a visitor without an account has no serious accessibility violations', async ({ page }) => {
      await openScenario(page, 'hang-time', 'signed-out')
      await expect(page.locator('[data-test="start-hint"]')).toBeVisible()
      await expectAccessible(page)
    })

    test('the player has no serious accessibility violations while rebrand-acme is applied', async ({
      page,
    }, testInfo) => {
      await openScenario(page, 'rebrand-acme')
      await expect(start(page)).toBeEnabled()
      await start(page).click()

      // Six tenants of three applications turn teal: the color is a fill, and the text on it still reads.
      await show(page, testInfo, 'The effect')
      await expect(page.locator('[data-test="tenant-effect"][data-mark="noticed"]')).toHaveCount(6, afterAPoll)
      await expect(card(page, rocketSkates).locator('[data-test="tenant-band"]')).toHaveAttribute(
        'data-brand',
        '#0e8a7d',
      )
      await expect(card(page, lairForce).locator('[data-test="tenant-band"]')).toHaveAttribute('data-brand', '#7a2bd1')
      await expectAccessible(page)

      await show(page, testInfo, 'The script')
      await expect(step(page, 'brand-color').locator('[data-test="step-mark"]')).toHaveText('Done')
      await expectAccessible(page)

      // And on its way back.
      await putBack(page).click()
      await show(page, testInfo, 'The effect')
      await expect(page.locator('[data-test="tenant-effect"][data-mark="restored"]')).toHaveCount(6, afterAPoll)
      await expectAccessible(page)
    })

    test('the last step of the wizard has no serious accessibility violations with the player in it', async ({
      page,
    }) => {
      await openApp(page, '/?step=scenarios', 'member')
      await expect(player(page)).toHaveAttribute('data-scenario', 'kaboom')
      await expect(start(page)).toBeEnabled()
      await expectAccessible(page)
    })
  })
}
