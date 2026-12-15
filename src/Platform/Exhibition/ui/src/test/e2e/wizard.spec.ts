import { expect, test, type Locator, type Page } from '@playwright/test'
import {
  ageBox,
  answerSignUp,
  arriveWhilePlatformIsDown,
  back,
  currentStep,
  goto,
  headerMenu,
  joinAs,
  joinButton,
  nextTo,
  openApp,
  signUpAnswer,
  signUpLine,
  signUpQuestion,
  stepHeading,
  stepList,
  watch,
} from './support'

// The wizard on the mock (spec 5.4 and 8): a visitor who never signs in, a person who joins the exhibition and
// accepts the agreements of the account that the join creates, and an exhibition that is closed. The step is in the
// address, so a test opens a step by it.

const admin = '/mock/admin/fourth-wall/toons-and-tyrants'

/** The mock's session, as the mock 2S API sees the visitor. */
const mockSession = (page: Page) =>
  page.evaluate(
    () =>
      JSON.parse(sessionStorage.getItem('2s-exhibition:mock-session') ?? 'null') as {
        signedIn: boolean
        account: { SignedUpAs?: string; Agreements?: Record<string, unknown>[] } | null
      },
  )

/** The person in the header or its menu. The menu of a phone repeats the header's own row, hidden. */
const person = (menu: Locator) => menu.getByText('Wile E. Visitor').filter({ visible: true })

/** The address without its origin. */
const address = (page: Page) => {
  const url = new URL(page.url())
  return `${url.pathname}${url.search}`
}

test('a visitor walks through step 3 and into an application without a sign-in', async ({ page }) => {
  const seen = watch(page)
  await openApp(page, '/')

  await expect(page.getByRole('heading', { name: 'The exhibition of the 2S Platform', level: 1 })).toBeVisible()
  await expect(stepList(page).getByRole('button')).toHaveCount(5)
  await expect(stepHeading(page, 'Welcome to the exhibition')).toBeVisible()
  await expect(currentStep(page)).toHaveAccessibleName('Step 1: Welcome')
  await expect(page.getByText('Fourth Wall Software is a fictional software house')).toBeVisible()

  await nextTo(page, 'Get an account')
  expect(address(page)).toBe('/?step=account')
  await expect(page.getByRole('button', { name: 'Create an account' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'I have one' })).toBeVisible()
  await expect(page.getByText('A new account sets up an authenticator app')).toBeVisible()
  // The focus is on the heading of the new step.
  await expect(stepHeading(page, 'Get an account')).toBeFocused()

  await nextTo(page, 'Join the exhibition')
  expect(address(page)).toBe('/?step=exhibition')
  await expect(page.getByText('Joining needs an account.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Join the exhibition' })).toHaveCount(0)

  await nextTo(page, 'Meet the applications')
  await expect(page.getByRole('list', { name: 'Applications' }).getByRole('listitem')).toHaveCount(4)
  await page.getByRole('link', { name: 'Open LooneyCAD' }).click()

  await expect(page).toHaveURL(/\/apps\/cad$/)
  await expect(page.getByRole('heading', { name: 'LooneyCAD', level: 1 })).toBeVisible()
  // The application answers a visitor: its shell shows the tenant.
  await expect(page.locator('[data-test="app-shell"][data-app="cad"]')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'LooneyCAD for Anvil Logistics', level: 2 })).toBeVisible()

  // Nothing signed the visitor in: no user call was made (so none was refused), and the page never left for a sign-in.
  expect(seen.calls).toEqual(['GET /v1/auth/configuration 200'])
  expect(seen.addresses).not.toContain('/callback')
  expect((await mockSession(page)).signedIn).toBe(false)
  await expect(page.getByRole('banner').getByText('Wile E. Visitor')).toHaveCount(0)
})

test('the steps follow the step list, the browser history and a reload', async ({ page }) => {
  await openApp(page, '/')

  await stepList(page).getByRole('button', { name: 'Step 4: Applications' }).click()
  await expect(stepHeading(page, 'Meet the applications')).toBeVisible()
  await nextTo(page, 'Change a value, see what happens')
  await expect(page.locator('[data-test="scenario-stage"]')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Next', exact: true })).toHaveCount(0)

  await page.goBack()
  await expect(stepHeading(page, 'Meet the applications')).toBeVisible()
  await page.goBack()
  await expect(stepHeading(page, 'Welcome to the exhibition')).toBeVisible()
  await page.goForward()
  await expect(stepHeading(page, 'Meet the applications')).toBeVisible()

  await page.reload()
  await expect(stepHeading(page, 'Meet the applications')).toBeVisible()
  await expect(currentStep(page)).toHaveAccessibleName('Step 4: Applications')

  await back(page).click()
  await expect(stepHeading(page, 'Join the exhibition')).toBeVisible()
})

test('a visitor signs in from the account step and comes back to it', async ({ page }, testInfo) => {
  const seen = watch(page)
  await openApp(page, '/?step=account')

  await page.getByRole('button', { name: 'I have one' }).click()

  // Through /callback, as the redirect of AuthKit, and back to the step.
  await expect(page.getByText('You are signed in as Wile E. Visitor.')).toBeVisible()
  expect(address(page)).toBe('/?step=account')
  expect(seen.addresses).toContain('/callback')
  await expect(page.getByRole('button', { name: 'I have one' })).toHaveCount(0)
  await expect(person(await headerMenu(page, testInfo))).toBeVisible()
})

test('a signed-in person joins the exhibition and is in', async ({ page }) => {
  const seen = watch(page)
  await openApp(page, '/', 'signed-in')

  await nextTo(page, 'Get an account')
  await expect(page.getByText('You are signed in as Wile E. Visitor.')).toBeVisible()
  await nextTo(page, 'Join the exhibition')

  // The exhibition as the API offers it, the two facts above the button and the agreements below it.
  await expect(
    page.getByText('Toons & Tyrants: Fourth Wall Software delivers CRM, HR, CAD and Social solutions'),
  ).toBeVisible()
  await expect(page.getByText('stored and processed only in the EU (Sweden).')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Sub-processors list' })).toHaveAttribute(
    'href',
    'https://42for.software/legal/sub-processors',
  )
  await expect(page.getByText('2S alone decides what you may do.')).toBeVisible()
  // The join creates the account, so the step asks how the person signs up. The line below the button names the
  // agreement that everyone accepts, with the link of the deployment, and follows the answer.
  await expect(signUpQuestion(page)).toBeVisible()
  await expect(signUpLine(page)).toHaveText('By joining the exhibition, you agree to the Customer License Agreement.')
  await expect(page.getByRole('link', { name: 'Customer License Agreement' })).toHaveAttribute(
    'href',
    'https://42for.software/legal/customer-license-agreement',
  )
  await expect(page.getByRole('link', { name: 'Data Processing Agreement' })).toHaveCount(0)

  await answerSignUp(page)

  await expect(signUpLine(page)).toHaveText(
    'By joining the exhibition, you agree to the Customer License Agreement and the Data Processing Agreement.',
  )
  await expect(page.getByRole('link', { name: 'Data Processing Agreement' })).toHaveAttribute(
    'href',
    'https://42for.software/legal/data-processing-agreement',
  )

  await joinButton(page).click()

  const joined = page.getByRole('heading', { name: 'You are in', level: 3 })
  await expect(joined).toBeVisible()
  await expect(joined).toBeFocused()
  await expect(page.getByRole('link', { name: 'Open the exhibition' })).toHaveAttribute(
    'href',
    new RegExp(`${admin}/default/annotations$`),
  )
  await expect(page.getByRole('link', { name: 'Open its stage' })).toHaveAttribute(
    'href',
    new RegExp(`${admin}/stage/annotations$`),
  )
  await expect(page.getByText('The admin UI asks for one more click to sign in.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Join the exhibition' })).toHaveCount(0)
  expect(address(page)).toBe('/?step=exhibition')

  // The account came with the join: it was not asked for again. The agreements were read once, for the missing
  // account.
  expect(seen.calls).toEqual(
    expect.arrayContaining([
      'GET /v1/access/account 404',
      'GET /v1/access/agreements 200',
      'GET /v1/access/exhibition 200',
      'POST /v1/access/exhibition/join 200',
    ]),
  )
  expect(seen.calls.filter((call) => call.startsWith('GET /v1/access/account'))).toHaveLength(1)
  expect(seen.calls.filter((call) => call.startsWith('GET /v1/access/agreements'))).toHaveLength(1)
  // The account accepted both agreements as a business, by joining the exhibition.
  const { account } = await mockSession(page)
  expect(account?.SignedUpAs).toBe('Business')
  expect(account?.Agreements).toMatchObject([
    {
      CustomerLicenseVersion: '0.1',
      DataProcessingVersion: '0.1',
      Path: 'Exhibition',
      SignedUpAs: 'Business',
      AgeConfirmed: true,
    },
  ])

  // The membership is the account's: a reload finds it, and asks a person with an account nothing.
  await page.reload()
  await expect(page.getByRole('heading', { name: 'You are in', level: 3 })).toBeVisible()
  await expect(signUpQuestion(page)).toHaveCount(0)
  expect(seen.calls.filter((call) => call.startsWith('GET /v1/access/agreements'))).toHaveLength(1)
  await nextTo(page, 'Meet the applications')
})

test('the join waits for both answers, and a private person joins with the Customer License Agreement alone', async ({
  page,
}) => {
  await openApp(page, '/?step=exhibition', 'signed-in')
  const seen = watch(page)

  // Without the answers nothing is sent: each one that is missing says so, and the focus goes to the first.
  await joinButton(page).click()

  await expect(page.getByText('Choose how you sign up.')).toBeVisible()
  await expect(page.getByText('Confirm that you are at least 18.')).toBeVisible()
  await expect(signUpAnswer(page, 'As a business')).toBeFocused()

  await signUpAnswer(page, 'As a private person').check()

  await expect(page.getByText('Choose how you sign up.')).toHaveCount(0)
  // A private person accepts no Data Processing Agreement; the line says where the Privacy Policy is.
  await expect(signUpLine(page)).toHaveText(
    'By joining the exhibition, you agree to the Customer License Agreement. The Privacy Policy says how we handle your personal data.',
  )
  await expect(signUpLine(page).getByRole('link', { name: 'Privacy Policy' })).toHaveAttribute(
    'href',
    'https://42for.software/legal/privacy-policy',
  )
  await expect(page.getByRole('link', { name: 'Data Processing Agreement' })).toHaveCount(0)

  await joinButton(page).click()

  await expect(ageBox(page)).toBeFocused()
  expect(seen.calls.filter((call) => call.startsWith('POST'))).toEqual([])

  await ageBox(page).check()
  await expect(page.getByText('Confirm that you are at least 18.')).toHaveCount(0)
  await joinButton(page).click()

  await expect(page.getByRole('heading', { name: 'You are in', level: 3 })).toBeFocused()
  expect(seen.calls.filter((call) => call.startsWith('POST'))).toEqual(['POST /v1/access/exhibition/join 200'])
  const { account } = await mockSession(page)
  expect(account?.SignedUpAs).toBe('Consumer')
  expect(account?.Agreements).toMatchObject([
    { CustomerLicenseVersion: '0.1', Path: 'Exhibition', SignedUpAs: 'Consumer', AgeConfirmed: true },
  ])
  expect(account?.Agreements?.[0]).not.toHaveProperty('DataProcessingVersion')
})

test('agreements that change under an open page are shown again, and the join goes through with them', async ({
  page,
}) => {
  await openApp(page, '/?step=exhibition', 'signed-in')
  const seen = watch(page)
  await answerSignUp(page)
  // The deployment publishes new versions while the page is open.
  await page.evaluate(() => window.exhibitionMock!.changeAgreements('0.2'))

  await joinButton(page).click()

  const changed = page.locator('[data-test="agreements-changed"]')
  await expect(changed).toHaveText('The agreements changed since you opened this page. Review them, then try again.')
  await expect(page.getByRole('alert').filter({ hasText: 'Joining the exhibition failed' })).toHaveCount(0)
  // Nothing was created, the answers stay, and the button has the focus again.
  expect((await mockSession(page)).account).toBeNull()
  await expect(signUpAnswer(page, 'As a business')).toBeChecked()
  await expect(ageBox(page)).toBeChecked()
  await expect(joinButton(page)).toBeFocused()
  expect(seen.calls).toEqual(['POST /v1/access/exhibition/join 409', 'GET /v1/access/agreements 200'])

  await joinButton(page).click()

  await expect(page.getByRole('heading', { name: 'You are in', level: 3 })).toBeVisible()
  await expect(changed).toHaveCount(0)
  expect((await mockSession(page)).account?.Agreements).toMatchObject([
    { CustomerLicenseVersion: '0.2', DataProcessingVersion: '0.2' },
  ])
})

test('a deployment without agreements asks nothing, and the join needs no answer', async ({ page }) => {
  await openApp(page, '/?step=exhibition', 'signed-in')
  await expect(signUpQuestion(page)).toBeVisible()
  await page.evaluate(() => window.exhibitionMock!.changeAgreements(null))
  const seen = watch(page)

  await page.reload()

  await expect(joinButton(page)).toBeVisible()
  await expect(signUpQuestion(page)).toHaveCount(0)
  await expect(signUpLine(page)).toHaveCount(0)
  expect(seen.calls).toContain('GET /v1/access/agreements 404')

  await joinButton(page).click()

  await expect(page.getByRole('heading', { name: 'You are in', level: 3 })).toBeVisible()
  expect((await mockSession(page)).account?.Agreements).toBeUndefined()
})

test('a failed join shows the failure with Try again, and the wizard goes on', async ({ page }) => {
  await openApp(page, '/?step=exhibition', 'signed-in')
  await page.evaluate(() => window.exhibitionMock!.failNextJoin(500))

  await joinAs(page)

  const failure = page.getByRole('alert').filter({ hasText: 'Joining the exhibition failed' })
  await expect(failure).toContainText('The exhibition has no room for another member.')
  const again = page.getByRole('button', { name: 'Try again' })
  await expect(again).toBeFocused()
  await expect(page.getByRole('button', { name: 'Next', exact: true })).toBeEnabled()

  await again.click()

  await expect(page.getByRole('heading', { name: 'You are in', level: 3 })).toBeVisible()
  await expect(failure).toHaveCount(0)
})

test('a closed exhibition says so, and the wizard goes on', async ({ page }) => {
  const seen = watch(page)
  await openApp(page, '/?step=exhibition', 'closed')

  await expect(page.getByText('The exhibition is closed for now')).toBeVisible()
  await expect(page.getByText('The applications and the scenarios work without it.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Join the exhibition' })).toHaveCount(0)
  expect(seen.calls).toContain('GET /v1/access/exhibition 404')

  await nextTo(page, 'Meet the applications')
  await nextTo(page, 'Change a value, see what happens')
})

test('a member is told so at once', async ({ page }) => {
  await openApp(page, '/?step=exhibition', 'member')

  await expect(page.getByRole('heading', { name: 'You are in', level: 3 })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Join the exhibition' })).toHaveCount(0)
  // The header leads a member to the stage.
  await expect(page.getByRole('link', { name: 'Open its stage' })).toBeVisible()
})

test('a visitor who came for a scenario signs in, joins and goes back to it', async ({ page }) => {
  await openApp(page, '/?step=account&then=/scenarios/kaboom')
  await expect(page.getByText('Once you are in, you go back to where you were.')).toBeVisible()

  await page.getByRole('button', { name: 'Create an account' }).click()

  // Back from the sign-in on the account step, with the target still in the address. The step says what is left
  // between the visitor and the scenario: the join.
  await expect(page.getByText('You are signed in as Wile E. Visitor.')).toBeVisible()
  expect(address(page)).toBe('/?step=account&then=/scenarios/kaboom')
  await expect(page.locator('[data-test="signed-in-next"]')).toHaveText(
    'Next: join the exhibition. Then you go back to where you were.',
  )

  await nextTo(page, 'Join the exhibition')
  await joinAs(page)

  await expect(page).toHaveURL(/\/scenarios\/kaboom$/)
  await expect(page.getByRole('heading', { name: 'Scenario kaboom', level: 1 })).toBeVisible()

  // The wizard's address was replaced: Back does not return to a wizard that sends the visitor away again.
  await page.goBack()
  await expect(page).not.toHaveURL(/then=/)
})

test('a member who is sent to the wizard goes straight back', async ({ page }) => {
  await openApp(page, '/?step=account&then=/scenarios/gravity-on', 'member')

  await expect(page).toHaveURL(/\/scenarios\/gravity-on$/)
})

test('a target outside the app is ignored', async ({ page, baseURL }) => {
  await openApp(page, '/?step=exhibition&then=https://evil.example/', 'member')

  await expect(page.getByRole('heading', { name: 'You are in', level: 3 })).toBeVisible()
  // The host of the run: the preview on 4184, or the server of E2E_BASE_URL.
  expect(new URL(page.url()).host).toBe(new URL(baseURL!).host)
})

test('Sign out returns to the wizard, signed out', async ({ page }, testInfo) => {
  await openApp(page, '/apps', 'member')

  const menu = await headerMenu(page, testInfo)
  await expect(person(menu)).toBeVisible()
  await menu.getByRole('button', { name: 'Sign out' }).click()

  await expect(stepHeading(page, 'Welcome to the exhibition')).toBeVisible()
  expect(address(page)).toBe('/')
  expect((await mockSession(page)).signedIn).toBe(false)
  await goto(page, '/?step=account')
  await expect(page.getByRole('button', { name: 'I have one' })).toBeVisible()
})

test('a platform that is down leaves the sign-in unavailable, with Retry, and the rest goes on', async ({ page }) => {
  await openApp(page, '/?step=account')
  const seen = watch(page)

  await arriveWhilePlatformIsDown(page)

  const unavailable = page.getByRole('alert').filter({ hasText: 'Sign-in is not available right now' })
  await expect(unavailable).toContainText('The applications and the scenarios still work.')
  await expect(unavailable).toContainText('The platform is not available.')
  await expect(page.getByRole('button', { name: 'Create an account' })).toHaveCount(0)
  expect(seen.calls).toContain('GET /v1/auth/configuration 503')
  expect(seen.addresses).not.toContain('/callback')

  // The wizard goes on without the sign-in.
  await nextTo(page, 'Join the exhibition')
  await expect(page.getByText('Joining needs an account.')).toBeVisible()
  await back(page).click()

  await page.evaluate(() => window.exhibitionMock!.platformDown(false))
  await unavailable.getByRole('button', { name: 'Retry' }).click()

  await expect(page.getByRole('button', { name: 'Create an account' })).toBeVisible()
  await expect(unavailable).toHaveCount(0)
})
