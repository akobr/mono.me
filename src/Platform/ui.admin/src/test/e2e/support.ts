import { expect, type Locator, type Page, type TestInfo } from '@playwright/test'
import { AxeBuilder } from '@axe-core/playwright'
import type {
  KeyValueProtection,
  MachineAccess,
  MachineCredentialKind,
  ProjectSettingsMergePatch,
} from '@42for.net/2splatform.sdk'

export type MockScenario = 'default' | 'new-user' | 'invited' | 'large' | 'showcase'

/** The plan of an organization in the mock (MockPlan of app/mock/features.ts, 424-458). */
export interface MockPlan {
  Plan?: 'PersonalFree' | 'PersonalPlus' | 'CommercialFree' | 'CommercialStarter' | 'CommercialBusiness'
  ExpiresAt?: string
  AddOns?: Partial<Record<'FederatedMachines' | 'Certificates' | 'Hsm' | 'Byok' | 'Hyok', { ExpiresAt?: string }>>
  IntroducedAt: string
  State?: 'LastKnown' | 'Unknown'
}

declare global {
  interface Window {
    /** The hooks of the mock API (app/mock/browser.ts) that the tests call from the page. */
    storytellerMock?: {
      changeConfiguration: (key: string, changes: Record<string, unknown>) => void
      /** Typed as the API's machines, so the machines of a test follow the SDK. */
      addMachine: (projectKey: string, machine: MachineAccess) => void
      /** Turns credential kinds off for the whole deployment (424-480); a test opens the page again. */
      turnOffCredentialKinds: (kinds: MachineCredentialKind[]) => void
      /** Turns secret levels off for the whole deployment (424-458); a test opens the page again. */
      turnOffProtections: (levels: KeyValueProtection[]) => void
      /** Shows or hides what the deployment doesn't offer (424-607); a test opens the page again. */
      showNotOffered: (show?: boolean) => void
      /** Gives an organization a plan, or none with null (424-458); a test opens the page again. */
      setPlan: (organization: string, plan: MockPlan | null) => void
      /** null turns the exhibition off; onboarding asks for it once per page load, so a test opens the page again. */
      setExhibition: (value: { Organization: string; Project: string } | null) => void
      /** Makes the sign-in stale (false: recent): the guarded operations answer the step-up 401 until the step-up. */
      staleSignIn: (stale?: boolean) => void
      /** Merges a patch into a project's settings as another user, like a concurrent change (424-266). */
      changeProjectSettings: (projectKey: string, patch: ProjectSettingsMergePatch) => void
      /** Publishes new versions of the agreements (424-279); loaded once per page load, so a test opens the page again. */
      setAgreements: (customerLicense: string, dataProcessing: string) => void
      /** Empties the account's record of the agreements: it is asked to accept them at the next page load. */
      forgetAgreements: () => void
    }
  }
}

/**
 * Opens a path of the app with a fresh mock data set. Every test has its own browser context, so the
 * sessionStorage-backed mock API starts from the scenario's seed. The scenario goes before the hash of a path with an
 * anchor (`/settings#secrets`).
 */
export async function openApp(page: Page, path: string, scenario: MockScenario = 'default'): Promise<void> {
  const [location, hash] = path.split('#')
  await page.goto(`${location}${location!.includes('?') ? '&' : '?'}mock-scenario=${scenario}${hash ? `#${hash}` : ''}`)
  await page.waitForLoadState('networkidle')
}

/** Navigates within a test without resetting the mock data (no scenario parameter). */
export async function goto(page: Page, path: string): Promise<void> {
  await page.goto(path)
  await page.waitForLoadState('networkidle')
}

/** Starts the tab signed out (the mock sign-in keeps its state in sessionStorage). */
export async function signedOut(page: Page): Promise<void> {
  await page.addInitScript(() => {
    if (!sessionStorage.getItem('2s-admin:e2e-started')) {
      sessionStorage.setItem('2s-admin:e2e-started', '1')
      sessionStorage.setItem('2s-admin:mock-session', 'signed-out')
    }
  })
}

export const isMobile = (testInfo: TestInfo) => testInfo.project.name === 'mobile'

/**
 * Sends a request to the mock API from the page, as another tab would: the page shows the change after `goto`. Waits
 * for the mock's service worker first, and fails the test when the mock API refuses the request.
 */
export async function callMockApi(page: Page, method: string, path: string): Promise<void> {
  await page.waitForFunction(() => !!navigator.serviceWorker?.controller)
  const status = await page.evaluate(
    async ([verb, target]) => (await fetch(`/api/v1${target}`, { method: verb })).status,
    [method, path] as const,
  )
  expect(status, `${method} ${path}`).toBeLessThan(300)
}

/** Deletes an organization or a project through the mock API, with its key as the confirmation (424-390). */
export const deleteAccessPoint = (page: Page, key: string) =>
  callMockApi(page, 'DELETE', `/access/points/${key}?confirm=${key}`)

/** Deletes a view of a project (`acme.billing`) through the mock API, with its name as the confirmation (424-390). */
export const deleteView = (page: Page, projectKey: string, view: string) =>
  callMockApi(page, 'DELETE', `/${projectKey.replace('.', '/')}/views/${view}?confirm=${view}`)

/** Opens an annotation from the grid (desktop) or the list (mobile). */
export async function openFromList(page: Page, key: string, testInfo: TestInfo): Promise<void> {
  const item = isMobile(testInfo)
    ? page.getByRole('listitem').filter({ hasText: key }).getByRole('button')
    : page.getByRole('row').filter({ hasText: key })
  await item.first().click()
}

/** Opens Bulk create from the navbar (desktop) or the command palette (mobile, where the navbar has no room for it). */
export async function openBulkCreate(page: Page, testInfo: TestInfo): Promise<Locator> {
  if (isMobile(testInfo)) {
    await page.getByRole('button', { name: 'Search…' }).click()
    await page.getByPlaceholder('Search annotations, pages, projects and actions…').fill('Bulk create')
    await page.getByRole('option', { name: 'Bulk create annotations' }).click()
  } else {
    await page.getByRole('button', { name: 'Bulk create', exact: true }).click()
  }
  const dialog = page.getByRole('dialog', { name: 'Bulk create annotations' })
  await expect(dialog).toBeVisible()
  return dialog
}

/** Replaces the text of the visible CodeMirror editor. */
export async function replaceEditorText(page: Page, text: string): Promise<void> {
  const editor = page.locator('.cm-content').first()
  await editor.click()
  await page.keyboard.press('ControlOrMeta+A')
  await page.keyboard.insertText(text)
}

/**
 * Serious and critical WCAG 2.1 A/AA violations of the current page. It waits for the running animations that end: axe
 * measures a dialog that still fades in with its half-transparent text, below the contrast it has a moment later.
 */
export async function expectAccessible(page: Page, exclude: string[] = []): Promise<void> {
  await page.evaluate(async () => {
    const ending = document
      .getAnimations()
      .filter(
        ({ playState, effect }) => playState === 'running' && Number.isFinite(effect?.getComputedTiming().endTime),
      )
    await Promise.allSettled(ending.map(({ finished }) => finished))
  })
  let builder = new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
  for (const selector of exclude) {
    builder = builder.exclude(selector)
  }
  const { violations } = await builder.analyze()
  const serious = violations
    .filter((violation) => violation.impact === 'serious' || violation.impact === 'critical')
    .map((violation) => ({
      id: violation.id,
      help: violation.help,
      targets: violation.nodes.slice(0, 5).map((node) => node.target.join(' ')),
    }))
  expect(serious, JSON.stringify(serious, null, 2)).toEqual([])
}
