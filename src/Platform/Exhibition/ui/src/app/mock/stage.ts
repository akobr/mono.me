import {
  scenariosAnswerSchema,
  type RunStep,
  type RunView,
  type Scenario,
  type ScenariosAnswer,
  type StageView,
  type WriteRecord,
  type WriteRequest,
} from '@/api/director-schemas'
import type { AppName } from '@/utils/apps'
import scenariosFixture from './fixtures/scenarios.json'

/**
 * The stage of the mock Director. A run is kept as its few facts (which scenario, who started it, when, how long it
 * holds, when it was put back early), and everything else is worked out from the clock when somebody asks: the state
 * of the run, the record of every step, what the tenants show. So nothing runs in the background, a reload keeps a
 * run (the facts are in sessionStorage), and a test moves the clock instead of waiting.
 *
 * It plays the catalog of the fixture scenarios.json, which is the real Director's answer.
 */

/** How long the mock platform takes to answer a write of a step. */
export const mockStepMs = 600
/** How long a restore of a step takes. */
export const mockRestoreMs = 400
/** The stage stays live this long after a run ended, as the real one. */
export const mockLiveAfterMs = 60_000
/** The Director shows this many ended runs. */
const recentRuns = 5
/** A run cannot hold longer than this, as in the real catalog. */
const maxHoldSeconds = 120

/** The message of the one refused step of the catalog (nine-lives): the platform's sentence and the schema's first error. */
const refusedBySchema =
  'One or more existing configurations are not compliant with the provided schema. #/hr.survivalTracking.livesPerEmployee: NumberTooBig'

/** Who started a run: this tab's visitor, or somebody else (window.exhibitionMock.startRunAsOther). */
export type MockRunner = 'me' | 'other'

/** The facts of a run. */
interface MockRun {
  id: string
  scenario: string
  by: MockRunner
  startedAt: number
  holdSeconds: number
  /** When the visitor put it back before its hold ended. */
  restoreAt?: number
  /** The index of the step that the mock platform turns down (failNextRun): the run fails there and is put back. */
  failsAt?: number
}

interface MockStageState {
  /** The runs, the newest first: the one on stage and the ended ones. */
  runs: MockRun[]
  counter: number
  /** The hold of the next runs in seconds, in place of each scenario's own (setHold). */
  hold?: number
  /** The code of the problem that the next start answers, once (failNextStart). */
  nextStartFailure?: MockStartFailure
  /** The next run fails at its first step that is meant to be accepted, once (failNextRun). */
  nextRunFails?: boolean
  /** The stage is still being set (stagePreparing): no run can start. */
  preparing?: boolean
}

const storageKey = '2s-exhibition:mock-stage'

let catalog: ScenariosAnswer | undefined

/** The catalog of the mock: the fixture, checked against the contract once. */
export function mockCatalog(): ScenariosAnswer {
  catalog ??= scenariosAnswerSchema.parse(scenariosFixture)
  return catalog
}

export const mockScenario = (id: string): Scenario | undefined =>
  mockCatalog().scenarios.find((scenario) => scenario.id === id)

function load(): MockStageState {
  try {
    const stored = JSON.parse(sessionStorage.getItem(storageKey) ?? 'null') as MockStageState | null
    if (stored && Array.isArray(stored.runs)) {
      return stored
    }
  } catch {
    // a broken entry: start over
  }
  return { runs: [], counter: 0 }
}

function save(state: MockStageState): void {
  sessionStorage.setItem(storageKey, JSON.stringify(state))
}

function update(change: (state: MockStageState) => void): MockStageState {
  const state = load()
  change(state)
  save(state)
  return state
}

/** Forgets every run and every hook: the stage is free and at its baseline. */
export function resetMockStage(): void {
  sessionStorage.removeItem(storageKey)
}

const iso = (milliseconds: number) => new Date(milliseconds).toISOString().replace('.000Z', 'Z')

/** The times of a run, from its facts. */
function timesOf(run: MockRun, scenario: Scenario) {
  const stepDone = scenario.steps.map((_, index) => run.startedAt + (index + 1) * mockStepMs)
  // A run that fails stops at its failed step: nothing is applied, and the restore starts there.
  const failedAt = run.failsAt === undefined ? undefined : stepDone[run.failsAt]
  const lastSent = run.failsAt ?? scenario.steps.length - 1
  const appliedAt = run.startedAt + scenario.steps.length * mockStepMs
  const restoreStart =
    failedAt ?? Math.max(appliedAt, Math.min(appliedAt + run.holdSeconds * 1000, run.restoreAt ?? Infinity))

  // The restores go in reverse order, the failed step included: a write can fail after it was stored. A Refused
  // step stored nothing and has none.
  const restoreDone: (number | undefined)[] = scenario.steps.map(() => undefined)
  let cursor = restoreStart
  for (let index = lastSent; index >= 0; index--) {
    if (scenario.steps[index]!.restore) {
      cursor += mockRestoreMs
      restoreDone[index] = cursor
    }
  }

  return {
    stepDone,
    failedAt,
    appliedAt,
    restoresAt: appliedAt + run.holdSeconds * 1000,
    restoreStart,
    restoredAt: cursor,
    restoreDone,
  }
}

/** Only a configuration patch names a new version of its document. */
const versionOf = (request: WriteRequest, version: number) =>
  request.contentType === 'application/json-patch+json' ? version : null

/** How the mock platform answered a write: it took it, refused it by a schema as planned, or turned it down. */
type MockVerdict = 'accepted' | 'refused' | 'rejected'

const responses: Record<MockVerdict, WriteRecord['response']> = {
  accepted: { status: 200, code: null, message: null },
  refused: { status: 409, code: null, message: refusedBySchema },
  rejected: { status: 422, code: 'UnprocessableEntity', message: null },
}

function recordOf(
  request: WriteRequest,
  at: number,
  order: number,
  verdict: MockVerdict,
  version: number,
): WriteRecord {
  return {
    request,
    response: responses[verdict],
    durationMs: 180 + order * 20,
    attempts: 1,
    version: verdict === 'accepted' ? versionOf(request, version) : null,
    at: iso(at),
  }
}

/** A run as the Director answers it at a moment. */
function runViewAt(run: MockRun, scenario: Scenario, now: number): RunView {
  const times = timesOf(run, scenario)

  const failed = times.failedAt !== undefined && now >= times.failedAt

  const steps = scenario.steps.map((step, index): RunStep => {
    const sendingFrom = run.startedAt + index * mockStepMs
    const done = times.stepDone[index]!
    const restored = times.restoreDone[index]
    const fails = index === run.failsAt
    // The steps after a failed one are never sent.
    const sent = run.failsAt === undefined || index <= run.failsAt
    const verdict: MockVerdict = fails ? 'rejected' : step.outcome === 'Refused' ? 'refused' : 'accepted'

    return {
      id: step.id,
      outcome: step.outcome,
      // The answer of a start has every step Pending, as the real one: the first write goes out a moment later.
      state: !sent ? 'Pending' : now >= done ? (fails ? 'Failed' : 'Done') : now > sendingFrom ? 'Sending' : 'Pending',
      apply: sent && now >= done ? recordOf(step.apply, done, index, verdict, 2) : null,
      restore:
        step.restore && restored !== undefined && now >= restored
          ? recordOf(step.restore, restored, index, 'accepted', 3)
          : null,
    }
  })

  const applied = times.failedAt === undefined && now >= times.appliedAt
  const state = failed
    ? 'Failed'
    : now < times.appliedAt
      ? 'Applying'
      : now < times.restoreStart
        ? 'Applied'
        : now < times.restoredAt
          ? 'Restoring'
          : 'Restored'

  return {
    id: run.id,
    scenario: run.scenario,
    state,
    // True while restores are on their way: of a run that is put back, and of a failed one.
    restoring: now >= times.restoreStart && now < times.restoredAt,
    startedAt: iso(run.startedAt),
    appliedAt: applied ? iso(times.appliedAt) : null,
    restoresAt: applied ? iso(times.restoresAt) : null,
    restoredAt: now >= times.restoredAt ? iso(times.restoredAt) : null,
    error: failed
      ? {
          step: scenario.steps[run.failsAt!]!.id,
          code: 'StepRejected',
          message: 'The platform turned this write down, so the run stopped.',
        }
      : null,
    steps,
  }
}

interface PlayedRun {
  run: MockRun
  scenario: Scenario
  restoredAt: number
}

/** The runs whose scenario the catalog still has, the newest first. */
function played(state: MockStageState): PlayedRun[] {
  return state.runs.flatMap((run) => {
    const scenario = mockScenario(run.scenario)
    return scenario ? [{ run, scenario, restoredAt: timesOf(run, scenario).restoredAt }] : []
  })
}

/** GET /api/stage of the mock at a moment. */
export function mockStageAt(now: number): StageView {
  const state = load()
  const runs = played(state).filter((entry) => entry.run.startedAt <= now)
  const onStage = runs.find((entry) => now < entry.restoredAt)
  const ended = runs.filter((entry) => now >= entry.restoredAt)
  const lastEnd = Math.max(-Infinity, ...ended.map((entry) => entry.restoredAt))

  return {
    state: onStage ? 'Busy' : state.preparing ? 'Preparing' : 'Free',
    // Live while the stage is busy or being set, and for a minute after a run, as the real one.
    live: onStage !== undefined || state.preparing === true || now < lastEnd + mockLiveAfterMs,
    run: onStage ? runViewAt(onStage.run, onStage.scenario, now) : null,
    recent: ended.slice(0, recentRuns).map((entry) => runViewAt(entry.run, entry.scenario, now)),
    now: iso(now),
  }
}

/**
 * Whether the stage is live: busy, being set, or a run ended less than a minute ago. The applications then read at
 * their fast pace.
 */
export const mockLiveAt = (now: number): boolean => mockStageAt(now).live

/**
 * What the runs changed in the tenants of an application at a moment: the `expect` values of every effect of a step
 * that is done and not put back yet, by tenant key and path (`status` too). Nothing for a stage at its baseline.
 */
export function mockOverridesAt(app: AppName, at: number): Record<string, Record<string, unknown>> {
  const overrides: Record<string, Record<string, unknown>> = {}

  // The oldest first, so a newer run wins; only one is ever on stage.
  for (const { run, scenario } of played(load()).toReversed()) {
    const times = timesOf(run, scenario)

    scenario.steps.forEach((step, index) => {
      const restored = times.restoreDone[index]
      // A step that failed, and the steps after it, changed nothing.
      const stored = run.failsAt === undefined || index < run.failsAt
      if (
        !stored ||
        step.outcome !== 'Accepted' ||
        at < times.stepDone[index]! ||
        (restored !== undefined && at >= restored)
      ) {
        return
      }

      for (const effect of step.effects) {
        if (effect.app !== app) {
          continue
        }
        for (const tenant of effect.tenants) {
          overrides[tenant] = { ...overrides[tenant], ...effect.expect }
        }
      }
    })
  }

  return overrides
}

/** Why the mock Director did not start a run: the codes of its problems. */
export type MockStartFailure =
  'ScenarioNotFound' | 'StageBusy' | 'TooSoon' | 'PlatformUnavailable' | 'ScenarioUnavailable'

/** What a start of a run came to in the mock. */
export type MockStart = { ok: true; run: RunView } | { ok: false; code: MockStartFailure }

/** POST /api/runs of the mock: starts a run unless one is on stage. The hold is the scenario's own, or setHold's. */
export function startMockRun(scenarioId: string, by: MockRunner, now: number): MockStart {
  const scenario = mockScenario(scenarioId)
  if (!scenario) {
    return { ok: false, code: 'ScenarioNotFound' }
  }

  const before = load()
  if (before.nextStartFailure !== undefined) {
    const code = before.nextStartFailure
    update((state) => {
      delete state.nextStartFailure
    })
    return { ok: false, code }
  }
  if (mockStageAt(now).state !== 'Free') {
    return { ok: false, code: 'StageBusy' }
  }

  const state = update((next) => {
    // The step that fails is the first one the platform should take: a Refused step is meant to be turned down.
    const failsAt = next.nextRunFails ? scenario.steps.findIndex((step) => step.outcome === 'Accepted') : -1
    delete next.nextRunFails

    next.counter++
    next.runs = [
      {
        id: `run-${String(next.counter).padStart(4, '0')}`,
        scenario: scenario.id,
        by,
        startedAt: now,
        holdSeconds: Math.min(maxHoldSeconds, next.hold ?? scenario.holdSeconds),
        ...(failsAt >= 0 ? { failsAt } : {}),
      },
      ...next.runs,
    ].slice(0, recentRuns + 1)
  })

  return { ok: true, run: runViewAt(state.runs[0]!, scenario, now) }
}

/** What Put it back came to in the mock. */
export type MockRestore = { ok: true; run: RunView } | { ok: false; code: 'NotYours' | 'RunNotApplied' }

/** POST /api/runs/{id}/restore of the mock: only the run on stage, only while it holds, only by who started it. */
export function restoreMockRun(id: string, by: MockRunner, now: number): MockRestore {
  const entry = played(load()).find((candidate) => candidate.run.id === id)
  if (!entry || runViewAt(entry.run, entry.scenario, now).state !== 'Applied') {
    return { ok: false, code: 'RunNotApplied' }
  }
  if (entry.run.by !== by) {
    return { ok: false, code: 'NotYours' }
  }

  const state = update((next) => {
    const run = next.runs.find((candidate) => candidate.id === id)
    if (run) {
      run.restoreAt = now
    }
  })

  return {
    ok: true,
    run: runViewAt(
      state.runs.find((run) => run.id === id)!,
      entry.scenario,
      now,
    ),
  }
}

/** The hold of the runs that start from now on, in seconds; undefined gives each scenario its own again. */
export function setMockHold(seconds: number | undefined): void {
  update((state) => {
    if (seconds === undefined) {
      delete state.hold
    } else {
      state.hold = Math.max(0, seconds)
    }
  })
}

/** The next start answers this problem instead of starting, once. */
export function failNextMockStart(code: MockStartFailure): void {
  update((state) => {
    state.nextStartFailure = code
  })
}

/** The next run fails at its first step that the platform should take, and is put back, once. */
export function failNextMockRun(): void {
  update((state) => {
    state.nextRunFails = true
  })
}

/** The stage is still being set (false: it is ready): its state is Preparing, and a start answers 409 StageBusy. */
export function setMockPreparing(preparing: boolean): void {
  update((state) => {
    if (preparing) {
      state.preparing = true
    } else {
      delete state.preparing
    }
  })
}
