import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import type { RouteLocationNormalized } from 'vue-router'
import type { AuthService } from '@/boot/auth'
import { setBootState } from '@/boot/state'
import { authGuard } from '@/router/guards/auth'
import { contextGuard } from '@/router/guards/context'
import { useContextStore } from '@/stores/context'
import { usePreferencesStore } from '@/stores/preferences'
import { useSessionStore } from '@/stores/session'

const agreements = {
  CustomerLicense: { Version: '0.1', Url: 'https://42for.software/legal/customer-license-agreement' },
  DataProcessing: { Version: '0.1', Url: 'https://42for.software/legal/data-processing-agreement' },
}
// The guard loads the agreements of every signed-in user with the account (424-279).
const server = setupServer(http.get('*/api/v1/access/agreements', () => HttpResponse.json(agreements)))
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

const route = (path: string, extra: Partial<RouteLocationNormalized> = {}) =>
  ({ path, fullPath: path, params: {}, query: {}, meta: {}, ...extra }) as RouteLocationNormalized

function fakeAuth(signedIn = true): AuthService {
  return {
    kind: 'mock',
    getUser: () => (signedIn ? { id: 'user_1', email: 'ada@example.com', name: 'Ada' } : null),
    getAccessToken: async () => (signedIn ? 'token' : undefined),
    signIn: vi.fn(async () => {}),
    signOut: vi.fn(async () => {}),
    consumeReturnTo: () => undefined,
    getAuthTime: async () => Date.now(),
    getStepUpReturn: () => undefined,
  }
}

const account = (accessMap: Record<string, string>) =>
  http.get('*/api/v1/access/account', () => HttpResponse.json({ Id: 'user_1', AccessMap: accessMap }))

describe('auth guard', () => {
  beforeEach(() => setBootState({ status: 'ready', auth: fakeAuth() }))

  it('sends every route to /unsupported when the deployment cannot sign in', async () => {
    setBootState({ status: 'unsupported', provider: 'EntraId' })

    await expect(authGuard(route('/orgs'))).resolves.toEqual({ path: '/unsupported', replace: true })
    await expect(authGuard(route('/unsupported'))).resolves.toBe(true)
  })

  it('lets public routes pass without a user', async () => {
    setBootState({ status: 'ready', auth: fakeAuth(false) })

    await expect(authGuard(route('/login', { meta: { public: true } }))).resolves.toBe(true)
  })

  it('signs a signed-out user in with the target as returnTo', async () => {
    const auth = fakeAuth(false)
    setBootState({ status: 'ready', auth })

    await expect(authGuard(route('/acme/billing/default/annotations?q=x'))).resolves.toBe(false)
    expect(auth.signIn).toHaveBeenCalledWith({ returnTo: '/acme/billing/default/annotations?q=x' })
  })

  it('sends a user without an account to their pending invitations', async () => {
    server.use(
      http.get('*/api/v1/access/account', () => HttpResponse.json({ Message: 'No account.' }, { status: 404 })),
      http.get('*/api/v1/access/invitations/mine', () => HttpResponse.json([{ Id: 'inv_1', Status: 'Pending' }])),
    )

    await expect(authGuard(route('/orgs'))).resolves.toEqual({ path: '/invitations', replace: true })
  })

  it('sends a user without an account to onboarding', async () => {
    server.use(
      http.get('*/api/v1/access/account', () => HttpResponse.json({ Message: 'No account.' }, { status: 404 })),
      http.get('*/api/v1/access/invitations/mine', () => HttpResponse.json([{ Id: 'inv_1', Status: 'Declined' }])),
    )

    await expect(authGuard(route('/orgs'))).resolves.toEqual({ path: '/onboarding', replace: true })
    await expect(authGuard(route('/onboarding', { meta: { allowWithoutAccount: true } }))).resolves.toBe(true)
    expect(useSessionStore().accountStatus).toBe('missing')
  })

  it('loads the account once and keeps users with an account out of onboarding', async () => {
    let calls = 0
    server.use(
      http.get(
        '*/api/v1/access/account',
        () => (calls++, HttpResponse.json({ Id: 'user_1', AccessMap: { acme: 'Owner' } })),
      ),
    )

    await expect(authGuard(route('/orgs'))).resolves.toBe(true)
    await expect(authGuard(route('/onboarding', { meta: { allowWithoutAccount: true } }))).resolves.toEqual({
      path: '/',
      replace: true,
    })
    expect(calls).toBe(1)
    expect(useSessionStore().accessMap).toEqual({ acme: 'Owner' })
  })

  it('loads the account and the agreements together, the account first, once per session', async () => {
    const requests: string[] = []
    server.events.on('request:start', function record({ request }) {
      requests.push(new URL(request.url).pathname)
    })
    server.use(account({ acme: 'Owner' }))

    await expect(authGuard(route('/orgs'))).resolves.toBe(true)
    await expect(authGuard(route('/acme'))).resolves.toBe(true)
    server.events.removeAllListeners('request:start')

    expect(requests).toEqual(['/api/v1/access/account', '/api/v1/access/agreements'])
    const session = useSessionStore()
    expect(session.agreementsStatus).toBe('ready')
    expect(session.agreements).toEqual(agreements)
    // The seeded account accepted nothing: the question shows over the first page.
    expect(session.agreementsDue).toBe(true)
  })

  it('loads the agreements for a user without an account too, for the links of onboarding', async () => {
    server.use(
      http.get('*/api/v1/access/account', () => HttpResponse.json({ Message: 'No account.' }, { status: 404 })),
      http.get('*/api/v1/access/invitations/mine', () => HttpResponse.json([])),
    )

    await expect(authGuard(route('/onboarding', { meta: { allowWithoutAccount: true } }))).resolves.toBe(true)

    expect(useSessionStore().agreements).toEqual(agreements)
    expect(useSessionStore().agreementsDue).toBe(false)
  })

  it('lets every route pass when the agreements fail to load, and asks for them no more this session', async () => {
    let calls = 0
    server.use(
      account({ acme: 'Owner' }),
      http.get('*/api/v1/access/agreements', () => (calls++, HttpResponse.json({ Message: 'Down' }, { status: 503 }))),
    )

    await expect(authGuard(route('/orgs'))).resolves.toBe(true)
    await expect(authGuard(route('/acme'))).resolves.toBe(true)

    expect(calls).toBe(1)
    const session = useSessionStore()
    expect(session.agreementsStatus).toBe('error')
    expect(session.agreementsDue).toBe(false)
  })
})

describe('context guard', () => {
  beforeEach(async () => {
    setBootState({ status: 'ready', auth: fakeAuth() })
    server.use(account({ 'acme.billing': 'Reader', 'northwind.portal': 'None' }))
    await useSessionStore().loadAccount()
  })

  it('sets the context and remembers it for "/"', () => {
    contextGuard(
      route('/acme/billing/staging/annotations', { params: { org: 'acme', project: 'billing', view: 'staging' } }),
    )

    expect(useContextStore().scope).toEqual({ org: 'acme', project: 'billing', view: 'staging' })
    expect(useContextStore().access).toBe('ok')
    expect(usePreferencesStore().state.lastContext).toEqual({ org: 'acme', project: 'billing', view: 'staging' })
  })

  it('checks the exact project key: an organization or a None role is not enough', () => {
    contextGuard(
      route('/acme/shipping/default/annotations', { params: { org: 'acme', project: 'shipping', view: 'default' } }),
    )
    expect(useContextStore().access).toBe('forbidden')

    contextGuard(route('/northwind/portal', { params: { org: 'northwind', project: 'portal' } }))
    expect(useContextStore().access).toBe('forbidden')
    expect(usePreferencesStore().state.lastContext).toBeUndefined()
  })

  it('allows an organization page to members of one of its projects', () => {
    contextGuard(route('/acme', { params: { org: 'acme' } }))
    expect(useContextStore().access).toBe('ok')

    contextGuard(route('/globex', { params: { org: 'globex' } }))
    expect(useContextStore().access).toBe('forbidden')
  })

  it('clears the context outside organizations', () => {
    contextGuard(route('/acme', { params: { org: 'acme' } }))
    contextGuard(route('/orgs'))

    expect(useContextStore().org).toBeUndefined()
  })

  it('keeps the remembered view on the pages of the same project and organization, and outside organizations', () => {
    const preferences = usePreferencesStore()
    contextGuard(
      route('/acme/billing/staging/annotations', { params: { org: 'acme', project: 'billing', view: 'staging' } }),
    )

    contextGuard(route('/acme/billing/settings', { params: { org: 'acme', project: 'billing' } }))
    expect(preferences.state.lastContext).toEqual({ org: 'acme', project: 'billing', view: 'staging' })

    contextGuard(route('/acme', { params: { org: 'acme' } }))
    contextGuard(route('/orgs'))
    expect(preferences.state.lastContext).toEqual({ org: 'acme', project: 'billing', view: 'staging' })
  })

  it('remembers project and organization pages of another context without the view of the previous one', async () => {
    server.use(account({ 'acme.billing': 'Reader', 'acme.shipping': 'Reader', globex: 'Reader' }))
    await useSessionStore().loadAccount(true)
    const preferences = usePreferencesStore()
    contextGuard(
      route('/acme/billing/staging/annotations', { params: { org: 'acme', project: 'billing', view: 'staging' } }),
    )

    contextGuard(route('/acme/shipping/members', { params: { org: 'acme', project: 'shipping' } }))
    expect(preferences.state.lastContext).toEqual({ org: 'acme', project: 'shipping' })

    contextGuard(route('/globex', { params: { org: 'globex' } }))
    expect(preferences.state.lastContext).toEqual({ org: 'globex' })
  })

  it('does not remember a forbidden route', () => {
    contextGuard(
      route('/acme/billing/staging/annotations', { params: { org: 'acme', project: 'billing', view: 'staging' } }),
    )
    contextGuard(route('/northwind/portal', { params: { org: 'northwind', project: 'portal' } }))

    expect(usePreferencesStore().state.lastContext).toEqual({ org: 'acme', project: 'billing', view: 'staging' })
  })
})
