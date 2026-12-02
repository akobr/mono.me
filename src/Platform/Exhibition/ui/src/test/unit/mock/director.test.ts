import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { tenantsAnswerSchema } from '@/api/app-schemas'
import { directorClient } from '@/api/director'
import { scenariosAnswerSchema, stageSchema } from '@/api/director-schemas'
import type { BackendError } from '@/api/errors'
import { mockTenantsAt } from '@/mock/apps'
import {
  failNextMockRun,
  mockCatalog,
  mockLiveAfterMs,
  mockLiveAt,
  mockOverridesAt,
  mockRestoreMs,
  mockStageAt,
  mockStepMs,
  resetMockStage,
  restoreMockRun,
  setMockHold,
  setMockPreparing,
  startMockRun,
} from '@/mock/stage'
import { valueAt } from '@/utils/changes'
import { mismatchOf } from '../../fixtures'
import { bootMockSession, mockHooks, useMockBackends } from '../../mock-backends'

// The mock Director (spec 5.7): a run from its start to its end, what it sets on the mock tenants, and its routes.
// The run is worked out from the clock, so the tests name the moments instead of waiting for them.

const t0 = Date.parse('2026-12-01T10:00:00Z')
const rocketSkates = 'exe.acme.crm.rocket-skates'
const tunnelPainting = 'exe.acme.crm.tunnel-painting'
const lairForce = 'exe.globex.crm.talent-acquisition'

const iso = (milliseconds: number) => new Date(milliseconds).toISOString().replace('.000Z', 'Z')

/** The value at a path of a mock tenant at a moment. */
const shown = (app: 'cad' | 'crm' | 'hr' | 'social', key: string, path: string, at: number) =>
  valueAt(
    mockTenantsAt(app, undefined, at).tenants.find((tenant) => tenant.key === key),
    path,
  )

describe('a run of the mock Director', () => {
  // kaboom has one step and holds for sixty seconds.
  const applied = t0 + mockStepMs
  const holdEnds = applied + 60_000
  const restored = holdEnds + mockRestoreMs

  it('starts in Applying with every step pending, and the stage is busy and live at once', () => {
    const start = startMockRun('kaboom', 'me', t0)

    expect(start).toEqual({
      ok: true,
      run: {
        id: 'run-0001',
        scenario: 'kaboom',
        state: 'Applying',
        restoring: false,
        startedAt: '2026-12-01T10:00:00Z',
        appliedAt: null,
        restoresAt: null,
        restoredAt: null,
        error: null,
        steps: [{ id: 'prefix', outcome: 'Accepted', state: 'Pending', apply: null, restore: null }],
      },
    })
    expect(mockStageAt(t0)).toMatchObject({ state: 'Busy', live: true, run: { id: 'run-0001' }, recent: [] })
    expect(mockStageAt(t0 + 1).run!.steps[0]!.state).toBe('Sending')
    // Before it started there was nothing.
    expect(mockStageAt(t0 - 1)).toEqual({ state: 'Free', live: false, run: null, recent: [], now: iso(t0 - 1) })
  })

  it('has its step done with a record of the write, and is Applied with the end of its hold', () => {
    startMockRun('kaboom', 'me', t0)
    const scenario = mockCatalog().scenarios[0]!

    expect(mockStageAt(applied - 1).run).toMatchObject({ state: 'Applying', appliedAt: null })

    const run = mockStageAt(applied).run!
    expect(run).toMatchObject({
      state: 'Applied',
      restoring: false,
      appliedAt: iso(applied),
      restoresAt: iso(holdEnds),
      restoredAt: null,
    })
    expect(run.steps).toEqual([
      {
        id: 'prefix',
        outcome: 'Accepted',
        state: 'Done',
        apply: {
          request: scenario.steps[0]!.apply,
          response: { status: 200, code: null, message: null },
          durationMs: 180,
          attempts: 1,
          version: 2,
          at: iso(applied),
        },
        restore: null,
      },
    ])
  })

  it('is put back when its hold ends, and is then the first of the recent runs', () => {
    startMockRun('kaboom', 'me', t0)

    expect(mockStageAt(holdEnds - 1).run!.state).toBe('Applied')
    expect(mockStageAt(holdEnds)).toMatchObject({ state: 'Busy', run: { state: 'Restoring', restoring: true } })

    const after = mockStageAt(restored)
    expect(after).toMatchObject({ state: 'Free', live: true, run: null })
    expect(after.recent).toHaveLength(1)
    expect(after.recent[0]).toMatchObject({
      id: 'run-0001',
      state: 'Restored',
      restoring: false,
      restoredAt: iso(restored),
      steps: [{ state: 'Done', restore: { response: { status: 200 }, version: 3, at: iso(restored) } }],
    })
  })

  it('is live from its start until a minute after its end, as the real one', () => {
    expect(mockLiveAfterMs).toBe(60_000)
    startMockRun('kaboom', 'me', t0)

    expect(mockLiveAt(t0 - 1)).toBe(false)
    expect(mockLiveAt(t0)).toBe(true)
    expect(mockLiveAt(restored + mockLiveAfterMs - 1)).toBe(true)
    expect(mockLiveAt(restored + mockLiveAfterMs)).toBe(false)
  })

  it('sets the expected values on the mock tenants when the step is done, and the baseline when it is put back', () => {
    startMockRun('kaboom', 'me', t0)

    expect(mockOverridesAt('crm', applied - 1)).toEqual({})
    expect(mockOverridesAt('crm', applied)).toEqual({
      [rocketSkates]: { 'tickets.prefix': 'KABOOM', 'tickets.numberFormat': 'KABOOM-000000' },
      [tunnelPainting]: { 'tickets.prefix': 'KABOOM', 'tickets.numberFormat': 'KABOOM-000000' },
    })
    expect(mockOverridesAt('hr', applied)).toEqual({})
    expect(mockOverridesAt('crm', restored - 1)[rocketSkates]).toBeDefined()
    expect(mockOverridesAt('crm', restored)).toEqual({})
  })

  it('shows the change in an application from its first read after the step, as a real one would', () => {
    startMockRun('kaboom', 'me', t0)

    // While the stage is live the application reads every three seconds: the step is done after 0.6 s, the next
    // read is at 3 s.
    expect(shown('crm', rocketSkates, 'tickets.prefix', applied)).toBe('BOOM')
    expect(shown('crm', rocketSkates, 'tickets.prefix', t0 + 2999)).toBe('BOOM')
    expect(shown('crm', rocketSkates, 'tickets.prefix', t0 + 3000)).toBe('KABOOM')
    expect(shown('crm', tunnelPainting, 'tickets.numberFormat', t0 + 3000)).toBe('KABOOM-000000')
    // A tenant that the effect leaves alone keeps its own.
    expect(shown('crm', lairForce, 'tickets.prefix', t0 + 3000)).toBe('HIRE')

    const during = mockTenantsAt('crm', undefined, t0 + 4000)
    expect(during.live).toBe(true)
    expect(during.now).toBe(iso(t0 + 4000))
    expect(during.tenants[0]!.read.readAt).toBe(iso(t0 + 3000))
    // What was read changed, so its tag did.
    expect(during.tenants[0]!.read.etag).not.toBe(mockTenantsAt('crm', undefined, t0 - 1).tenants[0]!.read.etag)

    // Back at the baseline with the first read after the restore.
    expect(shown('crm', rocketSkates, 'tickets.prefix', restored + 2999 - (restored % 3000))).toBe('KABOOM')
    expect(shown('crm', rocketSkates, 'tickets.prefix', restored + 3000)).toBe('BOOM')
  })

  it('sets the status of a tenant too', () => {
    startMockRun('contract-over', 'me', t0)

    expect(shown('crm', rocketSkates, 'status', t0 + 3000)).toBe('Disabled')
    expect(shown('crm', tunnelPainting, 'status', t0 + 3000)).toBe('Active')
    // The settings stay: a disabled tenant still reads its configuration.
    expect(shown('crm', rocketSkates, 'tickets.prefix', t0 + 3000)).toBe('BOOM')
  })

  it('reaches the applications of every effect of a step', () => {
    startMockRun('rebrand-acme', 'me', t0)

    for (const [app, key] of [
      ['cad', 'exe.acme.cad.anvil-logistics'],
      ['crm', rocketSkates],
      ['hr', 'exe.acme.hr.tunnel-painting'],
    ] as const) {
      expect(shown(app, key, 'branding.primaryColor', t0 + 3000), key).toBe('#0E8A7D')
    }
    expect(shown('crm', lairForce, 'branding.primaryColor', t0 + 3000)).toBe('#7A2BD1')
    expect(shown('hr', 'exe.globex.hr.talent-acquisition', 'branding.primaryColor', t0 + 3000)).toBe('#7A2BD1')
    expect(mockOverridesAt('social', t0 + 3000)).toEqual({})
  })

  it('plays a refused step: the platform answers 409 with the schema, and nothing changes for it', () => {
    startMockRun('nine-lives', 'me', t0)
    const hr = 'exe.acme.hr.rocket-skates'

    const afterFirst = mockStageAt(t0 + mockStepMs).run!
    expect(afterFirst.state).toBe('Applying')
    expect(afterFirst.steps[0]).toMatchObject({
      id: 'ten-lives',
      outcome: 'Refused',
      state: 'Done',
      apply: {
        response: {
          status: 409,
          code: null,
          message:
            'One or more existing configurations are not compliant with the provided schema. #/hr.survivalTracking.livesPerEmployee: NumberTooBig',
        },
        version: null,
      },
      restore: null,
    })
    expect(afterFirst.steps[1]!.state).toBe('Pending')
    expect(mockOverridesAt('hr', t0 + mockStepMs)).toEqual({})

    const afterSecond = mockStageAt(t0 + 2 * mockStepMs).run!
    expect(afterSecond.state).toBe('Applied')
    expect(afterSecond.steps[1]).toMatchObject({
      id: 'three-lives',
      state: 'Done',
      apply: { response: { status: 200 } },
    })
    expect(mockOverridesAt('hr', t0 + 2 * mockStepMs)[hr]).toEqual({ 'survival.livesPerEmployee': 3 })
    expect(shown('hr', hr, 'survival.livesPerEmployee', t0 + 3000)).toBe(3)
    expect(shown('hr', hr, 'survival.livesPerEmployee', t0 - 1)).toBe(9)

    // Only the accepted step has something to put back.
    const end = mockStageAt(t0 + 2 * mockStepMs + 60_000 + mockRestoreMs).recent[0]!
    expect(end.state).toBe('Restored')
    expect(end.steps.map((step) => step.restore === null)).toEqual([true, false])
  })

  it('holds as long as setHold says, so a test need not wait a minute', () => {
    setMockHold(2)
    startMockRun('kaboom', 'me', t0)

    expect(mockStageAt(applied).run!.restoresAt).toBe(iso(applied + 2000))
    expect(mockStageAt(applied + 2000 + mockRestoreMs).recent[0]!.state).toBe('Restored')

    // Without a value every scenario holds its own time again; a hold is never longer than two minutes.
    setMockHold(undefined)
    startMockRun('kaboom', 'me', t0 + 10_000)
    expect(mockStageAt(t0 + 10_000 + mockStepMs).run!.restoresAt).toBe(iso(t0 + 10_000 + mockStepMs + 60_000))

    resetMockStage()
    setMockHold(900)
    startMockRun('kaboom', 'me', t0)
    expect(mockStageAt(applied).run!.restoresAt).toBe(iso(applied + 120_000))
  })

  it('is put back early by the one who started it, while it holds', () => {
    startMockRun('kaboom', 'me', t0)

    expect(restoreMockRun('run-0001', 'me', applied - 1)).toEqual({ ok: false, code: 'RunNotApplied' })
    expect(restoreMockRun('run-0001', 'other', applied + 5000)).toEqual({ ok: false, code: 'NotYours' })
    expect(restoreMockRun('run-0404', 'me', applied + 5000)).toEqual({ ok: false, code: 'RunNotApplied' })

    const back = restoreMockRun('run-0001', 'me', applied + 5000)
    expect(back).toMatchObject({ ok: true, run: { state: 'Restoring', restoring: true } })

    const end = applied + 5000 + mockRestoreMs
    expect(mockStageAt(end)).toMatchObject({
      state: 'Free',
      run: null,
      recent: [{ id: 'run-0001', state: 'Restored' }],
    })
    expect(mockOverridesAt('crm', end)).toEqual({})
    // What is over cannot be put back again.
    expect(restoreMockRun('run-0001', 'me', end)).toEqual({ ok: false, code: 'RunNotApplied' })
  })

  it('takes one run at a time, and keeps the last five that ended', () => {
    setMockHold(1)
    const length = mockStepMs + 1000 + mockRestoreMs

    expect(startMockRun('kaboom', 'me', t0)).toMatchObject({ ok: true })
    expect(startMockRun('gravity-on', 'me', t0 + 500)).toEqual({ ok: false, code: 'StageBusy' })
    expect(startMockRun('nope', 'me', t0 + 500)).toEqual({ ok: false, code: 'ScenarioNotFound' })

    for (let index = 1; index <= 6; index++) {
      expect(startMockRun('kaboom', index % 2 ? 'other' : 'me', t0 + index * length)).toMatchObject({
        ok: true,
        run: { id: `run-000${index + 1}` },
      })
    }

    const stage = mockStageAt(t0 + 7 * length)
    expect(stage.run).toBeNull()
    expect(stage.recent.map((run) => run.id)).toEqual(['run-0007', 'run-0006', 'run-0005', 'run-0004', 'run-0003'])
  })

  it('keeps a run over a reload of the page, and forgets it at a reset', () => {
    startMockRun('kaboom', 'me', t0)

    // Everything it knows is in the tab's storage; nothing runs in the background.
    expect(JSON.parse(sessionStorage.getItem('2s-exhibition:mock-stage')!)).toMatchObject({
      runs: [{ id: 'run-0001', scenario: 'kaboom', by: 'me', startedAt: t0, holdSeconds: 60 }],
      counter: 1,
    })
    expect(mockStageAt(applied).run!.state).toBe('Applied')

    resetMockStage()
    expect(mockStageAt(applied)).toMatchObject({ state: 'Free', live: false, run: null, recent: [] })
    expect(mockOverridesAt('crm', applied)).toEqual({})
  })

  it('fails on request: the platform turns the write down, nothing changes, and the run ends as Failed', () => {
    failNextMockRun()
    startMockRun('nine-lives', 'me', t0)
    // The refused step is meant to be turned down; the run fails at the step after it.
    const failedAt = t0 + 2 * mockStepMs
    const end = failedAt + mockRestoreMs

    expect(mockStageAt(failedAt - 1).run!.state).toBe('Applying')

    const failed = mockStageAt(failedAt)
    expect(failed.state).toBe('Busy')
    expect(failed.run).toMatchObject({
      state: 'Failed',
      restoring: true,
      appliedAt: null,
      restoresAt: null,
      restoredAt: null,
      error: {
        step: 'three-lives',
        code: 'StepRejected',
        message: 'The platform turned this write down, so the run stopped.',
      },
    })
    expect(failed.run!.steps.map((step) => step.state)).toEqual(['Done', 'Failed'])
    expect(failed.run!.steps[1]!.apply!.response).toEqual({ status: 422, code: 'UnprocessableEntity', message: null })
    expect(mockOverridesAt('hr', failedAt)).toEqual({})

    // The failed step is put back too: a write can fail after it was stored.
    const over = mockStageAt(end)
    expect(over).toMatchObject({ state: 'Free', run: null })
    expect(over.recent[0]).toMatchObject({ state: 'Failed', restoring: false, restoredAt: iso(end) })
    expect(over.recent[0]!.steps[1]!.restore).not.toBeNull()

    // Once: the next run plays.
    startMockRun('kaboom', 'me', end)
    expect(mockStageAt(end + mockStepMs).run!.state).toBe('Applied')
  })

  it('can be a stage that is still being set', () => {
    setMockPreparing(true)

    // The applications read at their fast pace while the stage is set, as while a run is on.
    expect(mockStageAt(t0)).toMatchObject({ state: 'Preparing', live: true, run: null })
    expect(startMockRun('kaboom', 'me', t0)).toEqual({ ok: false, code: 'StageBusy' })

    setMockPreparing(false)
    expect(mockStageAt(t0)).toMatchObject({ state: 'Free', live: false })
  })

  it('answers what the real Director answers, at every moment of a run', () => {
    failNextMockRun()
    startMockRun('nine-lives', 'me', t0)
    startMockRun('rebrand-acme', 'other', t0 + 10_000)

    for (const at of [
      t0 - 1,
      t0,
      t0 + 1,
      t0 + 700,
      t0 + 1300,
      t0 + 5000,
      t0 + 10_000,
      t0 + 10_700,
      t0 + 71_000,
      t0 + 200_000,
    ]) {
      expect(mismatchOf(stageSchema, mockStageAt(at)), `the stage at ${at - t0} ms`).toBeUndefined()
      for (const app of ['cad', 'crm', 'hr', 'social'] as const) {
        expect(
          mismatchOf(tenantsAnswerSchema, mockTenantsAt(app, undefined, at)),
          `${app} at ${at - t0} ms`,
        ).toBeUndefined()
      }
    }
  })
})

describe('the routes of the mock Director', () => {
  useMockBackends('member')

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'], now: t0 })
  })
  afterEach(() => {
    vi.useRealTimers()
  })

  const failure = (call: Promise<unknown>) =>
    call.then(
      () => undefined,
      (error: BackendError) => error,
    )

  it('serves the catalog of the fixture and a free stage to anyone', async () => {
    const client = directorClient()

    expect(await client.root()).toEqual({ app: 'director', version: '0.0.0-mock' })

    const catalog = await client.getScenarios()
    expect(catalog.scenarios.map((scenario) => scenario.id)).toEqual(
      mockCatalog().scenarios.map((scenario) => scenario.id),
    )
    expect(catalog.now).toBe('2026-12-01T10:00:00.000Z')
    expect(mismatchOf(scenariosAnswerSchema, catalog)).toBeUndefined()

    expect(await client.getStage()).toEqual({
      state: 'Free',
      live: false,
      run: null,
      recent: [],
      now: '2026-12-01T10:00:00Z',
    })
  })

  it('answers 401 to a start of a visitor who is signed out', async () => {
    mockHooks().setState('signed-out')
    await bootMockSession()

    expect(await failure(directorClient().startRun('kaboom'))).toMatchObject({
      status: 401,
      code: 'Unauthorized',
      detail: 'Sign in first. The stage door has a list.',
    })
    expect((await directorClient().getStage()).state).toBe('Free')
  })

  it('starts a run of a signed-in visitor with 201, and answers 409 StageBusy with the stage while it plays', async () => {
    await bootMockSession()
    const client = directorClient()

    const run = await client.startRun('kaboom')
    expect(run).toMatchObject({ id: 'run-0001', scenario: 'kaboom', state: 'Applying' })

    vi.setSystemTime(t0 + 1000)
    const busy = (await failure(client.startRun('gravity-on')))!
    expect(busy).toMatchObject({
      status: 409,
      code: 'StageBusy',
      detail: 'Another scenario is on stage. One anvil at a time.',
    })
    // The stage of the problem went through the schema of the stage.
    expect(busy.stage).toMatchObject({ state: 'Busy', run: { id: 'run-0001', state: 'Applied' } })

    expect((await client.getStage()).run!.state).toBe('Applied')
  })

  it("puts the visitor's own run back with 202, and nobody else's", async () => {
    await bootMockSession()
    const client = directorClient()
    await client.startRun('kaboom')

    expect(await failure(client.restoreRun('run-0001'))).toMatchObject({ status: 409, code: 'RunNotApplied' })

    vi.setSystemTime(t0 + 5000)
    expect(await client.restoreRun('run-0001')).toMatchObject({ state: 'Restoring', restoring: true })

    // Another visitor's run: window.exhibitionMock.startRunAsOther.
    vi.setSystemTime(t0 + 10_000)
    expect(mockHooks().startRunAsOther('gif-freeze')).toBe(true)
    expect(mockHooks().startRunAsOther('kaboom')).toBe(false)
    vi.setSystemTime(t0 + 15_000)
    expect((await client.getStage()).run).toMatchObject({ id: 'run-0002', scenario: 'gif-freeze', state: 'Applied' })
    expect(await failure(client.restoreRun('run-0002'))).toMatchObject({
      status: 403,
      code: 'NotYours',
      detail: "That run is somebody else's. Only they can put it back early.",
    })
  })

  it('names what is wrong with a start', async () => {
    await bootMockSession()
    const client = directorClient()

    expect(await failure(client.startRun('nope'))).toMatchObject({ status: 404, code: 'ScenarioNotFound' })
    expect(await failure(client.startRun(''))).toMatchObject({ status: 400, code: 'InvalidInput' })

    mockHooks().failNextStart('TooSoon')
    expect(await failure(client.startRun('kaboom'))).toMatchObject({
      status: 429,
      code: 'TooSoon',
      retryAfterSeconds: 20,
    })
    mockHooks().failNextStart('PlatformUnavailable')
    expect(await failure(client.startRun('kaboom'))).toMatchObject({ status: 503, code: 'PlatformUnavailable' })
    mockHooks().failNextStart('ScenarioUnavailable')
    expect(await failure(client.startRun('kaboom'))).toMatchObject({ status: 409, code: 'ScenarioUnavailable' })

    mockHooks().stagePreparing()
    expect(await failure(client.startRun('kaboom'))).toMatchObject({
      status: 409,
      code: 'StageBusy',
      detail: 'The stage is still being set. Give it a moment.',
      stage: { state: 'Preparing' },
    })
    mockHooks().stagePreparing(false)

    // Each failure was once: now it starts.
    expect((await client.startRun('kaboom')).state).toBe('Applying')
  })

  it('holds as long as window.exhibitionMock.setHold says, and forgets everything at a reset', async () => {
    await bootMockSession()
    mockHooks().setHold(3)
    await directorClient().startRun('kaboom')

    vi.setSystemTime(t0 + mockStepMs)
    expect((await directorClient().getStage()).run!.restoresAt).toBe(iso(t0 + mockStepMs + 3000))

    mockHooks().reset()
    expect((await directorClient().getStage()).state).toBe('Free')
  })

  it('answers 404 for an address that is no route', async () => {
    const response = await fetch('http://mock.test/mock/director/api/nothing')

    expect(response.status).toBe(404)
    expect(await response.json()).toMatchObject({ code: 'NotFound' })
  })
})
