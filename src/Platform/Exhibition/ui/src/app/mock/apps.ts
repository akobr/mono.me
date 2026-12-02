import {
  appAnswerSchema,
  tenantsAnswerSchema,
  type AppAnswer,
  type CommonSettings,
  type ConfigurationAnswer,
  type SessionState,
  type TenantsAnswer,
  type TenantView,
} from '@/api/app-schemas'
import { appNames, type AppName } from '@/utils/apps'
import { statusPath } from '@/utils/changes'
import cadApp from './fixtures/cad.app.json'
import cadTenants from './fixtures/cad.tenants.json'
import crmApp from './fixtures/crm.app.json'
import crmTenants from './fixtures/crm.tenants.json'
import hrApp from './fixtures/hr.app.json'
import hrTenants from './fixtures/hr.tenants.json'
import socialApp from './fixtures/social.app.json'
import socialTenants from './fixtures/social.tenants.json'
import { defineMockModule, type MockModule } from './registry'
import { mockLiveAt, mockOverridesAt } from './stage'

/**
 * The four applications of the mock. Each answers its fixture, which is the real application's answer at the
 * baseline, with what moves laid over it: the values that a run of the mock Director changed, the visitor's state
 * per session and tenant (sessionStorage), the clock, and whether the stage is live. The actions are each
 * application's own and are registered by its page (`defineMockActions`).
 */

/** The answer of a mock route: a status and a JSON body. */
export interface MockAnswer {
  status: number
  body: unknown
  headers?: Record<string, string>
}

/** The two speeds of an application's reads of the platform, as the real ones. */
const liveReadMs = 3000
const idleReadMs = 30_000

const fixtures: Record<AppName, { tenants: unknown; app: unknown }> = {
  cad: { tenants: cadTenants, app: cadApp },
  crm: { tenants: crmTenants, app: crmApp },
  hr: { tenants: hrTenants, app: hrApp },
  social: { tenants: socialTenants, app: socialApp },
}

const parsedTenants = new Map<AppName, TenantsAnswer>()
const parsedApps = new Map<AppName, AppAnswer>()

/** The fixture of GET /api/tenants, checked against the contract once. */
function baselineTenants(app: AppName): TenantsAnswer {
  let parsed = parsedTenants.get(app)
  if (!parsed) {
    parsed = tenantsAnswerSchema.parse(fixtures[app].tenants)
    parsedTenants.set(app, parsed)
  }
  return parsed
}

function baselineApp(app: AppName): AppAnswer {
  let parsed = parsedApps.get(app)
  if (!parsed) {
    parsed = appAnswerSchema.parse(fixtures[app].app)
    parsedApps.set(app, parsed)
  }
  return parsed
}

const iso = (milliseconds: number) => new Date(milliseconds).toISOString().replace('.000Z', 'Z')

// ---- What the mock keeps: the visitor's state per session and tenant, and the hooks of a test ----

const stateKey = '2s-exhibition:mock-app-state'
const hooksKey = '2s-exhibition:mock-app-hooks'

function readStored<T>(key: string, fallback: T): T {
  try {
    const stored = JSON.parse(sessionStorage.getItem(key) ?? 'null') as T | null
    return stored && typeof stored === 'object' ? stored : fallback
  } catch {
    return fallback
  }
}

const stateId = (app: AppName, session: string, tenant: string) => `${app}|${session.toLowerCase()}|${tenant}`

function storedState(app: AppName, session: string | undefined, tenant: string): SessionState | undefined {
  return session === undefined
    ? undefined
    : readStored<Record<string, SessionState>>(stateKey, {})[stateId(app, session, tenant)]
}

function storeState(app: AppName, session: string, tenant: string, state: SessionState): void {
  const all = readStored<Record<string, SessionState>>(stateKey, {})
  all[stateId(app, session, tenant)] = state
  sessionStorage.setItem(stateKey, JSON.stringify(all))
}

/** What a test asked of an application: see the methods of modules/apps.ts. */
interface AppHooks {
  /** GET / answers this many milliseconds late, once. */
  asleepMs?: number
  /** Every route below /api answers 503. */
  down?: boolean
  /** The next GET /api/tenants answers 429 with this many seconds to wait, once. */
  limitSeconds?: number
}

export function appHooks(app: AppName): AppHooks {
  return readStored<Partial<Record<AppName, AppHooks>>>(hooksKey, {})[app] ?? {}
}

export function setAppHooks(app: AppName, change: (hooks: AppHooks) => void): void {
  const all = readStored<Partial<Record<AppName, AppHooks>>>(hooksKey, {})
  const hooks = all[app] ?? {}
  change(hooks)
  all[app] = hooks
  sessionStorage.setItem(hooksKey, JSON.stringify(all))
}

/** The applications forget every visitor, as after twenty quiet minutes or a restart. */
export function forgetMockAppSessions(): void {
  sessionStorage.removeItem(stateKey)
}

/** Forgets every visitor's state and every hook. */
export function resetMockApps(): void {
  forgetMockAppSessions()
  sessionStorage.removeItem(hooksKey)
}

// ---- The answers ----

/** Sets a value at a path of a settings object (`tickets.prefix`), making the objects on the way. */
function setAt(target: Record<string, unknown>, path: string, value: unknown): void {
  const segments = path.split('.')
  let node = target

  for (const segment of segments.slice(0, -1)) {
    const next = node[segment]
    if (typeof next !== 'object' || next === null || Array.isArray(next)) {
      node[segment] = {}
    }
    node = node[segment] as Record<string, unknown>
  }
  node[segments.at(-1)!] = value
}

/** A short mark of what was read, so the tag moves when the values do. */
function tagOf(value: unknown): string {
  let hash = 0
  for (const character of JSON.stringify(value)) {
    hash = (hash * 31 + character.charCodeAt(0)) >>> 0
  }
  return `W/"mock-${hash.toString(16)}"`
}

const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

/** The session of a request: undefined without the header, null for one that is no GUID. */
export function sessionOf(request: Request): string | undefined | null {
  const header = request.headers.get('X-Exhibition-Session')
  if (header === null) {
    return undefined
  }
  return guid.test(header) ? header : null
}

/**
 * GET /api/tenants of a mock application at a moment. An application reads the platform on a beat: every three
 * seconds while the stage is live, every half minute otherwise. So `readAt` is the last beat, and a value that a
 * run changed shows from the first beat after its step, a moment later than the step itself, as in the real thing.
 */
export function mockTenantsAt(app: AppName, session: string | undefined, now: number): TenantsAnswer {
  const live = mockLiveAt(now)
  const beat = live ? liveReadMs : idleReadMs
  const readAt = Math.floor(now / beat) * beat
  const overrides = mockOverridesAt(app, readAt)

  const tenants = baselineTenants(app).tenants.map((baseline): TenantView => {
    const tenant = structuredClone(baseline)
    const changed = overrides[tenant.key]

    for (const [path, value] of Object.entries(changed ?? {})) {
      if (path === statusPath) {
        tenant.status = value as TenantView['status']
      } else if (tenant.settings) {
        setAt(tenant.settings, path, value)
      }
    }

    // The countdown of social ends seven days after every read: the template says so.
    const countdown = tenant.settings?.countdown
    if (typeof countdown === 'object' && countdown !== null && 'endsAt' in countdown) {
      ;(countdown as Record<string, unknown>).endsAt = iso(readAt + 7 * 24 * 60 * 60_000)
    }

    tenant.read = { ...tenant.read, readAt: iso(readAt), etag: changed ? tagOf(changed) : tenant.read.etag }
    tenant.state = storedState(app, session, tenant.key) ?? tenant.state
    return tenant
  })

  return { tenants, live, now: iso(now) }
}

/** GET /api/app of a mock application at a moment. */
export function mockAppAt(app: AppName, now: number): AppAnswer {
  const baseline = baselineApp(app)
  return { ...baseline, refresh: { ...baseline.refresh, live: mockLiveAt(now) }, now: iso(now) }
}

/**
 * GET /api/tenants/{key}/configuration of a mock application: a plain document made from the tenant's settings. The
 * real application returns what the platform resolved; the mock has no platform, and its document says so.
 */
export function mockConfigurationAt(app: AppName, key: string, now: number): ConfigurationAnswer | undefined {
  const tenant = mockTenantsAt(app, undefined, now).tenants.find((entry) => entry.key === key)
  if (!tenant?.settings || tenant.read.readAt === null) {
    return undefined
  }

  const { application, branding, support, features, ...own } = tenant.settings
  return {
    key,
    version: tenant.read.version ?? 1,
    etag: tenant.read.etag,
    readAt: tenant.read.readAt,
    stale: tenant.read.stale,
    content: {
      $mock:
        'A simple document that the mock made from the settings. The real application shows what the platform resolved.',
      application,
      branding,
      solution: { supportTier: support.tier, sla: { responseMinutes: support.responseMinutes } },
      features,
      [app]: own,
    },
    now: iso(now),
  }
}

// ---- Problems ----

const titles: Record<number, string> = {
  400: 'Bad Request',
  401: 'Unauthorized',
  403: 'Forbidden',
  404: 'Not Found',
  409: 'Conflict',
  429: 'Too Many Requests',
  503: 'Service Unavailable',
}

/** A problem document as the backends write it. */
export function mockProblem(
  status: number,
  code: string,
  detail: string,
  extras: Record<string, unknown> = {},
): MockAnswer {
  return {
    status,
    body: { type: 'about:blank', title: titles[status] ?? 'Error', status, code, detail, ...extras },
    headers: {
      'Content-Type': 'application/problem+json',
      ...(typeof extras.retryAfterSeconds === 'number' ? { 'Retry-After': String(extras.retryAfterSeconds) } : {}),
    },
  }
}

export const mockProblems = {
  tenantNotFound: () => mockProblem(404, 'TenantNotFound', 'This application has no tenant with that key.'),
  notFound: () => mockProblem(404, 'NotFound', 'Nothing lives at this address.'),
  tenantInactive: (status: string) =>
    mockProblem(
      409,
      'TenantInactive',
      `This tenant is ${status.toLowerCase()}, so the application takes no work for it.`,
      {
        tenantStatus: status,
      },
    ),
  session: () => mockProblem(400, 'InvalidInput', 'Send the header X-Exhibition-Session with a GUID of your own.'),
  body: () => mockProblem(400, 'InvalidInput', 'The body is not the JSON that this action takes.'),
  invalid: (detail: string) => mockProblem(400, 'InvalidInput', detail),
  platformUnavailable: () =>
    mockProblem(503, 'PlatformUnavailable', 'The platform did not answer. The application keeps asking.'),
  rateLimited: (seconds: number) =>
    mockProblem(
      429,
      'RateLimited',
      `That is a lot of requests. Try again in ${seconds} ${seconds === 1 ? 'second' : 'seconds'}.`,
      {
        retryAfterSeconds: seconds,
      },
    ),
}

// ---- Actions ----

/** What a mock action came to. Make one with `done`, `refused` or `invalid` of the context. */
export type MockActionOutcome =
  | { kind: 'done'; result: unknown; state: unknown }
  | { kind: 'refused'; reason: string }
  | { kind: 'invalid'; detail: string }

/** What a mock action works with: the tenant as the application shows it now, and the visitor's state in it. */
export interface MockActionContext<TSettings, TState> {
  app: AppName
  /** The tenant with the values that a run changed. It is Active and has settings: the mock checked both. */
  tenant: TenantView
  /** `tenant.settings`, as the page's own type. */
  settings: TSettings
  /** The visitor's state in the tenant: the stored one, or the empty one of the fixture. */
  state: TState
  /** The JSON body of the request; an empty object without one. */
  body: Record<string, unknown>
  /** The time of the action, as the answer's `now`. */
  now: string
  /** Sets the state that the action leaves behind; `done(result)` then answers it. */
  setState(state: TState): void
  /** 200 Done with the result and the new state: the one given here, or the one set before, or the old one. */
  done(result: unknown, state?: TState): MockActionOutcome
  /** 200 Refused: the configuration says no. The state stays. */
  refused(reason: string): MockActionOutcome
  /** 400 InvalidInput: the input is not on the list. */
  invalid(detail: string): MockActionOutcome
}

export type MockAction<TSettings, TState> = (context: MockActionContext<TSettings, TState>) => MockActionOutcome

type AnyMockAction = MockAction<unknown, unknown>

const actions = new Map<AppName, Record<string, AnyMockAction>>()

/**
 * Registers the actions of one application in the mock, in a file of app/mock/modules/ of its own. The mock does
 * what every application does before an action (the tenant, its status, the session header, the body) and keeps the
 * state; an action is only the simplified logic:
 *
 *   // app/mock/modules/crm.ts
 *   export default defineMockActions<CrmSettings, CrmState>('crm', {
 *     tickets: ({ settings, state, body, now, done, invalid }) => {
 *       const category = String(body.category)
 *       if (!settings.tickets.categories.includes(category)) {
 *         return invalid('A ticket takes a category: one of tickets.categories of this tenant.')
 *       }
 *       const ticket = { number: `${settings.tickets.prefix}-000001`, category, createdAt: now }
 *       return done(ticket, { ...state, tickets: [...state.tickets, ticket] })
 *     },
 *   })
 */
export function defineMockActions<TSettings = CommonSettings, TState = SessionState>(
  app: AppName,
  own: Record<string, MockAction<TSettings, TState>>,
): MockModule {
  actions.set(app, { ...actions.get(app), ...(own as unknown as Record<string, AnyMockAction>) })
  // The routes are those of modules/apps.ts, which looks the action up here: this module brings no handler.
  return defineMockModule({ handlers: [] })
}

/** The names of the actions that an application registered. */
export const mockActionsOf = (app: AppName): string[] => Object.keys(actions.get(app) ?? {})

/**
 * POST /api/tenants/{key}/{action} of a mock application, with the checks in the order of the real one: the tenant
 * (404), its status (409), the session (400), the body (400), the settings (503), then the action itself.
 */
export function mockActionAt(
  app: AppName,
  key: string,
  action: string,
  session: string | undefined | null,
  body: unknown,
  now: number,
): MockAnswer {
  const tenant = mockTenantsAt(app, session ?? undefined, now).tenants.find((entry) => entry.key === key)
  if (!tenant) {
    return mockProblems.tenantNotFound()
  }

  const handler = actions.get(app)?.[action]
  if (!handler) {
    return mockProblems.notFound()
  }
  if (tenant.status !== 'Active') {
    return mockProblems.tenantInactive(tenant.status)
  }
  if (session === undefined || session === null) {
    return mockProblems.session()
  }
  if (body !== undefined && (typeof body !== 'object' || body === null || Array.isArray(body))) {
    return mockProblems.body()
  }
  if (!tenant.settings) {
    return mockProblems.platformUnavailable()
  }

  let next: unknown = tenant.state
  const outcome = handler({
    app,
    tenant,
    settings: tenant.settings,
    state: tenant.state,
    body: (body ?? {}) as Record<string, unknown>,
    now: iso(now),
    setState: (state) => {
      next = state
    },
    done: (result, state) => ({ kind: 'done', result, state: state ?? next }),
    refused: (reason) => ({ kind: 'refused', reason }),
    invalid: (detail) => ({ kind: 'invalid', detail }),
  })

  if (outcome.kind === 'invalid') {
    return mockProblems.invalid(outcome.detail)
  }
  if (outcome.kind === 'refused') {
    return { status: 200, body: { outcome: 'Refused', reason: outcome.reason, state: tenant.state, now: iso(now) } }
  }

  // The first action that is done starts the visitor's session in the tenant.
  const state = { ...(outcome.state as SessionState) }
  state.startedAt ??= iso(now)
  storeState(app, session, key, state)
  return { status: 200, body: { outcome: 'Done', result: outcome.result, state, now: iso(now) } }
}

export const isMockApp = (value: string | undefined): value is AppName =>
  value !== undefined && (appNames as readonly string[]).includes(value)
