import { describe, expect, it } from 'vitest'
import { tenantsAnswerSchema } from '@/api/app-schemas'
import { scenariosAnswerSchema } from '@/api/director-schemas'
import {
  cadActions,
  cadSettingsSchema,
  cadStateSchema,
  simulationResultSchema,
} from '@/components/apps/cad/cad-schemas'
import cadTenants from '@/mock/fixtures/cad.tenants.json'
import scenarios from '@/mock/fixtures/scenarios.json'
import { valueAt } from '@/utils/changes'
import { mismatchOf } from '../../../fixtures'

// The schemas of LooneyCAD's page against the real answers of the application: the fixture of its tenants, which the
// .NET tests write, and the results that its report gives word for word. A schema that refuses a member, or would
// drop one, fails here with the path.

const anvilLogistics = 'exe.acme.cad.anvil-logistics'
const tenant = cadTenants.tenants[0]!

/** The four ways a drop can end, as the application answers them (Apps.Cad/test/SimulationTests.cs). */
const heldThenDrifted = {
  part: 'anvil-1t',
  kind: 'anvil',
  weightKg: 1000,
  suspended: true,
  hangTimeMs: 3000,
  falls: false,
  drawing: { style: 'cel-shaded', outlines: true, speedLines: true },
  verdict: 'The worker held it over the ledge, then let go. Nothing pulled, so it drifted off.',
}
const heldThenFell = {
  part: 'anvil-10t',
  kind: 'anvil',
  weightKg: 10_000,
  suspended: true,
  hangTimeMs: 3000,
  falls: true,
  fallMs: 2019,
  drawing: { style: 'cel-shaded', outlines: true, speedLines: true },
  verdict: 'The worker held it over the ledge, then let go. Gravity did the rest.',
}
const fellAtOnce = {
  part: 'dehydrated-boulder',
  kind: 'boulder',
  weightKg: 2,
  suspended: false,
  hangTimeMs: 0,
  falls: true,
  fallMs: 2019,
  drawing: { style: 'cel-shaded', outlines: true, speedLines: true },
  verdict: 'The worker took no notice of it. It fell at once, like in a physics book.',
}
const driftedAtOnce = {
  part: 'dehydrated-boulder',
  kind: 'boulder',
  weightKg: 2,
  suspended: false,
  hangTimeMs: 0,
  falls: false,
  drawing: { style: 'cel-shaded', outlines: true, speedLines: true },
  verdict: 'The worker took no notice of it, and nothing pulled. It drifted off the ledge.',
}

describe('the settings of a CAD tenant', () => {
  it('fit the fixture of the application, member for member', () => {
    expect(cadTenants.tenants.map((entry) => entry.key)).toEqual([anvilLogistics])
    expect(mismatchOf(cadSettingsSchema, tenant.settings)).toBeUndefined()
  })

  it('have the worker of the JobInstance as job, and the two gravities in their own types', () => {
    const settings = cadSettingsSchema.parse(tenant.settings)

    expect(settings.job).toEqual({
      scan: { objects: ['anvil', 'piano', 'safe', 'boulder'], minWeightKg: 100, intervalSeconds: 2 },
      suspend: { until: 'user_looked_down', hangTimeMs: 3000 },
      onTimeout: 'let-go',
    })
    // The gravity of the simulation is a number, the gravity of the Department's policy a word.
    expect(settings.simulation?.gravity).toBe(0)
    expect(settings.physics).toEqual({ gravity: 'optional', gravityDelayMs: 3000 })
    expect(settings.catalogParts).toEqual([
      'anvil-1t',
      'anvil-10t',
      'grand-piano',
      'safe',
      'dehydrated-boulder',
      'anvil-100t',
    ])
  })

  it('need only the common settings and the catalog: every other member may be absent', () => {
    const { application, branding, support, features } = tenant.settings
    const bare = { application, branding, support, features, catalogParts: [] }

    expect(mismatchOf(cadSettingsSchema, bare)).toBeUndefined()
    // A JobInstance that was never read leaves no job at all; one without its parts leaves an empty one.
    expect(mismatchOf(cadSettingsSchema, { ...bare, job: {} })).toBeUndefined()
    expect(
      mismatchOf(cadSettingsSchema, { ...bare, job: { scan: {}, suspend: {} }, simulation: {}, physics: {} }),
    ).toBeUndefined()
    expect(mismatchOf(cadSettingsSchema, { ...bare, simulation: { gravity: 9.81 } })).toBeUndefined()
  })

  it('refuse settings without a catalog, and a member of another type', () => {
    const { catalogParts: _dropped, ...withoutCatalog } = tenant.settings

    expect(mismatchOf(cadSettingsSchema, withoutCatalog)).toContain('catalogParts')
    expect(mismatchOf(cadSettingsSchema, { ...tenant.settings, simulation: { gravity: 'optional' } })).toContain(
      'simulation.gravity',
    )
    expect(mismatchOf(cadSettingsSchema, { ...tenant.settings, job: null })).toContain('job')
  })

  it('have every path that a scenario names for CAD, with its baseline value', () => {
    const parsed = tenantsAnswerSchema.parse(cadTenants).tenants[0]!
    const effects = scenariosAnswerSchema
      .parse(scenarios)
      .scenarios.flatMap((scenario) => scenario.steps.flatMap((step) => step.effects))
      .filter((effect) => effect.app === 'cad')

    const paths = effects.flatMap((effect) => Object.keys(effect.baseline))
    expect(paths.toSorted()).toEqual([
      'branding.primaryColor',
      'job.suspend.hangTimeMs',
      'physics.gravityDelayMs',
      'simulation.gravity',
    ])
    for (const effect of effects) {
      expect(effect.tenants).toEqual([anvilLogistics])
      for (const [path, value] of Object.entries(effect.baseline)) {
        expect(valueAt(parsed, path), path).toEqual(value)
      }
    }
  })
})

describe('the state of a visitor in a CAD tenant', () => {
  it('fits the fixture: no session yet, no drops', () => {
    expect(mismatchOf(cadStateSchema, tenant.state)).toBeUndefined()
    expect(cadStateSchema.parse(tenant.state)).toEqual({ startedAt: null, simulations: [] })
  })

  it('keeps each drop as the application answered it', () => {
    const state = { startedAt: '2026-12-01T10:00:00Z', simulations: [heldThenDrifted, heldThenFell, fellAtOnce] }

    expect(mismatchOf(cadStateSchema, state)).toBeUndefined()
  })

  it('refuses a state without its list', () => {
    expect(mismatchOf(cadStateSchema, { startedAt: null })).toContain('simulations')
  })
})

describe('the result of a simulation', () => {
  it.each([
    ['held, then drifted off', heldThenDrifted],
    ['held, then fell', heldThenFell],
    ['fell at once', fellAtOnce],
    ['drifted off at once', driftedAtOnce],
  ])('fits the answer of a part that was %s', (_name, result) => {
    expect(mismatchOf(simulationResultSchema, result)).toBeUndefined()
  })

  it('has the time of a fall only when the part falls, and a style only when the tenant names one', () => {
    expect(simulationResultSchema.parse(heldThenDrifted).fallMs).toBeUndefined()
    expect(simulationResultSchema.parse(heldThenFell).fallMs).toBe(2019)
    expect(
      mismatchOf(simulationResultSchema, { ...driftedAtOnce, drawing: { outlines: false, speedLines: false } }),
    ).toBeUndefined()
  })

  it('refuses a result without its verdict or with a time that is no number', () => {
    const { verdict: _dropped, ...withoutVerdict } = heldThenFell

    expect(mismatchOf(simulationResultSchema, withoutVerdict)).toContain('verdict')
    expect(mismatchOf(simulationResultSchema, { ...heldThenFell, fallMs: null })).toContain('fallMs')
    expect(mismatchOf(simulationResultSchema, { ...heldThenFell, hangTimeMs: '3000' })).toContain('hangTimeMs')
  })
})

describe('the action of CAD', () => {
  it('is named as the route of the application names it', () => {
    expect(cadActions).toEqual({ simulations: 'simulations' })
  })
})
