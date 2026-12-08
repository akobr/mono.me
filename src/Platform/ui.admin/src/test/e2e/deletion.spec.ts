import { expect, test, type Locator, type Page, type TestInfo } from '@playwright/test'
import { deleteAccessPoint, deleteView, goto, isMobile, openApp } from './support'

// Deleting organizations and projects, and the deep links into deleted targets (424-390, spec section 19), in the
// default dataset: Ada is the Owner of acme and acme/billing, a Contributor of acme/shipping, which she may delete as
// the Owner of acme, and a Reader of northwind/portal, whose organization she does not own. The mock API purges at once
// when Delete now asks for it. The Views page's deletions are in views.spec.ts, the Danger zone per role in
// settings.spec.ts.

const day = String.raw`\d{4}-\d{2}-\d{2}`

const dangerZone = (page: Page) => page.locator('#danger-zone')

/** The deletion dialog, by its title: "Delete acme.billing?", "Delete acme.shipping now?". */
const deletionDialog = (page: Page, title: string) => page.getByRole('dialog', { name: title, exact: true })

/** Types the name into the dialog's confirmation and clicks its button, which waits for the exact name. */
async function confirmIn(dialog: Locator, name: string, button: string): Promise<void> {
  const submit = dialog.getByRole('button', { name: button, exact: true })
  const field = dialog.getByRole('textbox', { name: `Type ${name} to confirm`, exact: true })
  await expect(field).toHaveAttribute('placeholder', name)
  await field.fill(name.slice(0, -1))
  await expect(submit).toBeDisabled()
  await field.fill(name)
  await expect(submit).toBeEnabled()
  await submit.click()
}

/** The writes to the mock API from now on, with their query, without the API's base: `DELETE /access/points/acme`. */
function recordWrites(page: Page): string[] {
  const writes: string[] = []
  page.on('request', (request) => {
    const url = new URL(request.url())
    if (request.method() !== 'GET' && url.pathname.includes('/api/v1/')) {
      writes.push(`${request.method()} ${url.pathname.replace(/^.*\/api\/v1/, '')}${url.search}`)
    }
  })
  return writes
}

/** The card of a project on the organization's overview, by its key. */
const projectCard = (page: Page, key: string) => page.getByText(key, { exact: true })

/** An item of Recently deleted on the organization's settings, by its key. */
const recentlyDeleted = (page: Page, key: string) =>
  page.getByRole('listitem').filter({ has: page.getByText(key, { exact: true }) })

/** The navigation menu: the docked sidebar, or on a phone the slideover behind the menu button. */
async function menu(page: Page, testInfo: TestInfo): Promise<Locator> {
  if (isMobile(testInfo)) {
    await page.getByRole('button', { name: 'Open navigation' }).click()
    return page.getByRole('dialog')
  }
  return page.locator('nav').filter({ has: page.getByRole('link', { name: 'Organizations' }) })
}

test('an Owner deletes a project from its Danger zone, and Undo of the toast restores it', async ({ page }) => {
  await openApp(page, '/acme/billing/settings#danger-zone')
  const zone = dangerZone(page)
  await expect(zone.getByRole('heading', { name: 'Danger zone', exact: true })).toBeVisible()
  await expect(zone.getByText(/Deletes the project with its views, annotations, configurations/)).toBeVisible()

  // Cancel sends nothing.
  const writes = recordWrites(page)
  await zone.getByRole('button', { name: 'Delete project', exact: true }).click()
  const dialog = deletionDialog(page, 'Delete acme.billing?')
  await expect(dialog).toBeVisible()
  await expect(dialog.getByText('It deletes', { exact: true })).toBeVisible()
  await expect(dialog.getByText('2 views', { exact: true })).toBeVisible()
  await expect(dialog.getByText('3 members', { exact: true })).toBeVisible()
  await dialog.getByRole('button', { name: 'Cancel', exact: true }).click()
  await expect(dialog).toHaveCount(0)
  expect(writes).toEqual([])

  await zone.getByRole('button', { name: 'Delete project', exact: true }).click()
  await confirmIn(deletionDialog(page, 'Delete acme.billing?'), 'acme.billing', 'Delete project')

  // The organization's overview, without the project; the toast says until when it is restorable.
  await expect(page).toHaveURL(/\/acme$/)
  await expect(page.getByText('Project acme.billing deleted', { exact: true })).toBeVisible()
  await expect(page.getByText(new RegExp(`^Restorable in the organization's settings until ${day}\\.$`))).toBeVisible()
  expect(writes).toEqual(['DELETE /access/points/acme.billing?confirm=acme.billing'])
  await expect(projectCard(page, 'acme.shipping')).toBeVisible()
  await expect(projectCard(page, 'acme.billing')).toHaveCount(0)

  await page.getByRole('button', { name: 'Undo', exact: true }).click()
  await expect(page.getByText('Project acme.billing restored', { exact: true })).toBeVisible()
  expect(writes).toEqual([
    'DELETE /access/points/acme.billing?confirm=acme.billing',
    'POST /access/points/acme.billing/restore?confirm=acme.billing',
  ])
  await expect(projectCard(page, 'acme.billing')).toBeVisible()

  await goto(page, '/acme/billing/settings')
  await expect(page.getByRole('textbox', { name: 'Description', exact: true })).toHaveValue(/^Billing of Acme's/)
})

test('the Owner of the organization deletes a project and restores it from Recently deleted', async ({ page }) => {
  // Ada is a Contributor of acme/shipping: the Danger zone is hers as the Owner of acme.
  await openApp(page, '/acme/shipping/settings')
  await dangerZone(page).getByRole('button', { name: 'Delete project', exact: true }).click()
  await confirmIn(deletionDialog(page, 'Delete acme.shipping?'), 'acme.shipping', 'Delete project')
  await expect(page).toHaveURL(/\/acme$/)
  await expect(page.getByText('Project acme.shipping deleted', { exact: true })).toBeVisible()
  await expect(projectCard(page, 'acme.shipping')).toHaveCount(0)

  await goto(page, '/acme/settings')
  await expect(page.getByRole('heading', { name: 'Recently deleted', exact: true })).toBeVisible()
  const item = recentlyDeleted(page, 'acme.shipping')
  await expect(item.getByText('project', { exact: true })).toBeVisible()
  await expect(item).toContainText('by Ada Lovelace')
  await expect(item).toContainText(new RegExp(`The purge starts on ${day}\\.`))

  await item.getByRole('button', { name: 'Restore', exact: true }).click()
  await expect(page.getByText('Project acme.shipping restored', { exact: true })).toBeVisible()
  await expect(page.getByText('Nothing of this organization was deleted recently.', { exact: true })).toBeVisible()

  await goto(page, '/acme')
  await expect(projectCard(page, 'acme.shipping')).toBeVisible()
})

test('Delete now purges a deleted project, which then cannot be restored', async ({ page }) => {
  await openApp(page, '/acme/settings')
  await deleteAccessPoint(page, 'acme.shipping')
  await goto(page, '/acme/settings')

  const item = recentlyDeleted(page, 'acme.shipping')
  await item.getByRole('button', { name: 'Delete now', exact: true }).click()
  const dialog = deletionDialog(page, 'Delete acme.shipping now?')
  await expect(
    dialog.getByText(
      'Its purge starts within a minute and cannot be undone: everything in the project is removed for good.',
    ),
  ).toBeVisible()
  const writes = recordWrites(page)
  await confirmIn(dialog, 'acme.shipping', 'Delete now')

  await expect(page.getByText('The purge of project acme.shipping starts', { exact: true })).toBeVisible()
  expect(writes).toEqual(['POST /access/points/acme.shipping/purge?confirm=acme.shipping'])
  await expect(page.getByText('Nothing of this organization was deleted recently.', { exact: true })).toBeVisible()

  // Its deep link tells when it was purged, and offers neither Restore nor Delete now.
  await goto(page, '/acme/shipping/default/annotations')
  await expect(page.getByRole('heading', { name: 'The project acme.shipping was deleted', exact: true })).toBeVisible()
  await expect(page.getByText(new RegExp(`^Deleted on ${day} by Ada Lovelace, purged on ${day}\\.$`))).toBeVisible()
  await expect(page.getByRole('button', { name: 'Restore', exact: true })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Delete now', exact: true })).toHaveCount(0)
})

test('an Owner deletes an organization with every project in it, and restores it on Organizations', async ({
  page,
}) => {
  await openApp(page, '/acme/settings')
  await page.getByRole('button', { name: 'Delete organization', exact: true }).click()
  const dialog = deletionDialog(page, 'Delete acme?')
  await expect(dialog.getByText('Every project of the organization goes with it (2)', { exact: true })).toBeVisible()
  await expect(dialog.getByRole('list').last().getByRole('listitem')).toHaveText(['acme.billing', 'acme.shipping'])
  await confirmIn(dialog, 'acme', 'Delete organization')

  await expect(page).toHaveURL(/\/orgs$/)
  await expect(page.getByText('Organization acme deleted', { exact: true })).toBeVisible()
  await expect(page.getByText(new RegExp(`^Restorable on Organizations until ${day}\\.$`))).toBeVisible()
  await expect(page.getByRole('link', { name: 'acme', exact: true })).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'northwind', exact: true })).toBeVisible()

  const section = page.locator('section').filter({
    has: page.getByRole('heading', { name: 'Recently deleted organizations', exact: true }),
  })
  await expect(section.getByRole('listitem')).toContainText(
    new RegExp(`^acme\\s*Deleted .+ with 2 projects\\. Restorable until ${day}\\.`),
  )
  await section.getByRole('button', { name: 'Restore acme', exact: true }).click()
  await expect(page.getByText('Organization acme restored', { exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'acme', exact: true })).toBeVisible()
  await expect(section).toHaveCount(0)

  await goto(page, '/acme')
  await expect(projectCard(page, 'acme.billing')).toBeVisible()
  await expect(projectCard(page, 'acme.shipping')).toBeVisible()
})

test('a deep link into a deleted project shows its deletion, and Restore opens the page again', async ({ page }) => {
  await openApp(page, '/acme')
  await deleteAccessPoint(page, 'acme.billing')
  await goto(page, '/acme/billing/default/annotations')

  await expect(page.getByRole('heading', { name: 'The project acme.billing was deleted', exact: true })).toBeVisible()
  await expect(
    page.getByText(new RegExp(`^Deleted on ${day} by Ada Lovelace, restorable until ${day}\\.$`)),
  ).toBeVisible()
  await expect(page.getByRole('button', { name: 'Delete now', exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Your organizations', exact: true })).toBeVisible()
  await expect(page.getByText('You have no access here', { exact: true })).toHaveCount(0)

  await page.getByRole('button', { name: 'Restore', exact: true }).click()
  await expect(page.getByText('Project acme.billing restored', { exact: true })).toBeVisible()
  await expect(page).toHaveURL(/\/acme\/billing\/default\/annotations$/)
  await expect(page.getByRole('heading', { name: 'The project acme.billing was deleted' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Reload the catalog' })).toBeEnabled()
})

test('a deep link into a deleted view shows its deletion with the views of the project', async ({ page }) => {
  await openApp(page, '/acme/billing/views')
  await deleteView(page, 'acme.billing', 'staging')
  await goto(page, '/acme/billing/staging/configurations')

  await expect(
    page.getByRole('heading', { name: 'The view staging of acme.billing was deleted', exact: true }),
  ).toBeVisible()
  await expect(
    page.getByText(new RegExp(`^Deleted on ${day} by Ada Lovelace, restorable until ${day}\\.$`)),
  ).toBeVisible()
  await page.getByRole('link', { name: 'Views of the project', exact: true }).click()
  await expect(page).toHaveURL(/\/acme\/billing\/views$/)
  await expect(page.getByRole('link', { name: 'staging', exact: true })).toHaveCount(0)
})

test('Organization settings is in the menu of an Owner and nowhere else', async ({ page }, testInfo) => {
  await openApp(page, '/acme')
  const link = (await menu(page, testInfo)).getByRole('link', { name: 'Organization settings', exact: true })
  await expect(link).toHaveAttribute('href', '/acme/settings')
  await link.click()
  await expect(page).toHaveURL(/\/acme\/settings$/)
  await expect(page.getByRole('button', { name: 'Delete organization', exact: true })).toBeVisible()

  // Ada is a Reader of a project of northwind, not of the organization itself.
  await goto(page, '/northwind/portal/settings')
  const navigation = await menu(page, testInfo)
  await expect(navigation.getByRole('link', { name: 'Overview', exact: true })).toHaveAttribute('href', '/northwind')
  await expect(navigation.getByRole('link', { name: 'Organization settings', exact: true })).toHaveCount(0)
})

test('a Reader gets no Danger zone, and the settings of an organization she does not own ask for nothing', async ({
  page,
}) => {
  await openApp(page, '/northwind/portal/settings')
  await expect(page.getByRole('heading', { name: 'Project', exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Danger zone', exact: true })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Delete project', exact: true })).toHaveCount(0)

  const reads: string[] = []
  page.on('request', (request) => {
    const path = new URL(request.url()).pathname
    if (path.includes('/deletion')) {
      reads.push(path)
    }
  })
  await goto(page, '/northwind/settings')
  await expect(page.getByRole('heading', { name: 'Owners only', exact: true })).toBeVisible()
  await expect(page.getByText('The settings of the organization are for its Owners.', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Delete organization', exact: true })).toHaveCount(0)
  await expect(page.getByRole('heading', { name: 'Recently deleted', exact: true })).toHaveCount(0)
  expect(reads).toEqual([])
})

test('the exhibition is not deleted, and the dialog says why', async ({ page }) => {
  await openApp(page, '/acme')
  // The deployment shows acme/billing as its exhibition; Settings asks for it once per page load.
  await page.evaluate(() => window.storytellerMock!.setExhibition({ Organization: 'acme', Project: 'billing' }))
  await goto(page, '/acme/billing/settings')

  await dangerZone(page).getByRole('button', { name: 'Delete project', exact: true }).click()
  const dialog = deletionDialog(page, 'Delete acme.billing?')
  await confirmIn(dialog, 'acme.billing', 'Delete project')
  await expect(
    dialog.getByText('The exhibition of this deployment uses this project, so it cannot be deleted or purged.', {
      exact: true,
    }),
  ).toBeVisible()
  await expect(dialog).toBeVisible()
  await expect(page).toHaveURL(/\/acme\/billing\/settings$/)

  await dialog.getByRole('button', { name: 'Cancel', exact: true }).click()
  await goto(page, '/acme')
  await expect(projectCard(page, 'acme.billing')).toBeVisible()
})

// 424-264: a stale sign-in asks "Confirm it's you" before the dialog opens, so the redirect loses nothing typed; after
// the return the delete is clicked again (writes are never replayed).
test('a stale sign-in is confirmed before the deletion dialog opens', async ({ page }) => {
  await openApp(page, '/acme/billing/settings')
  await page.evaluate(() => window.storytellerMock?.staleSignIn())
  const writes = recordWrites(page)

  await dangerZone(page).getByRole('button', { name: 'Delete project', exact: true }).click()
  const confirmation = page.getByRole('dialog', { name: "Confirm it's you" })
  await expect(confirmation).toBeVisible()
  await expect(deletionDialog(page, 'Delete acme.billing?')).toHaveCount(0)
  await confirmation.getByRole('button', { name: 'Sign in again' }).click()

  await expect(page.getByText('You signed in again').first()).toBeVisible()
  await expect(page).toHaveURL(/\/acme\/billing\/settings/)
  expect(writes).toEqual([])

  await dangerZone(page).getByRole('button', { name: 'Delete project', exact: true }).click()
  await confirmIn(deletionDialog(page, 'Delete acme.billing?'), 'acme.billing', 'Delete project')
  await expect(page).toHaveURL(/\/acme$/)
  await expect(page.getByText('Project acme.billing deleted', { exact: true })).toBeVisible()
})

// A sign-in that goes stale while the dialog is open: the API's 401 StepUpRequired opens "Confirm it's you" too, the
// dialog keeps the refusal, and nothing is deleted.
test('a delete refused for the step-up asks to confirm it is you and deletes nothing', async ({ page }) => {
  await openApp(page, '/acme/billing/settings')
  await dangerZone(page).getByRole('button', { name: 'Delete project', exact: true }).click()
  const dialog = deletionDialog(page, 'Delete acme.billing?')
  await expect(dialog.getByText('It deletes', { exact: true })).toBeVisible()
  await page.evaluate(() => window.storytellerMock?.staleSignIn())
  const writes = recordWrites(page)

  await confirmIn(dialog, 'acme.billing', 'Delete project')
  const confirmation = page.getByRole('dialog', { name: "Confirm it's you" })
  await expect(confirmation).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(confirmation).toHaveCount(0)
  await expect(
    dialog.getByText(
      'For your security, this needs a recent sign-in. Sign in again, then repeat it. A sign-in counts for 10 minutes.',
      { exact: true },
    ),
  ).toBeVisible()
  expect(writes).toEqual(['DELETE /access/points/acme.billing?confirm=acme.billing'])

  await page.evaluate(() => window.storytellerMock?.staleSignIn(false))
  await goto(page, '/acme')
  await expect(projectCard(page, 'acme.billing')).toBeVisible()
})
