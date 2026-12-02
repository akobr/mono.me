import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { appClient } from '@/api/apps'
import { appAnswerSchema, tenantsAnswerSchema, type SessionState } from '@/api/app-schemas'
import type { BackendError } from '@/api/errors'
import { defineMockActions, mockActionsOf, mockConfigurationAt, mockTenantsAt } from '@/mock/apps'
import cadApp from '@/mock/fixtures/cad.app.json'
import crmTenants from '@/mock/fixtures/crm.tenants.json'
import hrTenants from '@/mock/fixtures/hr.tenants.json'
import socialApp from '@/mock/fixtures/social.app.json'
import { startMockRun } from '@/mock/stage'
import { appSessionHeader, appSessionId } from '@/utils/app-session'
import { appNames } from '@/utils/apps'
import type { LooseSettings } from '../../answers'
import { mismatchOf } from '../../fixtures'
import { mockConfig, mockHooks, useMockBackends } from '../../mock-backends'

// The four mock applications (spec 5.7): the fixtures with what moves laid over them, and the actions that a page
// registers.

const t0 = Date.parse('2026-12-01T10:00:00Z')
const rocketSkates = 'exe.acme.crm.rocket-skates'
const lairForce = 'exe.globex.crm.talent-acquisition'

useMockBackends()

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'], now: t0 + 7000 })
})
afterEach(() => {
  vi.useRealTimers()
})

const failure = (call: Promise<unknown>) =>
  call.then(
    () => undefined,
    (error: BackendError) => error,
  )

// The actions of this test, under names that no application has. A page registers its own the same way, in a file of
// app/mock/modules/.
interface Pings extends SessionState {
  pings?: string[]
}
defineMockActions<{ tickets: { prefix: string } }, Pings>('crm', {
  'test-ping': ({ settings, state, body, now, done, invalid }) => {
    if (typeof body.word !== 'string') {
      return invalid('A ping takes a word.')
    }
    const ping = `${settings.tickets.prefix}:${body.word}`
    return done({ ping, at: now }, { ...state, pings: [...(state.pings ?? []), ping] })
  },
  'test-refusal': ({ refused }) => refused('The configuration says no.'),
  'test-setter': ({ state, setState, done }) => {
    setState({ ...state, pings: ['set'] })
    return done({ ok: true })
  },
})

describe('the answers of a mock application', () => {
  it.each(appNames)('%s answers the wake-up call without its platform', async (app) => {
    mockHooks().appDown(app)

    expect(await appClient(app).root()).toEqual({ app, solution: `rst.${app}`, version: '0.0.0-mock' })
  })

  it.each(appNames)('%s answers its fixture of GET /api/app, with the clock and the stage of now', async (app) => {
    const idle = await appClient(app).getApp()

    expect(mismatchOf(appAnswerSchema, idle)).toBeUndefined()
    expect(idle).toMatchObject({
      app,
      solution: { key: `rst.${app}` },
      refresh: { live: false },
      now: '2026-12-01T10:00:07Z',
    })

    startMockRun('kaboom', 'other', t0)
    expect((await appClient(app).getApp()).refresh.live).toBe(true)
  })

  it('publishes the choices of social, and none for the others', async () => {
    const social = await appClient('social').getApp()
    expect(social.choices).toEqual(socialApp.choices)
    expect((social.choices!.messages as { id: string }[]).map((message) => message.id)).toEqual([
      'cookies',
      'hammock',
      'cupholders',
      'submarine',
      'monologue',
    ])

    expect('choices' in cadApp).toBe(false)
    expect((await appClient('cad').getApp()).choices).toBeUndefined()
  })

  it('answers the tenants of its fixture, read on the beat of an idle application', async () => {
    const answer = await appClient('crm').getTenants()

    expect(mismatchOf(tenantsAnswerSchema, answer)).toBeUndefined()
    expect(answer.live).toBe(false)
    expect(answer.now).toBe('2026-12-01T10:00:07Z')
    // An idle application reads every half minute: the last read was seven seconds ago.
    expect(answer.tenants.map((tenant) => tenant.read.readAt)).toEqual(Array(3).fill('2026-12-01T10:00:00Z'))

    // Everything else is the real answer of the application.
    const fixture = tenantsAnswerSchema.parse(crmTenants)
    expect(answer.tenants.map((tenant) => ({ ...tenant, read: { ...tenant.read, readAt: null } }))).toEqual(
      fixture.tenants.map((tenant) => ({ ...tenant, read: { ...tenant.read, readAt: null } })),
    )
  })

  it('moves the countdown of social with every read, as the real one', () => {
    const first = mockTenantsAt('social', undefined, t0).tenants[0]!
    const later = mockTenantsAt('social', undefined, t0 + 30_000).tenants[0]!

    expect((first.settings!.countdown as { endsAt: string }).endsAt).toBe('2026-12-08T10:00:00Z')
    expect((later.settings!.countdown as { endsAt: string }).endsAt).toBe('2026-12-08T10:00:30Z')
  })

  it('keeps the roster of an HR tenant as its empty state', async () => {
    const answer = await appClient('hr').getTenants()

    expect(answer.tenants.map((tenant) => tenant.state)).toEqual(hrTenants.tenants.map((tenant) => tenant.state))
  })

  it("answers a plain resolved document, made from the settings and saying that it is the mock's", async () => {
    const answer = await appClient('crm').getConfiguration(rocketSkates)

    expect(answer).toMatchObject({
      key: rocketSkates,
      version: 1,
      readAt: '2026-12-01T10:00:00Z',
      stale: false,
      now: '2026-12-01T10:00:07Z',
    })
    const content = answer.content as LooseSettings
    expect(content.$mock).toMatch(/^A simple document that the mock made/)
    expect(content.crm.tickets.prefix).toBe('BOOM')
    expect(content.application.name).toBe('BoomDesk')
    expect(content.solution).toEqual({ supportTier: 'platinum', sla: { responseMinutes: 60 } })

    // What a run changed is in the document too, and its tag moves with it.
    startMockRun('kaboom', 'other', t0)
    const changed = mockConfigurationAt('crm', rocketSkates, t0 + 3000)!
    expect((changed.content as LooseSettings).crm.tickets.prefix).toBe('KABOOM')
    expect(changed.etag).not.toBe(answer.etag)
  })

  it('answers 404 TenantNotFound for a key that is no tenant', async () => {
    for (const key of ['exe.acme.crm.nowhere', 'usg.acme.crm', 'exe.acme.hr.anvil-logistics', '<script>']) {
      expect(await failure(appClient('crm').getConfiguration(key)), key).toMatchObject({
        status: 404,
        code: 'TenantNotFound',
      })
      expect(await failure(appClient('crm').postAction(key, 'test-ping', { word: 'x' })), key).toMatchObject({
        status: 404,
        code: 'TenantNotFound',
      })
    }
  })

  it('refuses a session that is no GUID, on a read too', async () => {
    const response = await fetch(`${mockConfig.apps.crm}/api/tenants`, { headers: { [appSessionHeader]: 'me' } })

    expect(response.status).toBe(400)
    expect(await response.json()).toMatchObject({ code: 'InvalidInput' })

    // A read without the header is fine: it answers the empty state.
    expect((await fetch(`${mockConfig.apps.crm}/api/tenants`)).status).toBe(200)
  })

  it('answers 404 for an address that is no route', async () => {
    for (const path of ['/nothing', '/api/nothing', `/api/tenants/${rocketSkates}`]) {
      const response = await fetch(`${mockConfig.apps.crm}${path}`)
      expect(response.status, path).toBe(404)
      expect(await response.json(), path).toMatchObject({ code: 'NotFound' })
    }
  })
})

describe('the actions of a mock application', () => {
  it("are registered by the page, with the tenant's settings, the visitor's state and a way to answer", async () => {
    expect(mockActionsOf('crm')).toEqual(expect.arrayContaining(['test-ping', 'test-refusal', 'test-setter']))

    const answer = await appClient('crm').postAction(rocketSkates, 'test-ping', { word: 'hello' })

    expect(answer).toEqual({
      outcome: 'Done',
      result: { ping: 'BOOM:hello', at: '2026-12-01T10:00:07Z' },
      // The first action that is done starts the session in the tenant.
      state: { startedAt: '2026-12-01T10:00:07Z', tickets: [], pings: ['BOOM:hello'] },
      now: '2026-12-01T10:00:07Z',
    })
  })

  it("keep the state per session and tenant, in the tab's storage", async () => {
    const client = appClient('crm')
    await client.postAction(rocketSkates, 'test-ping', { word: 'one' })
    vi.setSystemTime(t0 + 9000)
    const second = await client.postAction(rocketSkates, 'test-ping', { word: 'two' })

    expect(second.state).toMatchObject({ startedAt: '2026-12-01T10:00:07Z', pings: ['BOOM:one', 'BOOM:two'] })

    // The next poll of the same session has it; the other tenants are untouched.
    const mine = await client.getTenants()
    expect(mine.tenants.find((tenant) => tenant.key === rocketSkates)!.state).toEqual(second.state)
    expect(mine.tenants.find((tenant) => tenant.key === lairForce)!.state).toEqual({ startedAt: null, tickets: [] })

    // Another session, and a read without one, see the empty state.
    const other = mockTenantsAt('crm', '0f8fad5b-d9cb-469f-a165-70867728950e', Date.now())
    expect(other.tenants[0]!.state).toEqual({ startedAt: null, tickets: [] })
    expect(mockTenantsAt('crm', undefined, Date.now()).tenants[0]!.state.startedAt).toBeNull()
    expect(mockTenantsAt('crm', appSessionId().toUpperCase(), Date.now()).tenants[0]!.state).toEqual(second.state)

    // A reload keeps it; the applications forgetting their visitors does not.
    expect(sessionStorage.getItem('2s-exhibition:mock-app-state')).toContain('BOOM:two')
    mockHooks().forgetAppSessions()
    expect((await client.getTenants()).tenants[0]!.state.startedAt).toBeNull()
  })

  it('work with the settings that a run changed', async () => {
    startMockRun('kaboom', 'other', t0)

    const answer = await appClient('crm').postAction(rocketSkates, 'test-ping', { word: 'x' })

    expect(answer).toMatchObject({ outcome: 'Done', result: { ping: 'KABOOM:x' } })
  })

  it('answer a refusal with 200 and leave the state as it was', async () => {
    const answer = await appClient('crm').postAction(rocketSkates, 'test-refusal')

    expect(answer).toEqual({
      outcome: 'Refused',
      reason: 'The configuration says no.',
      state: { startedAt: null, tickets: [] },
      now: '2026-12-01T10:00:07Z',
    })
    expect((await appClient('crm').getTenants()).tenants[0]!.state.startedAt).toBeNull()
  })

  it('answer the state that the setter set', async () => {
    const answer = await appClient('crm').postAction(rocketSkates, 'test-setter')

    expect(answer).toMatchObject({ outcome: 'Done', result: { ok: true }, state: { pings: ['set'] } })
  })

  it('answer 400 InvalidInput for an input that is not on the list, and for a body that is no object', async () => {
    expect(await failure(appClient('crm').postAction(rocketSkates, 'test-ping', { word: 7 }))).toMatchObject({
      status: 400,
      code: 'InvalidInput',
      detail: 'A ping takes a word.',
    })
    expect(await failure(appClient('crm').postAction(rocketSkates, 'test-ping', ['word']))).toMatchObject({
      status: 400,
      code: 'InvalidInput',
    })

    const noSession = await fetch(`${mockConfig.apps.crm}/api/tenants/${rocketSkates}/test-ping`, {
      method: 'POST',
      body: JSON.stringify({ word: 'x' }),
    })
    expect(noSession.status).toBe(400)

    const noJson = await fetch(`${mockConfig.apps.crm}/api/tenants/${rocketSkates}/test-ping`, {
      method: 'POST',
      headers: { [appSessionHeader]: appSessionId() },
      body: '{word',
    })
    expect(noJson.status).toBe(400)
    expect(await noJson.json()).toMatchObject({
      code: 'InvalidInput',
      detail: 'The body is not the JSON that this action takes.',
    })
  })

  it('answer 404 for an action that nobody registered', async () => {
    expect(await failure(appClient('crm').postAction(rocketSkates, 'nothing'))).toMatchObject({
      status: 404,
      code: 'NotFound',
    })
    // The actions of crm are not those of hr.
    expect(
      await failure(appClient('hr').postAction('exe.acme.hr.rocket-skates', 'test-ping', { word: 'x' })),
    ).toMatchObject({
      status: 404,
      code: 'NotFound',
    })
  })

  it('answer 409 TenantInactive for a tenant that a run disabled, before the input is looked at', async () => {
    startMockRun('contract-over', 'other', t0)

    const refused = await failure(appClient('crm').postAction(rocketSkates, 'test-ping', { word: 7 }))

    expect(refused).toMatchObject({
      status: 409,
      code: 'TenantInactive',
      tenantStatus: 'Disabled',
      detail: 'This tenant is disabled, so the application takes no work for it.',
    })
    // The other Department of the same Application works on.
    expect(await appClient('crm').postAction('exe.acme.crm.tunnel-painting', 'test-ping', { word: 'x' })).toMatchObject(
      {
        outcome: 'Done',
      },
    )
  })
})

describe('the hooks of the mock applications', () => {
  it('take the platform of an application away: everything below /api answers 503', async () => {
    mockHooks().appDown('crm')

    expect(await failure(appClient('crm').getTenants())).toMatchObject({ status: 503, code: 'PlatformUnavailable' })
    expect(await failure(appClient('crm').getApp())).toMatchObject({ status: 503 })
    expect((await appClient('hr').getTenants()).tenants).toHaveLength(4)

    mockHooks().appDown('crm', false)
    expect((await appClient('crm').getTenants()).tenants).toHaveLength(3)
  })

  it('limit the next read of the tenants, once', async () => {
    mockHooks().appLimited('crm', 12)

    expect(await failure(appClient('crm').getTenants())).toMatchObject({
      status: 429,
      code: 'RateLimited',
      retryAfterSeconds: 12,
    })
    expect((await appClient('crm').getTenants()).tenants).toHaveLength(3)
  })

  it('let an application sleep through its next wake-up call, once', async () => {
    mockHooks().appAsleep('crm', 0.2)
    const before = performance.now()

    await appClient('crm').root()
    expect(performance.now() - before).toBeGreaterThanOrEqual(150)

    const again = performance.now()
    await appClient('crm').root()
    expect(performance.now() - again).toBeLessThan(150)
  })

  it('are forgotten at a reset', async () => {
    mockHooks().appDown('crm')
    await appClient('hr').getTenants()

    mockHooks().reset()

    expect((await appClient('crm').getTenants()).tenants).toHaveLength(3)
  })
})
