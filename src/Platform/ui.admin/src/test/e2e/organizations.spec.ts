import { expect, test, type Locator, type Page } from '@playwright/test'
import { expectAccessible, goto, openApp } from './support'

// The type of an organization, its plan and its features (424-458): a personal organization of the dialog "New
// organization", its switch to a commercial one, and the way of a private person to both.

const heading = (page: Page, name: string) => page.getByRole('heading', { name, exact: true })
/** The badges next to the name of the organization on its overview. */
const header = (page: Page, organization: string) => heading(page, organization).locator('..')
const plan = (page: Page, name = 'Plan and features') => page.getByRole('region', { name, exact: true })
const feature = (section: Locator, name: string) => section.getByRole('listitem').filter({ hasText: name })

async function openNewOrganization(page: Page): Promise<Locator> {
  await page.getByRole('button', { name: 'New organization' }).click()
  const dialog = page.getByRole('dialog', { name: 'New organization' })
  await expect(dialog).toBeVisible()
  return dialog
}

async function create(dialog: Locator, organization: string, project: string): Promise<void> {
  await dialog.getByRole('textbox', { name: 'Organization' }).fill(organization)
  await dialog.getByRole('textbox', { name: 'First project' }).fill(project)
  await dialog.getByRole('button', { name: 'Create organization' }).click()
}

const type = (dialog: Locator, name: 'Personal' | 'Commercial') =>
  dialog.getByRole('radiogroup', { name: 'Type' }).getByRole('radio', { name, exact: true })

test('a personal organization is created once, and becomes a commercial one after a confirmation', async ({ page }) => {
  await openApp(page, '/orgs')
  let dialog = await openNewOrganization(page)
  await expect(type(dialog, 'Commercial')).toBeChecked()
  await type(dialog, 'Personal').click()
  const created = page.waitForRequest(
    (request) => request.method() === 'POST' && new URL(request.url()).pathname.endsWith('/access/points'),
  )
  await create(dialog, 'ada-home', 'garden')
  expect((await created).postDataJSON()).toEqual({
    Organization: 'ada-home',
    OrganizationType: 'Personal',
    Project: 'garden',
  })
  await expect(page).toHaveURL(/\/ada-home\/garden\/default\/annotations$/)

  // An account has one personal organization: the API names it, and the name of the new one is not at fault.
  await goto(page, '/orgs')
  dialog = await openNewOrganization(page)
  await type(dialog, 'Personal').click()
  await create(dialog, 'ada-car', 'trips')
  await expect(dialog.getByRole('alert')).toContainText(/has a personal organization already, 'ada-home'/)
  await expect(dialog.getByText('This organization already exists')).toHaveCount(0)

  // The operator gave it a personal plan.
  await page.evaluate(() =>
    window.storytellerMock!.setPlan('ada-home', { Plan: 'PersonalPlus', IntroducedAt: new Date().toISOString() }),
  )
  await goto(page, '/ada-home')
  await expect(header(page, 'ada-home').getByText('Personal', { exact: true })).toBeVisible()
  await expect(plan(page).getByText('Plan: Plus', { exact: true })).toBeVisible()
  await expect(feature(plan(page), 'BYOK secrets')).toContainText('Included')

  // Cancel changes nothing.
  await page.getByRole('button', { name: 'Switch to commercial' }).click()
  const question = page.getByRole('dialog', { name: 'Switch to commercial' })
  await expect(question).toContainText('ada-home becomes a commercial organization.')
  await expect(question).toContainText('Its personal plan ends. Then it has the free commercial plan')
  await expect(question).toContainText('Only the operator of the platform can change a commercial organization back')
  await question.getByRole('button', { name: 'Cancel' }).click()
  await expect(question).toBeHidden()
  await expect(header(page, 'ada-home').getByText('Personal', { exact: true })).toBeVisible()

  await page.getByRole('button', { name: 'Switch to commercial' }).click()
  await question.getByRole('button', { name: 'Switch to commercial' }).click()
  await expect(question).toBeHidden()
  await expect(page.getByText('ada-home is a commercial organization now', { exact: true }).first()).toBeVisible()
  await expect(header(page, 'ada-home').getByText('Commercial', { exact: true })).toBeVisible()
  await expect(plan(page).getByText('Plan: Free', { exact: true })).toBeVisible()
  await expect(feature(plan(page), 'Machines with a certificate')).toContainText(/Existing machines work until /)
  await expect(page.getByRole('button', { name: 'Switch to commercial' })).toHaveCount(0)
  // The focus was on the button that is gone.
  await expect(heading(page, 'ada-home')).toBeFocused()

  await goto(page, '/ada-home/audit')
  await expect(page.getByText('Organization type changed', { exact: true }).first()).toBeVisible()
})

test('a private person has a personal organization, and signs up as a business before a commercial one', async ({
  page,
}) => {
  await openApp(page, '/onboarding?step=organization', 'new-user')
  await page.getByRole('radio', { name: 'As a private person', exact: true }).click()
  await page.getByRole('checkbox', { name: 'I am at least 18 years old.' }).click()
  await page.getByRole('textbox', { name: 'Organization' }).fill('ada-home')
  await page.getByRole('textbox', { name: 'First project' }).fill('garden')
  await page.getByRole('button', { name: 'Create and continue' }).click()
  await expect(page).toHaveURL(/\/ada-home\/garden\/default\/annotations$/)

  // The overview says what comes first instead of a button that the API would refuse.
  await goto(page, '/ada-home')
  await expect(header(page, 'ada-home').getByText('Personal', { exact: true })).toBeVisible()
  await expect(page.getByText('You signed up as a private person, so first')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Switch to commercial' })).toHaveCount(0)
  await expectAccessible(page)

  // So does the dialog, whose link opens the account page.
  await goto(page, '/orgs')
  const dialog = await openNewOrganization(page)
  await expect(type(dialog, 'Personal')).toBeChecked()
  await expect(type(dialog, 'Commercial')).toBeDisabled()
  await expectAccessible(page)
  await dialog.getByRole('link', { name: 'switch your account to business' }).click()
  await expect(page).toHaveURL('/account')
  await expect(dialog).toBeHidden()
  await page.getByRole('button', { name: 'Switch to business' }).click()
  await page.getByRole('button', { name: 'Sign up as a business' }).click()
  await expect(page.getByText('You signed up as a business.', { exact: true }).first()).toBeVisible()

  await goto(page, '/ada-home')
  await expect(page.getByRole('button', { name: 'Switch to commercial' })).toBeVisible()
})

test('the overview of an organization shows its plan and what it can use', async ({ page }) => {
  await openApp(page, '/gatherly', 'showcase')
  const section = plan(page)
  await expect(section.getByText('Plan: Starter', { exact: true })).toBeVisible()
  await expect(section.getByRole('listitem')).toHaveCount(9)
  await expect(feature(section, 'Federated machines')).toContainText('Included')
  await expect(feature(section, 'HSM secrets')).toContainText(/Add-on\s*Ends on /)
  await expect(feature(section, 'HYOK secrets')).toContainText('Not in the plan')
  await expect(feature(section, 'Single sign-on')).toContainText('Not offered')

  // No plan decides about the others.
  await goto(page, '/fabrikam')
  await expect(plan(page, 'Features').getByText(/^No plan limits this organization/)).toBeVisible()
})
