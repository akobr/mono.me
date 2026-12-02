import { describe, expect, it } from 'vitest'
import { tenantsAnswerSchema, type TenantView } from '@/api/app-schemas'
import { scenariosAnswerSchema, type ScenarioEffect } from '@/api/director-schemas'
import crmTenants from '@/mock/fixtures/crm.tenants.json'
import hrTenants from '@/mock/fixtures/hr.tenants.json'
import scenarios from '@/mock/fixtures/scenarios.json'
import { effectLateAfterMs, effectMark, effectPaths, effectState } from '@/utils/effects'
import type { LooseSettings } from '../../answers'

// The effect of a scenario's step, read from a tenant's current view (spec 5.6), on the real catalog and the real
// answers of the applications.

const catalog = scenariosAnswerSchema.parse(scenarios).scenarios
const effectsOf = (id: string): ScenarioEffect[] =>
  catalog.find((scenario) => scenario.id === id)!.steps.flatMap((step) => step.effects)

const crm = tenantsAnswerSchema.parse(crmTenants).tenants
const hr = tenantsAnswerSchema.parse(hrTenants).tenants
const rocketSkates = crm.find((tenant) => tenant.key === 'exe.acme.crm.rocket-skates')!
const anvilLogistics = hr.find((tenant) => tenant.key === 'exe.acme.hr.anvil-logistics')!

function changed(tenant: TenantView, change: (settings: LooseSettings, tenant: TenantView) => void): TenantView {
  const copy = JSON.parse(JSON.stringify(tenant)) as TenantView
  change(copy.settings as LooseSettings, copy)
  return copy
}

describe('the state of an effect', () => {
  const [kaboom] = effectsOf('kaboom')

  it('is the baseline while every path has its baseline value', () => {
    expect(effectState(kaboom!, rocketSkates)).toEqual({
      state: 'baseline',
      paths: [
        { path: 'tickets.prefix', baseline: 'BOOM', expect: 'KABOOM', current: 'BOOM', is: 'baseline' },
        {
          path: 'tickets.numberFormat',
          baseline: 'BOOM-000000',
          expect: 'KABOOM-000000',
          current: 'BOOM-000000',
          is: 'baseline',
        },
      ],
    })
    expect(effectPaths(kaboom!)).toEqual(['tickets.prefix', 'tickets.numberFormat'])
  })

  it('is applied once every path has its expected value', () => {
    const applied = changed(rocketSkates, (settings) => {
      settings.tickets.prefix = 'KABOOM'
      settings.tickets.numberFormat = 'KABOOM-000000'
    })

    const evaluation = effectState(kaboom!, applied)
    expect(evaluation.state).toBe('applied')
    expect(evaluation.paths.map((path) => [path.path, path.current, path.is])).toEqual([
      ['tickets.prefix', 'KABOOM', 'expect'],
      ['tickets.numberFormat', 'KABOOM-000000', 'expect'],
    ])
  })

  it('is neither while only some paths arrived, and says which', () => {
    const half = changed(rocketSkates, (settings) => {
      settings.tickets.prefix = 'KABOOM'
    })

    const evaluation = effectState(kaboom!, half)
    expect(evaluation.state).toBe('neither')
    expect(evaluation.paths.map((path) => path.is)).toEqual(['expect', 'baseline'])
  })

  it('is neither for a value that is neither', () => {
    const other = changed(rocketSkates, (settings) => {
      settings.tickets.prefix = 'BANG'
      settings.tickets.numberFormat = 'BANG-000000'
    })

    const evaluation = effectState(kaboom!, other)
    expect(evaluation.state).toBe('neither')
    expect(evaluation.paths.map((path) => path.is)).toEqual(['neither', 'neither'])
  })

  it('is neither for a tenant that did not answer, or has no settings', () => {
    expect(effectState(kaboom!, undefined).state).toBe('neither')
    expect(effectState(kaboom!, undefined).paths.map((path) => path.current)).toEqual([undefined, undefined])
    expect(effectState(kaboom!, { status: 'Active', settings: undefined }).state).toBe('neither')
  })

  it('compares numbers by value: 27 equals 27.0', () => {
    const moreLeave = effectsOf('more-leave').find((effect) => effect.tenants.includes(anvilLogistics.key))!
    // The catalog and the application both write whole numbers; a platform that answers 27.0 means the same.
    const baseline = JSON.parse('{"leave.baseDays": 20.0, "leave.totalDays": 27.0}') as Record<string, unknown>
    expect(moreLeave.baseline).toEqual(baseline)

    expect(effectState({ baseline, expect: moreLeave.expect }, anvilLogistics).state).toBe('baseline')

    const applied = changed(anvilLogistics, (settings) => {
      settings.leave.baseDays = JSON.parse('25.0')
      settings.leave.totalDays = JSON.parse('32.00')
    })
    expect(effectState(moreLeave, applied).state).toBe('applied')

    const gravity = effectsOf('gravity-on')[0]!
    expect(gravity.baseline['simulation.gravity']).toBe(0)
    expect(gravity.expect['simulation.gravity']).toBe(9.81)
  })

  it('reads the status of the tenant at the reserved path', () => {
    const [contractOver] = effectsOf('contract-over')
    expect(contractOver!.expect).toEqual({ status: 'Disabled' })

    expect(effectState(contractOver!, rocketSkates).state).toBe('baseline')
    const disabled = changed(rocketSkates, (_settings, tenant) => {
      tenant.status = 'Disabled'
    })
    expect(effectState(contractOver!, disabled)).toEqual({
      state: 'applied',
      paths: [{ path: 'status', baseline: 'Active', expect: 'Disabled', current: 'Disabled', is: 'expect' }],
    })
  })

  it('is neither for an effect without a path', () => {
    expect(effectState({ baseline: {}, expect: {} }, rocketSkates)).toEqual({ state: 'neither', paths: [] })
  })

  it('finds every tenant of every effect of the catalog at its baseline in the fixtures', () => {
    // The whole catalog, as a sanity check of the paths: test/unit/api/fixtures.test.ts does it per application.
    const all = [...crm, ...hr]
    for (const scenario of catalog) {
      for (const effect of scenario.steps.flatMap((step) => step.effects)) {
        for (const tenant of all.filter((entry) => effect.tenants.includes(entry.key))) {
          expect(effectState(effect, tenant).state, `${scenario.id} in ${tenant.key}`).toBe('baseline')
        }
      }
    }
  })
})

describe('the mark of an effect', () => {
  const stepDoneAt = Date.parse('2026-12-01T10:00:00Z')
  const baseline = { state: 'baseline' } as const
  const applied = { state: 'applied' } as const
  const neither = { state: 'neither' } as const

  it('is idle while nothing plays, or the step was not sent yet', () => {
    expect(effectMark({ evaluation: baseline, now: stepDoneAt })).toEqual({ state: 'idle' })
    expect(effectMark({ evaluation: applied, now: stepDoneAt })).toEqual({ state: 'idle' })
    expect(effectMark({ evaluation: baseline, runState: 'Applying', now: stepDoneAt })).toEqual({ state: 'idle' })
  })

  it('waits once the step is done, until the application shows it', () => {
    expect(effectMark({ evaluation: baseline, runState: 'Applying', stepDoneAt, now: stepDoneAt })).toEqual({
      state: 'waiting',
    })
    expect(effectMark({ evaluation: neither, runState: 'Applied', stepDoneAt, now: stepDoneAt + 29_999 })).toEqual({
      state: 'waiting',
    })
  })

  it('is noticed when every path has its expected value, whoever watched', () => {
    // A visitor who reloads or arrives during the hold: no moment of noticing, so no seconds.
    expect(effectMark({ evaluation: applied, runState: 'Applied', stepDoneAt, now: stepDoneAt + 40_000 })).toEqual({
      state: 'noticed',
    })
  })

  it('says after how many seconds, when the player saw it happen', () => {
    expect(
      effectMark({
        evaluation: applied,
        runState: 'Applied',
        stepDoneAt,
        now: stepDoneAt + 9000,
        noticedAt: stepDoneAt + 3600,
      }),
    ).toEqual({ state: 'noticed', seconds: 4 })

    // The clocks of the Director and of the page differ by a moment: never a negative time.
    expect(
      effectMark({
        evaluation: applied,
        runState: 'Applied',
        stepDoneAt,
        now: stepDoneAt,
        noticedAt: stepDoneAt - 200,
      }),
    ).toEqual({ state: 'noticed', seconds: 0 })
  })

  it('is late thirty seconds after the step without the expected values', () => {
    expect(effectLateAfterMs).toBe(30_000)
    expect(effectMark({ evaluation: baseline, runState: 'Applied', stepDoneAt, now: stepDoneAt + 30_000 })).toEqual({
      state: 'late',
    })
  })

  it('is back at the baseline once the run is put back and the tenant shows it', () => {
    for (const runState of ['Restoring', 'Restored'] as const) {
      expect(effectMark({ evaluation: baseline, runState, stepDoneAt, now: stepDoneAt + 70_000 })).toEqual({
        state: 'restored',
      })
    }
  })

  it('goes back while the run is put back and the tenant still shows the change: nothing is late then', () => {
    for (const runState of ['Restoring', 'Restored'] as const) {
      expect(effectMark({ evaluation: applied, runState, stepDoneAt, now: stepDoneAt + 70_000 })).toEqual({
        state: 'restoring',
      })
      expect(effectMark({ evaluation: neither, runState, stepDoneAt, now: stepDoneAt + 70_000 })).toEqual({
        state: 'restoring',
      })
    }
  })

  it('leads to the baseline for a run that failed after the step', () => {
    expect(effectMark({ evaluation: baseline, runState: 'Failed', stepDoneAt, now: stepDoneAt + 5000 })).toEqual({
      state: 'restored',
    })
    expect(effectMark({ evaluation: applied, runState: 'Failed', stepDoneAt, now: stepDoneAt + 5000 })).toEqual({
      state: 'restoring',
    })
    // A step that never was done has no effect to speak of.
    expect(effectMark({ evaluation: baseline, runState: 'Failed', now: stepDoneAt + 5000 })).toEqual({ state: 'idle' })
  })
})
