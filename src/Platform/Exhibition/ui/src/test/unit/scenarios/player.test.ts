import { describe, expect, it } from 'vitest'
import { directorErrorCodes, type RunView, type StageView } from '@/api/director-schemas'
import { BackendError, clientErrorCodes } from '@/api/errors'
import {
  appsOf,
  bodyText,
  callText,
  currentStepNumber,
  describeProblem,
  formatCountdown,
  formatWait,
  holdFraction,
  holdLeftMs,
  playerView,
  recordFacts,
  runToFollow,
  stepMark,
  tryLinks,
  type PlayerInput,
} from '@/components/scenarios/player'
import { catalogTexts, levelOf, levels, listOf, playerTexts, problemTitle } from '@/components/scenarios/scenario-texts'
import { catalog, runOf, scenarioOf, stageOf } from '../../answers'

// The scenario player as pure functions (spec 5.6): where it stands from the stage and the run it follows, whether
// Start is open, the countdown of a hold, and how a step and a refusal read.

const t0 = Date.parse('2026-12-01T10:00:00Z')
const iso = (milliseconds: number) => new Date(milliseconds).toISOString()

/** A run of kaboom at a moment of its life. */
function run(state: RunView['state'], change: Partial<RunView> = {}): RunView {
  const applied = state !== 'Applying'
  return runOf({
    id: 'run-0007',
    state,
    restoring: state === 'Restoring',
    appliedAt: applied ? iso(t0 + 600) : null,
    restoresAt: applied ? iso(t0 + 60_600) : null,
    restoredAt: state === 'Restored' ? iso(t0 + 61_000) : null,
    ...change,
  })
}

const busy = (onStage: RunView, recent: RunView[] = []): StageView =>
  stageOf((stage) => {
    stage.state = 'Busy'
    stage.live = true
    stage.run = onStage
    stage.recent = recent
  })

const free = (recent: RunView[] = []): StageView =>
  stageOf((stage) => {
    stage.recent = recent
  })

/** A member on a free stage with every application awake: Start is open. */
const input = (change: Partial<PlayerInput> = {}): PlayerInput => ({
  scenario: { id: 'kaboom', available: true },
  stage: free(),
  run: undefined,
  ownRunId: undefined,
  canStart: true,
  checking: false,
  appsReady: true,
  waitSeconds: 0,
  starting: false,
  ...change,
})

describe('where the player stands', () => {
  it('asks while the stage has not answered, and Start is closed', () => {
    const view = playerView(input({ stage: undefined }))

    expect(view).toMatchObject({ phase: 'asking', blocked: 'asking', playing: false, canPutBack: false })
    expect(view.needsAccount).toBe(false)
  })

  it('is free with Start open on a free stage', () => {
    expect(playerView(input())).toEqual({
      phase: 'free',
      playing: false,
      failed: false,
      own: false,
      other: undefined,
      blocked: undefined,
      needsAccount: false,
      canPutBack: false,
    })
  })

  it('says that the stage is being set, and keeps Start closed', () => {
    const preparing = stageOf((stage) => {
      stage.state = 'Preparing'
      stage.live = true
    })

    expect(playerView(input({ stage: preparing }))).toMatchObject({ phase: 'preparing', blocked: 'preparing' })
    // A run that ended before does not hide that the stage is being set again.
    expect(playerView(input({ stage: preparing, run: run('Restored') })).phase).toBe('preparing')
  })

  it.each([
    ['Applying', 'applying'],
    ['Applied', 'applied'],
    ['Restoring', 'restoring'],
  ] as const)('follows its own run on stage while it is %s', (state, phase) => {
    const own = run(state)
    const view = playerView(input({ stage: busy(own), run: own, ownRunId: own.id }))

    expect(view).toMatchObject({ phase, playing: true, own: true, failed: false, blocked: 'playing', other: undefined })
    // Put it back is for a run that holds, and for nothing else.
    expect(view.canPutBack).toBe(state === 'Applied')
  })

  it('follows a run of another visitor the same way, without Put it back', () => {
    const theirs = run('Applied')
    const view = playerView(input({ stage: busy(theirs), run: theirs, ownRunId: 'run-0001' }))

    expect(view).toMatchObject({ phase: 'applied', playing: true, own: false, canPutBack: false, blocked: 'playing' })
  })

  it('is restoring, and failed, while the restore of a failed run is still tried', () => {
    const failing = run('Failed', {
      restoring: true,
      error: { step: 'prefix', code: 'StepRejected', message: 'The platform turned this write down.' },
    })

    expect(playerView(input({ stage: busy(failing), run: failing, ownRunId: failing.id }))).toMatchObject({
      phase: 'restoring',
      failed: true,
      canPutBack: false,
      blocked: 'playing',
    })
  })

  it('shows the end of the run it followed, with Start open again', () => {
    const restored = run('Restored')
    expect(playerView(input({ stage: free([restored]), run: restored, ownRunId: restored.id }))).toMatchObject({
      phase: 'restored',
      playing: false,
      own: true,
      failed: false,
      blocked: undefined,
      canPutBack: false,
    })

    const failed = run('Failed', { error: { step: 'prefix', code: 'StepRejected', message: 'No.' } })
    expect(playerView(input({ stage: free([failed]), run: failed }))).toMatchObject({
      phase: 'failed',
      failed: true,
      blocked: undefined,
    })
  })

  it('is busy while a run of another scenario is on stage, also after its own run ended', () => {
    const other = run('Applied', { id: 'run-0009', scenario: 'gravity-on' })

    const watching = playerView(input({ stage: busy(other) }))
    expect(watching).toMatchObject({ phase: 'busy', blocked: 'busy', playing: false, canPutBack: false })
    expect(watching.other).toBe(other)

    const after = playerView(input({ stage: busy(other, [run('Restored')]), run: run('Restored') }))
    expect(after).toMatchObject({ phase: 'busy', blocked: 'busy' })
    expect(after.other).toBe(other)
  })

  it('is busy for a stage that says so without a run', () => {
    const odd = stageOf((stage) => {
      stage.state = 'Busy'
    })

    expect(playerView(input({ stage: odd }))).toMatchObject({ phase: 'busy', blocked: 'busy', other: undefined })
  })
})

describe('whether Start is open', () => {
  it('is closed for a scenario that the Director rests', () => {
    expect(playerView(input({ scenario: { id: 'kaboom', available: false } }))).toMatchObject({
      phase: 'free',
      blocked: 'unavailable',
      needsAccount: false,
    })
  })

  it('is closed while the Director asked to wait, and while a start is on its way', () => {
    expect(playerView(input({ waitSeconds: 12 })).blocked).toBe('waiting')
    expect(playerView(input({ starting: true })).blocked).toBe('starting')
  })

  it('waits for the applications of the scenario to answer', () => {
    expect(playerView(input({ appsReady: false })).blocked).toBe('waking')
  })

  it('leads a visitor without an account to the wizard, whatever the applications do', () => {
    expect(playerView(input({ canStart: false }))).toMatchObject({ blocked: undefined, needsAccount: true })
    expect(playerView(input({ canStart: false, appsReady: false }))).toMatchObject({
      blocked: undefined,
      needsAccount: true,
    })
  })

  it('waits while the sign-in still boots, and sends nobody to the wizard meanwhile', () => {
    expect(playerView(input({ canStart: false, checking: true }))).toMatchObject({
      blocked: 'checking',
      needsAccount: false,
    })
    // Once the visitor may start, nothing is checked anymore that matters here.
    expect(playerView(input({ canStart: true, checking: true })).blocked).toBeUndefined()
  })

  it('stays closed for a visitor without an account while the stage is not free', () => {
    const other = run('Applied', { scenario: 'gravity-on' })

    expect(playerView(input({ canStart: false, stage: busy(other) }))).toMatchObject({
      blocked: 'busy',
      needsAccount: false,
    })
    expect(playerView(input({ canStart: false, scenario: { id: 'kaboom', available: false } }))).toMatchObject({
      blocked: 'unavailable',
      needsAccount: false,
    })
  })

  it('names the stage before anything else as the reason', () => {
    const other = run('Applied', { scenario: 'gravity-on' })
    const closed = { scenario: { id: 'kaboom', available: false }, waitSeconds: 9, appsReady: false }

    expect(playerView(input({ ...closed, stage: busy(other) })).blocked).toBe('busy')
    expect(playerView(input({ ...closed, stage: undefined })).blocked).toBe('asking')
    expect(playerView(input(closed)).blocked).toBe('unavailable')
    expect(playerView(input({ ...closed, scenario: { id: 'kaboom', available: true } })).blocked).toBe('waiting')
  })
})

describe('the run that a player takes up when it opens', () => {
  it('is the run on stage when it plays this scenario', () => {
    const onStage = run('Applied')

    expect(runToFollow('kaboom', busy(onStage), t0)).toBe(onStage)
    expect(runToFollow('gravity-on', busy(onStage), t0)).toBeUndefined()
  })

  it('is the newest ended run of this scenario for a minute after it ended', () => {
    const ended = run('Restored')
    const at = Date.parse(ended.restoredAt!)

    expect(runToFollow('kaboom', free([ended]), at + 59_000)).toBe(ended)
    expect(runToFollow('kaboom', free([ended]), at + 60_000)).toBeUndefined()
    expect(runToFollow('gravity-on', free([ended]), at + 1000)).toBeUndefined()
  })

  it('is none when another run ended since, or nothing is known', () => {
    const ended = run('Restored')
    const newer = run('Restored', { id: 'run-0008', scenario: 'gravity-on' })
    const at = Date.parse(ended.restoredAt!)

    expect(runToFollow('kaboom', free([newer, ended]), at + 1000)).toBeUndefined()
    expect(runToFollow('kaboom', free([ended]), undefined)).toBeUndefined()
    expect(runToFollow('kaboom', undefined, at)).toBeUndefined()
    expect(runToFollow(undefined, free([ended]), at)).toBeUndefined()
    expect(runToFollow('kaboom', free(), at)).toBeUndefined()
  })

  it('counts a failed run that could not be put back from its start', () => {
    const failed = run('Failed', { restoredAt: null })

    expect(runToFollow('kaboom', free([failed]), Date.parse(failed.startedAt) + 30_000)).toBe(failed)
    expect(runToFollow('kaboom', free([failed]), Date.parse(failed.startedAt) + 90_000)).toBeUndefined()
  })
})

describe('the countdown of a hold', () => {
  const applied = run('Applied')

  it('is the time until the run is put back, on the Director’s clock', () => {
    expect(holdLeftMs(applied, t0 + 600)).toBe(60_000)
    expect(holdLeftMs(applied, t0 + 45_600)).toBe(15_000)
    // The run is due: the countdown stays at nothing until the Director says that it went back.
    expect(holdLeftMs(applied, t0 + 90_000)).toBe(0)
  })

  it('is unknown before the run holds, and before the Director told the time', () => {
    expect(holdLeftMs(run('Applying'), t0)).toBeUndefined()
    expect(holdLeftMs(applied, undefined)).toBeUndefined()
    expect(holdLeftMs(undefined, t0)).toBeUndefined()
    expect(holdLeftMs({ restoresAt: 'soon' }, t0)).toBeUndefined()
  })

  it('knows how much of the hold is over', () => {
    expect(holdFraction(applied, t0 + 600)).toBe(0)
    expect(holdFraction(applied, t0 + 30_600)).toBe(0.5)
    expect(holdFraction(applied, t0 + 120_000)).toBe(1)
    expect(holdFraction(applied, t0)).toBe(0)
    expect(holdFraction(run('Applying'), t0)).toBeUndefined()
    expect(holdFraction(applied, undefined)).toBeUndefined()
  })

  it('reads in seconds, and in minutes from a minute on', () => {
    expect(formatCountdown(42_000)).toBe('42 s')
    expect(formatCountdown(41_001)).toBe('42 s')
    expect(formatCountdown(400)).toBe('1 s')
    expect(formatCountdown(0)).toBe('0 s')
    expect(formatCountdown(-5)).toBe('0 s')
    expect(formatCountdown(60_000)).toBe('1 min 00 s')
    expect(formatCountdown(65_000)).toBe('1 min 05 s')
    expect(formatCountdown(120_000)).toBe('2 min 00 s')
  })

  it('writes the wait of a limit in the unit that fits', () => {
    expect(formatWait(1)).toBe('1 second')
    expect(formatWait(0.2)).toBe('1 second')
    expect(formatWait(20)).toBe('20 seconds')
    expect(formatWait(89)).toBe('89 seconds')
    expect(formatWait(90)).toBe('2 minutes')
    expect(formatWait(1800)).toBe('30 minutes')
    // A daily limit waits until midnight.
    expect(formatWait(6 * 3600)).toBe('6 hours')
    expect(formatWait(13 * 3600 + 60)).toBe('14 hours')
  })
})

describe('a step of a run', () => {
  const accepted = scenarioOf('kaboom').steps[0]!
  const refused = scenarioOf('nine-lives').steps[0]!
  const done = runOf().steps[0]!

  it('has no mark while no run is followed', () => {
    expect(stepMark(accepted, undefined)).toBe('none')
  })

  it.each([
    ['Pending', 'pending'],
    ['Sending', 'sending'],
    ['Done', 'done'],
    ['Failed', 'failed'],
  ] as const)('is %s as the Director says', (state, mark) => {
    expect(stepMark(accepted, { state })).toBe(mark)
  })

  it('is refused, as planned, when the platform refused a step that it must refuse', () => {
    expect(refused.outcome).toBe('Refused')
    expect(stepMark(refused, { state: 'Done' })).toBe('refused')
    // The platform took the write that it should have refused: the Director fails the step.
    expect(stepMark(refused, { state: 'Failed' })).toBe('failed')
    expect(stepMark(refused, { state: 'Sending' })).toBe('sending')
  })

  it('tells the step that a run is at', () => {
    const two = (first: 'Pending' | 'Sending' | 'Done', second: 'Pending' | 'Sending' | 'Done') => ({
      steps: [
        { ...done, state: first },
        { ...done, id: 'second', state: second },
      ],
    })

    expect(currentStepNumber(two('Pending', 'Pending'))).toBe(1)
    expect(currentStepNumber(two('Sending', 'Pending'))).toBe(1)
    expect(currentStepNumber(two('Done', 'Sending'))).toBe(2)
    expect(currentStepNumber(two('Done', 'Done'))).toBe(2)
    expect(currentStepNumber({ steps: [] })).toBe(1)
  })

  it('reads the record of a write: the status, the time, the attempts, the new version', () => {
    expect(recordFacts(done.apply!)).toEqual(['Status 200', '180 ms', '1 attempt', 'New version 2'])
    expect(recordFacts({ ...done.apply!, attempts: 3, durationMs: 1204.6, version: null })).toEqual([
      'Status 200',
      '1205 ms',
      '3 attempts',
    ])
  })

  it('reads the code of the platform, and a write that got no answer', () => {
    const record = done.apply!

    expect(
      recordFacts({ ...record, version: null, response: { status: 422, code: 'UnprocessableEntity', message: null } }),
    ).toEqual(['Status 422 UnprocessableEntity', '180 ms', '1 attempt'])
    expect(
      recordFacts({ ...record, version: null, attempts: 3, response: { status: 0, code: 'Timeout', message: null } }),
    ).toEqual(['No answer (Timeout)', '180 ms', '3 attempts'])
    expect(recordFacts({ ...record, version: null, response: { status: 0, code: null, message: null } })[0]).toBe(
      'No answer',
    )
  })
})

describe('a call as text', () => {
  const step = scenarioOf('kaboom').steps[0]!

  it('prints the body as pretty JSON', () => {
    expect(bodyText(step.apply.body)).toBe(
      [
        '[',
        '  {',
        '    "op": "replace",',
        '    "path": "/crm/tickets/prefix",',
        '    "value": "KABOOM"',
        '  }',
        ']',
      ].join('\n'),
    )
    expect(bodyText(undefined)).toBe('')
    expect(bodyText(null)).toBe('')
    expect(bodyText({ IsDisabled: true })).toBe('{\n  "IsDisabled": true\n}')
  })

  it('writes the whole call as an HTTP client takes it', () => {
    expect(callText(step.apply)).toBe(
      [
        'PATCH /v1/fourth-wall/toons-and-tyrants/stage/configuration/usg.acme.crm',
        'Content-Type: application/json-patch+json',
        '',
        bodyText(step.apply.body),
      ].join('\n'),
    )
    expect(callText({ method: 'POST', path: '/v1/x', contentType: null, body: undefined })).toBe('POST /v1/x')
  })

  it('has every call of the catalog as text, the restores too', () => {
    for (const scenario of catalog()) {
      for (const entry of scenario.steps) {
        expect(callText(entry.apply), `${scenario.id} ${entry.id}`).toContain(`${entry.apply.method} /v1/fourth-wall/`)
        if (entry.restore) {
          expect(JSON.parse(bodyText(entry.restore.body))).toEqual(entry.restore.body)
        }
      }
    }
  })
})

describe('the applications of a scenario', () => {
  it('are named once each, in the order of the script', () => {
    expect(appsOf(scenarioOf('kaboom'))).toEqual(['crm'])
    expect(appsOf(scenarioOf('rebrand-acme'))).toEqual(['cad', 'crm', 'hr'])
    expect(appsOf(scenarioOf('more-leave'))).toEqual(['hr'])
    expect(appsOf({ steps: [] })).toEqual([])
  })

  it('get one way in each: the first tenant of their first effect', () => {
    expect(tryLinks(scenarioOf('kaboom'))).toEqual([
      {
        app: 'crm',
        tenantKey: 'exe.acme.crm.rocket-skates',
        to: { path: '/apps/crm', query: { tenant: 'exe.acme.crm.rocket-skates' } },
      },
    ])
    expect(tryLinks(scenarioOf('rebrand-acme')).map((link) => [link.app, link.tenantKey])).toEqual([
      ['cad', 'exe.acme.cad.anvil-logistics'],
      ['crm', 'exe.acme.crm.rocket-skates'],
      ['hr', 'exe.acme.hr.anvil-logistics'],
    ])
    // Four effects of one application are one way in.
    expect(tryLinks(scenarioOf('more-leave')).map((link) => link.tenantKey)).toEqual(['exe.acme.hr.anvil-logistics'])
  })

  it('give every scenario of the catalog a way into each of its applications', () => {
    for (const scenario of catalog()) {
      expect(
        tryLinks(scenario).map((link) => link.app),
        scenario.id,
      ).toEqual(appsOf(scenario))
    }
  })
})

describe('a refusal of the Director', () => {
  const problem = (status: number, code: string, detail: string, retryAfterSeconds?: number) =>
    describeProblem(new BackendError('director', status, code, detail, { retryAfterSeconds }))

  it.each([
    [409, directorErrorCodes.stageBusy, 'Another scenario is on stage. One anvil at a time.', 'The stage is taken'],
    [
      409,
      directorErrorCodes.scenarioUnavailable,
      'The platform turned a write of this scenario down. It rests until the Director starts again.',
      'This scenario rests',
    ],
    [
      401,
      directorErrorCodes.unauthorized,
      'Sign in first. The stage door has a list.',
      'The Director wants to see a sign-in',
    ],
    [403, directorErrorCodes.notYours, `That run is somebody else's. Only they can put it back early.`, 'Not your run'],
    [
      409,
      directorErrorCodes.runNotApplied,
      'That run is not waiting on stage, so there is nothing to put back.',
      'Nothing to put back',
    ],
  ])('is a refusal in the Director’s own words: %i %s', (status, code, detail, title) => {
    expect(problem(status, code, detail)).toEqual({ code, title, text: detail, color: 'warning' })
  })

  it.each([
    [directorErrorCodes.tooSoon, 'The stage needs a breath between two runs.', 20, 'Too soon', '20 seconds'],
    [
      directorErrorCodes.visitorLimit,
      'That is enough drama from you for this hour.',
      1500,
      'Your runs of this hour are used up',
      '25 minutes',
    ],
    [
      directorErrorCodes.scenarioLimit,
      'This scenario has had its share of today. The others are still fresh.',
      7 * 3600,
      'This scenario is done for today',
      '7 hours',
    ],
    [
      directorErrorCodes.dailyLimit,
      'The stage is closed for today. Even anvils need rest.',
      3 * 3600,
      'The stage is closed for today',
      '3 hours',
    ],
    [directorErrorCodes.rateLimited, 'Too many requests.', 60, 'Too many requests', '60 seconds'],
  ])('has its own sentence and the wait for the limit %s', (code, detail, seconds, title, wait) => {
    expect(problem(429, code, detail, seconds)).toEqual({ code, title, text: detail, wait, color: 'warning' })
  })

  it('is a failure when the Director cannot play, or does not answer', () => {
    expect(
      problem(
        503,
        directorErrorCodes.platformUnavailable,
        'The Director has no key to the platform, so nothing can be played.',
      ),
    ).toEqual({
      code: 'PlatformUnavailable',
      title: 'The Director cannot play right now',
      text: 'The Director has no key to the platform, so nothing can be played.',
      color: 'error',
    })
    expect(problem(0, clientErrorCodes.unreachable, 'The Director cannot be reached.')).toMatchObject({
      title: 'The Director does not answer',
      color: 'error',
    })
    expect(problem(0, clientErrorCodes.timeout, 'The Director did not answer in time.').title).toBe(
      'The Director did not answer in time',
    )
    expect(problem(404, directorErrorCodes.scenarioNotFound, 'The catalog is short.').title).toBe('No such scenario')
    expect(problem(500, 'InternalError', 'Something broke.')).toMatchObject({
      title: 'That did not work',
      color: 'error',
    })
  })

  it('names no wait without one, and none for another status', () => {
    expect(problem(429, directorErrorCodes.tooSoon, 'Wait.')).not.toHaveProperty('wait')
    expect(problem(409, directorErrorCodes.stageBusy, 'Busy.', 20)).not.toHaveProperty('wait')
  })

  it('has a title for every code of the Director, and no surprise for a code like a member of an object', () => {
    const general = problemTitle('NoSuchCode')
    for (const code of Object.values(directorErrorCodes).filter((entry) => entry !== 'InvalidInput')) {
      expect(problemTitle(code), code).not.toBe(general)
    }
    expect(problemTitle('constructor')).toBe(general)
    expect(problemTitle('__proto__')).toBe(general)
  })
})

describe('the levels', () => {
  it('are the type names of the project and the pair, each with its line', () => {
    expect(Object.keys(levels)).toEqual([
      'Solution',
      'Company',
      'Application',
      'Department',
      'AppUsage',
      'Job',
      'JobInstance',
      'KeyValue',
    ])
    for (const [name, level] of Object.entries(levels)) {
      expect(level.icon, name).toMatch(/^i-lucide-[a-z0-9-]+$/)
      expect(level.explain.length, name).toBeGreaterThan(20)
      expect(level.explain.endsWith('.'), name).toBe(true)
    }
    expect(levels.KeyValue!.label).toBe('Key/value pair')
    expect(levels.AppUsage!.label).toBe('AppUsage')
  })

  it('cover every level of the catalog', () => {
    for (const scenario of catalog()) {
      expect(Object.keys(levels), scenario.id).toContain(scenario.level)
    }
  })

  it('show a level they do not know by its name, also one named like a member of an object', () => {
    expect(levelOf('Galaxy')).toEqual({ label: 'Galaxy', icon: 'i-lucide-layers', explain: '' })
    expect(levelOf('constructor').label).toBe('constructor')
    expect(levelOf('Application').label).toBe('Application')
  })
})

describe('the texts of the player and the catalog', () => {
  /** Every text of an object of texts, the functions called with plain values. */
  function textsOf(value: unknown): string[] {
    if (typeof value === 'string') {
      return [value]
    }
    if (typeof value === 'function') {
      return textsOf((value as (...values: unknown[]) => unknown)('BoomDesk', 2, 3))
    }
    return value !== null && typeof value === 'object' ? Object.values(value).flatMap((entry) => textsOf(entry)) : []
  }

  it('are plain: no exclamation marks, no marketing words', () => {
    const all = [...textsOf(playerTexts), ...textsOf(catalogTexts), ...textsOf(levels)]

    expect(all.length).toBeGreaterThan(80)
    for (const text of all) {
      expect(text, text).not.toMatch(/!|\b(seamless|powerful|awesome|amazing|simply|just click|effortless)\b/i)
    }
  })

  it('list names as a sentence does', () => {
    expect(listOf([])).toBe('')
    expect(listOf(['LooneyCAD'])).toBe('LooneyCAD')
    expect(listOf(['LooneyCAD', 'ScorpioSlack'])).toBe('LooneyCAD and ScorpioSlack')
    expect(listOf(['LooneyCAD', 'BoomDesk', 'ScorpioSlack'])).toBe('LooneyCAD, BoomDesk and ScorpioSlack')
  })

  it('count in the singular and the plural', () => {
    expect(playerTexts.effect.changed(1)).toBe('1 value changed')
    expect(playerTexts.effect.changed(4)).toBe('4 values changed')
    expect(playerTexts.script.attempts(1)).toBe('1 attempt')
    expect(playerTexts.status.waking.text('LooneyCAD', 1)).toBe('Waking LooneyCAD. Start opens once it has answered.')
    expect(playerTexts.status.waking.text('LooneyCAD and ScorpioSlack', 2)).toBe(
      'Waking LooneyCAD and ScorpioSlack. Start opens once they have answered.',
    )
    expect(playerTexts.announce.applied('Rename the tickets', 60)).toBe(
      'Rename the tickets: applied. It goes back in 60 seconds.',
    )
    expect(playerTexts.announce.applied('Rename the tickets')).toBe('Rename the tickets: applied.')
  })
})
