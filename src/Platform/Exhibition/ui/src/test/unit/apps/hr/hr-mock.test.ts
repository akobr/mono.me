import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { appClient } from '@/api/apps'
import type { ActionAnswer } from '@/api/app-schemas'
import type { BackendError } from '@/api/errors'
import {
  hrActions,
  hrSettingsSchema,
  hrStateSchema,
  incidentResultSchema,
  leaveResultSchema,
  type HrSettings,
  type HrState,
} from '@/components/apps/hr/hr-schemas'
import { mockActionsOf, type MockActionContext, type MockActionOutcome } from '@/mock/apps'
import hrTenants from '@/mock/fixtures/hr.tenants.json'
import { hrMockActions } from '@/mock/modules/hr'
import { startMockRun } from '@/mock/stage'
import { tenantOf, type LooseSettings } from '../../../answers'
import { mismatchOf } from '../../../fixtures'
import { useMockBackends } from '../../../mock-backends'

// The two actions of the mock application "hr" (app/mock/modules/hr.ts), through the client of the SPA. They follow
// the rules and the sentences of the real application, so the mock, the page and the e2e tests agree with it: the
// order of the refusals, the alert from the number of losses on, the methods in turn, the leave against the total.

const t0 = Date.parse('2026-12-01T10:00:00Z')
const anvilLogistics = 'exe.acme.hr.anvil-logistics'
const rocketSkates = 'exe.acme.hr.rocket-skates'
const tunnelPainting = 'exe.acme.hr.tunnel-painting'
const talentAcquisition = 'exe.globex.hr.talent-acquisition'

useMockBackends()

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'], now: t0 + 7000 })
})
afterEach(() => {
  vi.useRealTimers()
})

const hr = () => appClient('hr')
const incident = (tenant: string, employee: unknown) => hr().postAction(tenant, hrActions.incidents, { employee })
const leave = (tenant: string, employee: unknown, days: unknown) =>
  hr().postAction(tenant, hrActions.leaveRequests, { employee, days })

const failure = (call: Promise<unknown>) =>
  call.then(
    () => undefined,
    (error: BackendError) => error,
  )

/** The result of a done action, checked member for member against the page's schema. */
function incidentOf(answer: ActionAnswer) {
  expect(answer.outcome).toBe('Done')
  const result = (answer as Extract<ActionAnswer, { outcome: 'Done' }>).result
  expect(mismatchOf(incidentResultSchema, result)).toBeUndefined()
  return incidentResultSchema.parse(result)
}

function leaveOf(answer: ActionAnswer) {
  expect(answer.outcome).toBe('Done')
  const result = (answer as Extract<ActionAnswer, { outcome: 'Done' }>).result
  expect(mismatchOf(leaveResultSchema, result)).toBeUndefined()
  return leaveResultSchema.parse(result)
}

const refusalOf = (answer: ActionAnswer) =>
  answer.outcome === 'Refused' ? answer.reason : `not refused: ${answer.outcome}`

const stateOf = (answer: ActionAnswer) => hrStateSchema.parse(answer.state)

describe('the mock of hr', () => {
  it('has the two actions of the application', () => {
    expect(mockActionsOf('hr')).toEqual(expect.arrayContaining(['incidents', 'leave-requests']))
  })
})

describe('an incident in the mock of hr', () => {
  it('costs the employee a life and answers how they were put back together', async () => {
    const answer = await incident(anvilLogistics, 'ann-vill')

    // The answer of the real application, as its report prints it.
    expect(incidentOf(answer)).toEqual({
      employee: 'ann-vill',
      name: 'Ann Vill',
      livesLost: 1,
      livesLeft: 8,
      alert: false,
      method: 'accordion-shake',
      form: 'TD-7 (Flattened)',
      message: 'Shaken back into shape. May play a faint tune when walking.',
    })
    expect(answer.state).toEqual({
      startedAt: '2026-12-01T10:00:07Z',
      employees: [
        { id: 'ann-vill', name: 'Ann Vill', role: 'Senior Anvil Rigger', livesLost: 1, leaveDaysTaken: 0 },
        { id: 'luke-downe', name: 'Luke Downe', role: 'Ledge Inspector', livesLost: 0, leaveDaysTaken: 0 },
        { id: 'miles-below', name: 'Miles Below', role: 'Canyon Floor Surveyor', livesLost: 0, leaveDaysTaken: 0 },
        { id: 'hugo-first', name: 'Hugo First', role: 'Drop Zone Volunteer', livesLost: 0, leaveDaysTaken: 0 },
      ],
      reconstitutionsToday: 1,
    })
  })

  it('is kept for the session: the next poll has the roster with the loss', async () => {
    await incident(rocketSkates, 'axel-rate')

    const tenants = (await hr().getTenants()).tenants
    const mine = hrStateSchema.parse(tenants.find((tenant) => tenant.key === rocketSkates)!.state)

    expect(mine.employees.find((employee) => employee.id === 'axel-rate')!.livesLost).toBe(1)
    expect(mine.reconstitutionsToday).toBe(1)
    // The other tenants keep the roster of the fixture.
    expect(tenants.find((tenant) => tenant.key === anvilLogistics)!.state).toEqual(hrTenants.tenants[0]!.state)
  })

  it('takes the methods of the tenant in turn, each with its own sentence', async () => {
    const results = []
    for (const employee of ['axel-rate', 'otto-brakes', 'crash-landon', 'cliff-hanger']) {
      results.push(incidentOf(await incident(rocketSkates, employee)))
    }

    expect(results.map((result) => [result.method, result.message])).toEqual([
      ['accordion-shake', 'Shaken back into shape. May play a faint tune when walking.'],
      ['inflate-with-bicycle-pump', 'Inflated back to regulation size. Please keep away from cacti.'],
      ['peel-off-the-pavement', 'Peeled off the pavement and popped back into three dimensions.'],
      ['accordion-shake', 'Shaken back into shape. May play a faint tune when walking.'],
    ])
    expect(results.every((result) => result.form === 'TD-7 (Flattened)')).toBe(true)
  })

  it('raises the alert from the number of losses on, with the channel of the Department', async () => {
    // Rocket Skates hears of it after two losses of one employee.
    const first = incidentOf(await incident(rocketSkates, 'axel-rate'))
    const other = incidentOf(await incident(rocketSkates, 'otto-brakes'))
    const second = incidentOf(await incident(rocketSkates, 'axel-rate'))
    const third = incidentOf(await incident(rocketSkates, 'axel-rate'))

    expect([first.alert, other.alert, second.alert, third.alert]).toEqual([false, false, true, true])
    expect(first.alertChannel).toBeUndefined()
    expect(second).toMatchObject({ livesLost: 2, livesLeft: 7, alertChannel: '#skates-launch-log' })
    expect(third).toMatchObject({ livesLost: 3, livesLeft: 6, alertChannel: '#skates-launch-log' })
  })

  it('is refused once the reconstitutions of the day reached the limit, and the state stays', async () => {
    // Anvil Logistics allows three a day.
    for (const employee of ['ann-vill', 'luke-downe', 'miles-below']) {
      incidentOf(await incident(anvilLogistics, employee))
    }

    const fourth = await incident(anvilLogistics, 'hugo-first')

    expect(refusalOf(fourth)).toBe(
      'The reconstitution desk has reached its limit for today. Please stay in one piece until tomorrow.',
    )
    expect(stateOf(fourth).reconstitutionsToday).toBe(3)
    expect(stateOf(fourth).employees.find((employee) => employee.id === 'hugo-first')!.livesLost).toBe(0)
    // Rocket Skates has a limit and a count of its own.
    expect(incidentOf(await incident(rocketSkates, 'axel-rate')).livesLost).toBe(1)
  })

  it('is refused where nobody counts lives: HammockHR', async () => {
    const answer = await incident(talentAcquisition, 'dot-edline')

    expect(refusalOf(answer)).toBe('Nobody counts lives here. Everybody is expected to make do with one.')
    // A refusal starts no session.
    expect(answer.state).toEqual(hrTenants.tenants[3]!.state)
  })

  it('takes only an employee of the roster of this tenant, and says so before any refusal', async () => {
    const detail = 'An incident takes an employee: the id of one of state.employees of this tenant.'

    for (const [tenant, employee] of [
      [anvilLogistics, 'axel-rate'],
      [anvilLogistics, 'Ann-Vill'],
      [anvilLogistics, undefined],
      [anvilLogistics, 7],
      // The input is looked at first in HammockHR too.
      [talentAcquisition, 'ann-vill'],
    ] as const) {
      expect(await failure(incident(tenant, employee)), `${tenant} ${String(employee)}`).toMatchObject({
        status: 400,
        code: 'InvalidInput',
        detail,
      })
    }
  })

  it('counts down from three once nine-lives is applied, and refuses the employee who is out of lives', async () => {
    const before = incidentOf(await incident(rocketSkates, 'axel-rate'))
    expect(before).toMatchObject({ livesLost: 1, livesLeft: 8 })

    // Another visitor plays nine-lives: the application reads three lives a moment later.
    startMockRun('nine-lives', 'other', Date.now())
    vi.setSystemTime(Date.now() + 6000)

    const second = incidentOf(await incident(rocketSkates, 'axel-rate'))
    const third = incidentOf(await incident(rocketSkates, 'axel-rate'))
    const fourth = await incident(rocketSkates, 'axel-rate')

    expect(second).toMatchObject({ livesLost: 2, livesLeft: 1, alert: true })
    expect(third).toMatchObject({ livesLost: 3, livesLeft: 0 })
    expect(refusalOf(fourth)).toBe('This employee is out of lives. Please stop dropping things on them.')
    // The others still have theirs: three, of which none is lost.
    expect(incidentOf(await incident(rocketSkates, 'otto-brakes'))).toMatchObject({ livesLost: 1, livesLeft: 2 })
    // HammockHR is untouched by the scenario.
    expect(refusalOf(await incident(talentAcquisition, 'sy-esta'))).toMatch(/^Nobody counts lives here/)
  })
})

describe('a leave request in the mock of hr', () => {
  it('is approved while the days taken stay within the total', async () => {
    const answer = await leave(anvilLogistics, 'luke-downe', 5)

    expect(leaveOf(answer)).toEqual({
      employee: 'luke-downe',
      name: 'Luke Downe',
      days: 5,
      leaveDaysTaken: 5,
      leaveDaysLeft: 22,
      totalDays: 27,
      message: 'Approved. The calendar has been warned.',
    })
    const state = stateOf(answer)
    expect(state.startedAt).toBe('2026-12-01T10:00:07Z')
    expect(state.employees.map((employee) => employee.leaveDaysTaken)).toEqual([0, 5, 0, 0])
    // Leave costs no life and no reconstitution.
    expect(state.reconstitutionsToday).toBe(0)
    expect(state.employees.every((employee) => employee.livesLost === 0)).toBe(true)
  })

  it('approves exactly the total, and refuses one day more with the days that are left', async () => {
    // Tunnel Painting has 22 days.
    expect(leaveOf(await leave(tunnelPainting, 'dee-tour', 10))).toMatchObject({ leaveDaysLeft: 12, totalDays: 22 })

    const tooMuch = await leave(tunnelPainting, 'dee-tour', 30)
    expect(refusalOf(tooMuch)).toBe('That is more leave than is left: 12 of 22 days.')
    expect(stateOf(tooMuch).employees.find((employee) => employee.id === 'dee-tour')!.leaveDaysTaken).toBe(10)

    expect(leaveOf(await leave(tunnelPainting, 'dee-tour', 12))).toMatchObject({ leaveDaysTaken: 22, leaveDaysLeft: 0 })
    expect(refusalOf(await leave(tunnelPainting, 'dee-tour', 1))).toBe('That is more leave than is left: 0 of 22 days.')
    // Everybody has their own days.
    expect(leaveOf(await leave(tunnelPainting, 'matt-finish', 1))).toMatchObject({ leaveDaysLeft: 21 })
  })

  it('works in HammockHR as well, against its own total', async () => {
    expect(leaveOf(await leave(talentAcquisition, 'sy-esta', 30))).toMatchObject({ leaveDaysLeft: 5, totalDays: 35 })
    expect(refusalOf(await leave(talentAcquisition, 'sy-esta', 10))).toBe(
      'That is more leave than is left: 5 of 35 days.',
    )
  })

  it('takes an employee of the roster and whole days from 1 to 60', async () => {
    const detail =
      'A leave request takes an employee, the id of one of state.employees of this tenant, and days from 1 to 60.'

    for (const [employee, days] of [
      ['nobody', 5],
      ['luke-downe', 0],
      ['luke-downe', 61],
      ['luke-downe', 2.5],
      ['luke-downe', '5'],
      ['luke-downe', undefined],
      [undefined, 5],
    ] as const) {
      expect(await failure(leave(anvilLogistics, employee, days)), `${String(employee)} ${String(days)}`).toMatchObject(
        { status: 400, code: 'InvalidInput', detail },
      )
    }

    // Sixty days are an input the application takes, and a request no tenant approves.
    expect(refusalOf(await leave(anvilLogistics, 'luke-downe', 60))).toBe(
      'That is more leave than is left: 27 of 27 days.',
    )
  })

  it('approves what was refused a moment before, once more-leave is applied', async () => {
    expect(leaveOf(await leave(rocketSkates, 'cliff-hanger', 30))).toMatchObject({ leaveDaysLeft: 0, totalDays: 30 })
    expect(refusalOf(await leave(rocketSkates, 'cliff-hanger', 5))).toBe(
      'That is more leave than is left: 0 of 30 days.',
    )

    // Another visitor plays more-leave: five more days on the Solution, so in every tenant.
    startMockRun('more-leave', 'other', Date.now())
    vi.setSystemTime(Date.now() + 6000)

    expect(leaveOf(await leave(rocketSkates, 'cliff-hanger', 5))).toMatchObject({
      leaveDaysTaken: 35,
      leaveDaysLeft: 0,
      totalDays: 35,
    })
    expect(leaveOf(await leave(talentAcquisition, 'van-parker', 30))).toMatchObject({
      leaveDaysLeft: 10,
      totalDays: 40,
    })
  })
})

// The rules that no fixture and no scenario reaches: a configuration that lost a member. The real application decides
// each of them without throwing (its report lists them), and the mock follows it.
describe('the mock of hr with a configuration that lost a member', () => {
  /** An action of the mock in Anvil Logistics, with the settings and the state as the test changes them. */
  function act(
    action: keyof typeof hrMockActions,
    body: Record<string, unknown>,
    change: (settings: LooseSettings, state: HrState) => void = () => undefined,
  ): MockActionOutcome {
    const tenant = tenantOf('hr', anvilLogistics)
    const loose = structuredClone(tenant.settings) as LooseSettings
    const state = hrStateSchema.parse(tenant.state)
    change(loose, state)

    const context: MockActionContext<HrSettings, HrState> = {
      app: 'hr',
      tenant,
      settings: hrSettingsSchema.parse(loose),
      state,
      body,
      now: '2026-12-01T10:00:07Z',
      setState: () => undefined,
      done: (result, next) => ({ kind: 'done', result, state: next }),
      refused: (reason) => ({ kind: 'refused', reason }),
      invalid: (detail) => ({ kind: 'invalid', detail }),
    }
    return hrMockActions[action](context)
  }

  const incidentAt = (change: (settings: LooseSettings, state: HrState) => void) =>
    act('incidents', { employee: 'ann-vill' }, change)
  const resultOf = (outcome: MockActionOutcome) =>
    incidentResultSchema.parse(outcome.kind === 'done' ? outcome.result : undefined)

  it('refuses an incident where survival tracking is not switched on', () => {
    const switchedOff = {
      kind: 'refused',
      reason: 'Survival tracking is switched off here. Incidents still happen; nobody writes them down.',
    }

    expect(
      incidentAt((settings) => {
        settings.survival.enabled = false
      }),
    ).toEqual(switchedOff)
    expect(
      incidentAt((settings) => {
        delete settings.survival.enabled
      }),
    ).toEqual(switchedOff)
    // Switched off comes before out of lives and before the limit of the day.
    expect(
      incidentAt((settings, state) => {
        settings.survival.enabled = false
        state.employees[0]!.livesLost = 9
        state.reconstitutionsToday = 3
      }),
    ).toEqual(switchedOff)
  })

  it('gives no lives where the configuration names no number, and out of lives comes before the limit', () => {
    const outOfLives = {
      kind: 'refused',
      reason: 'This employee is out of lives. Please stop dropping things on them.',
    }

    expect(
      incidentAt((settings) => {
        delete settings.survival.livesPerEmployee
      }),
    ).toEqual(outOfLives)
    expect(
      incidentAt((settings) => {
        settings.survival.livesPerEmployee = -1
      }),
    ).toEqual(outOfLives)
    expect(
      incidentAt((_, state) => {
        state.employees[0]!.livesLost = 9
        state.reconstitutionsToday = 3
      }),
    ).toEqual(outOfLives)
  })

  it('has no limit of a day where the configuration sets none', () => {
    const outcome = incidentAt((settings, state) => {
      delete settings.reconstitution.maxPerDay
      state.reconstitutionsToday = 40
    })

    expect(resultOf(outcome)).toMatchObject({ livesLost: 1, livesLeft: 8, method: 'inflate-with-bicycle-pump' })
    // And none at all without the reconstitution settings: nobody wrote down how.
    const bare = incidentAt((settings) => {
      delete settings.reconstitution
    })
    expect(resultOf(bare)).toEqual({
      employee: 'ann-vill',
      name: 'Ann Vill',
      livesLost: 1,
      livesLeft: 8,
      alert: false,
      message: 'Dusted off and sent back to work. Nobody wrote down how.',
    })
    expect(bare.kind === 'done' && 'method' in (bare.result as object)).toBe(false)
    expect(bare.kind === 'done' && 'form' in (bare.result as object)).toBe(false)
  })

  it('names the method and the form only where the configuration has them', () => {
    const noMethods = resultOf(
      incidentAt((settings) => {
        settings.reconstitution.methods = []
      }),
    )
    expect(noMethods.method).toBeUndefined()
    expect(noMethods.form).toBe('TD-7 (Flattened)')
    expect(noMethods.message).toBe('Dusted off and sent back to work. Nobody wrote down how.')

    const noForm = resultOf(
      incidentAt((settings) => {
        delete settings.reconstitution.requiresForm
      }),
    )
    expect(noForm).toMatchObject({ method: 'accordion-shake' })
    expect(noForm.form).toBeUndefined()

    const withMethod = (method: string) =>
      resultOf(
        incidentAt((settings) => {
          settings.reconstitution.methods = [method]
        }),
      )
    expect(withMethod('reassemble-from-ashes').message).toBe('Swept up and reassembled. The eyebrows will follow.')
    // A method that the manual does not know, also one that is named as a part of every object.
    for (const method of ['origami', 'toString', 'constructor']) {
      expect(withMethod(method), method).toMatchObject({
        method,
        message: 'Put back together by a method that the manual does not cover yet.',
      })
    }
  })

  it('raises no alert without a number of losses, and names no channel that the configuration does not have', () => {
    const atLosses = (change: (settings: LooseSettings) => void) =>
      resultOf(
        incidentAt((settings, state) => {
          state.employees[0]!.livesLost = 5
          change(settings)
        }),
      )

    expect(
      atLosses((settings) => {
        delete settings.survival.alertAfterLosses
      }),
    ).toMatchObject({ alert: false })
    const silent = atLosses((settings) => {
      delete settings.survival.alertChannel
    })
    expect(silent.alert).toBe(true)
    expect(silent.alertChannel).toBeUndefined()
    expect(atLosses(() => undefined)).toMatchObject({ alert: true, alertChannel: '#anvils-overhead' })
  })

  it('approves no leave without a total, and leaves nothing when the total shrank under the days taken', () => {
    const ask = (change: (settings: LooseSettings, state: HrState) => void) =>
      act('leave-requests', { employee: 'ann-vill', days: 1 }, change)

    expect(
      ask((settings) => {
        delete settings.leave.totalDays
      }),
    ).toEqual({
      kind: 'refused',
      reason: 'The configuration of this tenant sets no total of leave, so nothing can be approved.',
    })
    expect(
      ask((settings, state) => {
        settings.leave.totalDays = 5
        state.employees[0]!.leaveDaysTaken = 10
      }),
    ).toEqual({ kind: 'refused', reason: 'That is more leave than is left: 0 of 5 days.' })
    expect(
      ask((settings) => {
        settings.leave.totalDays = -4
      }),
    ).toEqual({ kind: 'refused', reason: 'That is more leave than is left: 0 of 0 days.' })
  })
})
