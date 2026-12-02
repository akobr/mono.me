import { expect, test, type Locator, type Page } from '@playwright/test'
import { appMain, expectAccessible, openTenant, settingRow, tenantBand, tenantLink } from './support'

// The page of ToonDayHR and HammockHR (spec 5.5) on the mock: the roster with its hearts, the two actions whose
// outcome is the tenant's configuration, the perks of HammockHR, and the two scenarios of HR as a visitor sees them
// while they play. The shell around the application has its own spec.

const anvilLogistics = 'exe.acme.hr.anvil-logistics'
const rocketSkates = 'exe.acme.hr.rocket-skates'
const talentAcquisition = 'exe.globex.hr.talent-acquisition'

/** A change of the mock's stage reaches the page with the next poll: ten seconds at most, three while it is live. */
const afterAPoll = { timeout: 20_000 }

// A test that waits for a poll or two and then asks axe has little left of the default thirty seconds on a busy
// machine.
test.describe.configure({ timeout: 60_000 })

const roster = (page: Page) => appMain(page).locator('[data-test="hr-roster"]')
const desk = (page: Page) => appMain(page).locator('[data-test="hr-leave"]')
const perks = (page: Page) => appMain(page).locator('[data-test="hr-perks"]')
const policy = (page: Page) => appMain(page).locator('[data-test="hr-policy"]')
const employee = (page: Page, id: string) => roster(page).locator(`[data-test="employee"][data-employee="${id}"]`)
const hearts = (page: Page, id: string) => employee(page, id).locator('[data-test="hearts"]')
const meter = (page: Page) => roster(page).locator('[data-test="reconstitution-meter"]')
/** A fact of the application by the path of its setting, inside a panel. */
const fact = (panel: Locator, path: string) => panel.locator(`[data-setting="${path}"]`)
const factValue = (panel: Locator, path: string) => fact(panel, path).locator('[data-test="fact-value"]')

/** Reports an incident for an employee and waits until the application answered. */
async function report(page: Page, id: string, name: string): Promise<void> {
  const button = employee(page, id).getByRole('button', { name: `Report an incident for ${name}` })
  await button.click()
  await expect(button).toBeEnabled()
}

/** Asks for leave at the desk: who, for how long, and the button. */
async function requestLeave(page: Page, name: string, days: string): Promise<void> {
  await desk(page)
    .getByRole('radio', { name: new RegExp(`^${name}`) })
    .check()
  await desk(page).getByRole('radio', { name: days, exact: true }).check()
  const button = desk(page).getByRole('button', { name: 'Request leave' })
  await button.click()
  await expect(button).toBeEnabled()
}

test('ToonDayHR shows the roster with nine hearts each, and an incident costs one', async ({ page }) => {
  await openTenant(page, 'hr', { title: 'ToonDayHR for Anvil Logistics' })

  await expect(roster(page).getByRole('heading', { name: 'The roster', level: 3 })).toBeVisible()
  await expect(roster(page).locator('[data-test="employee"]')).toHaveCount(4)
  await expect(roster(page).getByRole('heading', { level: 4 }).first()).toHaveText('Ann Vill')
  await expect(employee(page, 'ann-vill')).toContainText('Senior Anvil Rigger')
  for (const id of ['ann-vill', 'luke-downe', 'miles-below', 'hugo-first']) {
    await expect(hearts(page, id)).toHaveAttribute('data-left', '9')
    await expect(hearts(page, id).locator('[data-heart="whole"]')).toHaveCount(9)
    await expect(hearts(page, id)).toContainText('9 of 9 lives left')
  }
  // The settings that decide stand beside what they decide, by their paths.
  await expect(factValue(roster(page), 'survival.livesPerEmployee')).toHaveText('9')
  await expect(fact(roster(page), 'survival.livesPerEmployee').locator('[data-test="path"]')).toHaveText(
    'survival.livesPerEmployee',
  )
  await expect(meter(page)).toContainText('0 of 3')
  await expect(meter(page).locator('[data-test="path"]')).toHaveText('reconstitution.maxPerDay')
  await expect(roster(page)).toContainText('Nobody has needed a reconstitution yet.')

  await report(page, 'ann-vill', 'Ann Vill')

  await expect(hearts(page, 'ann-vill')).toContainText('8 of 9 lives left')
  await expect(hearts(page, 'ann-vill').locator('[data-heart="lost"]')).toHaveCount(1)
  const result = employee(page, 'ann-vill').locator('[data-test="incident-result"]')
  await expect(result).toContainText('Ann Vill lost a life. 8 of 9 left.')
  await expect(result).toContainText('Shaken back into shape. May play a faint tune when walking.')
  await expect(result.locator('[data-test="incident-method"]')).toContainText('accordion-shake')
  await expect(result.locator('[data-test="incident-form"]')).toContainText('TD-7 (Flattened)')
  await expect(meter(page)).toContainText('1 of 3')
  await expect(hearts(page, 'luke-downe')).toContainText('9 of 9 lives left')

  // The policy at a glance: nothing to press.
  await expect(factValue(policy(page), 'payroll.cycle')).toHaveText('monthly')
  await expect(factValue(policy(page), 'payroll.payday')).toHaveText('day 25 of the month')
  await expect(factValue(policy(page), 'payroll.currency')).toHaveText('USD')
  await expect(factValue(policy(page), 'reviews.frequency')).toHaveText('after-every-incident')
  await expect(fact(policy(page), 'onboarding.checklist')).toContainText('3 items')
  await expect(perks(page)).toHaveCount(0)

  // A reload keeps what the visitor did: the application holds it under the session of the tab.
  await page.reload()
  await expect(hearts(page, 'ann-vill')).toContainText('8 of 9 lives left')
  await expect(meter(page)).toContainText('1 of 3')
})

test('the second loss of an employee of Rocket Skates posts an alert to its channel', async ({ page }) => {
  await openTenant(page, 'hr', { tenant: rocketSkates, title: 'ToonDayHR for Rocket Skates' })
  await expect(factValue(roster(page), 'survival.alertAfterLosses')).toHaveText('2 losses')

  await report(page, 'axel-rate', 'Axel Rate')
  await expect(employee(page, 'axel-rate').locator('[data-test="incident-result"]')).toContainText('8 of 9 left')
  await expect(employee(page, 'axel-rate').locator('[data-test="incident-alert"]')).toHaveCount(0)

  await report(page, 'axel-rate', 'Axel Rate')

  const alert = employee(page, 'axel-rate').locator('[data-test="incident-alert"]')
  await expect(alert).toContainText('Alert posted to #skates-launch-log')
  await expect(alert).toContainText('Axel Rate is down 2 lives')
  await expect(alert.locator('[data-test="path"]')).toHaveText(['survival.alertAfterLosses', 'survival.alertChannel'])
  await expect(employee(page, 'axel-rate').locator('[data-test="incident-result"]')).toContainText(
    'Inflated back to regulation size. Please keep away from cacti.',
  )
  await expect(hearts(page, 'axel-rate')).toContainText('7 of 9 lives left')
})

test("the fourth incident of a day gets the application's own refusal in Anvil Logistics", async ({ page }) => {
  await openTenant(page, 'hr', { tenant: anvilLogistics, title: 'ToonDayHR for Anvil Logistics' })

  await report(page, 'ann-vill', 'Ann Vill')
  await report(page, 'luke-downe', 'Luke Downe')
  await report(page, 'miles-below', 'Miles Below')
  await expect(meter(page)).toContainText('3 of 3')
  await expect(meter(page)).toContainText('The desk takes no more today.')

  await report(page, 'hugo-first', 'Hugo First')

  // A refusal is the application's answer in the card, not an error somewhere else.
  const notice = employee(page, 'hugo-first').locator('[data-test="act-notice"]')
  await expect(notice).toHaveAttribute('data-kind', 'refused')
  await expect(notice).toContainText('The configuration says no')
  await expect(notice).toContainText(
    'The reconstitution desk has reached its limit for today. Please stay in one piece until tomorrow.',
  )
  await expect(hearts(page, 'hugo-first')).toContainText('9 of 9 lives left')
})

test('the leave desk approves a request within the total and refuses one beyond it', async ({ page }) => {
  await openTenant(page, 'hr', { tenant: anvilLogistics, title: 'ToonDayHR for Anvil Logistics' })

  // Base + bonus = total, each with its path.
  await expect(factValue(desk(page), 'leave.baseDays')).toHaveText('20 days')
  await expect(factValue(desk(page), 'leave.bonusDays')).toHaveText('7 days')
  await expect(factValue(desk(page), 'leave.totalDays')).toHaveText('27 days')
  await expect(desk(page)).toContainText('No requests yet. The calendar is suspiciously empty.')
  await expect(desk(page).getByRole('radio')).toHaveCount(8)

  await requestLeave(page, 'Luke Downe', '10 days')

  const approved = desk(page).locator('[data-test="leave-result"]')
  await expect(approved).toContainText('Approved. The calendar has been warned.')
  await expect(approved).toContainText('Luke Downe takes 10 days. 17 of 27 days are left.')
  await expect(desk(page).locator('[data-balance="luke-downe"]')).toHaveText('17 of 27 days left')

  await requestLeave(page, 'Luke Downe', '30 days')

  const refused = desk(page).locator('[data-test="act-notice"]')
  await expect(refused).toHaveAttribute('data-kind', 'refused')
  await expect(refused).toContainText('That is more leave than is left: 17 of 27 days.')
  await expect(approved).toHaveCount(0)
  await expect(desk(page).locator('[data-balance="luke-downe"]')).toHaveText('17 of 27 days left')
})

test('HammockHR shows perks in place of hearts, refuses an incident, and has the same leave desk', async ({ page }) => {
  await openTenant(page, 'hr', { title: 'ToonDayHR for Anvil Logistics' })
  await report(page, 'ann-vill', 'Ann Vill')

  await tenantLink(page, talentAcquisition).click()
  await expect(tenantBand(page).getByRole('heading')).toHaveText('HammockHR for Talent Acquisition')

  await expect(perks(page).getByRole('heading', { name: 'The perks', level: 3 })).toBeVisible()
  await expect(factValue(perks(page), 'relocation.package')).toHaveText('Cypress Creek Deluxe')
  await expect(fact(perks(page), 'relocation.includes')).toContainText('split-level home')
  await expect(fact(perks(page), 'relocation.includes')).toContainText('welcome basket')
  await expect(factValue(perks(page), 'relocation.quarterlyTarget')).toHaveText('128')
  await expect(factValue(perks(page), 'dressCode.default')).toHaveText('casual')
  await expect(factValue(perks(page), 'dressCode.neckties')).toHaveText('strongly discouraged')
  await expect(factValue(perks(page), 'dressCode.shoes')).toHaveText('optional')
  await expect(factValue(perks(page), 'payroll.currency')).toHaveText('XAU (gold)')
  await expect(factValue(perks(page), 'payroll.bonusDelivery')).toHaveText('gold bars, hand-delivered by the CEO')
  await expect(fact(policy(page), 'onboarding.checklist')).toContainText('7 items')
  await expect(factValue(policy(page), 'onboarding.durationDays')).toHaveText('half a day')

  // Nobody has hearts here, and the answer of the other tenant did not come along.
  await expect(roster(page).locator('[data-test="hearts"]')).toHaveCount(0)
  await expect(roster(page).locator('[data-test="no-lives"]')).toHaveCount(4)
  await expect(roster(page).locator('[data-test="incident-result"]')).toHaveCount(0)
  await expect(meter(page)).toHaveCount(0)

  await report(page, 'dot-edline', 'Dot Edline')
  const notice = employee(page, 'dot-edline').locator('[data-test="act-notice"]')
  await expect(notice).toHaveAttribute('data-kind', 'refused')
  await expect(notice).toContainText('Nobody counts lives here. Everybody is expected to make do with one.')

  await expect(factValue(desk(page), 'leave.totalDays')).toHaveText('35 days')
  await requestLeave(page, 'Sy Esta', '30 days')
  await expect(desk(page).locator('[data-test="leave-result"]')).toContainText(
    'Sy Esta takes 30 days. 5 of 35 days are left.',
  )

  // Back in Anvil Logistics the lost life is still lost.
  await tenantLink(page, anvilLogistics).click()
  await expect(hearts(page, 'ann-vill')).toContainText('8 of 9 lives left')
})

test('nine-lives: three hearts in place of nine in every card, without a reload', async ({ page }) => {
  await openTenant(page, 'hr', { tenant: rocketSkates, title: 'ToonDayHR for Rocket Skates' })
  await report(page, 'axel-rate', 'Axel Rate')
  await expect(hearts(page, 'axel-rate')).toContainText('8 of 9 lives left')

  // Another visitor plays the scenario: the Application's configuration now says three lives.
  expect(await page.evaluate(() => window.exhibitionMock!.startRunAsOther('nine-lives'))).toBe(true)

  await expect(hearts(page, 'otto-brakes')).toContainText('3 of 3 lives left', afterAPoll)
  await expect(hearts(page, 'otto-brakes').locator('[data-heart]')).toHaveCount(3)
  await expect(hearts(page, 'axel-rate')).toContainText('2 of 3 lives left')
  // The application marks it as "What the platform says" does, with the old value in words.
  const lives = fact(roster(page), 'survival.livesPerEmployee')
  await expect(lives.locator('[data-test="fact-value"]')).toHaveText('3')
  await expect(lives.locator('[data-test="fact-mark"]')).toHaveText('changed, was 9')
  await expect(settingRow(page, 'survival.livesPerEmployee').locator('[data-test="value"]')).toHaveText('3')
  await expect(employee(page, 'axel-rate').locator('[data-test="incident-outdated"]')).toContainText(
    'The configuration changed since this answer.',
  )

  // Two more incidents use up what is left; the next one is the application's refusal.
  await report(page, 'axel-rate', 'Axel Rate')
  await report(page, 'axel-rate', 'Axel Rate')
  await expect(hearts(page, 'axel-rate')).toContainText('0 of 3 lives left')
  await expect(hearts(page, 'axel-rate').locator('[data-heart="whole"]')).toHaveCount(0)
  await report(page, 'axel-rate', 'Axel Rate')
  await expect(employee(page, 'axel-rate').locator('[data-test="act-notice"]')).toContainText(
    'This employee is out of lives. Please stop dropping things on them.',
  )
})

test('more-leave: a request that was refused is approved once the total grew', async ({ page }) => {
  await openTenant(page, 'hr', { tenant: rocketSkates, title: 'ToonDayHR for Rocket Skates' })
  await requestLeave(page, 'Cliff Hanger', '30 days')
  await expect(desk(page).locator('[data-balance="cliff-hanger"]')).toHaveText('0 of 30 days left')
  await requestLeave(page, 'Cliff Hanger', '5 days')
  await expect(desk(page).locator('[data-test="act-notice"]')).toContainText(
    'That is more leave than is left: 0 of 30 days.',
  )

  // Another visitor raises the base leave on the Solution.
  expect(await page.evaluate(() => window.exhibitionMock!.startRunAsOther('more-leave'))).toBe(true)

  await expect(factValue(desk(page), 'leave.totalDays')).toHaveText('35 days', afterAPoll)
  await expect(factValue(desk(page), 'leave.baseDays')).toHaveText('25 days')
  await expect(fact(desk(page), 'leave.totalDays').locator('[data-test="fact-mark"]')).toHaveText('changed, was 30')
  await expect(desk(page).locator('[data-balance="cliff-hanger"]')).toHaveText('5 of 35 days left')
  await expect(desk(page).locator('[data-test="leave-outdated"]')).toContainText(
    'The configuration changed since this answer.',
  )

  // The same request again: the desk kept the choice through the poll.
  await desk(page).getByRole('button', { name: 'Request leave' }).click()
  await expect(desk(page).locator('[data-test="leave-result"]')).toContainText(
    'Cliff Hanger takes 5 days. 0 of 35 days are left.',
  )
  await expect(desk(page).locator('[data-test="leave-outdated"]')).toHaveCount(0)
})

test('both actions work from the keyboard alone', async ({ page }) => {
  await openTenant(page, 'hr', { tenant: rocketSkates, title: 'ToonDayHR for Rocket Skates' })

  const reportOtto = employee(page, 'otto-brakes').getByRole('button', { name: 'Report an incident for Otto Brakes' })
  await reportOtto.focus()
  await page.keyboard.press('Enter')
  await expect(hearts(page, 'otto-brakes')).toContainText('8 of 9 lives left')
  // The button was held while the application answered; the keyboard is back on it and can go on.
  await expect(reportOtto).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(hearts(page, 'otto-brakes')).toContainText('7 of 9 lives left')
  await expect(reportOtto).toBeFocused()

  // The arrows move through the roster of the desk and Space picks; Tab goes on to the days, and Enter asks.
  await desk(page)
    .getByRole('radio', { name: /^Axel Rate/ })
    .focus()
  await page.keyboard.press('ArrowDown')
  await expect(desk(page).getByRole('radio', { name: /^Otto Brakes/ })).toBeFocused()
  await page.keyboard.press('Space')
  await expect(desk(page).getByRole('radio', { name: /^Otto Brakes/ })).toBeChecked()
  await page.keyboard.press('Tab')
  await expect(desk(page).getByRole('radio', { name: '5 days', exact: true })).toBeFocused()
  await page.keyboard.press('ArrowRight')
  await page.keyboard.press('Space')
  await expect(desk(page).getByRole('radio', { name: '10 days', exact: true })).toBeChecked()
  await page.keyboard.press('Tab')
  await expect(desk(page).getByRole('button', { name: 'Request leave' })).toBeFocused()
  await page.keyboard.press('Enter')

  await expect(desk(page).locator('[data-test="leave-result"]')).toContainText(
    'Otto Brakes takes 10 days. 20 of 30 days are left.',
  )
  await expect(desk(page).getByRole('button', { name: 'Request leave' })).toBeFocused()
})

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(`${colorScheme}: the HR page`, () => {
    test.use({ colorScheme })

    test('has no serious accessibility violations in ToonDayHR, with an alert, a result and a refusal', async ({
      page,
    }) => {
      await openTenant(page, 'hr', { tenant: rocketSkates, title: 'ToonDayHR for Rocket Skates' })
      await expectAccessible(page)

      await report(page, 'axel-rate', 'Axel Rate')
      await report(page, 'axel-rate', 'Axel Rate')
      await expect(employee(page, 'axel-rate').locator('[data-test="incident-alert"]')).toBeVisible()
      await requestLeave(page, 'Crash Landon', '10 days')
      await expect(desk(page).locator('[data-test="leave-result"]')).toBeVisible()
      await expectAccessible(page)

      await requestLeave(page, 'Crash Landon', '30 days')
      await expect(desk(page).locator('[data-test="act-notice"]')).toBeVisible()
      await expectAccessible(page)
    })

    test('has no serious accessibility violations in HammockHR, with a refused incident', async ({ page }) => {
      await openTenant(page, 'hr', { tenant: talentAcquisition, title: 'HammockHR for Talent Acquisition' })
      await report(page, 'rhea-locate', 'Rhea Locate')
      await expect(employee(page, 'rhea-locate').locator('[data-test="act-notice"]')).toBeVisible()

      await expectAccessible(page)
    })

    test('has no serious accessibility violations while a scenario marks its values', async ({ page }) => {
      await openTenant(page, 'hr', { tenant: anvilLogistics, title: 'ToonDayHR for Anvil Logistics' })
      await report(page, 'ann-vill', 'Ann Vill')
      await requestLeave(page, 'Hugo First', '30 days')

      await page.evaluate(() => window.exhibitionMock!.startRunAsOther('nine-lives'))
      await expect(fact(roster(page), 'survival.livesPerEmployee').locator('[data-test="fact-mark"]')).toHaveText(
        'changed, was 9',
        afterAPoll,
      )
      await expect(employee(page, 'ann-vill').locator('[data-test="incident-outdated"]')).toBeVisible()
      await expectAccessible(page)
    })
  })
}
