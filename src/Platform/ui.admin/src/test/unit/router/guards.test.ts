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
    server.use(
      account({ 'acme.billing': 'Reader', 'northwind.portal': 'None' }),
      // a key the account does not list is asked about (424-390): nothing deleted unless a test says so
      http.get('*/api/v1/access/points/:key/deletion', () =>
        HttpResponse.json({ Message: 'No deletion.', ErrorCode: 'NotFound' }, { status: 404 }),
      ),
    )
    await useSessionStore().loadAccount()
  })

  it('sets the context and remembers it for "/"', async () => {
    await contextGuard(
      route('/acme/billing/staging/annotations', { params: { org: 'acme', project: 'billing', view: 'staging' } }),
    )

    expect(useContextStore().scope).toEqual({ org: 'acme', project: 'billing', view: 'staging' })
    expect(useContextStore().access).toBe('ok')
    expect(usePreferencesStore().state.lastContext).toEqual({ org: 'acme', project: 'billing', view: 'staging' })
  })

  it('checks the exact project key: an organization or a None role is not enough', async () => {
    await contextGuard(
      route('/acme/shipping/default/annotations', { params: { org: 'acme', project: 'shipping', view: 'default' } }),
    )
    expect(useContextStore().access).toBe('forbidden')

    await contextGuard(route('/northwind/portal', { params: { org: 'northwind', project: 'portal' } }))
    expect(useContextStore().access).toBe('forbidden')
    expect(usePreferencesStore().state.lastContext).toBeUndefined()
  })

  it('allows an organization page to members of one of its projects', async () => {
    await contextGuard(route('/acme', { params: { org: 'acme' } }))
    expect(useContextStore().access).toBe('ok')

    await contextGuard(route('/globex', { params: { org: 'globex' } }))
    expect(useContextStore().access).toBe('forbidden')
  })

  it('clears the context outside organizations', async () => {
    await contextGuard(route('/acme', { params: { org: 'acme' } }))
    await contextGuard(route('/orgs'))

    expect(useContextStore().org).toBeUndefined()
  })

  it('keeps the remembered view on the pages of the same project and organization, and outside organizations', async () => {
    const preferences = usePreferencesStore()
    await contextGuard(
      route('/acme/billing/staging/annotations', { params: { org: 'acme', project: 'billing', view: 'staging' } }),
    )

    await contextGuard(route('/acme/billing/settings', { params: { org: 'acme', project: 'billing' } }))
    expect(preferences.state.lastContext).toEqual({ org: 'acme', project: 'billing', view: 'staging' })

    await contextGuard(route('/acme', { params: { org: 'acme' } }))
    await contextGuard(route('/orgs'))
    expect(preferences.state.lastContext).toEqual({ org: 'acme', project: 'billing', view: 'staging' })
  })

  it('remembers project and organization pages of another context without the view of the previous one', async () => {
    server.use(account({ 'acme.billing': 'Reader', 'acme.shipping': 'Reader', globex: 'Reader' }))
    await useSessionStore().loadAccount(true)
    const preferences = usePreferencesStore()
    await contextGuard(
      route('/acme/billing/staging/annotations', { params: { org: 'acme', project: 'billing', view: 'staging' } }),
    )

    await contextGuard(route('/acme/shipping/members', { params: { org: 'acme', project: 'shipping' } }))
    expect(preferences.state.lastContext).toEqual({ org: 'acme', project: 'shipping' })

    await contextGuard(route('/globex', { params: { org: 'globex' } }))
    expect(preferences.state.lastContext).toEqual({ org: 'globex' })
  })

  it('does not remember a forbidden route', async () => {
    await contextGuard(
      route('/acme/billing/staging/annotations', { params: { org: 'acme', project: 'billing', view: 'staging' } }),
    )
    await contextGuard(route('/northwind/portal', { params: { org: 'northwind', project: 'portal' } }))

    expect(usePreferencesStore().state.lastContext).toEqual({ org: 'acme', project: 'billing', view: 'staging' })
  })

  // 424-390: the account leaves deleted targets out, so a deep link into one asks the API for its deletion.
  describe('a deleted target', () => {
    const deletion = (key: string, extra: Record<string, unknown> = {}) => ({
      DeletionId: '0190a1b2c3d47e8f9a0b1c2d3e4f5a6b',
      Key: key,
      Kind: key.includes('.') ? 'Project' : 'Organization',
      DeletedAt: '2026-12-01T10:00:00Z',
      DeletedBy: { Kind: 'Account', Id: 'user_1', Name: 'Ada' },
      PurgeAfter: '2026-12-15T10:00:00Z',
      Status: 'Pending',
      CanRestore: true,
      Progress: { Stage: 'Machines', Attempts: 0 },
      ...extra,
    })
    let asked: string[] = []
    beforeEach(() => {
      asked = []
      server.use(
        http.get('*/api/v1/access/points/:key/deletion', ({ params }) => {
          asked.push(String(params.key))
          return params.key === 'acme.shipping'
            ? HttpResponse.json(deletion('acme.shipping'))
            : params.key === 'globex' || params.key === 'globex.portal'
              ? HttpResponse.json(deletion('globex', { Projects: ['globex.portal'] }))
              : HttpResponse.json({ Message: 'No deletion.' }, { status: 404 })
        }),
      )
    })

    it('shows the deletion of a project the account does not list, with what the caller may do', async () => {
      await contextGuard(
        route('/acme/shipping/default/annotations', { params: { org: 'acme', project: 'shipping', view: 'default' } }),
      )

      const context = useContextStore()
      expect(asked).toEqual(['acme.shipping'])
      expect(context.access).toBe('deleted')
      expect(context.scope).toEqual({ org: 'acme', project: 'shipping', view: 'default' })
      expect(context.deletion).toMatchObject({
        target: { kind: 'Project', org: 'acme', project: 'shipping' },
        deletedAt: '2026-12-01T10:00:00Z',
        purgeAfter: '2026-12-15T10:00:00Z',
        canRestore: true,
        canPurge: true,
        detailed: true,
      })
      // a deleted target is not remembered for "/"
      expect(usePreferencesStore().state.lastContext).toBeUndefined()
    })

    it("answers a project of a deleted organization with the organization's deletion", async () => {
      await contextGuard(route('/globex/portal/settings', { params: { org: 'globex', project: 'portal' } }))

      expect(useContextStore().deletion).toMatchObject({
        target: { kind: 'Organization', org: 'globex' },
        projects: ['globex.portal'],
      })
    })

    it('stays "No access" without a deletion, after a restore, and when the lookup fails', async () => {
      await contextGuard(route('/northwind/portal', { params: { org: 'northwind', project: 'portal' } }))
      expect(useContextStore().access).toBe('forbidden')

      server.use(
        http.get('*/api/v1/access/points/:key/deletion', () =>
          HttpResponse.json(deletion('acme.shipping', { Status: 'Restored', CanRestore: false })),
        ),
      )
      await contextGuard(route('/acme/shipping', { params: { org: 'acme', project: 'shipping' } }))
      expect(useContextStore().access).toBe('forbidden')

      server.use(http.get('*/api/v1/access/points/:key/deletion', () => HttpResponse.error()))
      await contextGuard(route('/acme/shipping', { params: { org: 'acme', project: 'shipping' } }))
      expect(useContextStore().access).toBe('forbidden')
      expect(useContextStore().deletion).toBeUndefined()
    })

    it('asks nothing for a target of the account, and a later navigation wins over a slow lookup', async () => {
      await contextGuard(route('/acme/billing', { params: { org: 'acme', project: 'billing' } }))
      expect(asked).toEqual([])

      const slow = contextGuard(route('/acme/shipping', { params: { org: 'acme', project: 'shipping' } }))
      await contextGuard(route('/acme/billing', { params: { org: 'acme', project: 'billing' } }))
      await slow
      expect(useContextStore().access).toBe('ok')
      expect(useContextStore().project).toBe('billing')
    })

    it('offers neither Restore nor Delete now to a member who may not manage the deletion', async () => {
      server.use(
        http.get('*/api/v1/access/points/:key/deletion', () =>
          HttpResponse.json(deletion('acme.shipping', { CanRestore: false, Progress: undefined })),
        ),
      )
      await contextGuard(route('/acme/shipping', { params: { org: 'acme', project: 'shipping' } }))

      expect(useContextStore().deletion).toMatchObject({ canRestore: false, canPurge: false })
    })
  })
})
