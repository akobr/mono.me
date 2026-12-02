import { describe, expect, it } from 'vitest'
import { z } from 'zod'
import { appAnswerSchema, commonSettingsShape, sessionStateShape, tenantsAnswerSchema } from '@/api/app-schemas'
import { scenariosAnswerSchema, stageSchema } from '@/api/director-schemas'
import cadApp from '@/mock/fixtures/cad.app.json'
import cadTenants from '@/mock/fixtures/cad.tenants.json'
import crmApp from '@/mock/fixtures/crm.app.json'
import crmTenants from '@/mock/fixtures/crm.tenants.json'
import hrApp from '@/mock/fixtures/hr.app.json'
import hrTenants from '@/mock/fixtures/hr.tenants.json'
import scenarios from '@/mock/fixtures/scenarios.json'
import socialApp from '@/mock/fixtures/social.app.json'
import socialTenants from '@/mock/fixtures/social.tenants.json'
import stage from '@/mock/fixtures/stage.json'
import { appNames } from '@/utils/apps'
import { effectState } from '@/utils/effects'
import { firstDifference, mismatchOf } from '../../fixtures'

// The fixtures of app/mock/fixtures are the real answers of the backends: the .NET tests write them and fail when
// one differs (spec 5.7). Here each one goes through the SPA's schema. A schema that refuses a member, or would
// drop one it does not know, fails with the path, so the SPA and its mock cannot part from the backends unnoticed.

const tenants = { cad: cadTenants, crm: crmTenants, hr: hrTenants, social: socialTenants }
const apps = { cad: cadApp, crm: crmApp, hr: hrApp, social: socialApp }

describe('the fixtures of the Director', () => {
  it('scenarios.json is an answer of GET /api/scenarios', () => {
    expect(mismatchOf(scenariosAnswerSchema, scenarios)).toBeUndefined()
  })

  it('stage.json is an answer of GET /api/stage', () => {
    expect(mismatchOf(stageSchema, stage)).toBeUndefined()
  })

  it('has the ten scenarios in the order of the catalog, the first being the one the wizard plays', () => {
    expect(scenariosAnswerSchema.parse(scenarios).scenarios.map((scenario) => scenario.id)).toEqual([
      'kaboom',
      'slow-skates',
      'contract-over',
      'hang-time',
      'gravity-on',
      'nine-lives',
      'more-leave',
      'west-coast',
      'gif-freeze',
      'rebrand-acme',
    ])
  })
})

describe.each(appNames)('the fixtures of %s', (app) => {
  it('its tenants file is an answer of GET /api/tenants', () => {
    expect(mismatchOf(tenantsAnswerSchema, tenants[app])).toBeUndefined()
  })

  it('its app file is an answer of GET /api/app', () => {
    expect(mismatchOf(appAnswerSchema, apps[app])).toBeUndefined()
    expect(appAnswerSchema.parse(apps[app]).app).toBe(app)
  })

  it('has every tenant at the baseline of every effect that names it', () => {
    const answer = tenantsAnswerSchema.parse(tenants[app])
    const catalog = scenariosAnswerSchema.parse(scenarios)

    for (const scenario of catalog.scenarios) {
      for (const effect of scenario.steps.flatMap((step) => step.effects).filter((entry) => entry.app === app)) {
        for (const key of [...effect.tenants, ...effect.unchanged]) {
          expect(
            answer.tenants.map((tenant) => tenant.key),
            `${scenario.id} names ${key}`,
          ).toContain(key)
        }
        for (const key of effect.tenants) {
          const tenant = answer.tenants.find((entry) => entry.key === key)
          expect(effectState(effect, tenant).state, `${scenario.id} in ${key}`).toBe('baseline')
        }
      }
    }
  })
})

describe('the check itself', () => {
  const schema = z.object({ ...commonSettingsShape, state: z.object(sessionStateShape) })
  const answer = {
    application: { name: 'BoomDesk' },
    branding: { primaryColor: '#E8412C' },
    support: {},
    features: ['sso'],
    state: { startedAt: null },
  }

  it('passes an answer that fits', () => {
    expect(mismatchOf(schema, answer)).toBeUndefined()
  })

  it('names the path of a member of the wrong type', () => {
    expect(mismatchOf(schema, { ...answer, features: ['sso', 7] })).toMatch(/^features\.1: /)
  })

  it('names the path of a member that the schema does not know', () => {
    expect(mismatchOf(schema, { ...answer, branding: { primaryColor: '#E8412C', logo: 'anvil.svg' } })).toBe(
      'branding.logo: the schema does not know this member',
    )
  })

  it('names the first difference of two values', () => {
    expect(firstDifference({ a: [1, { b: 2 }] }, { a: [1, { b: 3 }] })).toBe('a.1.b: 2 against 3')
    expect(firstDifference({ a: [1] }, { a: [1, 2] })).toBe('a: 1 items against 2')
    expect(firstDifference({ a: 1 }, { a: 1 })).toBeUndefined()
  })
})
