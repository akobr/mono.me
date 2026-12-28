import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, type Component, type SetupContext } from 'vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { useToast } from '@nuxt/ui/composables'
import type { AuthConfiguration, WriteConsent } from '@42for.net/2splatform.sdk'
import type { AuthService } from '@/boot/auth'
import { setBootState } from '@/boot/state'
import AiAppsCard from '@/components/access/AiAppsCard.vue'
import { mockAgreements } from '@/mock/agreements'
import AccountPage from '@/pages/account.vue'
import { useSessionStore } from '@/stores/session'
import { mountScreen, settle } from '../../helpers'

// The AI apps card of the Account page (424-335): the client apps the person let write, with Revoke; nothing where the
// deployment offers no write consents.

// the navbar needs the dashboard shell
vi.mock('@/components/shell/AppNavbar.vue', async () => {
  const vue = await import('vue')
  return {
    default: {
      name: 'AppNavbar',
      props: ['title'],
      setup:
        (props: { title?: string }, { slots }: SetupContext) =>
        () =>
          vue.h('header', { 'data-navbar': props.title }, slots.right?.()),
    },
  }
})

const consentsUrl = '*/api/v1/access/account/write-consents'
const hour = 3_600_000
const at = (hours: number) => new Date(Date.now() + hours * hour + 60_000).toISOString()
const consent = (id: string, project: string, change: Partial<WriteConsent> = {}): WriteConsent => ({
  Id: id,
  Organization: 'acme',
  Project: project,
  ActorId: 'mcp',
  ClientId: `client_${id}`,
  GivenAt: at(-5),
  ExpiresAt: at(19),
  ...change,
})

/** Runs in the context of an app: the toasts are global state of Nuxt UI. */
const inApp = <T>(run: () => T): T => createApp({}).runWithContext(run)
const toasts = () => inApp(() => useToast().toasts.value.map((toast) => toast.title))

let stored: WriteConsent[] = []
const requests: string[] = []
const mounted: { host: { unmount: () => void } }[] = []
const server = setupServer(
  http.get(consentsUrl, () => HttpResponse.json(stored)),
  http.delete(`${consentsUrl}/:id`, ({ params }) => {
    stored = stored.filter((entry) => entry.Id !== params.id)
    return new HttpResponse(null, { status: 204 })
  }),
  http.get('*/api/v1/access/agreements', () => HttpResponse.json(mockAgreements())),
)
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  server.events.on('request:start', ({ request }) => {
    requests.push(`${request.method} ${new URL(request.url).pathname.replace(/^\/api\/v1/, '')}`)
  })
})
beforeEach(() => {
  requests.length = 0
  stored = [consent('one', 'billing'), consent('two', 'legacy')]
})
afterEach(() => {
  vi.useRealTimers()
  server.resetHandlers()
  mounted.splice(0).forEach((view) => view.host.unmount())
  document.body.innerHTML = ''
  inApp(() => useToast().clear())
})
afterAll(() => server.close())

const offering: AuthConfiguration = { Provider: 'AuthKit', TokenExchange: { Enabled: true, WriteConsents: true } }

async function mountIt(component: Component = AiAppsCard, configuration: AuthConfiguration | undefined = offering) {
  const auth: AuthService = {
    kind: 'mock',
    getUser: () => ({ id: 'user_1', email: 'ada@example.com', name: 'Ada' }),
    getAccessToken: async () => 'token',
    signIn: vi.fn(async () => {}),
    signOut: vi.fn(async () => {}),
    consumeReturnTo: () => undefined,
    getAuthTime: async () => Date.now(),
    getStepUpReturn: () => undefined,
  }
  setBootState({ status: 'ready', auth, authConfiguration: configuration })
  const view = await mountScreen(component, {}, { path: '/account', accessMap: { 'acme.billing': 'Contributor' } })
  mounted.push(view)
  await vi.waitFor(async () => {
    await settle()
    expect(text(document.body)).not.toContain('Loading…')
  })
  return view
}

const text = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
const card = () => document.body.querySelector<HTMLElement>('[data-ai-apps]')
const items = () => [...(card()?.querySelectorAll('li') ?? [])]
const dialog = () => document.body.querySelector<HTMLElement>('[role="dialog"]')
async function askToRevoke(project: string) {
  card()!.querySelector<HTMLElement>(`button[aria-label="Revoke acme.${project}"]`)!.click()
  await settle()
}
async function confirmRevoke() {
  const button = [...dialog()!.querySelectorAll('button')].find((candidate) => text(candidate) === 'Revoke')!
  button.click()
  await settle()
}

describe('the list', () => {
  it('shows each app with its project, when it was allowed and when it ends', async () => {
    await mountIt()

    expect(text(card()!.querySelector('h2'))).toBe('AI apps')
    expect(items().map((item) => [...item.querySelectorAll('p')].map(text))).toEqual([
      ['acme.billing', 'client_one', 'Allowed 4 hours ago · ends in 19 hours'],
      ['acme.legacy', 'client_two', 'Allowed 4 hours ago · ends in 19 hours'],
    ])
    expect(text(card())).toContain('Apps the operator of the platform trusts are not listed here.')
  })

  it('links a project the person still has, and nothing the app calls itself', async () => {
    stored = [consent('one', 'billing', { ClientId: 'https://assistant.example.com/client.json' }), stored[1]!]
    await mountIt()

    expect([...card()!.querySelectorAll('a')].map((anchor) => anchor.getAttribute('href'))).toEqual([
      '/acme/billing/default/annotations',
    ])
  })

  it('leaves out an app whose time ended since the list was loaded', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] })
    stored = [consent('one', 'billing', { ExpiresAt: at(1) })]
    await mountIt()
    expect(items()).toHaveLength(1)

    vi.setSystemTime(Date.now() + 2 * hour)
    vi.advanceTimersByTime(60_000)
    await settle()
    expect(items().map(text)).toEqual(['You let no app write.'])
  })

  it('never hides an app that may write because the clock of the browser runs ahead', async () => {
    stored = [consent('one', 'billing', { ExpiresAt: at(-1) })]
    await mountIt()

    expect(items()).toHaveLength(1)
    expect(text(items()[0])).toContain('client_one')
  })

  it('tells two apps of one project apart for a screen reader', async () => {
    stored = [consent('one', 'billing'), consent('two', 'billing')]
    await mountIt()

    const descriptions = [...card()!.querySelectorAll('button')].map((button) =>
      text(document.getElementById(button.getAttribute('aria-describedby') ?? '')),
    )
    expect(descriptions).toEqual(['client_one', 'client_two'])
  })

  it('says that there is none', async () => {
    stored = []
    await mountIt()

    expect(items().map(text)).toEqual(['You let no app write.'])
  })

  it('shows an error with Retry', async () => {
    server.use(http.get(consentsUrl, () => HttpResponse.json({ Message: 'Broken.' }, { status: 500 }), { once: true }))
    await mountIt()
    expect(text(card())).toContain('The AI apps could not be loaded')

    const retry = [...card()!.querySelectorAll('button')].find((candidate) => text(candidate) === 'Retry')!
    retry.click()
    await vi.waitFor(() => expect(items()).toHaveLength(2))
  })
})

describe('Revoke', () => {
  it('asks first, then takes the consent back and reads the list again', async () => {
    await mountIt()
    await askToRevoke('billing')
    expect(text(dialog())).toContain('Revoke write access to acme.billing?')
    expect(text(dialog())).toContain('client_one')
    expect(requests).not.toContain('DELETE /access/account/write-consents/one')

    await confirmRevoke()
    await vi.waitFor(() => expect(items()).toHaveLength(1))

    expect(requests).toEqual([
      'GET /access/account/write-consents',
      'DELETE /access/account/write-consents/one',
      'GET /access/account/write-consents',
    ])
    expect(toasts()).toEqual(['Write access revoked'])
    expect(text(items()[0])).toContain('acme.legacy')
  })

  it('is content with a consent that ended meanwhile', async () => {
    await mountIt()
    server.use(
      http.delete(`${consentsUrl}/:id`, () => {
        stored = [stored[1]!]
        return HttpResponse.json({ Message: 'There is no such write consent.', ErrorCode: 'NotFound' }, { status: 404 })
      }),
    )
    await askToRevoke('billing')
    await confirmRevoke()

    await vi.waitFor(() => expect(items()).toHaveLength(1))
    expect(toasts()).toEqual(['The write access had ended already'])
  })

  it('says when it failed, and keeps the question open', async () => {
    await mountIt()
    server.use(http.delete(`${consentsUrl}/:id`, () => HttpResponse.json({ Message: 'Broken.' }, { status: 500 })))
    await askToRevoke('billing')
    await confirmRevoke()

    await vi.waitFor(() => expect(toasts()).toEqual(['The write access was not revoked']))
    expect(dialog()).not.toBeNull()
    expect(items()).toHaveLength(2)
  })
})

describe('on the Account page', () => {
  const headings = () => [...document.body.querySelectorAll('h2')].map(text)

  it('stands between the memberships and the agreements, with no other Sign out or unnamed button', async () => {
    await useSessionStore().loadAgreements()
    await mountIt(AccountPage)

    expect(headings().slice(0, 3)).toEqual(['Memberships', 'AI apps', 'Agreements'])
    // The page objects of the automation tests find these page-wide.
    const names = [...card()!.querySelectorAll('button')].map((button) => button.getAttribute('aria-label') ?? '')
    expect(names).toEqual(['Revoke acme.billing', 'Revoke acme.legacy'])
  })

  it.each<[string, AuthConfiguration]>([
    ['no write consents', { Provider: 'AuthKit', TokenExchange: { Enabled: true, WriteConsents: false } }],
    ['no token exchange', { Provider: 'AuthKit', TokenExchange: { Enabled: false, WriteConsents: true } }],
    ['neither, as an older API', { Provider: 'AuthKit' }],
  ])('is hidden, and asks for nothing, when the deployment has %s', async (_, configuration) => {
    await mountIt(AccountPage, configuration)

    expect(headings()).not.toContain('AI apps')
    expect(requests).not.toContain('GET /access/account/write-consents')
  })
})
