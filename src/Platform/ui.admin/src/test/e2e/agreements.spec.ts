import { expect, test, type Page } from '@playwright/test'
import { expectAccessible, goto, openApp } from './support'

// The agreements an account accepts (424-279): the one-time question of an account that hasn't accepted the current
// versions, over the shell of any page, and the record on the Account page. The admin UI loads the agreements once per
// page load, so a test changes them through the mock and opens the page again.

const question = (page: Page, title: string) => page.getByRole('dialog', { name: title })
const userMenu = (page: Page) => page.getByRole('button', { name: 'User menu for Ada Lovelace' })
/** The card of the Account page; found with the page under an open question too, which hides it from the roles. */
const agreementsCard = (page: Page) =>
  page
    .getByRole('heading', { name: 'Agreements', exact: true, level: 2, includeHidden: true })
    .locator("xpath=ancestor::*[@data-slot='root'][1]")

test('new versions of the agreements are asked once, and the Account page lists every acceptance', async ({ page }) => {
  await openApp(page, '/orgs')
  await expect(userMenu(page)).toBeVisible()
  // Ada accepted version 0.1 of both with her first organization: nobody asks her.
  await expect(page.getByRole('dialog')).toHaveCount(0)

  await page.evaluate(() => window.storytellerMock!.setAgreements('0.2', '0.2'))
  await goto(page, '/orgs')

  const dialog = question(page, 'Our agreements changed')
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('link', { name: 'Customer License Agreement', exact: true })).toHaveAttribute(
    'href',
    'https://42for.software/legal/customer-license-agreement',
  )
  await expect(dialog.getByRole('link', { name: 'Data Processing Agreement', exact: true })).toHaveAttribute(
    'target',
    '_blank',
  )
  await expect(dialog.getByText('Version 0.2', { exact: true })).toHaveCount(2)
  await expectAccessible(page)

  // It can't be dismissed: Escape leaves it open, and it has no Close.
  await page.keyboard.press('Escape')
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('button', { name: 'Close' })).toHaveCount(0)

  const accepted = page.waitForRequest(
    (request) => request.method() === 'POST' && new URL(request.url()).pathname.endsWith('/access/account/agreements'),
  )
  await dialog.getByRole('button', { name: 'Accept and continue' }).click()
  // In the account's capacity: Ada signed up as a business (424-357).
  expect((await accepted).postDataJSON()).toEqual({
    CustomerLicenseVersion: '0.2',
    DataProcessingVersion: '0.2',
    SignedUpAs: 'Business',
  })
  await expect(dialog).toBeHidden()
  await expect(userMenu(page)).toBeVisible()

  // Asked once: the next page load asks nothing.
  await goto(page, '/account')
  await expect(page.getByRole('dialog')).toHaveCount(0)
  const items = agreementsCard(page).getByRole('listitem')
  await expect(items).toHaveCount(2)
  await expect(items.nth(0)).toContainText(
    'Customer License Agreement 0.2 and Data Processing Agreement 0.2 as a business',
  )
  await expect(items.nth(0)).toContainText('when you signed in')
  await expect(items.nth(1)).toContainText(
    'Customer License Agreement 0.1 and Data Processing Agreement 0.1 as a business',
  )
  await expect(items.nth(1)).toContainText('when you created your organization')
})

test('an account that accepted nothing is asked to accept the agreements, and may sign out instead', async ({
  page,
}) => {
  await openApp(page, '/orgs')
  await expect(userMenu(page)).toBeVisible()
  await page.evaluate(() => window.storytellerMock!.forgetAgreements())

  await goto(page, '/account')
  const dialog = question(page, 'Accept the agreements')
  await expect(dialog).toBeVisible()
  await expect(dialog.getByText('Version 0.1', { exact: true })).toHaveCount(2)
  // The page under the question says what is missing.
  await expect(agreementsCard(page).getByText("You haven't accepted the agreements yet.")).toBeAttached()

  await dialog.getByRole('button', { name: 'Sign out' }).click()

  await expect(page).toHaveURL(/\/login/)
  await expect(page.getByRole('heading', { name: 'Sign in to 2S Admin' })).toBeVisible()
})
