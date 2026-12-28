import { expect, test, type Locator, type Page } from '@playwright/test'
import { deleteAccessPoint, goto, openApp, signedOut } from './support'

// Letting an AI app write in one project (424-335), in the default dataset: a request waits for acme.billing under the
// code 482-915-037, and an app may write in acme.shipping. A person opens the app's link, chooses how long and allows
// it, and revokes it on the Account page.

const link = '/account/ai-apps?code=482-915-037'

const aiApps = (page: Page) => page.locator('[data-ai-apps]')
const row = (page: Page, project: string) => aiApps(page).getByRole('listitem').filter({ hasText: project })
const question = (page: Page) => page.getByRole('heading', { name: 'Let an app write in acme.billing?', level: 1 })
const allow = (page: Page) => page.getByRole('button', { name: 'Allow', exact: true })

/** The writes to the mock API from now on, with their body: `POST /access/write-consents/approve {…}`. */
function recordWrites(page: Page): string[] {
  const writes: string[] = []
  page.on('request', (request) => {
    const url = new URL(request.url())
    if (request.method() !== 'GET' && url.pathname.includes('/api/v1/')) {
      writes.push(
        `${request.method()} ${url.pathname.replace(/^.*\/api\/v1/, '')}${url.search} ${request.postData() ?? ''}`.trim(),
      )
    }
  })
  return writes
}

test('a person opens the link of an app, allows it for a time, and revokes it on the account page', async ({
  page,
}) => {
  await openApp(page, '/orgs')
  await goto(page, link)
  const writes = recordWrites(page)

  await expect(question(page)).toBeVisible()
  await expect(
    page.getByText('https://assistant.example.com/.well-known/oauth-client/workspace-connector.json'),
  ).toBeVisible()
  await expect(page.getByText('482-915-037', { exact: true })).toBeVisible()
  await expect(page.getByText('Owner', { exact: true })).toBeVisible()
  await expect(page.getByRole('radio', { name: '1 day' })).toBeChecked()
  await expect(page.getByRole('radiogroup', { name: 'How long may it write?' })).toBeVisible()
  // Nothing of the page is wider than the window, the long client id included.
  expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0)

  await page.getByRole('radiogroup').getByText('8 hours', { exact: true }).click()
  await expect(page.getByRole('radio', { name: '8 hours' })).toBeChecked()
  await allow(page).click()

  // The address with the code is left, and Back does not return to it.
  await expect(page).toHaveURL(/\/account$/)
  await expect(page.getByText('The app may write in acme.billing', { exact: true })).toBeVisible()
  expect(writes).toEqual(['POST /access/write-consents/approve {"Code":"482-915-037","ExpiresInHours":8}'])
  // The time is rounded: in the first moments after the approval it is still the whole time.
  await expect(row(page, 'acme.billing')).toContainText(/ends in [78] hours/)
  await expect(row(page, 'acme.shipping')).toHaveCount(1)
  await page.goBack()
  await expect(page).toHaveURL(/\/orgs/)

  await goto(page, '/account')
  await aiApps(page).getByRole('button', { name: 'Revoke acme.billing' }).click()
  const dialog = page.getByRole('dialog', { name: 'Revoke write access to acme.billing?' })
  await expect(dialog).toBeVisible()
  await dialog.getByRole('button', { name: 'Revoke', exact: true }).click()
  await expect(page.getByText('Write access revoked', { exact: true })).toBeVisible()
  await expect(row(page, 'acme.billing')).toHaveCount(0)
  await expect(row(page, 'acme.shipping')).toHaveCount(1)

  // The organization's audit has both, with the app and the end in words.
  await goto(page, '/acme/audit')
  const revoked = page.getByRole('row').filter({ hasText: 'Write consent revoked' })
  await expect(revoked).toContainText('https://assistant.example.com')
  await expect(revoked).toContainText(/until \d{4}-\d{2}-\d{2} \d{2}:\d{2}/)
  await expect(page.getByRole('row').filter({ hasText: 'Write consent given' })).toHaveCount(1)

  // The code worked once.
  await goto(page, link)
  await expect(page.getByText('No request waits with this code', { exact: true })).toBeVisible()
  await expect(page.getByText(/You're signed in as ada@example\.com\./)).toBeVisible()
})

test('a sign-in that is not recent comes first, and the choice survives it', async ({ page }) => {
  await openApp(page, '/orgs')
  await goto(page, link)
  await page.evaluate(() => window.storytellerMock?.staleSignIn())
  await page.getByRole('radiogroup').getByText('7 days', { exact: true }).click()
  const writes = recordWrites(page)
  await allow(page).click()

  // Cancel gives the focus back to Allow, and the choice stays.
  const confirmation = page.getByRole('dialog', { name: "Confirm it's you" })
  await expect(confirmation).toBeVisible()
  await confirmation.getByRole('button', { name: 'Cancel' }).click()
  await expect(allow(page)).toBeFocused()
  await expect(page.getByRole('radio', { name: '7 days' })).toBeChecked()

  await allow(page).click()
  await expect(confirmation).toBeVisible()
  await confirmation.getByRole('button', { name: 'Sign in again' }).click()

  await expect(page.getByText('You signed in again').first()).toBeVisible()
  await expect(page).toHaveURL(/\/account\/ai-apps\?code=482-915-037$/)
  await expect(page.getByRole('radio', { name: '7 days' })).toBeChecked()
  // The choice is back, and nothing was allowed without another click.
  expect(writes.filter((write) => write.includes('/approve'))).toEqual([])

  await allow(page).click()
  await expect(page).toHaveURL(/\/account$/)
  await expect(row(page, 'acme.billing')).toContainText(/ends (in 6 days|next week)/)
})

test('a signed-out person comes back to the request after the sign-in', async ({ page }) => {
  await signedOut(page)
  await openApp(page, link)

  await expect(question(page)).toBeVisible()
  await expect(page).toHaveURL(/\/account\/ai-apps\?code=482-915-037/)
  await expect(page.getByRole('radio', { name: '1 day' })).toBeChecked()
})

test('a code is typed as well, and Don’t allow leaves the request alone', async ({ page }) => {
  await openApp(page, '/account/ai-apps')
  const field = page.getByRole('textbox', { name: 'Code' })
  await expect(field).toBeFocused()

  await field.fill('BCDF-GHJK')
  await field.press('Enter')
  await expect(page.getByText(/One with letters signs in a device/)).toBeVisible()

  await field.fill('482915037')
  await field.press('Enter')
  // The answer takes the place of the field, and its focus.
  await expect(question(page)).toBeFocused()

  const writes = recordWrites(page)
  await page.getByRole('link', { name: "Don't allow" }).click()
  await expect(page).toHaveURL(/\/account$/)
  await expect(row(page, 'acme.shipping')).toHaveCount(1)
  await expect(row(page, 'acme.billing')).toHaveCount(0)
  expect(writes).toEqual([])
})

test('a deleted project is refused with what the API says', async ({ page }) => {
  await openApp(page, '/orgs')
  await goto(page, link)
  await expect(question(page)).toBeVisible()
  await deleteAccessPoint(page, 'acme.billing')
  await allow(page).click()

  const refusal = page.getByRole('alert').filter({ hasText: 'The app was not allowed to write' })
  await expect(refusal).toContainText(/The project 'acme\.billing' was deleted on .+; it is restorable until/)
  await expect(page).toHaveURL(/\/account\/ai-apps/)
  await expect(allow(page)).toBeFocused()
})

test('the longest client id wraps on every screen that shows it', async ({ page }) => {
  // 256 characters without a place to break; an id has no spaces.
  const clientId = `https://assistant.example.com/${'a'.repeat(226)}`
  expect(clientId).toHaveLength(256)
  // The list of the card seeds the apps of the mock.
  await openApp(page, '/account')
  await expect(row(page, 'acme.shipping')).toBeVisible()
  await page.evaluate((id) => {
    const key = Object.keys(sessionStorage).find((name) => name.startsWith('2s-admin:mock-db'))!
    const db = JSON.parse(sessionStorage.getItem(key)!)
    db.aiApps.consents[0].ClientId = id
    db.aiApps.requests[0].ClientId = id
    sessionStorage.setItem(key, JSON.stringify(db))
  }, clientId)

  const overflow = () => page.evaluate(() => document.documentElement.scrollWidth - innerWidth)
  const fits = async (scope: Locator) => {
    const id = scope.getByText(clientId, { exact: true })
    await expect(id).toBeVisible()
    expect(await id.evaluate((element) => element.scrollWidth - element.clientWidth)).toBeLessThanOrEqual(0)
    expect(await overflow()).toBeLessThanOrEqual(0)
  }

  await goto(page, link)
  await fits(page.locator('dl'))
  await goto(page, '/account')
  await fits(aiApps(page))
  await aiApps(page)
    .getByRole('listitem')
    .filter({ hasText: clientId })
    .getByRole('button', { name: /^Revoke/ })
    .click()
  await fits(page.getByRole('dialog'))
})
