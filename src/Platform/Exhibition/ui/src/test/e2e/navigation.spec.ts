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

test('every page has a title of its own, and a step of the wizard too', async ({ page }) => {
  for (const [path, title] of [
    ['/', 'Wizard: Welcome · 2S Exhibition'],
    ['/?step=apps', 'Wizard: Applications · 2S Exhibition'],
    ['/apps', 'Applications · 2S Exhibition'],
    ['/apps/cad', 'LooneyCAD · 2S Exhibition'],
    ['/apps/director', 'No such application · 2S Exhibition'],
    ['/scenarios', 'Scenarios · 2S Exhibition'],
    ['/scenarios/kaboom', 'Scenario kaboom · 2S Exhibition'],
    ['/nowhere/at/all', 'Page not found · 2S Exhibition'],
  ] as const) {
    await openApp(page, path)
    await expect(page).toHaveTitle(title)
  }

  // A step is a history entry of its own, so it has a title of its own.
  await openApp(page, '/')
  await page.getByRole('button', { name: 'Next', exact: true }).click()
  await expect(page).toHaveTitle('Wizard: Account · 2S Exhibition')
  await page.goBack()
  await expect(page).toHaveTitle('Wizard: Welcome · 2S Exhibition')
})

test('going to another page by keyboard moves the focus to that page, and the title follows', async ({ page }) => {
  await openApp(page, '/?step=apps')
  const main = page.locator('main#main')
  // The first page moves no focus: the browser reads it as it loads.
  await expect(main).not.toBeFocused()

  await page.getByRole('link', { name: 'Open LooneyCAD' }).focus()
  await page.keyboard.press('Enter')

  await expect(page).toHaveURL(/\/apps\/cad$/)
  await expect(page).toHaveTitle('LooneyCAD · 2S Exhibition')
  // Not on the link that is gone, and not lost on the body: a screen reader goes on from the start of the page.
  await expect(main).toBeFocused()
  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: 'All applications' })).toBeFocused()

  // The same with the browser's Back.
  await page.goBack()
  await expect(page).toHaveTitle('Wizard: Applications · 2S Exhibition')
  await expect(main).toBeFocused()

  // A step of the wizard is the same page: the focus goes to the heading of the step, as before.
  await page.getByRole('button', { name: 'Next', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Change a value, see what happens', level: 2 })).toBeFocused()
})

test('a link of the header leads to its page with the focus on the page', async ({ page }, testInfo) => {
  await openApp(page, '/')

  const menu = await headerMenu(page, testInfo)
  await menu.getByRole('link', { name: 'Scenarios' }).click()

  await expect(page).toHaveTitle('Scenarios · 2S Exhibition')
  await expect(page.getByRole('heading', { name: 'The scenarios', level: 1 })).toBeVisible()
  await expect(page.locator('main#main')).toBeFocused()

  // The menu of a phone is a dialog, which gives the focus back to its button when it closes. After a link it does
  // not: the focus is on the page. After Escape it is on the button, as a dialog should.
  if (isMobile(testInfo)) {
    const toggle = page.getByRole('banner').getByRole('button', { name: 'Open menu' })
    await toggle.click()
    await expect(page.getByRole('dialog')).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(page.getByRole('dialog')).toHaveCount(0)
    await expect(toggle).toBeFocused()
  }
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
