import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { z } from 'zod'
import { appClient } from '@/api/apps'
import { directorClient } from '@/api/director'
import { asBackendError, BackendError, clientErrorCodes, isBackendError } from '@/api/errors'
import { backendReadTimeoutMs, backendRequest } from '@/api/http'
import crmApp from '@/mock/fixtures/crm.app.json'
import crmTenants from '@/mock/fixtures/crm.tenants.json'
import scenarios from '@/mock/fixtures/scenarios.json'
import stage from '@/mock/fixtures/stage.json'
import { useSessionStore } from '@/stores/session'
import { appSessionId } from '@/utils/app-session'
import { describeError } from '@/utils/errors'
import { fakeBackends, json, networkFailure, never, problem, type FakeBackends } from '../../backends'
import { accountOf, bootSession, exhibition, fakeAuth } from '../../helpers'

// The clients of the applications and of the Director (spec 3.1, 3.2, 4.3 and 4.4): what they send, and how every
// kind of failure becomes the one BackendError.

const crm = 'http://crm.test'
const director = 'http://director.test'
const api = 'http://api.test/api/v1'

let backend: FakeBackends

beforeEach(() => {
  backend = fakeBackends()
})

/** The error that a call ends with. */
async function failureOf(call: Promise<unknown>): Promise<BackendError> {
  try {
    await call
  } catch (error) {
    expect(isBackendError(error)).toBe(true)
    return error as BackendError
  }
  throw new Error('The call did not fail.')
}

const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/

describe('the client of an application', () => {
  it('reads the five routes, each with the session of the tab and without a token', async () => {
    const key = 'exe.acme.crm.rocket-skates'
    const done = {
      outcome: 'Done',
      result: { number: 'BOOM-000001' },
      state: { startedAt: '2026-12-01T10:00:00Z' },
      now: '2026-12-01T10:00:00Z',
    }
    backend.get(`${crm}/`, () => json({ app: 'crm', solution: 'rst.crm', version: '0.10.0-alpha+bf34809d14' }))
    backend.get(`${crm}/api/app`, () => json(crmApp))
    backend.get(`${crm}/api/tenants`, () => json(crmTenants))
    backend.get(`${crm}/api/tenants/${key}/configuration`, () =>
      json({
        key,
        version: 1,
        etag: 'W/"1"',
        readAt: '2026-12-01T10:00:00Z',
        stale: false,
        content: { crm: {} },
        now: '2026-12-01T10:00:01Z',
      }),
    )
    backend.post(`${crm}/api/tenants/${key}/tickets`, () => json(done))

    const client = appClient('crm')
    expect(await client.root()).toEqual({ app: 'crm', solution: 'rst.crm', version: '0.10.0-alpha+bf34809d14' })
    expect((await client.getApp()).solution.key).toBe('rst.crm')
    expect((await client.getTenants()).tenants.map((tenant) => tenant.key)).toEqual([
      'exe.acme.crm.rocket-skates',
      'exe.acme.crm.tunnel-painting',
      'exe.globex.crm.talent-acquisition',
    ])
    expect((await client.getConfiguration(key)).content).toEqual({ crm: {} })
    expect(await client.postAction(key, 'tickets', { category: 'failed-to-stop' })).toEqual(done)

    // One GUID per tab, kept in sessionStorage, on every call; an application takes no token.
    const session = appSessionId()
    expect(session).toMatch(guid)
    expect(sessionStorage.getItem('2s-exhibition:app-session')).toBe(session)
    expect(backend.calls).toHaveLength(5)
    for (const call of backend.calls) {
      expect(call.headers.get('X-Exhibition-Session'), call.url).toBe(session)
      expect(call.headers.has('Authorization'), call.url).toBe(false)
    }

    const post = backend.calls.at(-1)!
    expect(post.method).toBe('POST')
    expect(post.body).toEqual({ category: 'failed-to-stop' })
    expect(post.headers.get('Content-Type')).toBe('application/json')
  })

  it('posts an action without a body as one without a body', async () => {
    const key = 'exe.globex.crm.talent-acquisition'
    backend.post(`${crm}/api/tenants/${key}/tectonic-disruption`, () =>
      json({ outcome: 'Refused', reason: 'Not today.', state: { startedAt: null }, now: '2026-12-01T10:00:00Z' }),
    )

    const answer = await appClient('crm').postAction(key, 'tectonic-disruption')

    expect(answer).toMatchObject({ outcome: 'Refused', reason: 'Not today.' })
    expect(backend.calls[0]!.body).toBeUndefined()
    expect(backend.calls[0]!.headers.has('Content-Type')).toBe(false)
  })

  it('keeps the session of the tab, and replaces one that is no GUID', () => {
    const first = appSessionId()
    expect(appSessionId()).toBe(first)

    sessionStorage.setItem('2s-exhibition:app-session', '<script>')
    expect(appSessionId()).toMatch(guid)
  })

  it('makes a problem document the error, with its code, detail and members', async () => {
    const key = 'exe.acme.crm.rocket-skates'
    backend.post(`${crm}/api/tenants/${key}/tickets`, () =>
      problem(409, 'TenantInactive', 'This tenant is disabled.', { tenantStatus: 'Disabled' }),
    )

    const failure = await failureOf(appClient('crm').postAction(key, 'tickets', { category: 'x' }))

    expect(failure).toMatchObject({
      name: 'BackendError',
      backend: 'crm',
      status: 409,
      code: 'TenantInactive',
      detail: 'This tenant is disabled.',
      message: 'This tenant is disabled.',
      tenantStatus: 'Disabled',
      unanswered: false,
    })
    expect(failure.retryAfterSeconds).toBeUndefined()
  })

  it.each([
    [404, 'TenantNotFound'],
    [400, 'InvalidInput'],
    [503, 'PlatformUnavailable'],
  ])('keeps the status %i and the code %s of a problem', async (status, code) => {
    backend.get(`${crm}/api/tenants`, () => problem(status, code, 'A fixed text.'))

    expect(await failureOf(appClient('crm').getTenants())).toMatchObject({ status, code, detail: 'A fixed text.' })
  })

  it('takes the wait of a 429 from the problem, and from the header when the problem has none', async () => {
    backend.get(`${crm}/api/tenants`, () => problem(429, 'RateLimited', 'Slow down.', { retryAfterSeconds: 7 }))
    expect(await failureOf(appClient('crm').getTenants())).toMatchObject({
      status: 429,
      code: 'RateLimited',
      retryAfterSeconds: 7,
    })

    backend.get(`${crm}/api/tenants`, () =>
      json({ type: 'about:blank', status: 429, code: 'RateLimited', detail: 'Slow down.' }, 429, {
        'Retry-After': '12',
      }),
    )
    expect((await failureOf(appClient('crm').getTenants())).retryAfterSeconds).toBe(12)
  })

  it('shows nothing of a failure that is no problem document', async () => {
    backend.get(
      `${crm}/api/tenants`,
      () => new Response('<html><b>502 Bad Gateway</b> at /secret/path</html>', { status: 502 }),
    )

    const failure = await failureOf(appClient('crm').getTenants())

    expect(failure).toMatchObject({ status: 502, code: clientErrorCodes.failed })
    expect(failure.detail).toBe('BoomDesk and LairForce CRM answered 502.')

    // A JSON body of another shape is no problem either: its text never reaches a page.
    backend.get(`${crm}/api/tenants`, () => json({ error: 'System.NullReferenceException at Program.cs:12' }, 500))
    expect((await failureOf(appClient('crm').getTenants())).detail).toBe('BoomDesk and LairForce CRM answered 500.')
  })

  it('has a code of its own for a network failure', async () => {
    backend.get(`${crm}/api/tenants`, networkFailure)

    const failure = await failureOf(appClient('crm').getTenants())

    expect(failure).toMatchObject({ status: 0, code: 'Unreachable', unanswered: true })
    expect(failure.detail).toBe('BoomDesk and LairForce CRM cannot be reached.')
  })

  it('refuses an answer of another shape, and says where it differs without showing it', async () => {
    const answer = JSON.parse(JSON.stringify(crmTenants)) as { tenants: { status: string }[] }
    answer.tenants[1]!.status = 'Retired'
    backend.get(`${crm}/api/tenants`, () => json(answer))

    const failure = await failureOf(appClient('crm').getTenants())

    expect(failure).toMatchObject({ status: 200, code: 'InvalidAnswer' })
    expect(failure.detail).toMatch(
      /^BoomDesk and LairForce CRM answered something this page does not understand \(tenants\.1\.status: /,
    )

    // No JSON at all is the same failure.
    backend.get(`${crm}/api/tenants`, () => new Response('OK', { status: 200 }))
    expect((await failureOf(appClient('crm').getTenants())).code).toBe('InvalidAnswer')
  })

  describe('with a clock', () => {
    beforeEach(() => {
      vi.useFakeTimers()
    })
    afterEach(() => {
      vi.useRealTimers()
    })

    it('has a code of its own for a call that is not answered in time', async () => {
      backend.get(`${crm}/api/tenants`, never)

      const failed = failureOf(appClient('crm').getTenants())
      await vi.advanceTimersByTimeAsync(backendReadTimeoutMs)
      const failure = await failed

      expect(failure).toMatchObject({ status: 0, code: 'Timeout', unanswered: true })
      expect(failure.detail).toBe('BoomDesk and LairForce CRM did not answer in time.')
    })

    it('gives the wake-up call the time its caller has left', async () => {
      backend.get(`${crm}/`, never)

      const failed = failureOf(appClient('crm').root({ timeoutMs: 5000 }))
      await vi.advanceTimersByTimeAsync(4999)
      await vi.advanceTimersByTimeAsync(1)

      expect((await failed).code).toBe('Timeout')
    })
  })
})

describe('the client of the Director', () => {
  /** A signed-in visitor whose token is `test-token`, and `fresh-token` after a refresh. */
  async function signIn() {
    backend.get(`${api}/access/account`, () => json(accountOf()))
    backend.get(`${api}/access/exhibition`, () => json(exhibition))
    const auth = fakeAuth()
    auth.getAccessToken.mockImplementation(async (options?: { forceRefresh?: boolean }) =>
      options?.forceRefresh ? 'fresh-token' : 'test-token',
    )
    const session = await bootSession(auth)
    backend.clearCalls()
    return { auth, session }
  }

  const run = {
    ...stage.recent[0]!,
    id: 'run-0002',
    state: 'Applying',
    appliedAt: null,
    restoresAt: null,
    restoredAt: null,
  }

  it('reads the three GET routes without a token, signed in or not', async () => {
    await signIn()
    backend.get(`${director}/`, () => json({ app: 'director', version: '0.10.0-alpha+bf34809d14' }))
    backend.get(`${director}/api/scenarios`, () => json(scenarios))
    backend.get(`${director}/api/stage`, () => json(stage))

    const client = directorClient()
    expect(await client.root()).toEqual({ app: 'director', version: '0.10.0-alpha+bf34809d14' })
    expect((await client.getScenarios()).scenarios).toHaveLength(10)
    expect((await client.getStage()).recent[0]!.id).toBe('run-0001')

    expect(backend.calls).toHaveLength(3)
    for (const call of backend.calls) {
      expect(call.headers.has('Authorization'), call.url).toBe(false)
      expect(call.headers.has('X-Exhibition-Session'), call.url).toBe(false)
    }
  })

  it('tells the session the view of the stage once the catalog names it', async () => {
    const session = useSessionStore()
    expect(session.stageView).toBe('stage')
    backend.get(`${director}/api/scenarios`, () =>
      json({ ...scenarios, stage: { ...scenarios.stage, view: 'rehearsal' } }),
    )

    await directorClient().getScenarios()

    expect(session.stageView).toBe('rehearsal')
  })

  it('sends the token of the visitor with the two POST routes only', async () => {
    await signIn()
    backend.post(`${director}/api/runs`, () => json(run, 201))
    backend.post(`${director}/api/runs/run-0002/restore`, () =>
      json({ ...run, state: 'Restoring', restoring: true }, 202),
    )

    const client = directorClient()
    expect((await client.startRun('kaboom')).state).toBe('Applying')
    expect((await client.restoreRun('run-0002')).state).toBe('Restoring')

    expect(backend.calls.map((call) => [call.method, call.url, call.headers.get('Authorization'), call.body])).toEqual([
      ['POST', `${director}/api/runs`, 'Bearer test-token', { scenario: 'kaboom' }],
      ['POST', `${director}/api/runs/run-0002/restore`, 'Bearer test-token', undefined],
    ])
  })

  it('tries a 401 once more with a fresh token, and goes on when that one is taken', async () => {
    const { session } = await signIn()
    backend.post(`${director}/api/runs`, (call) =>
      call.headers.get('Authorization') === 'Bearer fresh-token'
        ? json(run, 201)
        : problem(401, 'Unauthorized', 'Sign in first. The stage door has a list.'),
    )

    expect((await directorClient().startRun('kaboom')).id).toBe('run-0002')

    expect(backend.calls.map((call) => call.headers.get('Authorization'))).toEqual([
      'Bearer test-token',
      'Bearer fresh-token',
    ])
    expect(session.status).toBe('signedIn')
    expect(session.notice).toBeUndefined()
  })

  it('ends the session at a 401 that survives the refresh, with a notice and without a redirect', async () => {
    const { auth, session } = await signIn()
    backend.post(`${director}/api/runs`, () =>
      problem(401, 'Unauthorized', 'Sign in first. The stage door has a list.'),
    )

    const failure = await failureOf(directorClient().startRun('kaboom'))

    expect(failure).toMatchObject({ backend: 'director', status: 401, code: 'Unauthorized' })
    expect(backend.count(`POST ${director}/api/runs`)).toBe(2)
    expect(session.status).toBe('signedOut')
    expect(session.notice).toBe('sessionEnded')
    expect(auth.signIn).not.toHaveBeenCalled()
    expect(auth.signOut).not.toHaveBeenCalled()
  })

  it('answers the 401 of a visitor who is not signed in, without a token and without a notice', async () => {
    await bootSession(fakeAuth(null))
    const session = useSessionStore()
    backend.post(`${director}/api/runs`, () =>
      problem(401, 'Unauthorized', 'Sign in first. The stage door has a list.'),
    )

    const failure = await failureOf(directorClient().startRun('kaboom'))

    expect(failure.status).toBe(401)
    expect(backend.calls.every((call) => !call.headers.has('Authorization'))).toBe(true)
    expect(session.status).toBe('signedOut')
    expect(session.notice).toBeUndefined()
  })

  it('leaves the session alone at a 503', async () => {
    const { session } = await signIn()
    backend.post(`${director}/api/runs`, () =>
      problem(503, 'PlatformUnavailable', 'The Director cannot check who you are right now. Try again in a moment.'),
    )

    const failure = await failureOf(directorClient().startRun('kaboom'))

    expect(failure).toMatchObject({ status: 503, code: 'PlatformUnavailable' })
    expect(backend.count(`POST ${director}/api/runs`)).toBe(1)
    expect(session.status).toBe('signedIn')
    expect(session.notice).toBeUndefined()
  })

  it('carries the stage of a 409 StageBusy, checked against its schema', async () => {
    await signIn()
    const busy = { ...stage, state: 'Busy', run, recent: [] }
    backend.post(`${director}/api/runs`, () =>
      problem(409, 'StageBusy', 'Another scenario is on stage. One anvil at a time.', { stage: busy }),
    )

    const failure = await failureOf(directorClient().startRun('kaboom'))

    expect(failure).toMatchObject({
      status: 409,
      code: 'StageBusy',
      detail: 'Another scenario is on stage. One anvil at a time.',
    })
    expect(failure.stage).toEqual(busy)

    // A stage of another shape is dropped, not passed on.
    backend.post(`${director}/api/runs`, () => problem(409, 'StageBusy', 'Busy.', { stage: { state: 'Dancing' } }))
    expect((await failureOf(directorClient().startRun('kaboom'))).stage).toBeUndefined()
  })

  it.each([
    ['TooSoon', 20],
    ['VisitorLimit', 1800],
    ['ScenarioLimit', 50_000],
    ['DailyLimit', 50_000],
  ])('carries the wait of the limit %s', async (code, retryAfterSeconds) => {
    await signIn()
    backend.post(`${director}/api/runs`, () => problem(429, code, 'A limit.', { retryAfterSeconds }))

    expect(await failureOf(directorClient().startRun('kaboom'))).toMatchObject({ status: 429, code, retryAfterSeconds })
  })

  it.each([
    [403, 'NotYours'],
    [409, 'RunNotApplied'],
  ])('keeps the %i %s of a restore', async (status, code) => {
    await signIn()
    backend.post(`${director}/api/runs/run-0001/restore`, () => problem(status, code, 'No.'))

    expect(await failureOf(directorClient().restoreRun('run-0001'))).toMatchObject({ status, code })
  })
})

describe('one call of a backend', () => {
  it('drops the stage of a problem when the caller named no schema for it', async () => {
    backend.get('http://any.test/x', () => problem(409, 'StageBusy', 'Busy.', { stage }))

    const failure = await failureOf(
      backendRequest({ backend: 'any', label: 'Any', baseUrl: 'http://any.test', path: '/x', schema: z.unknown() }),
    )

    expect(failure.code).toBe('StageBusy')
    expect(failure.stage).toBeUndefined()
  })
})

describe('an error for a page', () => {
  it('is always a BackendError', () => {
    const plain = asBackendError(new Error('Something broke.'), 'crm')
    expect(plain).toMatchObject({ backend: 'crm', status: 0, code: 'Failed', detail: 'Something broke.' })

    const own = new BackendError('hr', 503, 'PlatformUnavailable', 'The platform did not answer.')
    expect(asBackendError(own)).toBe(own)
    expect(asBackendError('text').detail).toBe('text')
  })

  it('is described by its kind, with the detail as the message', () => {
    expect(describeError(new BackendError('crm', 0, 'Timeout', 'It did not answer in time.'))).toEqual({
      title: 'No answer in time',
      message: 'It did not answer in time.',
      status: 0,
      timedOut: true,
    })
    expect(describeError(new BackendError('crm', 0, 'Unreachable', 'It cannot be reached.')).title).toBe('No answer')
    expect(describeError(new BackendError('crm', 429, 'RateLimited', 'Slow down.')).title).toBe('Too many requests')
    expect(describeError(new BackendError('crm', 503, 'PlatformUnavailable', 'No platform.')).title).toBe(
      'The service failed',
    )
    expect(describeError(new BackendError('crm', 404, 'TenantNotFound', 'No tenant.'), 'No document')).toEqual({
      title: 'No document',
      message: 'No tenant.',
      status: 404,
    })
  })
})
