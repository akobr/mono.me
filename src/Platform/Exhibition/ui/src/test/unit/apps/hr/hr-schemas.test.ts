import { describe, expect, it } from 'vitest'
import { z } from 'zod'
import { appAnswerSchema, tenantSchema } from '@/api/app-schemas'
import {
  hrActions,
  hrSettingsSchema,
  hrStateSchema,
  incidentResultSchema,
  leaveResultSchema,
} from '@/components/apps/hr/hr-schemas'
import hrApp from '@/mock/fixtures/hr.app.json'
import hrTenants from '@/mock/fixtures/hr.tenants.json'
import { tenantOf } from '../../../answers'
import { mismatchOf } from '../../../fixtures'

// The contract of the application "hr" as the page reads it. The fixtures are the application's real answers (its
// .NET tests write them), so a schema that refuses a member, or would drop one, has parted from the backend. The
// results of the two actions are the answers that the application's report prints.

const anvilLogistics = 'exe.acme.hr.anvil-logistics'
const rocketSkates = 'exe.acme.hr.rocket-skates'
const tunnelPainting = 'exe.acme.hr.tunnel-painting'
const talentAcquisition = 'exe.globex.hr.talent-acquisition'

const tenants = z.array(tenantSchema).parse(hrTenants.tenants)
const settingsOf = (key: string) => hrSettingsSchema.parse(tenants.find((tenant) => tenant.key === key)!.settings)

describe('the settings and the state of hr', () => {
  it('fit the four tenants of the fixture, member for member', () => {
    expect(tenants.map((tenant) => tenant.key)).toEqual([
      anvilLogistics,
      rocketSkates,
      tunnelPainting,
      talentAcquisition,
    ])

    for (const tenant of hrTenants.tenants) {
      expect(mismatchOf(hrSettingsSchema, tenant.settings), `${tenant.key} settings`).toBeUndefined()
      expect(mismatchOf(hrStateSchema, tenant.state), `${tenant.key} state`).toBeUndefined()
    }
  })

  it('give ToonDayHR its lives and its reconstitutions, and no perks', () => {
    for (const key of [anvilLogistics, rocketSkates, tunnelPainting]) {
      const settings = settingsOf(key)

      expect(settings.application.name, key).toBe('ToonDayHR')
      expect(settings.survival, key).toMatchObject({ enabled: true, livesPerEmployee: 9 })
      expect(settings.reconstitution!.methods, key).toEqual([
        'accordion-shake',
        'inflate-with-bicycle-pump',
        'peel-off-the-pavement',
      ])
      expect(settings.relocation, key).toBeUndefined()
      expect(settings.dressCode, key).toBeUndefined()
      expect(settings.payroll.bonusDelivery, key).toBeUndefined()
    }

    // What the three Departments set for themselves.
    expect(
      [anvilLogistics, rocketSkates, tunnelPainting].map((key) => {
        const { leave, survival, reconstitution } = settingsOf(key)
        return [
          leave.bonusDays,
          leave.totalDays,
          survival!.alertAfterLosses,
          survival!.alertChannel,
          reconstitution!.maxPerDay,
        ]
      }),
    ).toEqual([
      [7, 27, 3, '#anvils-overhead', 3],
      [10, 30, 2, '#skates-launch-log', 5],
      [2, 22, 5, '#trompe-loeil', 3],
    ])
  })

  it('give HammockHR its perks, and no lives', () => {
    const settings = settingsOf(talentAcquisition)

    expect(settings.application.name).toBe('HammockHR')
    expect(settings.survival).toBeUndefined()
    expect(settings.reconstitution).toBeUndefined()
    expect(settings.riskProfile).toBeUndefined()
    expect(settings.relocation).toEqual({
      package: 'Cypress Creek Deluxe',
      includes: ['split-level home', 'moving truck', 'welcome basket'],
      quarterlyTarget: 128,
    })
    expect(settings.dressCode).toEqual({ default: 'casual', neckties: 'strongly discouraged', shoes: 'optional' })
    expect(settings.payroll).toMatchObject({ currency: 'XAU', bonusDelivery: 'gold bars, hand-delivered by the CEO' })
    expect(settings.onboarding.checklist).toHaveLength(7)
    expect(settings.onboarding.durationDays).toBe(0.5)
    expect(settings.leave).toEqual({ baseDays: 20, bonusDays: 15, totalDays: 35, carryOver: true })
  })

  it('take a tenant whose configuration has only what every HR tenant has', () => {
    const bare = {
      application: {},
      branding: { primaryColor: '#2E8B57' },
      support: {},
      features: [],
      leave: {},
      payroll: {},
      reviews: {},
      onboarding: { checklist: [] },
    }

    expect(hrSettingsSchema.safeParse(bare).success).toBe(true)
    // The two lists inside the optional parts are always lists.
    expect(hrSettingsSchema.safeParse({ ...bare, reconstitution: {} }).success).toBe(false)
    expect(hrSettingsSchema.safeParse({ ...bare, reconstitution: { methods: [] } }).success).toBe(true)
    expect(hrSettingsSchema.safeParse({ ...bare, relocation: { includes: [] } }).success).toBe(true)
    expect(hrSettingsSchema.safeParse({ ...bare, onboarding: {} }).success).toBe(false)
  })

  it('refuse a value of another type, so the page says that it and the application disagree', () => {
    const tenant = tenantOf('hr', anvilLogistics, (changed) => {
      changed.settings.survival.livesPerEmployee = 'nine'
    })

    expect(mismatchOf(hrSettingsSchema, tenant.settings)).toContain('survival.livesPerEmployee')
  })

  it('have a roster of four per tenant, nobody hurt and nobody away, with ids of their own', () => {
    const rosters = hrTenants.tenants.map((tenant) => hrStateSchema.parse(tenant.state))

    for (const roster of rosters) {
      expect(roster.startedAt).toBeNull()
      expect(roster.reconstitutionsToday).toBe(0)
      expect(roster.employees).toHaveLength(4)
      expect(roster.employees.every((employee) => employee.livesLost === 0 && employee.leaveDaysTaken === 0)).toBe(true)
    }
    expect(new Set(rosters.flatMap((roster) => roster.employees.map((employee) => employee.id))).size).toBe(16)
  })
})

describe('the answers of the actions of hr', () => {
  it('are named as the application routes them', () => {
    expect(hrActions).toEqual({ incidents: 'incidents', leaveRequests: 'leave-requests' })
  })

  it('an incident without an alert has no channel', () => {
    const result = {
      employee: 'ann-vill',
      name: 'Ann Vill',
      livesLost: 1,
      livesLeft: 8,
      alert: false,
      method: 'accordion-shake',
      form: 'TD-7 (Flattened)',
      message: 'Shaken back into shape. May play a faint tune when walking.',
    }

    expect(mismatchOf(incidentResultSchema, result)).toBeUndefined()
  })

  it('an incident with an alert names the channel', () => {
    const result = {
      employee: 'axel-rate',
      name: 'Axel Rate',
      livesLost: 2,
      livesLeft: 7,
      alert: true,
      alertChannel: '#skates-launch-log',
      method: 'inflate-with-bicycle-pump',
      form: 'TD-7 (Flattened)',
      message: 'Inflated back to regulation size. Please keep away from cacti.',
    }

    expect(mismatchOf(incidentResultSchema, result)).toBeUndefined()
  })

  it('an incident of a tenant without methods or a form has neither', () => {
    const result = {
      employee: 'ann-vill',
      name: 'Ann Vill',
      livesLost: 1,
      livesLeft: 8,
      alert: false,
      message: 'Dusted off and sent back to work. Nobody wrote down how.',
    }

    expect(mismatchOf(incidentResultSchema, result)).toBeUndefined()
    expect(incidentResultSchema.safeParse({ ...result, message: undefined }).success).toBe(false)
  })

  it('an approved leave request says where the employee stands', () => {
    const result = {
      employee: 'luke-downe',
      name: 'Luke Downe',
      days: 5,
      leaveDaysTaken: 5,
      leaveDaysLeft: 22,
      totalDays: 27,
      message: 'Approved. The calendar has been warned.',
    }

    expect(mismatchOf(leaveResultSchema, result)).toBeUndefined()
    expect(leaveResultSchema.safeParse({ ...result, days: '5' }).success).toBe(false)
  })
})

describe('the fixture of GET /api/app of hr', () => {
  it('publishes no choices: both actions take an employee of the roster', () => {
    const answer = appAnswerSchema.parse(hrApp)

    expect(answer.app).toBe('hr')
    expect(answer.solution.key).toBe('rst.hr')
    expect(answer.choices).toBeUndefined()
  })
})
