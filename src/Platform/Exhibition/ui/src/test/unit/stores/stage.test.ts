import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope } from 'vue'
import { createPinia, setActivePinia } from 'pinia'
import type { BackendError } from '@/api/errors'
import type { StageView } from '@/api/director-schemas'
import { useStage } from '@/composables/useStage'
import scenarios from '@/mock/fixtures/scenarios.json'
import { useActivityStore } from '@/stores/activity'
import { useScenariosStore } from '@/stores/scenarios'
import { useSessionStore } from '@/stores/session'
import { stagePollMs, stageSlowAfterMs, useStageStore } from '@/stores/stage'
import { runOf, stageOf } from '../../answers'
import { deferred, fakeBackends, json, networkFailure, problem, type FakeBackends } from '../../backends'
import { accountOf, bootSession, exhibition, fakeAuth } from '../../helpers'

// The stage and the catalog of the Director (spec 4.3, and "Polling" of 5.5), with the clock in the hands of the test.

const director = 'http://director.test'
const stageRoute = `GET ${director}/api/stage`
const runsRoute = `POST ${director}/api/runs`

let backend: FakeBackends
/** What GET /api/stage answers at the next poll. */
let answer: () => StageView

async function flush(): Promise<void> {
  for (let round = 0; round < 5; round++) {
    await vi.advanceTimersByTimeAsync(0)
  }
}

const advance = (milliseconds: number) => vi.advanceTimersByTimeAsync(milliseconds)

const releases: (() => void)[] = []

/** The stage store with one watcher, after its first answer. */
async function watched() {
  const stage = useStageStore()
  releases.push(stage.attach())
  await flush()
  return stage
}

/** A signed-in visitor whose calls of the 2S API are answered. */
async function signIn() {
  backend.get('http://api.test/api/v1/access/account', () => json(accountOf()))
  backend.get('http://api.test/api/v1/access/exhibition', () => json(exhibition))
  await bootSession(fakeAuth())
}

const applying = (id = 'run-0002') =>
  runOf({
    id,
    state: 'Applying',
    startedAt: new Date().toISOString(),
    appliedAt: null,
    restoresAt: null,
    restoredAt: null,
    steps: [{ id: 'prefix', outcome: 'Accepted', state: 'Pending', apply: null, restore: null }],
  })

beforeEach(() => {
  vi.useFakeTimers({ now: Date.parse('2026-12-01T10:00:00Z') })
  backend = fakeBackends()
  answer = () => stageOf()
  backend.get(`${director}/api/stage`, () => json(answer()))
})

afterEach(() => {
  for (const release of releases.splice(0)) {
    release()
  }
  vi.useRealTimers()
})

describe('the stage', () => {
  it('is asked every three seconds while a component watches it, and not at all otherwise', async () => {
    expect(stagePollMs).toBe(3000)
    const stage = useStageStore()
    await flush()
    await advance(30_000)
    expect(backend.calls).toEqual([])
    expect(stage.polling).toBe(false)

    const scope = effectScope()
    expect(scope.run(() => useStage())).toBe(stage)
    await flush()
    expect(backend.count(stageRoute)).toBe(1)
    expect(stage.stage).toEqual(stageOf())
    expect(stage.polling).toBe(true)

    await advance(stagePollMs - 1)
    expect(backend.count(stageRoute)).toBe(1)
    await advance(1)
    expect(backend.count(stageRoute)).toBe(2)
    await advance(stagePollMs * 2)
    expect(backend.count(stageRoute)).toBe(4)

    // The last one that watched is gone: the Director may sleep.
    scope.stop()
    await flush()
    await advance(30_000)
    expect(backend.count(stageRoute)).toBe(4)
    // No token ever goes with a read of the stage.
    expect(backend.calls.every((call) => !call.headers.has('Authorization'))).toBe(true)
  })

  it('is one poll for every component that watches it', async () => {
    const stage = useStageStore()
    const first = stage.attach()
    const second = stage.attach()
    releases.push(first, second)
    await flush()
    expect(stage.watchers).toBe(2)
    expect(backend.count(stageRoute)).toBe(1)

    first()
    first()
    await advance(stagePollMs)
    expect(backend.count(stageRoute)).toBe(2)
    expect(stage.watchers).toBe(1)
  })

  it('stops under the pause of the updates, and asks at once at Resume', async () => {
    await watched()
    const activity = useActivityStore()

    activity.pause()
    await flush()
    await advance(30_000)
    expect(backend.count(stageRoute)).toBe(1)

    activity.resume()
    await flush()
    expect(backend.count(stageRoute)).toBe(2)
  })

  it('says that the Director is waking up from two seconds without a first answer', async () => {
    expect(stageSlowAfterMs).toBe(2000)
    const first = deferred()
    backend.get(`${director}/api/stage`, () => first.promise)
    const stage = await watched()

    await advance(stageSlowAfterMs - 1)
    expect(stage.slow).toBe(false)
    await advance(1)
    expect(stage.slow).toBe(true)
    expect(stage.stage).toBeUndefined()

    first.resolve(json(stageOf()))
    await flush()
    expect(stage.slow).toBe(false)
    expect(stage.stage!.state).toBe('Free')
  })

  it('keeps the last good answer when a poll fails, and marks it', async () => {
    answer = () => stageOf((stage) => void (stage.recent = [runOf()]))
    const stage = await watched()
    backend.get(`${director}/api/stage`, networkFailure)

    await advance(stagePollMs)

    expect(stage.failure).toMatchObject({ backend: 'director', status: 0, code: 'Unreachable' })
    expect(stage.recent.map((run) => run.id)).toEqual(['run-0001'])

    backend.get(`${director}/api/stage`, () => json(answer()))
    await advance(stagePollMs)
    expect(stage.failure).toBeUndefined()
  })

  it('waits as long as a 429 says', async () => {
    const stage = await watched()
    backend.get(`${director}/api/stage`, () => problem(429, 'RateLimited', 'Slow down.', { retryAfterSeconds: 60 }))
    await advance(stagePollMs)
    expect(stage.waitSeconds).toBe(60)

    backend.get(`${director}/api/stage`, () => json(answer()))
    await advance(59_999)
    expect(backend.count(stageRoute)).toBe(2)
    await advance(1)
    expect(backend.count(stageRoute)).toBe(3)
    expect(stage.waitSeconds).toBeUndefined()
  })

  it('is live while the Director says so and the stage is watched', async () => {
    answer = () => stageOf((stage) => void (stage.live = true))
    const stage = useStageStore()
    expect(stage.live).toBe(false)

    const release = stage.attach()
    releases.push(release)
    await flush()
    expect(stage.live).toBe(true)

    // Nobody watches: what the stage said last is old news.
    release()
    await flush()
    expect(stage.live).toBe(false)
  })

  it('follows a run by its id: on stage first, then among the recent ones', async () => {
    const onStage = applying('run-0007')
    answer = () =>
      stageOf((stage) => {
        stage.state = 'Busy'
        stage.live = true
        stage.run = onStage
        stage.recent = [runOf()]
      })
    const stage = await watched()

    expect(stage.run!.id).toBe('run-0007')
    expect(stage.runById('run-0007')!.state).toBe('Applying')
    expect(stage.runById('run-0001')!.state).toBe('Restored')
    expect(stage.runById('run-0404')).toBeUndefined()
    expect(stage.runById(undefined)).toBeUndefined()

    // It ended: it left the stage and is the first of the recent runs, in the same answer.
    answer = () =>
      stageOf((next) => {
        next.live = true
        next.recent = [runOf({ id: 'run-0007' }), runOf()]
      })
    await advance(stagePollMs)

    expect(stage.run).toBeUndefined()
    expect(stage.runById('run-0007')!.state).toBe('Restored')
  })

  it('keeps the time of the Director between its answers', async () => {
    answer = () => stageOf(undefined, Date.parse('2031-05-05T05:05:05Z'))
    const stage = useStageStore()
    expect(stage.serverNow()).toBeUndefined()
    releases.push(stage.attach())
    await flush()

    await advance(1000)
    expect(stage.serverNow()).toBe(Date.parse('2031-05-05T05:05:06Z'))
  })
})

describe('a run of the visitor', () => {
  it("starts with the token, is this tab's own, and shows on stage before the next poll", async () => {
    await signIn()
    const stage = await watched()
    const started = applying()
    backend.post(`${director}/api/runs`, () => json(started, 201))
    backend.clearCalls()

    const run = await stage.start('kaboom')

    expect(run.id).toBe('run-0002')
    const post = backend.callsOf(runsRoute)[0]!
    expect(post.body).toEqual({ scenario: 'kaboom' })
    expect(post.headers.get('Authorization')).toBe('Bearer test-token')

    expect(stage.ownRunId).toBe('run-0002')
    expect(sessionStorage.getItem('2s-exhibition:own-run')).toBe('run-0002')
    expect(stage.isOwn(run)).toBe(true)
    expect(stage.isOwn(runOf())).toBe(false)
    expect(stage.isOwn(undefined)).toBe(false)
    expect(stage.stage).toMatchObject({ state: 'Busy', live: true, run: { id: 'run-0002', state: 'Applying' } })
    expect(stage.ownRun!.id).toBe('run-0002')

    // And the stage is asked at once, not three seconds later.
    await flush()
    expect(backend.count(stageRoute)).toBe(1)
  })

  it("is still the tab's own after a reload", async () => {
    sessionStorage.setItem('2s-exhibition:own-run', 'run-0001')
    answer = () => stageOf((stage) => void (stage.recent = [runOf()]))

    const stage = await watched()

    expect(stage.ownRunId).toBe('run-0001')
    expect(stage.ownRun!.state).toBe('Restored')
    stage.setOwnRun(undefined)
    expect(sessionStorage.getItem('2s-exhibition:own-run')).toBeNull()
    expect(stage.ownRun).toBeUndefined()
  })

  it('takes the stage of a 409 StageBusy, so the page shows what plays instead', async () => {
    await signIn()
    const stage = await watched()
    const busy = stageOf((next) => {
      next.state = 'Busy'
      next.live = true
      next.run = applying('run-0009')
    })
    backend.post(`${director}/api/runs`, () =>
      problem(409, 'StageBusy', 'Another scenario is on stage. One anvil at a time.', { stage: busy }),
    )

    const failure = (await stage.start('kaboom').catch((error: unknown) => error)) as BackendError

    expect(failure).toMatchObject({ status: 409, code: 'StageBusy' })
    expect(stage.stage).toEqual(busy)
    expect(stage.ownRunId).toBeUndefined()
    expect(stage.isOwn(stage.run)).toBe(false)
  })

  it('closes Start for as long as a limit says', async () => {
    await signIn()
    const stage = await watched()
    backend.post(`${director}/api/runs`, () =>
      problem(429, 'TooSoon', 'The stage needs a breath between two runs.', { retryAfterSeconds: 20 }),
    )
    expect(stage.startWaitSeconds()).toBe(0)

    const failure = (await stage.start('kaboom').catch((error: unknown) => error)) as BackendError

    expect(failure).toMatchObject({ status: 429, code: 'TooSoon', retryAfterSeconds: 20 })
    expect(stage.startWaitSeconds()).toBe(20)
    await advance(12_500)
    expect(stage.startWaitSeconds()).toBe(8)
    await advance(7500)
    expect(stage.startWaitSeconds()).toBe(0)

    // A start that works opens it for good.
    backend.post(`${director}/api/runs`, () => json(applying(), 201))
    await stage.start('kaboom')
    expect(stage.startBlockedUntil).toBeUndefined()
  })

  it('closes Start of one scenario only when that scenario had its share of the day', async () => {
    await signIn()
    const stage = await watched()
    backend.post(`${director}/api/runs`, () =>
      problem(429, 'ScenarioLimit', 'This scenario has had its share of today. The others are still fresh.', {
        retryAfterSeconds: 30_000,
      }),
    )

    const failure = (await stage.start('kaboom').catch((error: unknown) => error)) as BackendError

    expect(failure).toMatchObject({ status: 429, code: 'ScenarioLimit', retryAfterSeconds: 30_000 })
    expect(stage.startWaitSeconds('kaboom')).toBe(30_000)
    // The others are still fresh, and so is the stage.
    expect(stage.startWaitSeconds('slow-skates')).toBe(0)
    expect(stage.startWaitSeconds()).toBe(0)
    expect(stage.startBlockedUntil).toBeUndefined()

    // A limit of the visitor closes every Start; a scenario waits for the longer of the two.
    backend.post(`${director}/api/runs`, () =>
      problem(429, 'TooSoon', 'The stage needs a breath between two runs.', { retryAfterSeconds: 20 }),
    )
    await stage.start('slow-skates').catch(() => undefined)
    expect(stage.startWaitSeconds('slow-skates')).toBe(20)
    expect(stage.startWaitSeconds('gif-freeze')).toBe(20)
    expect(stage.startWaitSeconds('kaboom')).toBe(30_000)

    await advance(20_000)
    expect(stage.startWaitSeconds('slow-skates')).toBe(0)
    expect(stage.startWaitSeconds('kaboom')).toBe(29_980)

    // A start of another scenario that works leaves the scenario's own wait as it is.
    backend.post(`${director}/api/runs`, () => json(applying(), 201))
    await stage.start('slow-skates')
    expect(stage.startWaitSeconds('kaboom')).toBe(29_980)
  })

  it('ends a pause of the updates: a run that nobody watches helps nobody', async () => {
    await signIn()
    const stage = await watched()
    const activity = useActivityStore()
    activity.pause()
    await flush()
    backend.post(`${director}/api/runs`, () => json(applying(), 201))

    await stage.start('kaboom')
    await flush()

    expect(activity.paused).toBe(false)
    expect(stage.polling).toBe(true)
  })

  it('is put back by its id, and the stage is asked at once', async () => {
    await signIn()
    const applied = { ...applying(), state: 'Applied' as const }
    answer = () =>
      stageOf((stage) => {
        stage.state = 'Busy'
        stage.run = applied
      })
    sessionStorage.setItem('2s-exhibition:own-run', 'run-0002')
    const stage = await watched()
    backend.post(`${director}/api/runs/run-0002/restore`, () =>
      json({ ...applied, state: 'Restoring', restoring: true }, 202),
    )
    backend.clearCalls()

    const restoring = await stage.restore()

    expect(restoring.state).toBe('Restoring')
    expect(stage.run).toMatchObject({ id: 'run-0002', state: 'Restoring', restoring: true })
    await flush()
    expect(backend.count(stageRoute)).toBe(1)
  })

  it('says what the Director said when a run cannot be put back', async () => {
    await signIn()
    const stage = await watched()
    backend.post(`${director}/api/runs/run-0001/restore`, () =>
      problem(403, 'NotYours', "That run is somebody else's. Only they can put it back early."),
    )

    const failure = (await stage.restore('run-0001').catch((error: unknown) => error)) as BackendError
    expect(failure).toMatchObject({ status: 403, code: 'NotYours' })

    // Without a run of its own the tab has nothing to put back, and asks nobody.
    backend.clearCalls()
    const none = (await stage.restore().catch((error: unknown) => error)) as BackendError
    expect(none.detail).toBe('This tab started no run.')
    expect(backend.calls).toEqual([])
  })
})

describe('the catalog of scenarios', () => {
  const scenariosRoute = `GET ${director}/api/scenarios`

  beforeEach(() => {
    backend.get(`${director}/api/scenarios`, () => json(scenarios))
  })

  it('is read once for the whole app, and again on demand', async () => {
    const catalog = useScenariosStore()
    expect(catalog.status).toBe('idle')

    const both = Promise.all([catalog.load(), catalog.load()])
    expect(catalog.status).toBe('loading')
    await both

    expect(backend.count(scenariosRoute)).toBe(1)
    expect(catalog.status).toBe('ready')
    expect(catalog.scenarios).toHaveLength(10)

    await catalog.load()
    expect(backend.count(scenariosRoute)).toBe(1)

    await catalog.reload()
    expect(backend.count(scenariosRoute)).toBe(2)
  })

  it('reads again with every page that opens while a scenario rests, and keeps the catalog once all play', async () => {
    const reason = 'The platform no longer lets the Director write, so nothing can be played.'
    const resting = (rests: (id: string) => boolean) => ({
      ...scenarios,
      scenarios: scenarios.scenarios.map((scenario) =>
        rests(scenario.id) ? { ...scenario, available: false, unavailable: reason } : scenario,
      ),
    })
    backend.get(`${director}/api/scenarios`, () => json(resting(() => true)))
    const catalog = useScenariosStore()

    await catalog.load()
    expect(catalog.scenarios.every((scenario) => !scenario.available)).toBe(true)
    expect(backend.count(scenariosRoute)).toBe(1)

    // The Director started again and one scenario still rests: the next page that opens sees it, and asks on.
    backend.get(`${director}/api/scenarios`, () => json(resting((id) => id === 'kaboom')))
    const reading = catalog.load()
    // The old catalog stays on the page while the read runs.
    expect(catalog.status).toBe('ready')
    expect(catalog.scenarios).toHaveLength(10)
    await reading
    expect(backend.count(scenariosRoute)).toBe(2)
    expect(catalog.byId('kaboom')!.available).toBe(false)
    expect(catalog.byId('slow-skates')!.available).toBe(true)

    backend.get(`${director}/api/scenarios`, () => json(scenarios))
    await catalog.load()
    expect(backend.count(scenariosRoute)).toBe(3)
    expect(catalog.byId('kaboom')!.available).toBe(true)

    // Everything plays: the catalog is kept, as before.
    await catalog.load()
    await catalog.load()
    expect(backend.count(scenariosRoute)).toBe(3)
  })

  it('knows the first scenario, any scenario by its id, and the next one', async () => {
    const catalog = useScenariosStore()
    expect(catalog.first).toBeUndefined()
    await catalog.load()

    expect(catalog.first!.id).toBe('kaboom')
    expect(catalog.byId('nine-lives')!.steps.map((step) => step.outcome)).toEqual(['Refused', 'Accepted'])
    expect(catalog.byId('nope')).toBeUndefined()
    expect(catalog.byId(undefined)).toBeUndefined()
    expect(catalog.next('kaboom')!.id).toBe('slow-skates')
    // After the last one comes the first.
    expect(catalog.next('rebrand-acme')!.id).toBe('kaboom')
    expect(catalog.next('nope')).toBeUndefined()
  })

  it('names the view of the stage to the session, and builds the links of a scenario in it', async () => {
    backend.get(`${director}/api/scenarios`, () =>
      json({ ...scenarios, stage: { ...scenarios.stage, view: 'rehearsal' } }),
    )
    const catalog = useScenariosStore()
    expect(catalog.adminLinkOf({ path: 'annotations' })).toBeUndefined()

    await catalog.load()

    expect(useSessionStore().stageView).toBe('rehearsal')
    expect(catalog.stageScope).toEqual({ organization: 'fourth-wall', project: 'toons-and-tyrants', view: 'rehearsal' })
    expect(catalog.adminLinkOf(catalog.first!.admin[0]!)).toBe(
      'http://admin.test/fourth-wall/toons-and-tyrants/rehearsal/modeling/compare?key=usg.acme.crm&to=default',
    )
  })

  it('says why it did not come, and keeps the old catalog when a later read fails', async () => {
    backend.get(`${director}/api/scenarios`, networkFailure)
    const catalog = useScenariosStore()

    await catalog.load()
    expect(catalog.status).toBe('failed')
    expect(catalog.failure).toMatchObject({ code: 'Unreachable', detail: 'The Director cannot be reached.' })

    backend.get(`${director}/api/scenarios`, () => json(scenarios))
    await catalog.load()
    expect(catalog.status).toBe('ready')
    expect(catalog.failure).toBeUndefined()

    backend.get(`${director}/api/scenarios`, () => problem(503, 'PlatformUnavailable', 'Later.'))
    await catalog.reload()
    expect(catalog.scenarios).toHaveLength(10)
    expect(catalog.status).toBe('ready')
    expect(catalog.failure).toMatchObject({ status: 503 })
  })

  it('says that the Director is waking up from two seconds without an answer', async () => {
    const slow = deferred()
    backend.get(`${director}/api/scenarios`, () => slow.promise)
    const catalog = useScenariosStore()

    const loading = catalog.load()
    await advance(1999)
    expect(catalog.slow).toBe(false)
    await advance(1)
    expect(catalog.slow).toBe(true)

    slow.resolve(json(scenarios))
    await loading
    expect(catalog.slow).toBe(false)
    expect(catalog.loading).toBe(false)
  })

  it('is its own in every app: a new one reads again', async () => {
    await useScenariosStore().load()
    setActivePinia(createPinia())

    await useScenariosStore().load()

    expect(backend.count(scenariosRoute)).toBe(2)
  })
})
