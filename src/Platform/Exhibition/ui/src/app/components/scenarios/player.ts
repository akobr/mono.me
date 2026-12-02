import {
  directorErrorCodes,
  type RunStep,
  type RunView,
  type Scenario,
  type ScenarioStep,
  type StageView,
  type WriteRecord,
  type WriteRequest,
} from '@/api/director-schemas'
import type { BackendError } from '@/api/errors'
import { appPath, type AppName } from '@/utils/apps'
import { playerTexts, problemTitle } from './scenario-texts'

/**
 * The scenario player as pure functions (spec 5.6): where the player stands, from the stage and the run it follows;
 * whether Start is open and why not; the countdown of a hold; how a step of a run reads. Nothing here keeps state
 * or reads a clock: the components feed it, and a test feeds it the same way.
 */

/**
 * Where the player stands:
 * - `asking`: the stage has not answered yet;
 * - `preparing`: the Director is setting the stage;
 * - `free`: nothing plays, and the player follows no run;
 * - `busy`: a run of another scenario is on stage;
 * - `applying`, `applied`, `restoring`: the run that the player follows is on stage;
 * - `restored`, `failed`: the run that the player follows ended, and the stage is free again.
 */
export type PlayerPhase =
  'asking' | 'preparing' | 'free' | 'busy' | 'applying' | 'applied' | 'restoring' | 'restored' | 'failed'

/**
 * Why Start is closed:
 * - `asking`, `preparing`, `busy`: the stage is not free;
 * - `playing`: this scenario is on stage already;
 * - `unavailable`: the Director rests the scenario;
 * - `waiting`: the Director asked to wait (a 429);
 * - `starting`: a start is on its way;
 * - `waking`: an application of the scenario has not answered yet;
 * - `checking`: the sign-in still boots, so nobody knows yet whether the visitor may start.
 */
export type StartBlock =
  'asking' | 'preparing' | 'busy' | 'playing' | 'unavailable' | 'waiting' | 'starting' | 'waking' | 'checking'

export interface PlayerInput {
  /** The scenario of the player. */
  scenario: Pick<Scenario, 'id' | 'available'> | undefined
  /** The last answer of GET /api/stage. */
  stage: Pick<StageView, 'state' | 'run'> | undefined
  /** The run that the player follows by its id: on stage, or among the recent ones. */
  run: RunView | undefined
  /** The id of the run that this tab started. */
  ownRunId: string | undefined
  /** The visitor may start a run: signed in, and a member while the exhibition is offered. */
  canStart: boolean
  /** The sign-in, the account or the exhibition is still being read: `canStart` is not final yet. */
  checking: boolean
  /** Every application of the scenario answered GET /api/tenants. */
  appsReady: boolean
  /** The seconds the Director asked to wait before the next start; 0 when it asked for none. */
  waitSeconds: number
  /** A start is on its way. */
  starting: boolean
}

export interface PlayerView {
  phase: PlayerPhase
  /** The followed run is on stage. */
  playing: boolean
  /** The followed run failed: while its restore is still tried (`restoring`), and after (`failed`). */
  failed: boolean
  /** The followed run is the one this tab started. */
  own: boolean
  /** The run of another scenario that is on stage (`busy`). */
  other: RunView | undefined
  /** Why Start is closed; undefined while it is open. */
  blocked: StartBlock | undefined
  /**
   * Start is open, but the visitor has no account or no membership: it leads to the wizard, to the account step or,
   * for somebody who is signed in, to the exhibition step.
   */
  needsAccount: boolean
  /** Put it back is offered: the visitor's own run, while it holds. */
  canPutBack: boolean
}

/** Where the player stands and what its buttons may do. */
export function playerView(input: PlayerInput): PlayerView {
  const { scenario, stage, run } = input
  const onStage = stage?.run ?? undefined
  const playing = run !== undefined && onStage?.id === run.id
  const own = run !== undefined && run.id === input.ownRunId

  let phase: PlayerPhase
  if (!stage) {
    phase = 'asking'
  } else if (run && playing) {
    // A failed run stays on stage only while its restore is still tried.
    phase =
      run.state === 'Applying'
        ? 'applying'
        : run.state === 'Applied'
          ? 'applied'
          : run.state === 'Restored'
            ? 'restored'
            : 'restoring'
  } else if (onStage) {
    phase = 'busy'
  } else if (stage.state === 'Preparing') {
    phase = 'preparing'
  } else if (run) {
    phase = run.state === 'Failed' ? 'failed' : run.state === 'Restored' ? 'restored' : 'free'
  } else {
    phase = stage.state === 'Busy' ? 'busy' : 'free'
  }

  const stageBlock: StartBlock | undefined =
    phase === 'asking' || phase === 'preparing' || phase === 'busy'
      ? phase
      : phase === 'applying' || phase === 'applied' || phase === 'restoring'
        ? 'playing'
        : undefined

  const blocked: StartBlock | undefined =
    stageBlock ??
    (scenario?.available === false
      ? 'unavailable'
      : input.waitSeconds > 0
        ? 'waiting'
        : input.starting
          ? 'starting'
          : input.canStart
            ? input.appsReady
              ? undefined
              : 'waking'
            : // A visitor without an account is sent to the wizard: no application has to answer for that. One
              // whose sign-in still boots is not sent anywhere yet.
              input.checking
              ? 'checking'
              : undefined)

  return {
    phase,
    playing,
    failed: run?.state === 'Failed' && (phase === 'restoring' || phase === 'failed'),
    own,
    other: phase === 'busy' ? onStage : undefined,
    blocked,
    needsAccount: blocked === undefined && !input.canStart,
    canPutBack: playing && own && run.state === 'Applied',
  }
}

/**
 * The run that a player takes up when it opens: the one on stage when it plays this scenario; otherwise the newest
 * ended run, when it was of this scenario and ended less than `recentMs` ago. So a visitor who reloads right after a
 * restore still sees the run end, and one who comes back an hour later sees a fresh stage.
 */
export function runToFollow(
  scenarioId: string | undefined,
  stage: Pick<StageView, 'run' | 'recent'> | undefined,
  now: number | undefined,
  recentMs = 60_000,
): RunView | undefined {
  if (scenarioId === undefined || !stage) {
    return undefined
  }
  if (stage.run) {
    return stage.run.scenario === scenarioId ? stage.run : undefined
  }

  const newest = stage.recent[0]
  if (!newest || newest.scenario !== scenarioId || now === undefined) {
    return undefined
  }

  const ended = Date.parse(newest.restoredAt ?? newest.startedAt)
  return now - ended < recentMs ? newest : undefined
}

/** The milliseconds until a run is put back, on the Director's clock; undefined while that is not known. */
export function holdLeftMs(run: Pick<RunView, 'restoresAt'> | undefined, now: number | undefined): number | undefined {
  if (!run?.restoresAt || now === undefined) {
    return undefined
  }
  const restoresAt = Date.parse(run.restoresAt)
  return Number.isNaN(restoresAt) ? undefined : Math.max(0, restoresAt - now)
}

/** How much of a hold is over, from 0 to 1; undefined while the run does not hold. */
export function holdFraction(
  run: Pick<RunView, 'appliedAt' | 'restoresAt'> | undefined,
  now: number | undefined,
): number | undefined {
  if (!run?.appliedAt || !run.restoresAt || now === undefined) {
    return undefined
  }
  const from = Date.parse(run.appliedAt)
  const to = Date.parse(run.restoresAt)
  return to > from ? Math.min(1, Math.max(0, (now - from) / (to - from))) : 1
}

/** A countdown in the fewest words: "42 s", "1 min 05 s". It never shows less than a second while time is left. */
export function formatCountdown(milliseconds: number): string {
  const seconds = Math.max(0, Math.ceil(milliseconds / 1000))
  if (seconds < 60) {
    return `${seconds} s`
  }
  return `${Math.floor(seconds / 60)} min ${String(seconds % 60).padStart(2, '0')} s`
}

/** A wait of a 429 in words: "20 seconds", "12 minutes", "3 hours". A daily limit waits until midnight. */
export function formatWait(seconds: number): string {
  const whole = Math.max(1, Math.ceil(seconds))
  if (whole < 90) {
    return `${whole} ${whole === 1 ? 'second' : 'seconds'}`
  }

  const minutes = Math.ceil(whole / 60)
  if (minutes < 90) {
    return `${minutes} minutes`
  }
  return `${Math.ceil(minutes / 60)} hours`
}

/** The number of the step that a run is at, from 1: the first one that is not done, or the last. */
export function currentStepNumber(run: Pick<RunView, 'steps'>): number {
  const index = run.steps.findIndex((step) => step.state !== 'Done')
  return index < 0 ? Math.max(1, run.steps.length) : index + 1
}

/**
 * How a step of the script reads during a run: `none` while no run is followed; `refused` for a step that the
 * platform refused as the script wants, which is an outcome and no failure.
 */
export type StepMark = 'none' | 'pending' | 'sending' | 'done' | 'refused' | 'failed'

export function stepMark(step: Pick<ScenarioStep, 'outcome'>, played: Pick<RunStep, 'state'> | undefined): StepMark {
  switch (played?.state) {
    case undefined:
      return 'none'
    case 'Pending':
      return 'pending'
    case 'Sending':
      return 'sending'
    case 'Failed':
      return 'failed'
    case 'Done':
      return step.outcome === 'Refused' ? 'refused' : 'done'
  }
  return 'none'
}

/** What a record of a write says in a line: the status, the duration, the attempts, the new version. */
export function recordFacts(record: WriteRecord): string[] {
  const texts = playerTexts.script
  const { status, code } = record.response

  return [
    // A status of 0 says that no answer came; the code then says how: Timeout, Unreachable or Failed.
    status === 0 ? texts.noAnswer(code) : code ? `${texts.status(status)} ${code}` : texts.status(status),
    texts.duration(Math.round(record.durationMs)),
    texts.attempts(record.attempts),
    ...(record.version === null ? [] : [texts.version(record.version)]),
  ]
}

/** The body of a call, pretty printed; empty without one. */
export function bodyText(body: unknown): string {
  return body === undefined || body === null ? '' : JSON.stringify(body, null, 2)
}

/** A call as text, the way an HTTP client takes it: the request line, the content type, the body. */
export function callText(request: WriteRequest): string {
  const body = bodyText(request.body)
  return [
    `${request.method} ${request.path}`,
    ...(request.contentType ? [`Content-Type: ${request.contentType}`] : []),
    ...(body ? ['', body] : []),
  ].join('\n')
}

/** A way into an application while a change is applied: the first tenant of its first effect. */
export interface TryLink {
  app: AppName
  tenantKey: string
  to: { path: string; query: { tenant: string } }
}

/** One link per application of the scenario, in the order of the script. */
export function tryLinks(scenario: Pick<Scenario, 'steps'>): TryLink[] {
  const links = new Map<AppName, TryLink>()

  for (const effect of scenario.steps.flatMap((step) => step.effects)) {
    const tenantKey = effect.tenants[0]
    if (tenantKey !== undefined && !links.has(effect.app)) {
      links.set(effect.app, {
        app: effect.app,
        tenantKey,
        to: { path: appPath(effect.app), query: { tenant: tenantKey } },
      })
    }
  }

  return [...links.values()]
}

/** The applications that a scenario's effects name, each once, in the order of the script. */
export function appsOf(scenario: Pick<Scenario, 'steps'>): AppName[] {
  return [...new Set(scenario.steps.flatMap((step) => step.effects.map((effect) => effect.app)))]
}

/** A refusal of the Director as the player shows it. */
export interface PlayerProblem {
  code: string
  title: string
  /** The Director's own words, or a fixed text of the SPA when no answer came. */
  text: string
  /** The wait of a 429 in words, as the Director asked for it. */
  wait?: string
  color: 'warning' | 'error'
}

// A refusal that the Director means: the stage, the limits, the sign-in. Everything else is a failure.
const refusals: readonly string[] = [
  directorErrorCodes.unauthorized,
  directorErrorCodes.stageBusy,
  directorErrorCodes.scenarioUnavailable,
  directorErrorCodes.tooSoon,
  directorErrorCodes.visitorLimit,
  directorErrorCodes.scenarioLimit,
  directorErrorCodes.dailyLimit,
  directorErrorCodes.rateLimited,
  directorErrorCodes.notYours,
  directorErrorCodes.runNotApplied,
]

/** A failed start or restore in words: a title per code, and the Director's own sentence. */
export function describeProblem(
  error: Pick<BackendError, 'code' | 'detail' | 'status' | 'retryAfterSeconds'>,
): PlayerProblem {
  return {
    code: error.code,
    title: problemTitle(error.code),
    text: error.detail,
    ...(error.status === 429 && error.retryAfterSeconds !== undefined
      ? { wait: formatWait(error.retryAfterSeconds) }
      : {}),
    color: refusals.includes(error.code) ? 'warning' : 'error',
  }
}
