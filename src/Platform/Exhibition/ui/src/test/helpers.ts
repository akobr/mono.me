import { defineComponent, h, nextTick, type Component } from 'vue'
import { flushPromises, mount, type DOMWrapper, type VueWrapper } from '@vue/test-utils'
import { vi, type Mock } from 'vitest'
import ui from '@nuxt/ui/vue-plugin'
import UApp from '@nuxt/ui/components/App.vue'
import { createMemoryHistory, createRouter, type Router, type RouteRecordRaw } from 'vue-router'
import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { http, HttpResponse, type HttpHandler } from 'msw'
import type { Account, CurrentAgreements, Exhibition } from '@42for.net/2splatform.sdk'
import type { AuthService, AuthUser } from '@/boot/auth'
import { useSessionStore } from '@/stores/session'
import { testConfig } from './config'
import { track } from './mounted'

/** Lets pending requests, watchers and renders finish. */
export async function settle(rounds = 4): Promise<void> {
  for (let index = 0; index < rounds; index++) {
    await flushPromises()
    await nextTick()
  }
}

// ---- The 2S API of the tests (msw/node) ----

export const api = `${testConfig.apiBaseUrl}/v1`

export const exhibition: Required<Exhibition> = {
  Organization: 'fourth-wall',
  Project: 'toons-and-tyrants',
  Description: 'Toons & Tyrants: the demo project.',
}

/**
 * The agreements of a deployment that asks for them. The two versions differ, so a test sees which one a request
 * names.
 */
export const agreements: Required<CurrentAgreements> = {
  CustomerLicense: { Version: '0.3', Url: 'https://legal.test/customer-license-agreement' },
  DataProcessing: { Version: '0.2', Url: 'https://legal.test/data-processing-agreement' },
  PrivacyPolicyUrl: 'https://legal.test/privacy-policy',
}

export const visitor: AuthUser = { id: 'user_1', email: 'wile@acme.example', name: 'Wile E. Visitor' }

/** The account of the visitor, with the given memberships; a Reader of the exhibition by default. */
export const accountOf = (
  accessMap: Account['AccessMap'] = { 'fourth-wall.toons-and-tyrants': 'Reader' },
): Account => ({
  Id: visitor.id,
  UserName: visitor.email,
  Name: visitor.name,
  AccessMap: accessMap,
})

const answer = (value: object | number) =>
  typeof value === 'number'
    ? value === 404 || value === 401
      ? new HttpResponse(null, { status: value })
      : HttpResponse.json({ Message: `The API answered ${value}.`, ErrorCode: 'TestFailure' }, { status: value })
    : HttpResponse.json(value)

/**
 * A refusal of the API with its code, as a join that would create an account answers: `SignUpIncomplete` (400) and
 * `AgreementVersionsOutdated` (409).
 */
export const refusal = (status: number, code: string, message = `The API refused: ${code}.`) =>
  HttpResponse.json({ Message: message, ErrorCode: code }, { status })

/** Handlers of the four user calls; a number is the status of a failure (401 and 404 without a body, as the API). */
export const handlers = {
  account: (value: Account | number): HttpHandler => http.get(`${api}/access/account`, () => answer(value)),
  /**
   * The agreements, which only a person without an account is asked for. Without a value the deployment asks for
   * none: the 404 of the API.
   */
  agreements: (value: CurrentAgreements | number = 404): HttpHandler =>
    http.get(`${api}/access/agreements`, () => answer(value)),
  exhibition: (value: Exhibition | number = exhibition): HttpHandler =>
    http.get(`${api}/access/exhibition`, () => answer(value)),
  /**
   * The join: the account, the status of a failure, or a refusal with its code. `sent` collects what each request
   * sent: the acceptance of the agreements, or null for a join without a body.
   */
  join: (value: Account | number | Response, sent?: unknown[]): HttpHandler =>
    http.post(`${api}/access/exhibition/join`, async ({ request }) => {
      const body = await request.text()
      sent?.push(body === '' ? null : JSON.parse(body))
      return value instanceof Response ? value.clone() : answer(value)
    }),
}

// ---- The sign-in of the tests ----

export type FakeAuth = AuthService & {
  signIn: Mock
  signUp: Mock
  signOut: Mock
  endSession: Mock
  getAccessToken: Mock
}

/** An auth service that redirects nowhere: signed in as the visitor, or signed out with null. */
export function fakeAuth(user: AuthUser | null = visitor, returnTo?: string): FakeAuth {
  let pending = returnTo

  return {
    kind: 'mock',
    getUser: () => user,
    getAccessToken: vi.fn(async () => (user ? 'test-token' : undefined)),
    signIn: vi.fn(async () => {}),
    signUp: vi.fn(async () => {}),
    signOut: vi.fn(async () => {}),
    endSession: vi.fn(async () => {}),
    consumeReturnTo: () => {
      const value = pending
      pending = undefined
      return value
    },
  }
}

/** Boots the session store with the auth service and waits for its account and exhibition. */
export async function bootSession(auth: AuthService = fakeAuth()) {
  const session = useSessionStore()
  await session.boot(async () => auth)
  return session
}

// ---- Mounting ----

/**
 * Mounts a component inside <UApp> (tooltip and toast providers) with the Nuxt UI plugin, a memory router at `path`
 * and Vue Query. `routes` default to one catch-all route, so every address resolves. `stubs` replace components by
 * name (`{ ScenarioStage: true }`): a test of a page stubs the parts that have tests of their own.
 */
export async function mountInApp<T extends Component>(
  component: T,
  options: {
    props?: Record<string, unknown>
    path?: string
    routes?: RouteRecordRaw[]
    stubs?: Record<string, Component | boolean>
  } = {},
) {
  const router: Router = createRouter({
    history: createMemoryHistory(),
    routes: options.routes ?? [{ path: '/:pathMatch(.*)*', component: { render: () => null } }],
  })
  await router.push(options.path ?? '/')
  await router.isReady()

  const Host = defineComponent({
    setup(_, { attrs }) {
      return () => h(UApp, null, { default: () => h(component as Component, attrs) })
    },
  })

  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } })
  const host = track(
    mount(Host, {
      attrs: options.props,
      attachTo: document.body,
      global: { plugins: [ui, router, [VueQueryPlugin, { queryClient }]], stubs: options.stubs },
    }),
  )
  await settle()

  return { host, router, inner: () => host.findComponent(component as never) as VueWrapper }
}

/** The button or link with exactly this text, in a mounted component or in a part of it. */
export function byText(host: Pick<DOMWrapper<Element>, 'findAll'>, selector: string, text: string) {
  return host.findAll(selector).find((element) => element.text().trim() === text)
}
