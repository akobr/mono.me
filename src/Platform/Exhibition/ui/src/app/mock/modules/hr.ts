import { nextMethod } from '@/components/apps/hr/hr-logic'
import type { HrSettings, HrState, IncidentResult, LeaveResult } from '@/components/apps/hr/hr-schemas'
import { defineMockActions, type MockAction } from '../apps'

/**
 * The two actions of the application "hr" in the mock, by the rules of the real one (Apps.Hr/src/HrApp.cs) and with
 * its own sentences, so a visitor of the mock and the e2e tests see the same outcomes: done, refused with the
 * application's reason, or an input it does not take. The settings are those of the moment, with what a mock run
 * changed: three lives after nine-lives, five more days after more-leave.
 */

/** What the application says to an input it does not take. */
const incidentInput = 'An incident takes an employee: the id of one of state.employees of this tenant.'
const leaveInput =
  'A leave request takes an employee, the id of one of state.employees of this tenant, and days from 1 to 60.'

/** Why the configuration says no, in the application's words. */
const reasons = {
  noSurvivalTracking: 'Nobody counts lives here. Everybody is expected to make do with one.',
  survivalSwitchedOff: 'Survival tracking is switched off here. Incidents still happen; nobody writes them down.',
  outOfLives: 'This employee is out of lives. Please stop dropping things on them.',
  limitReached: 'The reconstitution desk has reached its limit for today. Please stay in one piece until tomorrow.',
  noLeaveTotal: 'The configuration of this tenant sets no total of leave, so nothing can be approved.',
  notEnoughLeave: (left: number, total: number) => `That is more leave than is left: ${left} of ${total} days.`,
} as const

const leaveApproved = 'Approved. The calendar has been warned.'

/** What ToonDayHR writes into the file about a reconstitution: a fixed text per method. */
const reconstitutions: Record<string, string> = {
  'accordion-shake': 'Shaken back into shape. May play a faint tune when walking.',
  'inflate-with-bicycle-pump': 'Inflated back to regulation size. Please keep away from cacti.',
  'peel-off-the-pavement': 'Peeled off the pavement and popped back into three dimensions.',
  'reassemble-from-ashes': 'Swept up and reassembled. The eyebrows will follow.',
}

function describe(method: string | undefined): string {
  if (method === undefined) {
    return 'Dusted off and sent back to work. Nobody wrote down how.'
  }
  return Object.hasOwn(reconstitutions, method)
    ? reconstitutions[method]!
    : 'Put back together by a method that the manual does not cover yet.'
}

/** The days of one leave request, as the application takes them. */
const minLeaveDays = 1
const maxLeaveDays = 60

/**
 * The actions by the names of the application's routes. Exported for the tests, which try them with configurations
 * that no fixture and no scenario has.
 */
export const hrMockActions: Record<'incidents' | 'leave-requests', MockAction<HrSettings, HrState>> = {
  incidents: ({ settings, state, body, done, refused, invalid }) => {
    // The input is checked before the configuration, so an unknown employee is a 400 in HammockHR too.
    const employee = state.employees.find((entry) => entry.id === body.employee)
    if (!employee) {
      return invalid(incidentInput)
    }

    const survival = settings.survival
    if (!survival) {
      return refused(reasons.noSurvivalTracking)
    }
    if (survival.enabled !== true) {
      return refused(reasons.survivalSwitchedOff)
    }

    const lives = Math.max(survival.livesPerEmployee ?? 0, 0)
    if (employee.livesLost >= lives) {
      return refused(reasons.outOfLives)
    }

    const reconstitution = settings.reconstitution
    if (reconstitution?.maxPerDay !== undefined && state.reconstitutionsToday >= reconstitution.maxPerDay) {
      return refused(reasons.limitReached)
    }

    const livesLost = employee.livesLost + 1
    // Every loss from the number on raises the alert, not only the one that reaches it.
    const alert = survival.alertAfterLosses !== undefined && livesLost >= survival.alertAfterLosses
    const method = nextMethod(reconstitution?.methods, state.reconstitutionsToday)

    // A member without a value is absent from the answer, as in the real one.
    const result: IncidentResult = {
      employee: employee.id,
      name: employee.name,
      livesLost,
      livesLeft: lives - livesLost,
      alert,
      ...(alert && survival.alertChannel !== undefined ? { alertChannel: survival.alertChannel } : {}),
      ...(method !== undefined ? { method } : {}),
      ...(reconstitution?.requiresForm !== undefined ? { form: reconstitution.requiresForm } : {}),
      message: describe(method),
    }

    return done(result, {
      ...state,
      employees: state.employees.map((entry) => (entry.id === employee.id ? { ...entry, livesLost } : entry)),
      reconstitutionsToday: state.reconstitutionsToday + 1,
    })
  },

  'leave-requests': ({ settings, state, body, done, refused, invalid }) => {
    const employee = state.employees.find((entry) => entry.id === body.employee)
    const days = body.days
    if (
      !employee ||
      typeof days !== 'number' ||
      !Number.isInteger(days) ||
      days < minLeaveDays ||
      days > maxLeaveDays
    ) {
      return invalid(leaveInput)
    }

    if (settings.leave.totalDays === undefined) {
      return refused(reasons.noLeaveTotal)
    }

    const total = Math.max(settings.leave.totalDays, 0)
    // Never below zero: a total that shrinks under what is taken leaves nothing, and takes nothing back.
    const left = Math.max(total - employee.leaveDaysTaken, 0)
    if (days > left) {
      return refused(reasons.notEnoughLeave(left, total))
    }

    const leaveDaysTaken = employee.leaveDaysTaken + days
    const result: LeaveResult = {
      employee: employee.id,
      name: employee.name,
      days,
      leaveDaysTaken,
      leaveDaysLeft: total - leaveDaysTaken,
      totalDays: total,
      message: leaveApproved,
    }

    return done(result, {
      ...state,
      employees: state.employees.map((entry) => (entry.id === employee.id ? { ...entry, leaveDaysTaken } : entry)),
    })
  },
}

export default defineMockActions<HrSettings, HrState>('hr', hrMockActions)
