import { expect, test, type Page } from '@playwright/test'
import { expectAccessible, goto, openApp } from './support'

// "Only these machines get secrets" (424-480) in the browser: the setting, the question when the last credential kind
// of a ticked box goes, a deployment without certificates, and the machine that gets no secrets. The seeded project
// enables API keys and Federated, and gives its secrets to federated machines.
const settings = '/acme/billing/settings#secrets'

const delivery = (page: Page) => page.getByRole('group', { name: 'Only these machines get secrets' })
const summary = (page: Page) => page.getByTestId('secret-delivery-summary')
const box = (page: Page, name: string) => delivery(page).getByRole('checkbox', { name, exact: true })
const kind = (page: Page, name: string) => page.getByRole('checkbox', { name, exact: true })

/** A machine with an API key that has a Secrets scope. */
const addMachine = (page: Page) =>
  page.evaluate(() =>
    window.storytellerMock!.addMachine('acme.billing', {
      Id: 'mach-nightly-report',
      CredentialKind: 'ApiKey',
      Scopes: ['ConfigurationRead', 'SecretsRead'],
    }),
  )

async function savePolicy(page: Page) {
  await page.getByRole('button', { name: 'Save secrets policy' }).click()
}

test('an Administrator opens the secrets to every machine and limits them again', async ({ page }) => {
  await openApp(page, settings)
  await expect(box(page, 'Federated machines')).toBeChecked()
  await addMachine(page)
  // no kind with a certificate is enabled, so its box can't be ticked and says why
  await expect(box(page, 'Machines with a certificate')).toBeDisabled()
  await expect(box(page, 'Machines with a certificate')).toHaveAccessibleDescription(
    'No credential kind for them is enabled. Enable one first in Machine authentication.',
  )
  await expect(summary(page)).toHaveText('Now only federated machines get secrets; machines with an API key do not.')

  await box(page, 'Federated machines').click()
  await expect(summary(page)).toContainText('After you save, every machine with a Secrets scope gets secrets.')
  await savePolicy(page)
  const wider = page.getByRole('dialog', { name: 'Give secrets to more machines?' })
  await expect(wider).toContainText(
    'Machines with an API key will read secrets with Secrets.Read and write them with Secrets.Write.',
  )
  await wider.getByRole('button', { name: 'Cancel' }).click()
  await expect(box(page, 'Federated machines')).toBeChecked()

  await box(page, 'Federated machines').click()
  await savePolicy(page)
  await wider.getByRole('button', { name: 'Give them secrets' }).click()
  await expect(page.getByText('Secrets policy saved', { exact: true })).toBeVisible()
  await expect(summary(page)).toHaveText('Now every machine with a Secrets scope gets secrets.')

  await goto(page, settings)
  await expect(box(page, 'Federated machines')).not.toBeChecked()
  // Save is disabled while it reads the machines, and still gets the focus back from the question; the level is a
  // change that stays after Cancel
  const byok = page.getByRole('switch', { name: 'Allow BYOK' })
  await byok.click()
  await box(page, 'Federated machines').click()
  await savePolicy(page)
  const narrower = page.getByRole('dialog', { name: 'Stop giving secrets to some machines?' })
  await expect(narrower).toContainText('mach-nightly-report')
  await page.keyboard.press('Escape')
  await expect(narrower).toBeHidden()
  await expect(page.getByRole('button', { name: 'Save secrets policy' })).toBeFocused()
  await byok.click()

  await box(page, 'Federated machines').click()
  await savePolicy(page)
  await expect(narrower).toContainText('mach-nightly-report')
  await narrower.getByRole('button', { name: 'Limit the secrets' }).click()
  await expect(page.getByText('Secrets policy saved', { exact: true })).toBeVisible()
  await expect(summary(page)).toHaveText('Now only federated machines get secrets; machines with an API key do not.')

  // both audits say it in words
  await goto(page, '/acme/billing/monitor?tab=audit')
  await expect(page.getByRole('row').filter({ hasText: 'PolicyChange' }).first()).toContainText(
    'secrets only for federated machines',
  )
  await goto(page, '/acme/audit')
  const newest = page.getByRole('row').filter({ hasText: 'Secrets policy changed' }).first()
  await newest.getByRole('button', { name: 'Show the full values' }).click()
  const values = page.getByRole('dialog', { name: 'Show the full values' })
  await expect(values).toContainText('Before: every machine with a Secrets scope')
  await expect(values).toContainText('After: only federated machines')
})

test('turning off the last kind of a ticked box asks, and keeps the secrets closed', async ({ page }) => {
  await openApp(page, settings)
  await kind(page, 'Federated').click()
  const save = page.getByRole('button', { name: 'Save machine policy' })
  const question = page.getByRole('dialog', { name: 'No kind for federated machines is left' })

  // Cancel saves nothing, and Save gets the focus back
  await save.click()
  await expect(question).toContainText('This project gives its secrets only to federated machines.')
  await expect(question.getByRole('button', { name: 'Keep them closed' })).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(question).toBeHidden()
  await expect(save).toBeFocused()
  await expect(box(page, 'Federated machines')).toHaveAccessibleDescription('')

  await save.click()
  await question.getByRole('button', { name: 'Keep them closed' }).click()
  await expect(page.getByText('Machine policy saved', { exact: true })).toBeVisible()
  await expect(box(page, 'Federated machines')).toBeChecked()
  await expect(box(page, 'Federated machines')).toHaveAccessibleDescription(
    'No credential kind for them is enabled, so none of them gets secrets. You can untick the box, or enable a kind in Machine authentication.',
  )
  await expect(summary(page)).toHaveText('Now no machine gets secrets: machines with an API key are left out.')

  // the link of the warning leads to the kinds
  await delivery(page).getByRole('link', { name: 'Machine authentication' }).last().click()
  await expect(page.getByRole('heading', { name: 'Machine authentication' })).toBeInViewport()
})

test('the question can open the secrets to every machine', async ({ page }) => {
  await openApp(page, settings)
  await kind(page, 'Federated').click()
  await page.getByRole('button', { name: 'Save machine policy' }).click()
  await page.getByRole('button', { name: 'Open secrets to every machine' }).click()
  await expect(page.getByText('Machine policy saved', { exact: true })).toBeVisible()

  await expect(box(page, 'Federated machines')).not.toBeChecked()
  await expect(summary(page)).toHaveText('Now every machine with a Secrets scope gets secrets.')
  await goto(page, settings)
  await expect(summary(page)).toHaveText('Now every machine with a Secrets scope gets secrets.')
})

test('a deployment without certificates never offers them', async ({ page }) => {
  await openApp(page, settings)
  // the hooks of the mock are there once the page is
  await expect(box(page, 'Federated machines')).toBeChecked()
  await page.evaluate(() => window.storytellerMock!.turnOffCredentialKinds(['Certificate', 'CertificateAndApiKey']))
  await goto(page, settings)

  await expect(box(page, 'Machines with a certificate')).toBeDisabled()
  await expect(box(page, 'Machines with a certificate')).toHaveAccessibleDescription(
    'This deployment offers no credential kind for them.',
  )
  await expect(box(page, 'Federated machines')).toBeEnabled()
})

test('a machine that gets no secrets says so, with the way to the setting', async ({ page }) => {
  await openApp(page, '/acme/billing/machines')
  await expect(page.getByRole('button', { name: 'New machine' }).first()).toBeVisible()
  await addMachine(page)

  await page.getByRole('button', { name: 'New machine' }).first().click()
  const dialog = page.getByRole('dialog', { name: 'New machine access' })
  await expect(dialog.getByTestId('secret-delivery-hint')).toHaveCount(0)
  await dialog.getByRole('checkbox', { name: 'Secrets.Read' }).check()
  await expect(dialog.getByTestId('secret-delivery-hint')).toContainText(
    'the project gives its secrets only to federated machines, and this is a machine with an API key',
  )

  await goto(page, '/acme/billing/machines/mach-nightly-report')
  const hint = page.getByTestId('secret-delivery-hint')
  await expect(hint).toContainText('This machine gets no secrets')
  await expectAccessible(page)
  await hint.getByRole('link', { name: 'Open the setting' }).click()
  await expect(page).toHaveURL(settings)
  await expect(page.locator('#secrets')).toBeInViewport()
})
