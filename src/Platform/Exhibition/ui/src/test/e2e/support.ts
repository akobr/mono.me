import { expect, type Locator, type Page, type TestInfo } from '@playwright/test'
import { AxeBuilder } from '@axe-core/playwright'

/** The states of the mock (app/mock/state.ts). */
export type MockState = 'signed-out' | 'signed-in' | 'member' | 'closed'

/** The four applications (app/utils/apps.ts). */
export type AppName = 'cad' | 'crm' | 'hr' | 'social'

/**
 * The hooks of the mock (app/mock/modules/*.ts) that the tests call from the page:
 * `await page.evaluate(() => window.exhibitionMock!.setHold(5))`.
 */
export interface MockHooks {
  setState: (state: MockState) => void
  reset: () => void
  // The 2S API (modules/sdk.ts)
  failNextJoin: (status?: number) => void
  platformDown: (down?: boolean) => void
  /** The current version of both agreements changes ('0.2' without a value); null: the mock asks for none. */
  changeAgreements: (version?: string | null) => void
  // The Director (modules/director.ts)
  /** Another visitor starts a scenario; false when the stage is not free. */
  startRunAsOther: (scenario: string) => boolean
  /** The hold of the runs that start from now on, in seconds, in place of each scenario's own. */
  setHold: (seconds?: number) => void
  failNextStart: (code: 'TooSoon' | 'PlatformUnavailable' | 'ScenarioUnavailable') => void
  /** The next run fails at its first write and is put back. */
  failNextRun: () => void
  stagePreparing: (preparing?: boolean) => void
  // The applications (modules/apps.ts)
  /** The next GET / of the application answers this many seconds late: an application that wakes up. */
  appAsleep: (app: AppName, seconds?: number) => void
  /** Every route below /api of the application answers 503. */
  appDown: (app: AppName, down?: boolean) => void
  /** The next GET /api/tenants of the application answers 429. */
  appLimited: (app: AppName, seconds?: number) => void
  /** The applications forget every visitor. */
  forgetAppSessions: () => void
}

declare global {
  interface Window {
    exhibitionMock?: MockHooks
  }
}

/**
 * Opens a path of the app with the mock in a state. Every test has its own browser context, so the mock's session
 * starts fresh; the parameter leaves the address before the app starts. It goes before the hash of a path with one.
 */
export async function openApp(page: Page, path: string, state: MockState = 'signed-out'): Promise<void> {
  const [location, hash] = path.split('#')
  await page.goto(`${location}${location!.includes('?') ? '&' : '?'}mock-state=${state}${hash ? `#${hash}` : ''}`)
  await page.waitForLoadState('networkidle')
}

/** Navigates within a test without starting the mock's state again. */
export async function goto(page: Page, path: string): Promise<void> {
  await page.goto(path)
  await page.waitForLoadState('networkidle')
}

export const isMobile = (testInfo: TestInfo) => testInfo.project.name === 'mobile'

/** A call of the 2S API as the page made it: the method, the path below /api and the status. */
export type ApiCall = `${string} ${string} ${number}`

/**
 * Records what a visit did behind the page: every call of the 2S API with its status, and every address the page was
 * at. A sign-in shows as /callback among the addresses, a refused user call as a 401 among the calls.
 */
export function watch(page: Page): { calls: ApiCall[]; addresses: string[] } {
  const calls: ApiCall[] = []
  const addresses: string[] = []

  page.on('response', (response) => {
    const url = new URL(response.url())
    if (url.pathname.startsWith('/api/')) {
      calls.push(`${response.request().method()} ${url.pathname.slice('/api'.length)} ${response.status()}`)
    }
  })
  page.on('framenavigated', (frame) => {
    if (frame === page.mainFrame()) {
      addresses.push(new URL(frame.url()).pathname)
    }
  })

  return { calls, addresses }
}

/** The step list of the wizard; a step is named "Step <n>: <name>" in every layout. */
export const stepList = (page: Page) => page.getByRole('navigation', { name: 'Wizard steps' })
export const currentStep = (page: Page) => stepList(page).locator('[aria-current="step"]')
export const stepHeading = (page: Page, name: string) => page.getByRole('heading', { name, exact: true, level: 2 })
export const next = (page: Page) => page.getByRole('button', { name: 'Next', exact: true })
export const back = (page: Page) => page.getByRole('button', { name: 'Back', exact: true })

/** Next, and the step it opens: a second click before the first one arrived would repeat the same step. */
export async function nextTo(page: Page, heading: string): Promise<void> {
  await next(page).click()
  await expect(stepHeading(page, heading)).toBeVisible()
}

// ---- The exhibition step: the question of a join that creates the account ----

export type SignUpAs = 'As a business' | 'As a private person'

export const joinButton = (page: Page) => page.getByRole('button', { name: 'Join the exhibition', exact: true })
/** The question "How do you sign up?", one of its two answers, and the box of the age. */
export const signUpQuestion = (page: Page) => page.getByRole('radiogroup', { name: 'How do you sign up?' })
export const signUpAnswer = (page: Page, as: SignUpAs) => signUpQuestion(page).getByRole('radio', { name: as })
export const ageBox = (page: Page) => page.getByRole('checkbox', { name: 'I am at least 18 years old.' })
/** The line of the agreements below the join. */
export const signUpLine = (page: Page) => page.locator('[data-test="sign-up-line"]')

/**
 * Answers the question of the exhibition step, as a business unless said otherwise, and confirms the age. The mock
 * asks every person without an account, as production does.
 */
export async function answerSignUp(page: Page, as: SignUpAs = 'As a business'): Promise<void> {
  await signUpAnswer(page, as).check()
  await ageBox(page).check()
}

/** Answers the question and joins the exhibition. */
export async function joinAs(page: Page, as: SignUpAs = 'As a business'): Promise<void> {
  await answerSignUp(page, as)
  await joinButton(page).click()
}

/** The header's links and the person: in the header on desktop, behind the menu button on a phone. */
export async function headerMenu(page: Page, testInfo: TestInfo): Promise<Locator> {
  if (!isMobile(testInfo)) {
    return page.getByRole('banner')
  }

  await page.getByRole('banner').getByRole('button', { name: 'Open menu' }).click()
  const menu = page.getByRole('dialog')
  await expect(menu).toBeVisible()
  return menu
}

/**
 * Takes the mock platform down and loads the page again, as a visitor who arrives while the 2S API does not answer.
 * The tab keeps the discovery of its first load for five minutes, so that goes too.
 */
export async function arriveWhilePlatformIsDown(page: Page): Promise<void> {
  await page.evaluate(() => {
    window.exhibitionMock!.platformDown()
    for (const key of Object.keys(sessionStorage)) {
      if (key.startsWith('2s-exhibition:auth-configuration:')) {
        sessionStorage.removeItem(key)
      }
    }
  })
  await page.reload()
  await page.waitForLoadState('networkidle')
}

// ---- The applications (spec 5.5): what the shell draws around each of them ----

/** The shell of an application's page. */
export const appShell = (page: Page, app: AppName) => page.locator(`[data-test="app-shell"][data-app="${app}"]`)

/** The band of the tenant that is shown; its heading is the tenant's title. */
export const tenantBand = (page: Page) => page.locator('[data-test="tenant-band"]').first()

/** The switcher of the tenants, and the link of one of them. */
export const tenantSwitcher = (page: Page) => page.getByRole('navigation', { name: 'Tenants' })
export const tenantLink = (page: Page, key: string) => tenantSwitcher(page).locator(`[data-tenant="${key}"]`)

/** The panel "What the platform says", and the row of one path of the settings. */
export const settingsPanel = (page: Page) => page.locator('[data-test="tenant-settings"]')
export const settingRow = (page: Page, path: string) => settingsPanel(page).locator(`[data-path="${path}"]`)

/** The panel "The configuration as read". */
export const configurationPanel = (page: Page) => page.locator('[data-test="tenant-configuration"]')

/** The part of the page that is the application itself: what its page puts into the shell. */
export const appMain = (page: Page) => page.locator('[data-test="app-main"]')

/**
 * Opens an application at a tenant and waits for the tenant to show. Without a key the application shows its first
 * tenant. `title` is the tenant's title, which is the heading of the band.
 */
export async function openTenant(
  page: Page,
  app: AppName,
  options: { tenant?: string; title?: string; state?: MockState } = {},
): Promise<void> {
  await openApp(page, `/apps/${app}${options.tenant ? `?tenant=${options.tenant}` : ''}`, options.state ?? 'member')
  await expect(appShell(page, app)).toBeVisible()
  await expect(
    options.title ? tenantBand(page).getByRole('heading', { name: options.title, exact: true }) : tenantBand(page),
  ).toBeVisible()
}

/**
 * Serious and critical WCAG 2.1 A/AA violations of the current page. It waits for the running animations that end: axe
 * measures the labels of two tabs in the middle of their change of color, below the contrast they have a moment later.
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
