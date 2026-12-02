import { expect, test, type Page } from '@playwright/test'
import { appMain, expectAccessible, openTenant, settingRow, tenantBand, tenantLink } from './support'

// The CRM application itself (spec 5.5), on the mock: the ticket desk of BoomDesk and of LairForce CRM, each action
// once with its result, and what the three scenarios of the CRM do to the page. The shell around it (the switcher,
// the band, what the platform says) has its own spec.

const rocketSkates = 'exe.acme.crm.rocket-skates'
const tunnelPainting = 'exe.acme.crm.tunnel-painting'
const lairForce = 'exe.globex.crm.talent-acquisition'

/** A change of the mock's stage reaches the page with the next poll: ten seconds at most, three while it is live. */
const afterAPoll = { timeout: 20_000 }

// A test that plays a scenario waits for that poll, which leaves little of the default thirty seconds on a busy
// machine.
test.describe.configure({ timeout: 60_000 })

const desk = (page: Page) => appMain(page).locator('[data-test="crm-desk"]')
const fact = (page: Page, path: string) => appMain(page).locator(`[data-fact="${path}"]`)
const factValue = (page: Page, path: string) => fact(page, path).locator('[data-test="fact-value"]')
const card = (page: Page) => desk(page).locator('[data-test="crm-ticket"]')
const rowNumbers = (page: Page) => appMain(page).locator('[data-test="crm-ticket-row"] [data-test="number"]')
const tectonics = (page: Page) => appMain(page).locator('[data-test="crm-tectonics"]')
const plates = (page: Page) => tectonics(page).getByRole('button', { name: 'Adjust the tectonic plates' })

const openRocketSkates = (page: Page) =>
  openTenant(page, 'crm', { tenant: rocketSkates, title: 'BoomDesk for Rocket Skates' })
const openLairForce = (page: Page) =>
  openTenant(page, 'crm', { tenant: lairForce, title: 'LairForce CRM for Talent Acquisition' })

/** Files a ticket of a category and waits for its card. */
async function file(page: Page, category: string, number: string): Promise<void> {
  await desk(page).getByRole('button', { name: category, exact: true }).click()
  await expect(card(page).locator('[data-test="ticket-number"]')).toHaveText(number)
}

test('BoomDesk says what the next ticket gets, and which setting decides it', async ({ page }) => {
  await openRocketSkates(page)

  await expect(desk(page).getByRole('heading', { name: 'The ticket desk', level: 3 })).toBeVisible()
  await expect(desk(page).getByRole('heading', { name: 'What the next ticket gets', level: 4 })).toBeVisible()
  await expect(factValue(page, 'tickets.numberFormat')).toHaveText('BOOM-000001')
  await expect(fact(page, 'tickets.numberFormat').locator('[data-test="path"]')).toHaveText('tickets.numberFormat')
  await expect(factValue(page, 'tickets.priority')).toHaveText('critical')
  await expect(fact(page, 'tickets.priority').locator('[data-test="path"]')).toHaveText('tickets.priority')
  await expect(factValue(page, 'support.responseMinutes')).toHaveText('60 minutes')
  // The same values as "What the platform says" beside it.
  await expect(settingRow(page, 'tickets.priority').locator('[data-test="value"]')).toHaveText('critical')

  // Before the first ticket: an empty desk that says what comes.
  await expect(desk(page).locator('[data-test="crm-no-ticket"]')).toContainText('No ticket yet.')
  await expect(appMain(page).locator('[data-test="crm-tickets-empty"]')).toContainText(
    'Nothing filed yet. The first one will be BOOM-000001.',
  )

  // Its single customer of record, and no ransom.
  const customer = appMain(page).locator('[data-test="crm-customer"]')
  await expect(customer.getByRole('heading', { name: 'The customer of record', level: 3 })).toBeVisible()
  await expect(customer.locator('[data-test="customer-name"]')).toHaveText('A. Coyote, Super Genius')
  await expect(appMain(page).locator('[data-test="crm-ransom"]')).toHaveCount(0)
})

test('BoomDesk files a ticket: the card, the reply in a bubble, and the list of the session', async ({ page }) => {
  await openRocketSkates(page)
  const categories = desk(page).getByRole('group', { name: 'File a ticket' })
  await expect(categories.getByRole('button')).toHaveText(['failed-to-stop', 'ignition-stuck', 'reached-orbit'])

  await file(page, 'failed-to-stop', 'BOOM-000001')

  await expect(card(page)).toHaveAccessibleName('Ticket BOOM-000001')
  await expect(card(page).locator('[data-test="ticket-priority"]')).toHaveText('critical')
  await expect(card(page).locator('[data-test="ticket-category"]')).toHaveText('failed-to-stop')
  await expect(card(page).locator('[data-test="ticket-queue"]')).toHaveText('propulsion-incidents')
  await expect(card(page).locator('[data-test="ticket-escalate"]')).toHaveText('Rhoda Rocket')
  await expect(card(page).locator('[data-test="ticket-respond"]')).toHaveText('60 minutes')
  await expect(card(page).locator('[data-test="ticket-digest"]')).toHaveText('hourly')
  const reply = card(page).locator('[data-test="crm-speech"]')
  await expect(reply).toContainText('BoomDesk replies')
  await expect(reply.locator('blockquote')).toHaveText(
    "We're sorry the product did not work as expected. Have you considered ordering a bigger one?",
  )
  // The band of the ticket is the brand color as a fill, with black on it.
  await expect(card(page).locator('[data-brand]')).toHaveAttribute('data-brand', '#e8412c')
  await expect(card(page).locator('[data-brand]')).toHaveCSS('color', 'rgb(0, 0, 0)')
  await expect(desk(page).locator('[data-test="crm-filed"]')).toHaveText('Ticket BOOM-000001 filed, priority critical.')

  await expect(factValue(page, 'tickets.numberFormat')).toHaveText('BOOM-000002')
  await file(page, 'reached-orbit', 'BOOM-000002')

  // Newest first.
  await expect(rowNumbers(page)).toHaveText(['BOOM-000002', 'BOOM-000001'])
  await expect(appMain(page).locator('[data-test="crm-ticket-count"]')).toHaveText('2 tickets')

  // The application keeps the tickets of the session: a reload finds them again.
  await page.reload()
  await expect(rowNumbers(page)).toHaveText(['BOOM-000002', 'BOOM-000001'])
  await expect(desk(page).locator('[data-test="crm-no-ticket"]')).toContainText('BOOM-000002 is in your list below.')
})

test('BoomDesk turns the tectonic plates down in its own words, not as an error', async ({ page }) => {
  await openRocketSkates(page)

  await expect(tectonics(page).getByRole('heading', { name: 'Not on this desk', level: 3 })).toBeVisible()
  await expect(tectonics(page).locator('[data-test="tectonics-setting"]')).toHaveText('not set')
  await plates(page).click()

  const answer = tectonics(page).locator('[data-test="crm-speech"]')
  await expect(answer).toHaveAttribute('data-refused', 'true')
  await expect(answer).toContainText('BoomDesk answers')
  await expect(answer).toContainText('The configuration says no')
  await expect(answer.locator('blockquote')).toHaveText(
    'This desk files tickets about things that fall. It does not move tectonic plates.',
  )
  await expect(appMain(page).getByRole('alert')).toHaveCount(0)
  await expect(tectonics(page).locator('[data-test="seismograph"]')).toHaveCount(0)
})

test('LairForce CRM shows the ransom, files a candidate and moves the plates', async ({ page }) => {
  await openRocketSkates(page)
  await file(page, 'ignition-stuck', 'BOOM-000001')

  // The other tenant: another Application of the same Solution, with its own desk and its own tickets.
  await tenantLink(page, lairForce).click()
  await expect(tenantBand(page).getByRole('heading')).toHaveText('LairForce CRM for Talent Acquisition')
  await expect(card(page)).toHaveCount(0)
  await expect(rowNumbers(page)).toHaveCount(0)
  await expect(desk(page)).toContainText('A candidate moved along the pipeline.')

  const ransom = appMain(page).locator('[data-test="crm-ransom"]')
  await expect(ransom.getByRole('heading', { name: 'The ransom', level: 3 })).toBeVisible()
  // A hundred billion, with separators and never in exponent form.
  await expect(ransom.locator('[data-test="ransom-amount"]')).toHaveText('100,000,000,000')
  await expect(ransom.locator('[data-test="ransom-currency"]')).toHaveText('XAU')
  await expect(fact(page, 'ransom.defaultAmount').locator('[data-test="path"]')).toHaveText('ransom.defaultAmount')
  await expect(appMain(page).locator('[data-test="crm-customer"]')).toHaveCount(0)

  await file(page, 'charmed', 'HIRE-000001')
  await expect(card(page).locator('[data-test="ticket-unrouted"]')).toBeVisible()
  await expect(card(page).locator('[data-test="ticket-no-reply"]')).toHaveText(
    'LairForce CRM sends no automatic reply for this tenant.',
  )
  await expect(card(page).locator('[data-brand]')).toHaveCSS('color', 'rgb(255, 255, 255)')

  await expect(tectonics(page).getByRole('heading', { name: 'Threats', level: 3 })).toBeVisible()
  await expect(tectonics(page).locator('[data-test="tectonics-setting"]')).toHaveText('Enabled')
  await expect(fact(page, 'threats.tectonicDisruption').locator('[data-test="path"]')).toHaveText(
    'threats.tectonicDisruption',
  )
  await plates(page).click()

  const line = tectonics(page).getByRole('img', {
    name: 'The line of a seismograph with one tremor, of magnitude 4.2.',
  })
  await expect(line).toBeVisible()
  await expect(tectonics(page).locator('[data-test="tectonics-magnitude"]')).toHaveText('4.2')
  await expect(tectonics(page).locator('[data-test="tectonics-moved"]')).toHaveText('4 cm')
  await expect(tectonics(page).locator('[data-test="crm-speech"]')).toContainText('LairForce CRM reports')
  await expect(tectonics(page).locator('[data-test="crm-speech"] blockquote')).toHaveText(
    'The plates moved four centimeters. Nobody was hurt, and everybody got the message.',
  )

  // Back at the first tenant, its ticket is where it was filed.
  await tenantLink(page, rocketSkates).click()
  await expect(card(page).locator('[data-test="ticket-number"]')).toHaveText('BOOM-000001')
  await expect(rowNumbers(page)).toHaveText(['BOOM-000001'])
})

test('the desk works from the keyboard', async ({ page }) => {
  await openRocketSkates(page)
  const buttons = desk(page).getByRole('group', { name: 'File a ticket' }).getByRole('button')

  await buttons.first().focus()
  await page.keyboard.press('Tab')
  await expect(buttons.nth(1)).toBeFocused()
  await page.keyboard.press('Enter')

  await expect(card(page).locator('[data-test="ticket-category"]')).toHaveText('ignition-stuck')
  await expect(card(page).locator('[data-test="ticket-number"]')).toHaveText('BOOM-000001')

  await plates(page).focus()
  await page.keyboard.press('Space')
  await expect(tectonics(page).locator('[data-test="crm-speech"]')).toHaveAttribute('data-refused', 'true')
})

test('kaboom: the next ticket is numbered KABOOM, and the earlier one keeps its number', async ({ page }) => {
  await openRocketSkates(page)
  await file(page, 'failed-to-stop', 'BOOM-000001')

  // Another visitor plays the scenario; nothing is reloaded here.
  expect(await page.evaluate(() => window.exhibitionMock!.startRunAsOther('kaboom'))).toBe(true)

  await expect(factValue(page, 'tickets.numberFormat')).toHaveText('KABOOM-000002', afterAPoll)
  await expect(fact(page, 'tickets.numberFormat')).toHaveAttribute('data-marked', 'true')
  await expect(fact(page, 'tickets.numberFormat').locator('[data-test="fact-mark"]')).toHaveText(
    'changed, was BOOM-000002',
  )
  // The ticket that is filed already says what it said.
  await expect(card(page).locator('[data-test="ticket-number"]')).toHaveText('BOOM-000001')

  await file(page, 'ignition-stuck', 'KABOOM-000002')
  await expect(rowNumbers(page)).toHaveText(['KABOOM-000002', 'BOOM-000001'])

  // The Department next door inherits the prefix; LairForce CRM keeps its own.
  await tenantLink(page, tunnelPainting).click()
  await expect(factValue(page, 'tickets.numberFormat')).toHaveText('KABOOM-000001')
  await tenantLink(page, lairForce).click()
  await expect(factValue(page, 'tickets.numberFormat')).toHaveText('HIRE-000001')
})

test('slow-skates: the tickets of Rocket Skates drop from critical to high', async ({ page }) => {
  await openRocketSkates(page)
  await file(page, 'failed-to-stop', 'BOOM-000001')

  expect(await page.evaluate(() => window.exhibitionMock!.startRunAsOther('slow-skates'))).toBe(true)

  await expect(factValue(page, 'tickets.priority')).toHaveText('high', afterAPoll)
  await expect(fact(page, 'tickets.priority').locator('[data-test="fact-mark"]')).toHaveText('changed, was critical')

  await file(page, 'reached-orbit', 'BOOM-000002')
  await expect(card(page).locator('[data-test="ticket-priority"]')).toHaveText('high')
  await expect(appMain(page).locator('[data-test="crm-ticket-row"] [data-test="priority"]')).toHaveText([
    'high',
    'critical',
  ])
})

test('contract-over: the desk of Rocket Skates is closed, and says what it would do', async ({ page }) => {
  await openRocketSkates(page)
  await file(page, 'failed-to-stop', 'BOOM-000001')

  expect(await page.evaluate(() => window.exhibitionMock!.startRunAsOther('contract-over'))).toBe(true)

  const closed = desk(page).locator('[data-test="crm-closed"]')
  await expect(closed).toBeVisible(afterAPoll)
  await expect(closed.getByRole('heading', { name: 'The desk is closed', level: 4 })).toBeVisible()
  await expect(closed).toContainText('BoomDesk files no ticket for a tenant that is disabled.')
  await expect(closed.getByRole('listitem')).toHaveText(['failed-to-stop', 'ignition-stuck', 'reached-orbit'])
  await expect(tenantBand(page).locator('[data-test="tenant-status"]')).toHaveText('Disabled')

  // Nothing to press, and everything still to read.
  await expect(desk(page).getByRole('button')).toHaveCount(0)
  await expect(plates(page)).toHaveCount(0)
  await expect(desk(page).getByRole('heading', { name: 'What the next ticket would get', level: 4 })).toBeVisible()
  await expect(factValue(page, 'tickets.numberFormat')).toHaveText('BOOM-000002')
  await expect(rowNumbers(page)).toHaveText(['BOOM-000001'])

  // The Department next door keeps its desk.
  await tenantLink(page, tunnelPainting).click()
  await expect(desk(page).locator('[data-test="crm-closed"]')).toHaveCount(0)
  await file(page, 'paint-still-wet', 'BOOM-000001')
})

test('a call that fails is said as a failure, and the desk stays as it was', async ({ page }) => {
  await openRocketSkates(page)
  await file(page, 'failed-to-stop', 'BOOM-000001')
  await page.evaluate(() => window.exhibitionMock!.appDown('crm'))

  await desk(page).getByRole('button', { name: 'reached-orbit', exact: true }).click()

  const notice = desk(page).locator('[data-test="act-notice"]')
  await expect(notice).toHaveAttribute('data-kind', 'failed')
  await expect(notice).toContainText('That did not work')
  await expect(rowNumbers(page)).toHaveText(['BOOM-000001'])

  await page.evaluate(() => window.exhibitionMock!.appDown('crm', false))
  await file(page, 'reached-orbit', 'BOOM-000002')
  await expect(desk(page).locator('[data-test="act-notice"]')).toHaveCount(0)
})

test('the page fits its width, with a ticket, a tremor and a refusal on it', async ({ page }) => {
  const fits = () => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)

  await openLairForce(page)
  await file(page, 'hammock-assigned', 'HIRE-000001')
  await plates(page).click()
  await expect(tectonics(page).locator('[data-test="seismograph"]')).toBeVisible()
  expect(await fits()).toBe(true)

  await tenantLink(page, rocketSkates).click()
  await file(page, 'failed-to-stop', 'BOOM-000001')
  await plates(page).click()
  await expect(tectonics(page).locator('[data-test="crm-speech"]')).toBeVisible()
  expect(await fits()).toBe(true)
})

test.describe('with reduced motion', () => {
  test.use({ reducedMotion: 'reduce' })

  test('the ticket and the line of the seismograph are simply there', async ({ page }) => {
    await openLairForce(page)

    await file(page, 'spotted', 'HIRE-000001')
    const ended = (selector: string) =>
      appMain(page)
        .locator(selector)
        .evaluate((element) => element.getAnimations().every((animation) => animation.playState === 'finished'))
    await expect.poll(() => ended('[data-test="crm-ticket"]')).toBe(true)

    await plates(page).click()
    await expect(tectonics(page).locator('[data-test="seismograph"]')).toBeVisible()
    await expect.poll(() => ended('.crm-seismograph-line')).toBe(true)
    // The whole line, not a part of it.
    await expect(tectonics(page).locator('.crm-seismograph-line')).toHaveCSS('clip-path', 'inset(0px)')
  })
})

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(`${colorScheme}: the CRM`, () => {
    test.use({ colorScheme })

    test('BoomDesk has no serious accessibility violations, empty and with a ticket and a refusal', async ({
      page,
    }) => {
      await openRocketSkates(page)
      await expectAccessible(page)

      await file(page, 'failed-to-stop', 'BOOM-000001')
      await file(page, 'reached-orbit', 'BOOM-000002')
      await plates(page).click()
      await expect(tectonics(page).locator('[data-test="crm-speech"]')).toBeVisible()
      await expectAccessible(page)
    })

    test('LairForce CRM has no serious accessibility violations, with a ticket and a tremor', async ({ page }) => {
      await openLairForce(page)
      await expectAccessible(page)

      await file(page, 'charmed', 'HIRE-000001')
      await plates(page).click()
      await expect(tectonics(page).locator('[data-test="seismograph"]')).toBeVisible()
      await expectAccessible(page)
    })

    test('has no serious accessibility violations while a value is marked', async ({ page }) => {
      await openRocketSkates(page)
      await file(page, 'failed-to-stop', 'BOOM-000001')

      // slow-skates marks the priority, whose badge has a color of its own; the check runs while the mark flashes.
      await page.evaluate(() => window.exhibitionMock!.startRunAsOther('slow-skates'))
      await expect(fact(page, 'tickets.priority')).toHaveAttribute('data-marked', 'true', afterAPoll)
      await expectAccessible(page)
    })

    test('has no serious accessibility violations while Acme is rebranded', async ({ page }) => {
      await openRocketSkates(page)
      await file(page, 'failed-to-stop', 'BOOM-000001')

      // rebrand-acme turns the band of the ticket teal: any brand color must still carry its text.
      await page.evaluate(() => window.exhibitionMock!.startRunAsOther('rebrand-acme'))
      await expect(card(page).locator('[data-brand]')).toHaveAttribute('data-brand', '#0e8a7d', afterAPoll)
      await expectAccessible(page)
    })

    test('has no serious accessibility violations while the desk is closed', async ({ page }) => {
      await openRocketSkates(page)
      await file(page, 'failed-to-stop', 'BOOM-000001')

      await page.evaluate(() => window.exhibitionMock!.startRunAsOther('contract-over'))
      await expect(desk(page).locator('[data-test="crm-closed"]')).toBeVisible(afterAPoll)
      await expectAccessible(page)
    })
  })
}
