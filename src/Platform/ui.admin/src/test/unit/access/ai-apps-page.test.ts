import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp } from 'vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { useToast } from '@nuxt/ui/composables'
import { onlineManager } from '@tanstack/vue-query'
import type { AuthConfiguration, WriteConsentRequest } from '@42for.net/2splatform.sdk'
import type { AuthService } from '@/boot/auth'
import { setBootState } from '@/boot/state'
import { useStepUpStore } from '@/composables/useStepUp'
import AiAppsPage from '@/pages/account.ai-apps.vue'
import { useSessionStore } from '@/stores/session'
import { approvalTexts, consentEnd } from '@/utils/ai-apps'
import { formatDateTime } from '@/utils/dates'
import { mountScreen, settle } from '../../helpers'

// The page where a person lets a client app write in one project (424-335): the code of the link or of the field, what
// the page says before it asks, the choice and what survives a new sign-in, and every answer of the API.

const lookupUrl = '*/api/v1/access/write-consents/lookup'
const approveUrl = '*/api/v1/access/write-consents/approve'
const clientId = `https://assistant.example.com/${'long-path/'.repeat(12)}client.json`
const choiceKey = '2s-admin:ai-app-choice'
const minute = 60_000

const waiting = (change: Partial<WriteConsentRequest> = {}): WriteConsentRequest => ({
  Code: '482-915-037',
  Organization: 'acme',
  Project: 'billing',
  ActorId: 'mcp',
  ClientId: clientId,
  ExpiresAt: new Date(Date.now() + 14.5 * minute).toISOString(),
  ...change,
})
const notFound = () =>
  HttpResponse.json({ Message: 'No request waits.', ErrorCode: 'WriteConsentRequestNotFound' }, { status: 404 })

/** Runs in the context of an app: the toasts are global state of Nuxt UI. */
const inApp = <T>(run: () => T): T => createApp({}).runWithContext(run)
const toasts = () => inApp(() => useToast().toasts.value.map((toast) => toast.title))

const server = setupServer()
/** Every request of a test: the method, the path with its query, and the body. */
const requests: { line: string; body: unknown }[] = []
const mounted: { host: { unmount: () => void } }[] = []
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
beforeEach(() => {
  requests.length = 0
  sessionStorage.clear()
  server.use(
    http.post(lookupUrl, async ({ request }) => {
      const url = new URL(request.url)
      requests.push({ line: `${url.pathname.replace('/api/v1', '')}${url.search}`, body: await request.json() })
      return HttpResponse.json(waiting())
    }),
    http.post(approveUrl, async ({ request }) => {
      const url = new URL(request.url)
      const body = (await request.json()) as { ExpiresInHours: number }
      requests.push({ line: `${url.pathname.replace('/api/v1', '')}${url.search}`, body })
      const { Code: _, ...party } = waiting()
      return HttpResponse.json({
        ...party,
        Id: 'a'.repeat(64),
        GivenAt: new Date().toISOString(),
        ExpiresAt: consentEnd(body.ExpiresInHours).toISOString(),
      })
    }),
  )
})
afterEach(() => {
  vi.useRealTimers()
  server.resetHandlers()
  mounted.splice(0).forEach((view) => view.host.unmount())
  document.body.innerHTML = ''
  inApp(() => useToast().clear())
})
afterAll(() => server.close())

const offering: AuthConfiguration = {
  Provider: 'AuthKit',
  StepUp: { Enabled: true, MaxAge: 600 },
  TokenExchange: { Enabled: true, WriteConsents: true },
}
const signOut = vi.fn(async () => {})

interface PageOptions {
  role?: string
  configuration?: AuthConfiguration
  /** How long ago the person signed in, in minutes. */
  signedInAgo?: number
}

const signedIn = (minutesAgo = 0): AuthService => ({
  kind: 'mock',
  getUser: () => ({ id: 'user_1', email: 'ada@example.com', name: 'Ada' }),
  getAccessToken: async () => 'token',
  signIn: vi.fn(async () => {}),
  signOut,
  consumeReturnTo: () => undefined,
  getAuthTime: async () => Date.now() - minutesAgo * minute,
  getStepUpReturn: () => undefined,
})

/** The page at a path, signed in as Ada with a role in acme.billing. */
async function mountPage(
  path: string,
  { role = 'Owner', configuration = offering, signedInAgo = 0 }: PageOptions = {},
) {
  setBootState({ status: 'ready', auth: signedIn(signedInAgo), authConfiguration: configuration })
  useSessionStore().refreshUser()
  const view = await mountScreen(AiAppsPage, {}, { path, accessMap: { 'acme.billing': role } })
  mounted.push(view)
  await loaded()
  return view
}

const text = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
const body = () => text(document.body)
/** What the page shows once the clock went on: useNow ticks each 10 seconds. */
async function wait(ms: number) {
  vi.setSystemTime(Date.now() + ms)
  vi.advanceTimersByTime(10_000)
  await settle()
}
const loaded = () =>
  vi.waitFor(async () => {
    await settle()
    expect(body()).not.toContain('Loading…')
  })
const heading = () => text(document.body.querySelector('h1'))
const alerts = () => [...document.body.querySelectorAll('[role="alert"]')].map(text)
/** A button or a link that looks like one. */
const control = (label: string) =>
  [...document.body.querySelectorAll<HTMLElement>('button, a')].find((candidate) => text(candidate) === label)
async function press(label: string) {
  control(label)!.click()
  await settle()
}
const radio = (label: string) =>
  [...document.body.querySelectorAll<HTMLElement>('label')]
    .find((candidate) => text(candidate) === label)!
    .querySelector<HTMLElement>('[role="radio"]')!
const chosen = () =>
  [...document.body.querySelectorAll('label')]
    .filter((label) => label.querySelector('[role="radio"][aria-checked="true"]'))
    .map(text)
async function choose(label: string) {
  radio(label).click()
  await settle()
}
async function enter(code: string) {
  const field = document.body.querySelector<HTMLInputElement>('input')!
  field.value = code
  field.dispatchEvent(new Event('input'))
  await settle()
  await press('Continue')
  await loaded()
}
const approvals = () => requests.filter(({ line }) => line.endsWith('/approve'))
const link = '/account/ai-apps?code=482-915-037'

describe('the request behind a link', () => {
  it('names the app, the project with the role, the code and how long the request waits', async () => {
    await mountPage(link)

    expect(heading()).toBe('Let an app write in acme.billing?')
    const facts = [...document.body.querySelectorAll('dl > div')].map((row) => [
      text(row.querySelector('dt')),
      text(row.querySelector('dd')),
    ])
    expect(facts.map(([name]) => name)).toEqual(['App', 'Project', 'Code'])
    expect(facts[0]![1]).toContain(clientId)
    expect(facts[0]![1]).toContain('Through mcp.')
    expect(facts[1]![1]).toBe('acme.billingYour role: Owner')
    expect(facts[2]![1]).toContain('482-915-037')
    expect(facts[2]![1]).toContain('The request ends in 14 minutes.')
  })

  it('shows the client id as text that wraps, never as a link', async () => {
    await mountPage(link)

    const id = [...document.body.querySelectorAll('dd p')].find((element) => text(element) === clientId)!
    expect(id.classList).toContain('wrap-anywhere')
    expect(id.closest('a')).toBeNull()
    expect([...document.body.querySelectorAll('a')].map((anchor) => anchor.getAttribute('href'))).toEqual(['/account'])
  })

  it('says what the app may and may not do, what stays changed, and where a consent is given', async () => {
    await mountPage(link)

    for (const line of [...approvalTexts.may, ...approvalTexts.mayNot]) {
      expect(body()).toContain(line)
    }
    expect(body()).toContain('It can change what running systems read')
    expect(body()).toContain('loses its old description, objects and lists')
    expect(body()).toContain('stay for a year only')
    expect(body()).toContain('every view of acme.billing and every conversation with this app, on all your computers')
    expect(body()).toContain(`only on this page of ${window.location.host}`)
    expect(body()).toContain('sign in a device gives an app full access')
  })

  it('sends the code in the body only, and hides the page from the telemetry', async () => {
    await mountPage('/account/ai-apps?code=482915037')

    expect(requests).toEqual([{ line: '/access/write-consents/lookup', body: { Code: '482-915-037' } }])
    expect(document.body.querySelector('h1')!.closest('.ph-no-capture')).not.toBeNull()
  })

  it('chooses a day, with the time it ends, whatever else the link says', async () => {
    await mountPage(`${link}&hours=168&ExpiresInHours=168`)

    expect(chosen()).toEqual(['1 day'])
    // The minute may turn between the render and the check.
    const ends = [0, -1].map((shift) => formatDateTime(new Date(consentEnd(24).getTime() + shift * minute)))
    expect(ends.some((end) => body().includes(`Until ${end}.`))).toBe(true)

    await choose('7 days')
    expect(chosen()).toEqual(['7 days'])
    const later = [0, -1].map((shift) => formatDateTime(new Date(consentEnd(168).getTime() + shift * minute)))
    expect(later.some((end) => body().includes(`Until ${end}.`))).toBe(true)
  })

  it('offers no Allow once the request has ended while the page was open', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] })
    await mountPage(link)
    expect(control('Allow')).toBeDefined()

    await wait(15 * minute)

    expect(alerts()[0]).toContain('The request has ended')
    expect(control('Allow')).toBeUndefined()
    expect(control("Don't allow")).toBeDefined()
  })

  it('lets the API decide when only a clock that runs ahead says that the request has ended', async () => {
    server.use(
      http.post(lookupUrl, () =>
        HttpResponse.json(waiting({ ExpiresAt: new Date(Date.now() - 5 * minute).toISOString() })),
      ),
    )
    await mountPage(link)

    expect(alerts()).toEqual([])
    expect(body()).not.toMatch(/The request (ends|has ended)/)
    expect(control('Allow')).toBeDefined()
  })

  it('takes a link that only opens without moving the focus', async () => {
    await mountPage(link)
    expect(document.activeElement).toBe(document.body)
  })
})

describe('the field for the code', () => {
  it('asks for a code without a link, and looks up the one typed without hyphens', async () => {
    const { router } = await mountPage('/account/ai-apps')
    expect(heading()).toBe('AI apps')
    expect(requests).toEqual([])

    await enter(' 482 915 037 ')

    // In the address too, so the reload of a new sign-in comes back to the request.
    expect(router.currentRoute.value.query).toEqual({ code: '482-915-037' })
    expect(requests.map(({ body: sent }) => sent)).toEqual([{ Code: '482-915-037' }])
    expect(heading()).toBe('Let an app write in acme.billing?')
    // The field is gone, and the focus with it.
    expect(document.activeElement).toBe(document.body.querySelector('h1'))
  })

  it('refuses what is no code without asking the API, and warns of the code of a device', async () => {
    await mountPage('/account/ai-apps')

    await enter('482-915')
    expect(body()).toContain('The code has nine digits')
    expect(document.activeElement).toBe(document.body.querySelector('input'))

    await enter('BCDF-GHJK')
    expect(body()).toContain('One with letters signs in a device, which gives full access.')
    expect(requests).toEqual([])
  })

  it('shows the field for a link whose code is none', async () => {
    await mountPage('/account/ai-apps?code=abc')

    expect(document.body.querySelector('input')!.value).toBe('abc')
    expect(body()).toContain('One with letters signs in a device')
    expect(requests).toEqual([])
  })
})

it('follows the address to another request, and approves the one on the screen', async () => {
  server.use(
    http.post(lookupUrl, async ({ request }) => {
      const { Code } = (await request.json()) as { Code: string }
      const isFirst = Code === '482-915-037'
      // The first answer comes after the second one.
      await new Promise((resolve) => setTimeout(resolve, isFirst ? 150 : 0))
      return HttpResponse.json(waiting(isFirst ? {} : { Code, Project: 'shipping' }))
    }),
  )
  setBootState({ status: 'ready', auth: signedIn(), authConfiguration: offering })
  const view = await mountScreen(
    AiAppsPage,
    {},
    { path: link, accessMap: { 'acme.billing': 'Owner', 'acme.shipping': 'Contributor' } },
  )
  mounted.push(view)
  await view.router.push('/account/ai-apps?code=111-222-333')
  await loaded()
  await new Promise((resolve) => setTimeout(resolve, 250))
  await settle()

  expect(heading()).toBe('Let an app write in acme.shipping?')
  await press('Allow')
  await vi.waitFor(() => expect(view.router.currentRoute.value.fullPath).toBe('/account'))
  expect(approvals().map(({ body: sent }) => sent)).toEqual([{ Code: '111-222-333', ExpiresInHours: 24 }])
  expect(toasts()).toEqual(['The app may write in acme.shipping'])

  // A field, too, shows what the address has.
  await view.router.push('/account/ai-apps?code=333')
  await settle()
  expect(document.body.querySelector('input')!.value).toBe('333')
  expect(body()).toContain('The code has nine digits')
})

it('does not hold a late refusal against the request that is on the screen by then', async () => {
  let answer = () => {}
  server.use(
    http.post(lookupUrl, async ({ request }) => {
      const { Code } = (await request.json()) as { Code: string }
      return HttpResponse.json(waiting(Code === '482-915-037' ? {} : { Code, Project: 'shipping' }))
    }),
    http.post(approveUrl, async () => {
      await new Promise<void>((resolve) => (answer = resolve))
      return HttpResponse.json({ Message: 'No Contributor access.', ErrorCode: 'AccessDenied' }, { status: 403 })
    }),
  )
  setBootState({ status: 'ready', auth: signedIn(), authConfiguration: offering })
  const view = await mountScreen(
    AiAppsPage,
    {},
    { path: link, accessMap: { 'acme.billing': 'Owner', 'acme.shipping': 'Contributor' } },
  )
  mounted.push(view)
  await loaded()
  await press('Allow')
  await view.router.push('/account/ai-apps?code=111-222-333')
  await vi.waitFor(() => expect(heading()).toBe('Let an app write in acme.shipping?'))
  answer()

  await vi.waitFor(() => expect(toasts()).toEqual(['The app was not allowed to write']))
  expect(inApp(() => useToast().toasts.value[0]!.description)).toContain('acme.billing: No Contributor access.')
  expect(body()).not.toContain('You need the Contributor role')
  expect(control('Allow')).toBeDefined()
})

describe('a code that finds nothing', () => {
  it('names the signed-in account, offers to sign out, and takes another code', async () => {
    server.use(http.post(lookupUrl, notFound, { once: true }))
    await mountPage('/account/ai-apps?code=111-222-333')

    expect(alerts()[0]).toContain('No request waits with this code')
    expect(alerts()[0]).toContain("You're signed in as ada@example.com.")
    await press('Sign out')
    expect(signOut).toHaveBeenCalledOnce()

    await enter('482-915-037')
    expect(heading()).toBe('Let an app write in acme.billing?')
  })

  it('asks again for the same code', async () => {
    server.use(http.post(lookupUrl, notFound, { once: true }))
    await mountPage(link)
    expect(alerts()[0]).toContain('No request waits with this code')

    await press('Continue')
    await loaded()
    expect(heading()).toBe('Let an app write in acme.billing?')
  })

  it('puts the focus back into the field when the typed code finds nothing either', async () => {
    server.use(http.post(lookupUrl, notFound))
    await mountPage('/account/ai-apps?code=111-222-333')
    expect(document.activeElement).toBe(document.body)

    for (const code of ['111-222-333', '444-555-666']) {
      await enter(code)
      expect(alerts()[0]).toContain('No request waits with this code')
      expect(document.activeElement).toBe(document.body.querySelector('input'))
    }
  })

  it('shows any other error with Retry', async () => {
    server.use(http.post(lookupUrl, () => HttpResponse.json({ Message: 'Broken.' }, { status: 500 }), { once: true }))
    await mountPage(link)
    expect(body()).toContain('The request could not be loaded')
    expect(body()).not.toContain('No request waits')

    await press('Retry')
    await loaded()
    expect(heading()).toBe('Let an app write in acme.billing?')
    expect(document.activeElement).toBe(document.body.querySelector('h1'))
  })
})

describe('Allow', () => {
  it('sends the code and the hours, says until when, and leaves the address with the code', async () => {
    const { router } = await mountPage(link)
    const replace = vi.spyOn(router, 'replace')
    const push = vi.spyOn(router, 'push')
    await choose('8 hours')

    await press('Allow')
    await vi.waitFor(() => expect(router.currentRoute.value.fullPath).toBe('/account'))

    expect(approvals()).toEqual([
      { line: '/access/write-consents/approve', body: { Code: '482-915-037', ExpiresInHours: 8 } },
    ])
    expect(toasts()).toEqual(['The app may write in acme.billing'])
    expect(replace).toHaveBeenCalledWith('/account')
    expect(push).not.toHaveBeenCalled()
    expect(sessionStorage.getItem(choiceKey)).toBeNull()
  })

  it('asks for a new sign-in first, and keeps the choice for the return, once', async () => {
    await mountPage(link, { signedInAgo: 30 })
    await choose('7 days')
    await press('Allow')
    await vi.waitFor(() => expect(useStepUpStore().open).toBe(true))
    expect(approvals()).toEqual([])
    expect(JSON.parse(sessionStorage.getItem(choiceKey)!)).toEqual({ code: '482-915-037', hours: 168 })

    // The sign-in reloads the page, which unmounts nothing.
    const kept = sessionStorage.getItem(choiceKey)!
    mounted.splice(0).forEach((view) => view.host.unmount())
    sessionStorage.setItem(choiceKey, kept)
    await mountPage(link)
    expect(chosen()).toEqual(['7 days'])
    expect(sessionStorage.getItem(choiceKey)).toBeNull()
    expect(approvals()).toEqual([])

    mounted.splice(0).forEach((view) => view.host.unmount())
    await mountPage(link)
    expect(chosen()).toEqual(['1 day'])
  })

  it('forgets the kept choice with another one, and when the person leaves the page', async () => {
    await mountPage(link, { signedInAgo: 30 })
    await choose('7 days')
    await press('Allow')
    await vi.waitFor(() => expect(sessionStorage.getItem(choiceKey)).not.toBeNull())
    // The confirmation was canceled.
    useStepUpStore().cancel()
    await choose('1 hour')
    expect(sessionStorage.getItem(choiceKey)).toBeNull()

    await press('Allow')
    await vi.waitFor(() => expect(sessionStorage.getItem(choiceKey)).not.toBeNull())
    useStepUpStore().cancel()
    mounted.splice(0).forEach((view) => view.host.unmount())
    expect(sessionStorage.getItem(choiceKey)).toBeNull()
  })

  it('names the project it was pressed for, and stays where the person went meanwhile', async () => {
    let answer = () => {}
    const pressed = new Promise<void>((resolve) => (answer = resolve))
    server.use(
      http.post(
        approveUrl,
        async () => {
          await pressed
          return undefined
        },
        { once: true },
      ),
    )
    const { router } = await mountPage(link)
    await press('Allow')
    await router.push('/orgs')
    await settle()
    answer()

    await vi.waitFor(() => expect(toasts()).toEqual(['The app may write in acme.billing']))
    await settle()
    expect(router.currentRoute.value.fullPath).toBe('/orgs')
  })

  it('keeps the choice too when only the API finds the sign-in too old', async () => {
    server.use(
      http.post(approveUrl, () =>
        HttpResponse.json({ Message: 'Sign in again.', ErrorCode: 'StepUpRequired' }, { status: 401 }),
      ),
    )
    const { router } = await mountPage(link)
    await choose('1 hour')
    await press('Allow')

    await vi.waitFor(() =>
      expect(JSON.parse(sessionStorage.getItem(choiceKey)!)).toEqual({ code: '482-915-037', hours: 1 }),
    )
    expect(router.currentRoute.value.path).toBe('/account/ai-apps')
    expect(toasts()).toEqual([])
  })

  it('does not take the choice made for another code', async () => {
    sessionStorage.setItem(choiceKey, JSON.stringify({ code: '111-222-333', hours: 168 }))
    await mountPage(link)

    expect(chosen()).toEqual(['1 day'])
    expect(sessionStorage.getItem(choiceKey)).toBeNull()
  })

  it('shows the field again when the request ended meanwhile', async () => {
    await mountPage(link)
    server.use(http.post(approveUrl, notFound), http.post(lookupUrl, notFound))
    await press('Allow')

    await vi.waitFor(() => expect(alerts()[0]).toContain('No request waits with this code'))
    expect(control('Allow')).toBeUndefined()
    await vi.waitFor(() => expect(document.activeElement).toBe(document.body.querySelector('input')))
  })

  it('says that it failed when the request waits after all', async () => {
    await mountPage(link)
    server.use(http.post(approveUrl, notFound))
    await press('Allow')

    await vi.waitFor(() => expect(alerts()[0]).toContain('The app was not allowed to write'))
    expect(control('Allow')).toBeDefined()
  })

  it('does not say that nothing was allowed when no answer came', async () => {
    server.use(http.post(approveUrl, () => HttpResponse.error()))
    const { router } = await mountPage(link)
    await press('Allow')

    await vi.waitFor(() => expect(alerts()[0]).toContain('No answer came: the app may be allowed already'))
    expect(alerts()[0]).toContain('Look at the AI apps on your account page before you try again.')
    expect(body()).not.toContain('The app was not allowed to write')
    expect(router.currentRoute.value.path).toBe('/account/ai-apps')
    expect(toasts()).toEqual([])
  })

  it('keeps the choice when the request is loaded again after a lost connection', async () => {
    await mountPage(link)
    await choose('1 hour')
    server.use(http.post(lookupUrl, () => HttpResponse.error(), { once: true }))
    onlineManager.setOnline(false)
    onlineManager.setOnline(true)
    await vi.waitFor(() => expect(body()).toContain('The request could not be loaded'))
    await press('Retry')

    await vi.waitFor(() => expect(control('Allow')).toBeDefined())
    expect(chosen()).toEqual(['1 hour'])
  })

  it('names the role it takes when the API refuses the person', async () => {
    server.use(
      http.post(approveUrl, () =>
        HttpResponse.json({ Message: 'No Contributor access.', ErrorCode: 'AccessDenied' }, { status: 403 }),
      ),
    )
    await mountPage(link)
    await press('Allow')

    await vi.waitFor(() => expect(alerts()[0]).toContain('You need the Contributor role in acme.billing'))
    expect(control('Allow')).toBeUndefined()
    // Not the role the page knew before, which would say the opposite.
    expect(body()).not.toContain('Your role:')
    await vi.waitFor(() => expect(document.activeElement).toBe(document.body.querySelector('h1')))
  })

  it('shows what the API says of a deleted project, and stays', async () => {
    const message = "The project 'acme.billing' was deleted on 2026-12-20 10:00:00Z."
    server.use(
      http.post(approveUrl, () =>
        HttpResponse.json({ Message: message, ErrorCode: 'ProjectDeleted' }, { status: 404 }),
      ),
    )
    const { router } = await mountPage(link)
    await press('Allow')

    await vi.waitFor(() => expect(alerts()[0]).toContain(message))
    expect(alerts()[0]).toContain('The app was not allowed to write')
    expect(router.currentRoute.value.path).toBe('/account/ai-apps')
    expect(control('Allow')).toBeDefined()
  })
})

describe('a person who cannot allow it', () => {
  it.each(['Reader', 'None'])('tells the role %s which one it takes, and offers no Allow', async (role) => {
    await mountPage(link, { role })

    expect(alerts()[0]).toContain('You need the Contributor role in acme.billing')
    expect(document.body.querySelector('[role="radio"]')).toBeNull()
    expect(control('Allow')).toBeUndefined()
    expect(control("Don't allow")).toBeDefined()
  })

  it('leaves the role to the API when the account could not be loaded', async () => {
    await mountPage(link)
    const session = useSessionStore()
    session.account = null
    session.accountStatus = 'error'
    await settle()

    expect(alerts()).toEqual([])
    expect(body()).not.toContain('Your role:')
    expect(control('Allow')).toBeDefined()
  })

  it('lets a Contributor allow it', async () => {
    await mountPage(link, { role: 'Contributor' })
    expect(alerts()).toEqual([])
    expect(control('Allow')).toBeDefined()
  })
})

it("Don't allow goes to the account and sends nothing", async () => {
  const { router } = await mountPage(link)
  const replace = vi.spyOn(router, 'replace')
  await press("Don't allow")
  await vi.waitFor(() => expect(router.currentRoute.value.fullPath).toBe('/account'))

  expect(replace).toHaveBeenCalled()
  expect(approvals()).toEqual([])
})

it.each<[string, AuthConfiguration]>([
  ['offers no consents', { Provider: 'AuthKit', TokenExchange: { Enabled: true, WriteConsents: false } }],
  ['has its token exchange off', { Provider: 'AuthKit', TokenExchange: { Enabled: false, WriteConsents: true } }],
  ['is older', { Provider: 'AuthKit' }],
])('says that there is nothing to allow when the deployment %s', async (_, configuration) => {
  await mountPage(link, { configuration })

  expect(body()).toContain("Apps can't ask for write access here")
  expect(document.body.querySelector('input')).toBeNull()
  expect(control('Allow')).toBeUndefined()
  expect(requests).toEqual([])
})
