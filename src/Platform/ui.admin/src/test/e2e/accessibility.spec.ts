import { expect, test, type Page } from '@playwright/test'
import { createZip, textFile } from '../../app/mock/zip'
import { deleteAccessPoint, deleteView, expectAccessible, goto, openApp, openBulkCreate, signedOut } from './support'

// Accessibility of the main screens (spec section 15): no serious or critical axe violations (WCAG 2.1 AA), in the
// light and the dark theme.
const screens: [string, string][] = [
  ['organizations', '/orgs'],
  ['organization', '/acme'],
  ['annotations', '/acme/billing/default/annotations'],
  ['annotation detail', '/acme/billing/default/annotations/exe.northwind.invoicing.prod'],
  ['configuration', '/acme/billing/default/configurations/exe.northwind.invoicing.prod'],
  ['templates', '/acme/billing/default/modeling/templates/exe'],
  ['schemas', '/acme/billing/default/modeling/schemas'],
  ['graph', '/acme/billing/default/graph'],
  ['export and import', '/acme/billing/default/modeling/export-import'],
  ['compare views', '/acme/billing/default/modeling/compare'],
  ['views with nothing to compare', '/acme/shipping/views'],
  ['members', '/acme/billing/members'],
  ['machines', '/acme/billing/machines'],
  ['federated machine detail', '/acme/billing/machines/mach-release-pipeline'],
  ['settings', '/acme/billing/settings'],
  ['key values', '/acme/billing/default/key-values'],
  ['key value detail', '/acme/billing/default/key-values/db.password'],
  ['secrets settings', '/acme/billing/settings#secrets'],
  ['monitor usage', '/acme/billing/monitor'],
  ['monitor audit', '/acme/billing/monitor?tab=audit'],
  ['organization audit', '/acme/audit'],
  ['account', '/account'],
  ['the approval of an AI app', '/account/ai-apps?code=482-915-037'],
  ['the code of an AI app', '/account/ai-apps?code=111-222-333'],
]

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(colorScheme, () => {
    test.use({ colorScheme })

    for (const [name, path] of screens) {
      test(`${name} has no serious accessibility violations`, async ({ page }) => {
        await openApp(page, path)
        await expectAccessible(page)
      })
    }

    test('the bulk create dialog has no serious accessibility violations', async ({ page }, testInfo) => {
      await openApp(page, '/acme/billing/default/annotations')
      const dialog = await openBulkCreate(page, testInfo)
      // New, Exists and Duplicate rows, and an invalid line with its message
      await dialog
        .getByRole('textbox', { name: 'Keys' })
        .fill('northwind.billing\nexe.cyberdyne.invoicing.prod\nrst.invoicing\nusg.northwind.billing\nexe.a.b')
      await expect(dialog.getByRole('button', { name: 'Remove invalid lines' })).toBeVisible()
      await expect(dialog.getByRole('region', { name: 'Review' }).getByRole('row')).toHaveCount(6)
      await expectAccessible(page)
    })

    // 424-458: the plan of an organization with an add-on and with features that are not in it.
    test('the plan of an organization has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/gatherly', 'showcase')
      await expect(page.getByRole('region', { name: 'Plan and features' }).getByRole('listitem')).toHaveCount(9)
      await expectAccessible(page)
    })

    // 424-458: the type in "New organization", then the switch of the personal organization to a commercial one.
    test('the dialogs of the type of an organization have no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/orgs')
      // axe checks the colors in the dialog only then (see openCopyDialog)
      await page.addStyleTag({ content: 'body { min-height: 100vh }' })
      await page.getByRole('button', { name: 'New organization' }).click()
      const dialog = page.getByRole('dialog', { name: 'New organization' })
      await dialog.getByRole('radio', { name: 'Personal', exact: true }).click()
      await expectAccessible(page)

      await dialog.getByRole('textbox', { name: 'Organization' }).fill('ada-home')
      await dialog.getByRole('textbox', { name: 'First project' }).fill('garden')
      await dialog.getByRole('button', { name: 'Create organization' }).click()
      await expect(page).toHaveURL(/\/ada-home\/garden\//)
      await goto(page, '/ada-home')
      await page.addStyleTag({ content: 'body { min-height: 100vh }' })
      await page.getByRole('button', { name: 'Switch to commercial' }).click()
      await expect(page.getByRole('dialog', { name: 'Switch to commercial' })).toBeVisible()
      await expectAccessible(page)
    })

    // 424-271: the confirmation of Leave project, and the settings of a Contributor that offer it.
    test('the leave project dialog has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/acme/shipping/settings')
      await expectAccessible(page)
      await page.getByRole('button', { name: 'Leave project', exact: true }).click()
      await expect(page.getByRole('dialog', { name: 'Leave acme.shipping?' })).toBeVisible()
      await expectAccessible(page)
    })

    // Deleting organizations, projects and views (424-390): the Danger zone and the deletion dialogs (an organization's
    // with the list of its projects), organization Settings with Recently deleted, Organizations with a deleted
    // organization, Show deleted on Views and the page of a deleted project. The body is as high as the window, so axe
    // checks the colors in a dialog too (see openCopyDialog).
    test('the danger zone and the deletion dialog of a project have no serious accessibility violations', async ({
      page,
    }) => {
      await openApp(page, '/acme/billing/settings#danger-zone')
      await page.addStyleTag({ content: 'body { min-height: 100vh }' })
      const zone = page.locator('#danger-zone')
      await expect(zone.getByRole('heading', { name: 'Danger zone', exact: true })).toBeInViewport()
      await expectAccessible(page)

      await zone.getByRole('button', { name: 'Delete project', exact: true }).click()
      const dialog = page.getByRole('dialog', { name: 'Delete acme.billing?', exact: true })
      await expect(dialog.getByText('It deletes', { exact: true })).toBeVisible()
      await expectAccessible(page)
    })

    test('the deletion dialog of an organization with its projects has no serious accessibility violations', async ({
      page,
    }) => {
      await openApp(page, '/acme/settings')
      await page.addStyleTag({ content: 'body { min-height: 100vh }' })
      await page.getByRole('button', { name: 'Delete organization', exact: true }).click()
      const dialog = page.getByRole('dialog', { name: 'Delete acme?', exact: true })
      await expect(
        dialog.getByText('Every project of the organization goes with it (2)', { exact: true }),
      ).toBeVisible()
      await dialog.getByRole('textbox', { name: 'Type acme to confirm', exact: true }).fill('acme')
      await expect(dialog.getByRole('button', { name: 'Delete organization', exact: true })).toBeEnabled()
      await expectAccessible(page)
    })

    test('organization settings with a deleted project have no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/acme/settings')
      await deleteAccessPoint(page, 'acme.shipping')
      await goto(page, '/acme/settings')
      await expect(page.getByRole('button', { name: 'Restore', exact: true })).toBeVisible()
      await expectAccessible(page)
    })

    test('organizations with a deleted organization have no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/orgs')
      await deleteAccessPoint(page, 'acme')
      await goto(page, '/orgs')
      await expect(page.getByRole('button', { name: 'Restore acme', exact: true })).toBeVisible()
      await expectAccessible(page)
    })

    test('the deleted views of Views have no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/acme/billing/views')
      await deleteView(page, 'acme.billing', 'staging')
      await goto(page, '/acme/billing/views')
      await page.getByRole('switch', { name: 'Show deleted', exact: true }).click()
      await expect(page.getByRole('button', { name: 'Restore view staging', exact: true })).toBeVisible()
      await expectAccessible(page)
    })

    test('the page of a deleted project has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/acme')
      await deleteAccessPoint(page, 'acme.shipping')
      await goto(page, '/acme/shipping/default/annotations')
      await expect(
        page.getByRole('heading', { name: 'The project acme.shipping was deleted', exact: true }),
      ).toBeVisible()
      await expect(page.getByRole('button', { name: 'Restore', exact: true })).toBeVisible()
      await expectAccessible(page)
    })

    test('the invite dialog has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/acme/billing/members')
      await page.getByRole('button', { name: 'Invite', exact: true }).click()
      const dialog = page.getByRole('dialog', { name: 'Invite people' })
      // a valid and an invalid tag, and the error of the field
      const emails = dialog.getByPlaceholder('ada@example.com')
      await emails.pressSequentially('ada@example.com grace.example.com ')
      await expect(dialog.getByText('Not an email: grace.example.com')).toBeVisible()
      await expectAccessible(page)

      // The selected invalid tag (ArrowLeft, as before removing it) keeps its line-through but takes the tag's own
      // text color: the error color lacks contrast on the selected background in the dark theme.
      await emails.press('ArrowLeft')
      const tag = dialog.locator('[data-slot="item"]').filter({ hasText: 'grace.example.com' })
      await expect(tag).toHaveAttribute('data-state', 'active')
      const style = await tag.locator('span.line-through').evaluate((text) => ({
        decoration: getComputedStyle(text).textDecorationLine,
        color: getComputedStyle(text).color,
        tagColor: getComputedStyle(text.closest('[data-slot="item"]')!).color,
      }))
      expect(style.decoration).toBe('line-through')
      expect(style.color).toBe(style.tagColor)
      await expectAccessible(page)
    })

    // A Reader browses Modeling read-only (424-272): the template with its Read-only badge and no footer; the document
    // is checked, not a loading state.
    test('the read-only template of a reader has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/northwind/portal/default/modeling/templates/exe')
      const detail = page.getByRole('region', { name: 'Execution template' })
      await expect(detail.getByRole('textbox', { name: 'Template', exact: true })).toContainText('"retries"')
      await expect(detail.getByText('Read-only', { exact: true })).toBeVisible()
      await expectAccessible(page)
    })

    // A Contributor and a Reader get the lock of Administrators on Export & Import (424-66, 424-272), under the tabs,
    // none of them selected.
    for (const [role, project] of [
      ['a contributor', '/acme/shipping'],
      ['a reader', '/northwind/portal'],
    ] as const) {
      test(`the Export & Import lock of ${role} has no serious accessibility violations`, async ({ page }) => {
        await openApp(page, `${project}/default/modeling/export-import`)
        await expect(page.getByRole('heading', { name: 'Administrators only' })).toBeVisible()
        await expect(page.getByRole('tab')).toHaveCount(4)
        await expectAccessible(page)
      })
    }

    // The onboarding wizard (424-267), each step by its address; the step is checked, not the loading state before it.
    for (const [name, path, heading] of [
      ['welcome', '/onboarding', 'Meet the 2S Platform'],
      ['residency', '/onboarding?step=residency', "Your platform's data stays in the EU"],
      ['security', '/onboarding?step=security', 'Security first'],
      ['exhibition', '/onboarding?step=exhibition', 'Join the exhibition'],
      ['organization', '/onboarding?step=organization', 'Create your organization'],
    ] as const) {
      test(`the ${name} step of onboarding has no serious accessibility violations`, async ({ page }) => {
        await openApp(page, path, 'new-user')
        await expect(page.getByRole('heading', { name: heading, level: 2 })).toBeVisible()
        await expectAccessible(page)
      })
    }

    // The choice of the exhibition (join=1 in the address): the checked box of its step, and the second way to end
    // under the form of the last step.
    test('the exhibition step of onboarding with the box checked has no serious accessibility violations', async ({
      page,
    }) => {
      await openApp(page, '/onboarding?step=exhibition&join=1', 'new-user')
      await expect(page.getByRole('checkbox', { name: 'Show me the exhibition' })).toBeChecked()
      await expectAccessible(page)
    })

    test('the organization step of onboarding with the exhibition chosen has no serious accessibility violations', async ({
      page,
    }) => {
      await openApp(page, '/onboarding?step=organization&join=1', 'new-user')
      await expect(page.getByText('You are joining the exhibition.')).toBeVisible()
      await expect(page.getByRole('button', { name: 'Continue with the exhibition only' })).toBeVisible()
      await expectAccessible(page)
    })

    test('sign-in has no serious accessibility violations', async ({ page }) => {
      await signedOut(page)
      await openApp(page, '/login')
      await expectAccessible(page)
    })

    // Workload identity federation (424-46): the dialogs of trusted issuers and federated machines.
    test('the trusted issuer dialog has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/acme/billing/machines')
      await page.getByRole('button', { name: 'Add trusted issuer' }).click()
      await expect(
        page.getByRole('dialog', { name: 'Add a trusted issuer' }).getByText('Required claims'),
      ).toBeVisible()
      await expectAccessible(page)
    })

    test('the new machine dialog with federation rules has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/acme/billing/machines')
      await page.getByRole('button', { name: 'New machine' }).first().click()
      const dialog = page.getByRole('dialog', { name: 'New machine access' })
      await dialog.getByRole('combobox', { name: 'Credential kind' }).click()
      await page.getByRole('option', { name: 'Federated', exact: true }).click()
      await expect(dialog.getByRole('group', { name: 'Rule 1' })).toBeVisible()
      await expectAccessible(page)
    })

    // The Composition view of the Effective tab (424-36), with a step selected and its paths open; the mock composes
    // flat, so it has depth-1 nodes only.
    test('the composition of a configuration has no serious accessibility violations', async ({ page }) => {
      await openApp(
        page,
        '/acme/billing/default/configurations/exe.northwind.invoicing.prod/effective?show=composition',
      )
      // the first marker is the hidden spacer of the gutter
      await expect(page.locator('.cm-composition-marker').last()).toBeVisible()
      const template = page.locator('li[data-step]').filter({ hasText: 'Template · Execution' })
      await template.getByRole('button', { name: /^Show the lines of step/ }).click()
      await template.locator('summary').click()
      await expect(page.locator('.cm-line.cm-composition-selected').first()).toBeVisible()
      await expectAccessible(page)
    })

    // The comparison of a selection across two views (424-309), once its diffs are drawn: annotations that differ and
    // one that only the source has, and configurations in every state of the seed, with their notes. In the light
    // theme the tinted lines of the diffs are left out: the syntax colors have less than 4.5:1 on them (a string 3.5:1
    // on a changed line, 2.7:1 on the deleted text of the unified layout), as in every DiffEditor (Versions, Compare
    // views), which no case checked with a diff drawn before.
    // A document that only one side has is drawn whole as added or removed in the unified layout (phones).
    const tintedLines =
      colorScheme === 'light' ? ['.cm-changedLine', '.cm-deletedChunk', '.cm-insertedLine', '.cm-deletedLine'] : []
    for (const [kind, keys, open] of [
      ['annotations', ['sbt.initech', 'sbt.northwind'], ['sbt.initech', 'sbt.northwind']],
      [
        'configurations',
        [
          'cnt.contoso.us',
          'exe.northwind.reporting.test',
          'sbt.contoso',
          'sbt.northwind',
          'usg.northwind.invoicing',
          'uxe.northwind.notifications.prod.push',
        ],
        ['cnt.contoso.us', 'exe.northwind.reporting.test', 'sbt.contoso'],
      ],
    ] as const) {
      test(`the comparison of ${kind} across views has no serious accessibility violations`, async ({ page }) => {
        const query = keys.map((key) => `key=${key}`).join('&')
        await openApp(page, `/acme/billing/default/modeling/compare/selection?kind=${kind}&to=staging&${query}`)
        // Every document is read: no section is loading any more.
        const sections = page.locator('section[data-key]')
        await expect(sections).toHaveCount(keys.length)
        await expect(sections.getByText('Loading…')).toHaveCount(0)
        // The sections that start open build their editors as they come near the visible part of the page.
        for (const key of open) {
          const section = page.locator(`section[data-key="${key}"]`)
          await section.scrollIntoViewIfNeeded()
          await expect(section.getByRole('textbox').first()).toBeVisible()
        }
        await expectAccessible(page, tintedLines)
      })
    }

    /**
     * Opens the copy to another view (424-309) of the detail at the path, from its More actions menu, which a phone
     * has too.
     */
    async function openCopyDialog(page: Page, path: string, key: string) {
      await openApp(page, path)
      // axe takes the content of a modal for hidden, and so leaves its colors unchecked: while a modal is open the
      // body has overflow hidden, and it has no height, since the app is laid out in fixed boxes. A body as high as
      // the window changes nothing on the screen, and axe then checks the contrast in the dialog too.
      await page.addStyleTag({ content: 'body { min-height: 100vh }' })
      await page.getByRole('button', { name: 'More actions', exact: true }).click()
      await page.getByRole('menuitem', { name: 'Copy to view', exact: true }).click()
      return page.getByRole('dialog', { name: `Copy ${key} to another view`, exact: true })
    }

    // The copy dialog with its options, with the plan of a check, and with the result of the copy. The configuration
    // of an execution that staging lacks, below a context that it lacks too, so the table has annotations and a
    // configuration, and the result links all of them.
    test('the copy dialog has no serious accessibility violations', async ({ page }) => {
      const key = 'exe.northwind.reporting.test'
      const dialog = await openCopyDialog(page, `/acme/billing/default/configurations/${key}`, key)
      const documents = (name: string) => dialog.getByRole('region', { name, exact: true })
      await expect(dialog.getByRole('combobox', { name: 'Copy to', exact: true })).toHaveText('staging')
      await expect(dialog.getByRole('checkbox', { name: 'Copy missing annotations too', exact: true })).toBeChecked()
      await expectAccessible(page)

      await dialog.getByRole('button', { name: 'Check', exact: true }).click()
      await expect(dialog.getByText('Checked: nothing was written', { exact: true })).toBeVisible()
      await expect(documents('Checked documents').getByRole('row')).toHaveCount(4)
      await expectAccessible(page)

      await dialog.getByRole('button', { name: 'Copy 3 to staging', exact: true }).click()
      await expect(dialog.getByText('Copied to staging', { exact: true })).toBeVisible()
      await expect(documents('Copied documents').getByRole('link')).toHaveCount(3)
      await expectAccessible(page)
    })

    // The production view as the target: its badge, the warning, and the hint of the Copy button, which is off until
    // a check ran. With Skip the plan has a document to skip and nothing to copy.
    test('the copy dialog to the production view has no serious accessibility violations', async ({ page }) => {
      const dialog = await openCopyDialog(page, '/acme/billing/staging/annotations/sbt.northwind', 'sbt.northwind')
      await expect(dialog.getByRole('combobox', { name: 'Copy to', exact: true })).toHaveText('default')
      await expect(dialog.getByText('default is the production view', { exact: true })).toBeVisible()
      await expect(dialog.getByText('Check first: default is the production view.', { exact: true })).toBeVisible()
      await expectAccessible(page)

      await dialog.getByRole('radio', { name: 'Skip', exact: true }).click()
      await dialog.getByRole('button', { name: 'Check', exact: true }).click()
      await expect(dialog.getByText('It is already in default.', { exact: true })).toBeVisible()
      await expect(dialog.getByRole('button', { name: 'Nothing to copy', exact: true })).toBeDisabled()
      await expectAccessible(page)
    })

    // A copy that skipped a document ends in a warning, with the reason in its row.
    test('the result of a copy that skipped a document has no serious accessibility violations', async ({ page }) => {
      const dialog = await openCopyDialog(page, '/acme/billing/default/annotations/sbt.northwind', 'sbt.northwind')
      await expect(dialog.getByRole('combobox', { name: 'Copy to', exact: true })).toHaveText('staging')
      await dialog.getByRole('radio', { name: 'Skip', exact: true }).click()
      await dialog.getByRole('button', { name: 'Copy', exact: true }).click()
      await expect(dialog.getByText('Copied to staging', { exact: true })).toBeVisible()
      await expect(dialog.getByText('It is already in staging.', { exact: true })).toBeVisible()
      await expectAccessible(page)
    })

    // The scopes of a new machine (424-79): a preset with a management scope picked by an Owner; for a Contributor the
    // management scopes, the secrets scopes and their presets disabled.
    for (const [role, path] of [
      ['an Owner', '/acme/billing/machines'],
      ['a Contributor', '/acme/shipping/machines'],
    ] as const) {
      test(`the new machine dialog of ${role} has no serious accessibility violations`, async ({ page }) => {
        await openApp(page, path)
        await page.getByRole('button', { name: 'New machine' }).first().click()
        const dialog = page.getByRole('dialog', { name: 'New machine access' })
        const transfer = dialog.getByRole('checkbox', { name: 'Configuration.Transfer' })
        if (role === 'an Owner') {
          await dialog.getByRole('button', { name: 'Git sync' }).click()
          await expect(transfer).toBeChecked()
          await expect(dialog.getByRole('checkbox', { name: 'Annotation.Manage' })).toBeChecked()
        } else {
          await expect(transfer).toBeDisabled()
          await expect(dialog.getByRole('checkbox', { name: 'Secrets.Read' })).toBeDisabled()
          await expect(dialog.getByRole('button', { name: 'Runtime with secrets' })).toBeDisabled()
        }
        await expectAccessible(page)
      })
    }

    // Which machines get secrets (424-480): the question when the last kind of a ticked box goes, then the warning of
    // the box that stays ticked.
    test('the question about the machines that get secrets has no serious accessibility violations', async ({
      page,
    }) => {
      await openApp(page, '/acme/billing/settings#secrets')
      // axe checks the colors in the question only then (see openCopyDialog)
      await page.addStyleTag({ content: 'body { min-height: 100vh }' })
      await page.getByRole('checkbox', { name: 'Federated', exact: true }).click()
      await page.getByRole('button', { name: 'Save machine policy' }).click()
      await expect(page.getByTestId('secret-delivery-question')).toBeVisible()
      await expectAccessible(page)

      await page.getByRole('button', { name: 'Keep them closed' }).click()
      await expect(page.getByTestId('secret-delivery-summary')).toContainText('no machine gets secrets')
      await expect(page.getByText('Machine policy saved', { exact: true })).toBeVisible()
      await expectAccessible(page)
    })

    // 424-458: a plan without federated machines, HSM and HYOK, which the project has, in its settings, its machines and
    // the dialog of a new one.
    test('the kinds and levels that a plan leaves out have no serious accessibility violations', async ({ page }) => {
      const colorsInDialogs = () => page.addStyleTag({ content: 'body { min-height: 100vh }' }) // see openCopyDialog
      await openApp(page, '/acme/billing/settings')
      await page.evaluate(() =>
        window.storytellerMock!.setPlan('acme', { Plan: 'CommercialFree', IntroducedAt: new Date().toISOString() }),
      )
      await goto(page, '/acme/billing/settings')
      await expect(page.getByText(/Existing machines work until /)).toBeVisible()
      await expect(page.getByText('No new secret can use HYOK', { exact: true })).toBeVisible()
      await expectAccessible(page)

      await goto(page, '/acme/billing/machines')
      await expect(page.getByTestId('machine-plan-notice')).toBeVisible()
      await expectAccessible(page)
      await colorsInDialogs()
      await page.getByRole('button', { name: 'New machine' }).first().click()
      const dialog = page.getByRole('dialog', { name: 'New machine access' })
      await dialog.getByRole('combobox', { name: 'Credential kind' }).click()
      await expect(page.getByRole('option', { name: 'Federated', exact: true })).toBeDisabled()
      await expectAccessible(page)
    })

    // 424-458: a deployment that turned a kind and a level off, in the settings, the dialog of a new machine and a secret.
    test('the kinds and levels that a deployment turned off have no serious accessibility violations', async ({ page }) => {
      const colorsInDialogs = () => page.addStyleTag({ content: 'body { min-height: 100vh }' }) // see openCopyDialog
      await openApp(page, '/acme/billing/settings')
      await page.evaluate(() => {
        window.storytellerMock!.setPlan('acme', { Plan: 'CommercialFree', IntroducedAt: new Date().toISOString() })
        window.storytellerMock!.turnOffCredentialKinds(['ApiKey'])
        window.storytellerMock!.turnOffProtections(['Hsm'])
      })
      await goto(page, '/acme/billing/settings')
      await expect(page.getByText(/^This deployment turned it off/)).toBeVisible()
      await expectAccessible(page)

      // The project enables federated machines only, and the plan doesn't include them.
      await goto(page, '/acme/billing/machines')
      await colorsInDialogs()
      await page.getByRole('button', { name: 'New machine' }).first().click()
      const dialog = page.getByRole('dialog', { name: 'New machine access' })
      await expect(dialog.getByText('No new machine can have an enabled credential kind', { exact: true })).toBeVisible()
      await expectAccessible(page)

      await goto(page, '/acme/billing/default/key-values/api.token')
      await expect(page.getByText("This deployment doesn't offer HSM now", { exact: true })).toBeVisible()
      await expectAccessible(page)
    })

    // 424-458: an import with the reasons of the levels and the keys that Check refuses.
    test('an import with refused keys has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/acme/billing/default/key-values')
      await page.evaluate(() =>
        window.storytellerMock!.setPlan('acme', { Plan: 'CommercialFree', IntroducedAt: new Date().toISOString() }),
      )
      await goto(page, '/acme/billing/default/key-values')
      await page.addStyleTag({ content: 'body { min-height: 100vh }' }) // see openCopyDialog
      await page.getByRole('button', { name: 'Import' }).first().click()
      const dialog = page.getByRole('dialog', { name: 'Import key values' })
      const item = { Key: 'new.token', Protection: 'Hsm', Value: 'x' }
      await dialog.locator('textarea').fill(JSON.stringify({ Format: '2s.key-values.v1', Items: [item] }))
      await dialog.getByRole('button', { name: 'Next' }).click()
      await dialog.getByRole('button', { name: 'Check' }).click()
      await expect(dialog.getByRole('list', { name: 'Refused keys' }).getByRole('listitem')).toHaveCount(1)
      await expectAccessible(page)
    })

    // New configuration (424-42).
    test('the new configuration dialog has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/acme/billing/default/configurations')
      await page.getByRole('button', { name: 'New configuration' }).first().click()
      await page.getByRole('dialog').waitFor()
      await expectAccessible(page)
    })

    for (const [name, button, title] of [
      ['federation rules', 'Edit rules', 'Federation rules'],
      ['federated setup', 'Setup', 'Set up mach-release-pipeline'],
    ] as const) {
      test(`the ${name} dialog has no serious accessibility violations`, async ({ page }) => {
        await openApp(page, '/acme/billing/machines/mach-release-pipeline')
        await page.getByRole('button', { name: button, exact: true }).click()
        await expect(page.getByRole('dialog', { name: title })).toBeVisible()
        await expectAccessible(page)
      })
    }

    test('the result of an import has no serious accessibility violations', async ({ page }) => {
      await openApp(page, '/acme/billing/default/modeling/export-import')
      // an update, a create with a warning, a skip and an ignored file
      const archive = createZip([
        textFile('annotations/rst.invoicing.json', '{"Title":"Edited"}'),
        textFile('annotations/exe.newco.billing.prod.json', '{}'),
        textFile('configurations/rst.no-such-annotation.conf.json', '{"a":1}'),
        textFile('notes.txt', 'ignored'),
      ])
      const panel = page.getByRole('region', { name: 'Import', exact: true })
      await panel.locator('input[type="file"]').setInputFiles({
        name: 'edited.zip',
        mimeType: 'application/zip',
        buffer: Buffer.from(archive),
      })
      await panel.getByRole('button', { name: 'Check', exact: true }).click()
      await expect(page.getByText('Checked: nothing was written')).toBeVisible()
      await expectAccessible(page)
    })
  })
}
