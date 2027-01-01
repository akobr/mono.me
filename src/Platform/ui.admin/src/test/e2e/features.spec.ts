import { expect, test, type Locator, type Page } from '@playwright/test'
import type { MachineCredentialKind } from '@42for.net/2splatform.sdk'
import { goto, isMobile, openApp, type MockPlan } from './support'

// The machine kinds and the secret levels that an organization can use (424-458), in the settings of a project, its
// machines and its secrets. The seeded project enables API keys and Federated, and allows Standard, HSM and HYOK.
const settings = '/acme/billing/settings'
const machines = '/acme/billing/machines'

const day = 86_400_000
const ago = (days: number) => new Date(Date.now() - days * day).toISOString()
/** The free plan of a commercial organization: only machines with an API key and client credentials. */
const freePlan = (introducedDaysAgo: number): MockPlan => ({
  Plan: 'CommercialFree',
  IntroducedAt: ago(introducedDaysAgo),
})

const notInPlan = "The plan of the organization doesn't include it."
const notOffered = "This deployment doesn't offer it."

const setPlan = (page: Page, plan: MockPlan | null) =>
  page.evaluate((value) => window.storytellerMock!.setPlan('acme', value), plan)
const kind = (page: Page, name: string) => page.getByRole('checkbox', { name, exact: true })
const level = (page: Page, name: string) => page.getByRole('switch', { name: `Allow ${name}`, exact: true })
const planNotice = (scope: Page | Locator) => scope.getByTestId('machine-plan-notice')

async function saveMachinePolicy(page: Page) {
  await page.getByRole('button', { name: 'Save machine policy' }).click()
}

async function openNewMachine(page: Page): Promise<Locator> {
  await page.getByRole('button', { name: 'New machine' }).first().click()
  const dialog = page.getByRole('dialog', { name: 'New machine access' })
  await expect(dialog).toBeVisible()
  return dialog
}

test('a credential kind that left the plan works on for a while, and can only be turned off', async ({ page }) => {
  await openApp(page, settings)
  await expect(kind(page, 'Certificate')).toBeEnabled()
  await expect(planNotice(page)).toHaveCount(0)

  // Ten days ago the organization got a plan without federated machines, so they have fifty days left.
  await setPlan(page, freePlan(10))
  await goto(page, machines)
  await expect(planNotice(page)).toContainText("The plan of the organization doesn't include federated machines")
  await expect(planNotice(page)).toContainText(/These machines work until .+, then they stop\./)

  const dialog = await openNewMachine(page)
  await expect(dialog.getByRole('combobox', { name: 'Credential kind' })).toHaveText('ApiKey')
  // The keyboard skips a disabled option, and a screen reader gets only its name: the reason describes the select.
  await expect(dialog.getByRole('combobox', { name: 'Credential kind' })).toHaveAccessibleDescription(
    new RegExp(`Federated: ${notInPlan}`),
  )
  await dialog.getByRole('combobox', { name: 'Credential kind' }).click()
  const federated = page.getByRole('option', { name: 'Federated', exact: true })
  await expect(federated).toBeDisabled()
  await expect(federated).toContainText(notInPlan)
  await expect(page.getByRole('option', { name: 'ApiKey', exact: true })).toBeEnabled()
  await page.keyboard.press('Escape')
  await dialog.getByRole('button', { name: 'Cancel' }).click()

  await goto(page, `${machines}/mach-release-pipeline`)
  const detail = (machine: string) => page.getByRole('region', { name: machine, exact: true })
  await expect(planNotice(detail('mach-release-pipeline'))).toContainText(
    /This machine works until .+, then it stops\./,
  )
  await goto(page, `${machines}/mach-invoicing-worker`)
  await expect(detail('mach-invoicing-worker').getByText('API key').first()).toBeVisible()
  await expect(planNotice(detail('mach-invoicing-worker'))).toHaveCount(0)

  await goto(page, settings)
  await expect(kind(page, 'Certificate')).toBeDisabled()
  await expect(kind(page, 'Certificate')).toHaveAccessibleDescription(new RegExp(notInPlan))
  await expect(kind(page, 'ClientCredentials')).toBeEnabled()
  await expect(kind(page, 'Federated')).toBeChecked()
  await expect(kind(page, 'Federated')).toBeEnabled()
  await expect(kind(page, 'Federated')).toHaveAccessibleDescription(
    /Existing machines work until .+ If you turn it off and save, you can't turn it on again\.$/,
  )

  // Until the save, the kind can be ticked again; after it, it can't.
  await kind(page, 'Federated').click()
  await kind(page, 'Federated').click()
  await expect(kind(page, 'Federated')).toBeChecked()
  await kind(page, 'Federated').click()
  await saveMachinePolicy(page)
  await page.getByRole('button', { name: 'Keep them closed' }).click()
  await expect(page.getByText('Machine policy saved', { exact: true })).toBeVisible()
  await expect(kind(page, 'Federated')).not.toBeChecked()
  await expect(kind(page, 'Federated')).toBeDisabled()
  await expect(kind(page, 'Federated')).toHaveAccessibleDescription(new RegExp(`${notInPlan}$`))

  // The project stops these machines itself now, whatever the plan.
  await goto(page, machines)
  await expect(page.getByRole('link', { name: 'mach-release-pipeline' }).first()).toBeVisible()
  await expect(planNotice(page)).toHaveCount(0)
})

test('the machines of a kind that left the plan stopped after their last day', async ({ page }) => {
  await openApp(page, settings)
  await setPlan(page, freePlan(90))

  await goto(page, settings)
  await expect(kind(page, 'Federated')).toBeEnabled()
  await expect(kind(page, 'Federated')).toHaveAccessibleDescription(/Existing machines stopped working on /)

  await goto(page, machines)
  await expect(planNotice(page)).toContainText(/These machines stopped working on /)
})

test('a credential kind that the deployment turned off stays in the project', async ({ page }) => {
  await openApp(page, settings)
  await page.evaluate(() => window.storytellerMock!.turnOffCredentialKinds(['Federated', 'Certificate']))
  await goto(page, settings)
  await expect(kind(page, 'Federated')).toBeChecked()
  await expect(kind(page, 'Federated')).toBeDisabled()
  await expect(kind(page, 'Federated')).toHaveAccessibleDescription(/The project keeps it/)
  await expect(kind(page, 'Certificate')).not.toBeChecked()
  await expect(kind(page, 'Certificate')).toBeDisabled()
  await expect(kind(page, 'Certificate')).toHaveAccessibleDescription(new RegExp(notOffered))

  await kind(page, 'ClientCredentials').click()
  await saveMachinePolicy(page)
  await expect(page.getByText('Machine policy saved', { exact: true })).toBeVisible()
  await expect(kind(page, 'Federated')).toBeChecked()

  // The deployment offers it again: the project has it as before.
  await page.evaluate(() => window.storytellerMock!.turnOffCredentialKinds([]))
  await goto(page, settings)
  await expect(kind(page, 'Federated')).toBeChecked()
  await expect(kind(page, 'Federated')).toBeEnabled()
  await expect(kind(page, 'ClientCredentials')).toBeChecked()
  await expect(kind(page, 'Certificate')).toBeEnabled()
})

test('a secret level that left the plan keeps its secrets, and no new one can have it', async ({ page }, testInfo) => {
  await openApp(page, `${settings}#secrets`)
  await expect(level(page, 'BYOK')).toBeEnabled()
  await setPlan(page, freePlan(0))

  await goto(page, `${settings}#secrets`)
  await expect(level(page, 'BYOK')).toBeDisabled()
  await expect(level(page, 'BYOK')).toHaveAccessibleDescription(notInPlan)
  await expect(level(page, 'HSM')).toBeChecked()
  await expect(level(page, 'HSM')).toBeEnabled()
  await expect(level(page, 'HSM')).toHaveAccessibleDescription(/Its secrets keep working, but no new secret can have it\./)
  await expect(page.getByText('No new secret can use HYOK', { exact: true })).toBeVisible()

  await goto(page, '/acme/billing/default/key-values')
  await page.getByRole('button', { name: 'New key' }).first().click()
  const dialog = page.getByRole('dialog', { name: 'New key' })
  await dialog.getByRole('switch', { name: 'Secret' }).click()
  await expect(dialog.getByRole('combobox', { name: 'Protection level' })).toHaveAccessibleDescription(
    new RegExp(`HSM: ${notInPlan} HYOK: ${notInPlan}`),
  )
  await dialog.getByRole('combobox', { name: 'Protection level' }).click()
  await expect(page.getByRole('option', { name: 'Standard', exact: true })).toBeEnabled()
  const hsm = page.getByRole('option', { name: 'HSM', exact: true })
  await expect(hsm).toBeDisabled()
  await expect(hsm).toContainText(notInPlan)
  await page.keyboard.press('Escape')
  await dialog.getByRole('button', { name: 'Cancel' }).click()

  // The menu of a selection (the list of a phone has none) and the one of a secret, and the new value of a secret.
  const change = page.getByRole('button', { name: 'Change protection' })
  if (!isMobile(testInfo)) {
    await page.getByRole('checkbox', { name: 'Select db.password' }).click()
    await expect(change).toHaveAccessibleDescription(`HSM: ${notInPlan}`)
  }
  await goto(page, '/acme/billing/default/key-values/db.password')
  await expect(change).toHaveAccessibleDescription(`HSM: ${notInPlan}`)
  await page.getByRole('button', { name: 'Set new value' }).click()
  await expect(page.getByRole('combobox', { name: 'New protection level' })).toHaveAccessibleDescription(
    new RegExp(`HSM: ${notInPlan} HYOK: ${notInPlan}`),
  )
})

test('an import renews a secret whose level left the plan, and names the keys that it refuses', async ({ page }) => {
  await openApp(page, '/acme/billing/default/key-values')
  await setPlan(page, freePlan(0))
  await goto(page, '/acme/billing/default/key-values')
  await page.getByRole('button', { name: 'Import' }).first().click()
  const dialog = page.getByRole('dialog', { name: 'Import key values' })
  await dialog.locator('textarea').fill('API__TOKEN=tok_live_new\nNEW__TOKEN=tok_new')
  await dialog.getByRole('button', { name: 'Next' }).click()

  const row = (key: string) => dialog.getByRole('combobox', { name: `Level of ${key}` })
  await expect(row('api.token')).toHaveAccessibleDescription(
    `HSM: ${notInPlan} HYOK: ${notInPlan} A secret that already has a level outside the plan can still get a new value. Check names the keys that are refused.`,
  )
  for (const key of ['api.token', 'new.token']) {
    await row(key).click()
    await page.getByRole('option', { name: 'HSM', exact: true }).click()
    await expect(row(key)).toHaveText('HSM')
  }
  await dialog.getByRole('button', { name: 'Check' }).click()
  await expect(dialog.getByRole('alert')).toContainText('1 item(s)')
  await expect(dialog.getByRole('list', { name: 'Refused keys' }).getByRole('listitem')).toHaveText([
    /^new\.token: The plan of the organization 'acme' doesn't include the protection level 'Hsm'/,
  ])
  await expect(dialog.getByRole('button', { name: 'Import', exact: true })).toBeDisabled()

  await row('new.token').click()
  await page.getByRole('option', { name: 'Standard', exact: true }).click()
  await dialog.getByRole('button', { name: 'Check' }).click()
  await expect(dialog.getByText('Plan: 1 update, 1 create')).toBeVisible()
  await expect(dialog.getByRole('alert')).toHaveCount(0)
  await dialog.getByRole('button', { name: 'Import', exact: true }).click()
  await expect(dialog.getByText('Imported', { exact: true })).toBeVisible()
})

test('a secret level that the deployment turned off keeps its secrets, but none can be read', async ({ page }) => {
  await openApp(page, '/acme/billing/default/key-values/api.token')
  await expect(page.getByRole('button', { name: 'Reveal' })).toBeEnabled()
  await page.evaluate(() => window.storytellerMock!.turnOffProtections(['Hsm']))

  await goto(page, '/acme/billing/default/key-values/api.token')
  await expect(page.getByText("This deployment doesn't offer HSM now", { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Reveal' })).toBeDisabled()

  await goto(page, `${settings}#secrets`)
  await expect(level(page, 'HSM')).toBeChecked()
  await expect(level(page, 'HSM')).toHaveAccessibleDescription(
    /Its secrets are kept, but none can be read or written now\./,
  )
})

test('a deployment shows what it does not offer, or leaves it out (424-607)', async ({ page }) => {
  const certificates: MachineCredentialKind[] = ['Certificate', 'CertificateAndApiKey']
  const settle = async (path: string) => {
    await goto(page, path)
    await expect(kind(page, 'ApiKey')).toBeVisible()
    await expect(level(page, 'Standard')).toBeVisible()
  }
  const card = (name: string) => page.getByRole('heading', { name, exact: true })
  const box = page.getByRole('checkbox', { name: 'Machines with a certificate' })

  // As on the hosted platform, two of the five kinds are offered; billing uses both, and none of the others.
  await openApp(page, settings)
  await page.evaluate((off) => {
    window.storytellerMock!.turnOffCredentialKinds([...off, 'ClientCredentials'])
    window.storytellerMock!.turnOffProtections(['Byok'])
  }, certificates)
  await settle(settings)
  await expect(kind(page, 'Certificate')).toHaveAccessibleDescription(notOffered)
  await expect(level(page, 'BYOK')).toHaveAccessibleDescription(notOffered)
  await expect(card('Certificate authority')).toBeVisible()
  await expect(card('Bring your own key')).toBeVisible()
  await expect(box).toBeVisible()

  await page.evaluate(() => window.storytellerMock!.showNotOffered(false))
  await settle(settings)
  for (const name of [...certificates, 'ClientCredentials']) {
    await expect(kind(page, name)).toHaveCount(0)
  }
  await expect(kind(page, 'Federated')).toBeChecked()
  await expect(level(page, 'BYOK')).toHaveCount(0)
  await expect(card('Certificate authority')).toHaveCount(0)
  await expect(card('Bring your own key')).toHaveCount(0)
  await expect(box).toHaveCount(0)
  await expect(page.getByText(notOffered)).toHaveCount(0)
  // billing allows HYOK, which is offered
  await expect(card('Recipients (HYOK)')).toBeVisible()

  // The list of the organization follows the same setting.
  const plan = page.getByRole('list').filter({ hasText: 'Machines with an API key' })
  await goto(page, '/acme')
  await expect(plan.getByText('Federated machines')).toBeVisible()
  await expect(plan.getByText('Not offered')).toHaveCount(0)

  // A level that the project allows stays, and a kind that the deployment offers again is back by itself.
  await page.evaluate(() => {
    window.storytellerMock!.turnOffCredentialKinds(['ClientCredentials'])
    window.storytellerMock!.turnOffProtections(['Hsm', 'Byok'])
  })
  await settle(settings)
  await expect(level(page, 'HSM')).toBeChecked()
  await expect(level(page, 'HSM')).toHaveAccessibleDescription(/Its secrets are kept, but none can be read/)
  await expect(kind(page, 'Certificate')).toBeEnabled()
  await expect(card('Certificate authority')).toBeVisible()
  await expect(kind(page, 'ClientCredentials')).toHaveCount(0)

  // The plan is another question: what it lacks stays, because the organization could have it.
  await setPlan(page, freePlan(0))
  await settle(settings)
  await expect(kind(page, 'Certificate')).toHaveAccessibleDescription(notInPlan)
  await expect(level(page, 'HYOK')).toBeVisible()

  await page.evaluate(() => window.storytellerMock!.showNotOffered())
  await goto(page, '/acme')
  await expect(plan.getByText('Not offered').first()).toBeVisible()
})
