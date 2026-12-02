import { expect, test, type Page } from '@playwright/test'
import {
  appMain,
  expectAccessible,
  openApp,
  openTenant,
  settingRow,
  tenantBand,
  tenantLink,
  tenantSwitcher,
} from './support'

// LooneyCAD on the mock (spec 5.5, "the application itself"): the ledge with its scene, a drop of each kind with
// its verdict, the two scenarios of the application as a visitor watches them, the still pictures of reduced
// motion, the one tenant, and axe on the page in the light and the dark theme.

const anvilLogistics = 'exe.acme.cad.anvil-logistics'
const title = 'LooneyCAD for Anvil Logistics'

/** A change of the mock's stage reaches the page with the next poll: ten seconds at most, three while it is live. */
const afterAPoll = { timeout: 20_000 }
/** A whole drop at the baseline: the hop, three seconds of hang, the release and the drift. */
const afterADrop = { timeout: 20_000 }
/** A test that waits for a poll and then watches a whole drop needs more than the half minute of the others. */
const forAScenario = 90_000

const ledge = (page: Page) => appMain(page).locator('[data-test="cad-ledge"]')
const scene = (page: Page) => ledge(page).locator('[data-test="cad-stage"] [data-test="cad-scene"]')
const sign = (page: Page) => ledge(page).locator('[data-test="cad-sign"]')
const picker = (page: Page) => ledge(page).getByRole('group', { name: 'Pick a part' })
const part = (page: Page, name: string) => picker(page).locator(`[data-part="${name}"]`)
const dropButton = (page: Page) => ledge(page).getByRole('button', { name: 'Drop it' })
const skipButton = (page: Page) => ledge(page).getByRole('button', { name: 'Skip to the end' })
const verdict = (page: Page) => ledge(page).locator('[data-test="verdict-text"]')
const summary = (page: Page) => ledge(page).locator('[data-test="verdict-summary"]')
const dropRows = (page: Page) => ledge(page).locator('[data-test="cad-drops"] li')
const dial = (page: Page, path: string) => ledge(page).locator(`[data-test="cad-dials"] [data-setting="${path}"]`)

const openCad = (page: Page) => openTenant(page, 'cad', { title })

/** Picks a part, drops it and jumps to the end of the scene: for a test that is about the outcome. */
async function dropAndSkip(page: Page, name: string): Promise<void> {
  await part(page, name).click()
  await dropButton(page).click()
  await skipButton(page).click()
  await expect(verdict(page)).toBeVisible()
}

test('LooneyCAD shows its ledge, the catalog of the tenant and what the configuration says', async ({ page }) => {
  await openCad(page)

  await expect(ledge(page).getByRole('heading', { name: 'The ledge', level: 3 })).toBeVisible()
  await expect(scene(page)).toHaveAccessibleName(
    'A mesa with a ledge. The One-ton anvil waits on the ledge, and the worker stands by.',
  )
  await expect(dial(page, 'simulation.gravity')).toContainText('0 m/s²')
  await expect(dial(page, 'simulation.gravity')).toContainText('simulation.gravity')
  await expect(dial(page, 'job.suspend.hangTimeMs')).toContainText('3 s')
  await expect(ledge(page).locator('[data-test="cad-drawn"]')).toContainText(
    'cel-shaded, with outlines, with speed lines',
  )

  await expect(picker(page).getByRole('radio')).toHaveCount(6)
  await expect(picker(page).getByRole('radio', { name: /^One-ton anvil/ })).toBeChecked()
  await expect(picker(page).getByRole('radio', { name: /^Dehydrated boulder/ })).not.toBeChecked()
  await expect(dropButton(page)).toBeEnabled()
  await expect(ledge(page)).toContainText('Nothing dropped yet. Pick a part and let it go.')
  await expect(ledge(page)).toContainText('No drops yet in this session.')

  // The cards beside the scene, each with the paths of "What the platform says".
  for (const name of ['The worker', 'Physics', 'Anvil stock', 'Safety gear']) {
    await expect(appMain(page).getByRole('heading', { name, level: 3 })).toBeVisible()
  }
  await expect(appMain(page).locator('[data-test="cad-worker"]')).toContainText(
    'The worker holds an anvil, piano, safe or boulder of 100 kg or more for 3 s, then lets go.',
  )
  await expect(appMain(page).getByRole('meter', { name: 'Anvil stock against the reorder level' })).toHaveAttribute(
    'aria-valuetext',
    '980 t in stock, reorder at 100 t',
  )
  await expect(settingRow(page, 'simulation.gravity').locator('[data-test="value"]')).toHaveText('0')
})

test('a drop hangs with a sign and a countdown, drifts off, and leaves its verdict and a row', async ({ page }) => {
  await openCad(page)

  await part(page, 'anvil-10t').click()
  await expect(picker(page).getByRole('radio', { name: /^Ten-ton anvil/ })).toBeChecked()
  await dropButton(page).click()

  // The worker holds it: the sign says so and counts down from three seconds.
  await expect(scene(page)).toHaveAttribute('data-phase', 'hang')
  await expect(sign(page)).toContainText('The worker holds it')
  await expect(sign(page).locator('[data-test="sign-countdown"]')).toHaveText(/^[0-2]\.\d s$/)
  await expect(ledge(page)).toContainText('The simulation is playing.')
  await expect(dropRows(page)).toHaveCount(1)
  await expect(dropRows(page).first()).toContainText('In the air')
  await expect(verdict(page)).toHaveCount(0)

  // Gravity is zero at the baseline, so the anvil drifts off; the verdict comes when the scene is through.
  await expect(scene(page)).toHaveAttribute('data-phase', 'drift', afterADrop)
  await expect(sign(page)).toHaveText('Nothing pulls. It drifts off.')
  await expect(verdict(page)).toHaveText(
    'The worker held it over the ledge, then let go. Nothing pulled, so it drifted off.',
    afterADrop,
  )
  await expect(summary(page)).toHaveText('Ten-ton anvil: anvil, 10,000 kg. Held for 3 s. Drifted off.')
  await expect(sign(page)).toHaveText('Gone')
  await expect(dropRows(page).first()).toContainText('Held for 3 s · Drifted off')
  // The picker knows the part now: the application said what it is.
  await expect(part(page, 'anvil-10t')).toContainText('anvil, 10,000 kg')

  // The row plays the drop again, and the scene can be skipped.
  await dropRows(page)
    .first()
    .getByRole('button', { name: /^Play again/ })
    .click()
  await expect(ledge(page)).toContainText('The simulation is playing.')
  await skipButton(page).click()
  await expect(verdict(page)).toBeVisible()
  await expect(dropRows(page)).toHaveCount(1)
})

test('the worker takes no notice of a part that is too light', async ({ page }) => {
  await openCad(page)

  await dropAndSkip(page, 'dehydrated-boulder')

  await expect(verdict(page)).toHaveText(
    'The worker took no notice of it, and nothing pulled. It drifted off the ledge.',
  )
  await expect(summary(page)).toHaveText('Dehydrated boulder: boulder, 2 kg. Not held. Drifted off.')
})

test('the catalog and the drop work from the keyboard', async ({ page }) => {
  await openCad(page)

  await picker(page)
    .getByRole('radio', { name: /^One-ton anvil/ })
    .focus()
  await page.keyboard.press('ArrowRight')
  await expect(picker(page).getByRole('radio', { name: /^Ten-ton anvil/ })).toBeChecked()
  await expect(scene(page)).toHaveAccessibleName(/The Ten-ton anvil waits on the ledge/)

  await page.keyboard.press('Tab')
  await expect(dropButton(page)).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(ledge(page)).toContainText('The simulation is playing.')

  await page.keyboard.press('Tab')
  await expect(skipButton(page)).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(summary(page)).toContainText('Ten-ton anvil: anvil, 10,000 kg.')
})

test('with gravity-on a part falls with speed lines and lands, without a reload', async ({ page }) => {
  test.setTimeout(forAScenario)
  await openCad(page)
  await dropAndSkip(page, 'anvil-1t')
  await expect(summary(page)).toContainText('Drifted off.')

  await page.evaluate(() => window.exhibitionMock!.startRunAsOther('gravity-on'))
  await expect(settingRow(page, 'simulation.gravity').locator('[data-test="value"]')).toHaveText('9.81', afterAPoll)

  // The page follows the poll: the dial, its mark and the forecast of the worker's card.
  await expect(dial(page, 'simulation.gravity')).toContainText('9.81 m/s²')
  await expect(dial(page, 'simulation.gravity')).toContainText('On: a part falls')
  await expect(dial(page, 'simulation.gravity')).toContainText('changed, was 0 m/s²')
  await expect(appMain(page).locator('[data-test="worker-forecast"]')).toContainText('Then gravity takes the part.')

  await part(page, 'grand-piano').click()
  await dropButton(page).click()

  await expect(scene(page)).toHaveAttribute('data-phase', 'fall', afterADrop)
  await expect(scene(page).locator('[data-test="speed-lines"] line')).toHaveCount(4)
  await expect(sign(page)).toContainText('Falling')
  await expect(verdict(page)).toHaveText('The worker held it over the ledge, then let go. Gravity did the rest.')
  await expect(summary(page)).toHaveText('Grand piano: piano, 480 kg. Held for 3 s. Fell in 2.02 s.')
  await expect(scene(page)).toHaveAttribute('data-phase', 'landed')
  await expect(sign(page)).toHaveText('Landed')

  // The drop of before the scenario is still what it was.
  await expect(dropRows(page)).toHaveCount(2)
  await expect(dropRows(page).nth(1)).toContainText('Held for 3 s · Drifted off')
})

test('with hang-time the anvil hangs for eight seconds before the worker lets go', async ({ page }) => {
  test.setTimeout(forAScenario)
  await openCad(page)

  await page.evaluate(() => window.exhibitionMock!.startRunAsOther('hang-time'))
  await expect(dial(page, 'job.suspend.hangTimeMs')).toContainText('8 s', afterAPoll)
  await expect(dial(page, 'job.suspend.hangTimeMs')).toContainText('changed, was 3 s')
  await expect(settingRow(page, 'physics.gravityDelayMs').locator('[data-test="value"]')).toHaveText('8000')

  await part(page, 'anvil-100t').click()
  await dropButton(page).click()

  // More is left on the countdown than a drop at the baseline ever has.
  await expect(sign(page).locator('[data-test="sign-countdown"]')).toHaveText(/^[4-7]\.\d s$/)
  await expect(scene(page)).toHaveAttribute('data-phase', 'hang')

  await skipButton(page).click()
  await expect(summary(page)).toHaveText('Hundred-ton anvil: anvil, 100,000 kg. Held for 8 s. Drifted off.')
})

test('with less motion a drop is three still pictures with the numbers', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await openCad(page)

  await part(page, 'safe').click()
  await dropButton(page).click()

  const stills = ledge(page).getByRole('list', { name: 'The drop in three pictures' })
  await expect(stills.getByRole('listitem')).toHaveCount(3)
  await expect(stills.getByRole('listitem').nth(0)).toContainText('The worker holds it for 3 s.')
  await expect(stills.getByRole('listitem').nth(1)).toContainText('Then the worker lets go.')
  await expect(stills.getByRole('listitem').nth(2)).toContainText('Nothing pulls. It drifts off.')
  await expect(stills.getByRole('img')).toHaveCount(3)
  // Nothing moves, so nothing is left to wait for or to skip.
  await expect(verdict(page)).toHaveText(
    'The worker held it over the ledge, then let go. Nothing pulled, so it drifted off.',
  )
  await expect(skipButton(page)).toHaveCount(0)
  await expectAccessible(page)
})

test('LooneyCAD has one tenant, and an address with another key opens it all the same', async ({ page }) => {
  await openCad(page)

  await expect(tenantSwitcher(page).getByRole('link')).toHaveCount(1)
  await expect(tenantLink(page, anvilLogistics)).toHaveAttribute('aria-current', 'true')
  await expect(tenantBand(page)).toContainText('Acme Corp · Anvil Logistics')
  await dropAndSkip(page, 'safe')

  // The switcher writes the tenant into the address; the drops of the session stay.
  await tenantLink(page, anvilLogistics).click()
  await expect(page).toHaveURL(new RegExp(`/apps/cad\\?tenant=${anvilLogistics}$`))
  await expect(tenantBand(page).getByRole('heading')).toHaveText(title)
  await expect(dropRows(page)).toHaveCount(1)

  // A key of another Department: LooneyCAD has none there, and shows the one it has.
  await openApp(page, '/apps/cad?tenant=exe.acme.cad.rocket-skates', 'member')
  await expect(page.locator('[data-test="unknown-tenant"]')).toBeVisible()
  await expect(tenantBand(page).getByRole('heading')).toHaveText(title)
  await expect(dropButton(page)).toBeEnabled()
})

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(`${colorScheme}: LooneyCAD`, () => {
    test.use({ colorScheme })

    test('has no serious accessibility violations before a drop, during one and after it', async ({ page }) => {
      await openCad(page)
      await expectAccessible(page)

      await part(page, 'anvil-100t').click()
      await dropButton(page).click()
      await expect(sign(page)).toContainText('The worker holds it')
      await expectAccessible(page)

      // No Skip here: on a busy machine axe can take longer than the rest of the scene, and the button is gone.
      await expect(verdict(page)).toBeVisible(afterADrop)
      await expectAccessible(page)
    })

    test('has no serious accessibility violations while a scenario marks what changed', async ({ page }) => {
      test.setTimeout(forAScenario)
      await openCad(page)

      await page.evaluate(() => window.exhibitionMock!.startRunAsOther('hang-time'))
      await expect(dial(page, 'job.suspend.hangTimeMs')).toContainText('changed, was 3 s', afterAPoll)
      await expectAccessible(page)
    })
  })
}
