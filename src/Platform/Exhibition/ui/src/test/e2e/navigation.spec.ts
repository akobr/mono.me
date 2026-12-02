import { expect, test } from '@playwright/test'
import { headerMenu, isMobile, openApp, watch } from './support'

// The frame around the pages (spec 5.2): the header on a desktop and behind the menu of a phone, the pages of the
// applications and the scenarios, and the addresses that are no page.

test('the header leads to the wizard, the applications, the scenarios and the admin UI', async ({ page }, testInfo) => {
  await openApp(page, '/')
  await expect(page.getByRole('banner').getByRole('link', { name: '2S Exhibition' })).toBeVisible()

  let menu = await headerMenu(page, testInfo)
  await expect(menu.getByRole('link', { name: 'Admin UI' })).toHaveAttribute('href', /\/mock\/admin$/)
  await expect(menu.getByRole('link', { name: 'Admin UI' })).toHaveAttribute('target', '_blank')
  await menu.getByRole('link', { name: 'Applications' }).click()

  await expect(page).toHaveURL(/\/apps$/)
  await expect(page.getByRole('heading', { name: 'The applications', level: 1 })).toBeVisible()
  // The menu of a phone closes when the page changes.
  await expect(page.getByRole('dialog')).toHaveCount(0)

  menu = await headerMenu(page, testInfo)
  await menu.getByRole('link', { name: 'Scenarios' }).click()
  await expect(page.getByRole('heading', { name: 'The scenarios', level: 1 })).toBeVisible()
  await expect(page.locator('[data-test="scenario-catalog"]')).toBeVisible()

  menu = await headerMenu(page, testInfo)
  await menu.getByRole('link', { name: 'Wizard' }).click()
  await expect(page.getByRole('heading', { name: 'Welcome to the exhibition', level: 2 })).toBeVisible()
})

test('a phone gets the links behind a menu button, a desktop in the header', async ({ page }, testInfo) => {
  await openApp(page, '/apps')

  const inHeader = page.getByRole('banner').getByRole('link', { name: 'Scenarios' })
  const toggle = page.getByRole('banner').getByRole('button', { name: 'Open menu' })

  if (isMobile(testInfo)) {
    await expect(inHeader).toBeHidden()
    await expect(toggle).toBeVisible()
  } else {
    await expect(inHeader).toBeVisible()
    await expect(toggle).toBeHidden()
  }
})

test('a visitor gets the way to the account step from the header, which starts no sign-in', async ({
  page,
}, testInfo) => {
  const seen = watch(page)
  await openApp(page, '/apps')

  const menu = await headerMenu(page, testInfo)
  await menu.getByRole('link', { name: 'Sign in' }).click()

  await expect(page.getByRole('heading', { name: 'Get an account', level: 2 })).toBeVisible()
  expect(seen.addresses).not.toContain('/callback')
})

test('the applications page shows four cards, each with its page', async ({ page }) => {
  await openApp(page, '/apps')

  const cards = page.getByRole('list', { name: 'Applications' }).getByRole('listitem')
  await expect(cards).toHaveCount(4)
  await expect(cards.getByRole('heading', { level: 2 })).toHaveText([
    'LooneyCAD',
    'BoomDesk and LairForce CRM',
    'ToonDayHR and HammockHR',
    'ScorpioSlack',
  ])

  for (const [link, path, title] of [
    ['Open BoomDesk and LairForce CRM', '/apps/crm', 'BoomDesk and LairForce CRM'],
    ['Open ToonDayHR and HammockHR', '/apps/hr', 'ToonDayHR and HammockHR'],
    ['Open ScorpioSlack', '/apps/social', 'ScorpioSlack'],
  ] as const) {
    await page.getByRole('link', { name: link }).click()
    await expect(page).toHaveURL(new RegExp(`${path}$`))
    await expect(page.getByRole('heading', { name: title, level: 1 })).toBeVisible()
    await page.getByRole('link', { name: 'All applications' }).click()
    await expect(page.getByRole('heading', { name: 'The applications', level: 1 })).toBeVisible()
  }
})

test('an application that does not exist is a page that is not there', async ({ page }) => {
  await openApp(page, '/apps/director')

  await expect(page.getByRole('heading', { name: 'No such application', level: 1 })).toBeVisible()
  await expect(page.getByText('The exhibition has no application named "director".')).toBeVisible()
  await page.getByRole('link', { name: 'All applications' }).click()
  await expect(page).toHaveURL(/\/apps$/)
})

test('a scenario has its page, with the way back to the catalog', async ({ page }) => {
  await openApp(page, '/scenarios/kaboom')

  await expect(page.getByRole('heading', { name: 'Scenario kaboom', level: 1 })).toBeVisible()
  await expect(page.locator('[data-test="scenario-stage"]')).toBeVisible()
  await page.getByRole('link', { name: 'All scenarios' }).click()
  await expect(page).toHaveURL(/\/scenarios$/)
})

test('an address that is no page says so and leads to the wizard', async ({ page }) => {
  await openApp(page, '/mock/admin/fourth-wall/toons-and-tyrants/stage/annotations')

  await expect(page.getByRole('heading', { name: 'Page not found', level: 1 })).toBeVisible()
  await expect(
    page.getByText('Nothing lives at /mock/admin/fourth-wall/toons-and-tyrants/stage/annotations.'),
  ).toBeVisible()
  await page.getByRole('link', { name: 'To the wizard' }).click()
  await expect(page.getByRole('heading', { name: 'Welcome to the exhibition', level: 2 })).toBeVisible()
})

test('the color mode button switches the theme and a reload keeps it', async ({ page }) => {
  await openApp(page, '/')
  const html = page.locator('html')
  await expect(html).not.toHaveClass(/dark/)

  await page.getByRole('banner').getByRole('button', { name: 'Switch to dark mode' }).click()
  await expect(html).toHaveClass(/dark/)

  await page.reload()
  await expect(html).toHaveClass(/dark/)
  await expect(page.getByRole('banner').getByRole('button', { name: 'Switch to light mode' })).toBeVisible()
})
