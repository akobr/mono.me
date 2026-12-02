import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { appClient } from '@/api/apps'
import type { ActionAnswer } from '@/api/app-schemas'
import type { BackendError } from '@/api/errors'
import {
  cadActions,
  cadSettingsSchema,
  cadStateSchema,
  simulationResultSchema,
  type CadSettings,
} from '@/components/apps/cad/cad-schemas'
import { mockActionsOf } from '@/mock/apps'
import cadTenants from '@/mock/fixtures/cad.tenants.json'
import { mockDrop, mockVerdicts } from '@/mock/modules/cad'
import { startMockRun } from '@/mock/stage'
import { mismatchOf } from '../../../fixtures'
import { useMockBackends } from '../../../mock-backends'

// The one action of the mock application "cad" (app/mock/modules/cad.ts), through the client of the SPA. It follows
// the rules and the sentences of the real application (Apps.Cad/src/LedgeSimulation.cs), so the mock, the page and
// the e2e tests agree with it: who is held, for how long, and whether a part falls or drifts.

const t0 = Date.parse('2026-12-01T10:00:00Z')
const anvilLogistics = 'exe.acme.cad.anvil-logistics'

useMockBackends()

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'], now: t0 + 7000 })
})
afterEach(() => {
  vi.useRealTimers()
})

const drop = (part: unknown, tenant = anvilLogistics) =>
  appClient('cad').postAction(tenant, cadActions.simulations, { part })

const failure = (call: Promise<unknown>) =>
  call.then(
    () => undefined,
    (error: BackendError) => error,
  )

/** The result of a done drop, checked member for member against the page's schema. */
function resultOf(answer: ActionAnswer) {
  expect(answer.outcome).toBe('Done')
  const result = (answer as Extract<ActionAnswer, { outcome: 'Done' }>).result
  expect(mismatchOf(simulationResultSchema, result)).toBeUndefined()
  return simulationResultSchema.parse(result)
}

const stateOf = (answer: ActionAnswer) => {
  expect(mismatchOf(cadStateSchema, answer.state)).toBeUndefined()
  return cadStateSchema.parse(answer.state)
}

/** Another visitor starts a scenario, and the application reads the platform a moment later. */
function play(scenario: string): void {
  expect(startMockRun(scenario, 'other', Date.now()).ok).toBe(true)
  vi.setSystemTime(Date.now() + 6000)
}

const baseline = () => cadSettingsSchema.parse(cadTenants.tenants[0]!.settings)
const withSettings = (change: (settings: CadSettings) => void): CadSettings => {
  const settings = baseline()
  change(settings)
  return settings
}

describe('the mock of cad', () => {
  it('has the one action of the application', () => {
    expect(mockActionsOf('cad')).toContain('simulations')
  })
})

describe('a drop in the mock of cad, at the baseline', () => {
  it('answers what the real application answers for an anvil: held for three seconds, then it drifts off', async () => {
    const answer = await drop('anvil-1t')

    // Word for word the answer of Apps.Cad at the baseline.
    expect(resultOf(answer)).toEqual({
      part: 'anvil-1t',
      kind: 'anvil',
      weightKg: 1000,
      suspended: true,
      hangTimeMs: 3000,
      falls: false,
      drawing: { style: 'cel-shaded', outlines: true, speedLines: true },
      verdict: 'The worker held it over the ledge, then let go. Nothing pulled, so it drifted off.',
    })
    expect(stateOf(answer).startedAt).toBe('2026-12-01T10:00:07Z')
    expect(stateOf(answer).simulations).toEqual([resultOf(answer)])
  })

  it.each([
    ['anvil-1t', 'anvil', 1000],
    ['anvil-10t', 'anvil', 10_000],
    ['anvil-100t', 'anvil', 100_000],
    ['grand-piano', 'piano', 480],
    ['safe', 'safe', 900],
  ])('holds the %s: a %s of %d kg is on the list of the worker and heavy enough', async (part, kind, weightKg) => {
    const result = resultOf(await drop(part))

    expect(result).toMatchObject({ part, kind, weightKg, suspended: true, hangTimeMs: 3000, falls: false })
    expect(result.fallMs).toBeUndefined()
  })

  it('takes no notice of the dehydrated boulder: the right kind, and two kilograms', async () => {
    expect(resultOf(await drop('dehydrated-boulder'))).toEqual({
      part: 'dehydrated-boulder',
      kind: 'boulder',
      weightKg: 2,
      suspended: false,
      hangTimeMs: 0,
      falls: false,
      drawing: { style: 'cel-shaded', outlines: true, speedLines: true },
      verdict: 'The worker took no notice of it, and nothing pulled. It drifted off the ledge.',
    })
  })

  it('refuses a part that is not in the catalog of the tenant, as the application does', async () => {
    const wrong = await failure(drop('rubber-chicken'))
    const cased = await failure(drop('Anvil-1T'))
    const missing = await failure(drop(undefined))
    const number = await failure(drop(7))

    for (const error of [wrong, cased, missing, number]) {
      expect(error).toMatchObject({
        status: 400,
        code: 'InvalidInput',
        detail: "A simulation takes a part: one of catalogParts of this tenant's settings.",
      })
    }
  })

  it('does not start a session with a drop that was refused', async () => {
    await failure(drop('rubber-chicken'))

    const tenants = await appClient('cad').getTenants()
    expect(tenants.tenants[0]!.state).toEqual({ startedAt: null, simulations: [] })
  })

  it('knows no tenant but Anvil Logistics, and not the JobInstance as one', async () => {
    const other = await failure(drop('anvil-1t', 'exe.acme.cad.rocket-skates'))
    const job = await failure(drop('anvil-1t', 'uxe.acme.cad.anvil-logistics.gravity-suspension-worker'))

    expect(other).toMatchObject({ status: 404, code: 'TenantNotFound' })
    expect(job).toMatchObject({ status: 404, code: 'TenantNotFound' })
  })

  it('keeps the last five drops of the session, the oldest first', async () => {
    const parts = ['anvil-1t', 'safe', 'grand-piano', 'dehydrated-boulder', 'anvil-10t', 'anvil-100t']
    let answer!: ActionAnswer
    for (const part of parts) {
      answer = await drop(part)
    }

    expect(stateOf(answer).simulations.map((kept) => kept.part)).toEqual(parts.slice(1))
    // The tenants answer the same state to this visitor.
    const tenants = await appClient('cad').getTenants()
    expect(cadStateSchema.parse(tenants.tenants[0]!.state).simulations.map((kept) => kept.part)).toEqual(parts.slice(1))
  })
})

describe('a drop in the mock of cad, while a scenario plays', () => {
  it('hangs for eight seconds with hang-time, and still drifts off', async () => {
    play('hang-time')

    expect(resultOf(await drop('anvil-10t'))).toMatchObject({
      suspended: true,
      hangTimeMs: 8000,
      falls: false,
      verdict: mockVerdicts.heldThenDrifted,
    })
    // The worker still ignores what is too light, however long it would hold it.
    expect(resultOf(await drop('dehydrated-boulder'))).toMatchObject({ suspended: false, hangTimeMs: 0 })
  })

  it('falls with gravity-on: 2019 milliseconds from a ledge of twenty meters at 9.81', async () => {
    play('gravity-on')

    expect(resultOf(await drop('anvil-10t'))).toEqual({
      part: 'anvil-10t',
      kind: 'anvil',
      weightKg: 10_000,
      suspended: true,
      hangTimeMs: 3000,
      falls: true,
      fallMs: 2019,
      drawing: { style: 'cel-shaded', outlines: true, speedLines: true },
      verdict: 'The worker held it over the ledge, then let go. Gravity did the rest.',
    })
    expect(resultOf(await drop('dehydrated-boulder'))).toMatchObject({
      suspended: false,
      hangTimeMs: 0,
      falls: true,
      fallMs: 2019,
      verdict: 'The worker took no notice of it. It fell at once, like in a physics book.',
    })
  })

  it('keeps a drop of before the scenario as it was', async () => {
    await drop('anvil-1t')
    play('gravity-on')
    const answer = await drop('anvil-1t')

    expect(stateOf(answer).simulations.map((kept) => kept.falls)).toEqual([false, true])
  })
})

describe('the rules of a drop', () => {
  it('holds nothing without a worker: the JobInstance was never read', () => {
    const result = mockDrop(
      'anvil-100t',
      withSettings((settings) => {
        delete settings.job
      }),
    )

    expect(result).toMatchObject({ suspended: false, hangTimeMs: 0, verdict: mockVerdicts.driftedAtOnce })
  })

  it('holds every object of a listed kind when the worker names no minimum weight', () => {
    const settings = withSettings((changed) => {
      delete changed.job!.scan!.minWeightKg
    })

    expect(mockDrop('dehydrated-boulder', settings)).toMatchObject({ suspended: true, hangTimeMs: 3000 })
  })

  it('holds only the kinds on the list of the worker', () => {
    const settings = withSettings((changed) => {
      changed.job!.scan!.objects = ['piano']
    })

    expect(mockDrop('grand-piano', settings).suspended).toBe(true)
    expect(mockDrop('anvil-100t', settings).suspended).toBe(false)
  })

  it('holds a part for no time when the worker has no hang time, or one below zero', () => {
    const none = withSettings((changed) => {
      delete changed.job!.suspend
    })
    const negative = withSettings((changed) => {
      changed.job!.suspend!.hangTimeMs = -500
    })

    expect(mockDrop('safe', none)).toMatchObject({ suspended: true, hangTimeMs: 0 })
    expect(mockDrop('safe', negative)).toMatchObject({ suspended: true, hangTimeMs: 0 })
  })

  it('lets a part drift where gravity is missing, zero or below zero', () => {
    const missing = withSettings((changed) => {
      delete changed.simulation
    })
    const negative = withSettings((changed) => {
      changed.simulation!.gravity = -9.81
    })

    for (const settings of [baseline(), missing, negative]) {
      const result = mockDrop('safe', settings)
      expect(result.falls).toBe(false)
      expect('fallMs' in result).toBe(false)
    }
  })

  it('makes a fall of ages for a gravity next to nothing, within the 32 bits of the application', () => {
    const tiny = withSettings((changed) => {
      changed.simulation!.gravity = 0.001
    })
    const almostNone = withSettings((changed) => {
      changed.simulation!.gravity = 1e-300
    })

    expect(mockDrop('safe', tiny).fallMs).toBe(200_000)
    expect(mockDrop('safe', almostNone).fallMs).toBe(2_147_483_647)
  })

  it('takes a part that the table does not know for some other, light thing', () => {
    expect(mockDrop('rubber-chicken', baseline())).toMatchObject({ kind: 'other', weightKg: 1, suspended: false })
    // A name that every object has is no row of the table.
    expect(mockDrop('constructor', baseline())).toMatchObject({ kind: 'other', weightKg: 1 })
  })

  it('draws as the tenant says, and leaves the style out when there is none', () => {
    const plain = withSettings((changed) => {
      delete changed.rendering
    })

    expect(mockDrop('safe', baseline()).drawing).toEqual({ style: 'cel-shaded', outlines: true, speedLines: true })
    expect(mockDrop('safe', plain).drawing).toEqual({ outlines: false, speedLines: false })
  })

  it('has one verdict for each way a drop can end', () => {
    const falling = withSettings((changed) => {
      changed.simulation!.gravity = 9.81
    })

    expect(mockDrop('safe', baseline()).verdict).toBe(mockVerdicts.heldThenDrifted)
    expect(mockDrop('dehydrated-boulder', baseline()).verdict).toBe(mockVerdicts.driftedAtOnce)
    expect(mockDrop('safe', falling).verdict).toBe(mockVerdicts.heldThenFell)
    expect(mockDrop('dehydrated-boulder', falling).verdict).toBe(mockVerdicts.fellAtOnce)
  })
})
