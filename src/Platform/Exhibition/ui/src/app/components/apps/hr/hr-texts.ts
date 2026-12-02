import { formatDays } from './hr-logic'
import type { IncidentResult, LeaveResult } from './hr-schemas'

/**
 * Every text of the HR page, so a change of the wording is this one file. What the application answers (the message
 * of a reconstitution, the reason of a refusal) is the application's own text and is not here.
 */

const lives = (count: number) => `${count} ${count === 1 ? 'life' : 'lives'}`
const losses = (count: number) => `${count} ${count === 1 ? 'loss' : 'losses'}`

export const hrTexts = {
  /** Beside a value that changed since the last poll, as in "What the platform says". */
  changed: 'changed',
  was: (old: string) => `was ${old}`,
  /** A member that the configuration of the tenant does not have. */
  notSet: 'not set',
  on: 'on',
  off: 'off',
  yes: 'yes',
  no: 'no',

  roster: {
    title: 'The roster',
    lead: (department: string) => `Four employees of ${department}. Every incident costs one of them a life.`,
    leadWithoutLives: (department: string, application: string) =>
      `Four employees of ${department}. ${application} counts no lives, so nobody here has hearts.`,
    report: 'Report an incident',
    reportFor: (name: string) => `Report an incident for ${name}`,
    lives: (left: number, of: number) => `${left} of ${of} lives left`,
    noLives: 'No lives counted',
    empty: 'Nobody has needed a reconstitution yet. Report an incident to see how it goes.',
    emptyWithoutLives: 'No incident reported yet. Report one to hear what this application makes of it.',
    inactive: (application: string, status: string) =>
      `${application} files no incidents while this tenant is ${status.toLowerCase()}. On an active tenant every report costs a life.`,
    inactiveWithoutLives: (application: string, status: string) =>
      `${application} files no incidents while this tenant is ${status.toLowerCase()}. On an active tenant it would only say that nobody counts lives here.`,
    /** Under an answer that a change of the configuration left behind. */
    outdated: 'The configuration changed since this answer. Report again to see what it says now.',
    meter: {
      label: 'Reconstitutions today',
      of: (used: number, max: number) => `${used} of ${max}`,
      noLimit: (used: number) => `${used}, and no limit is set`,
      full: 'The desk takes no more today.',
    },
    result: {
      lost: (name: string, left: number, of: number) => `${name} lost a life. ${left} of ${of} left.`,
      method: 'Put back together by',
      form: 'Form filed',
    },
    alert: {
      title: (channel: string | undefined) => (channel ? `Alert posted to ${channel}` : 'Alert raised'),
      text: (name: string, lost: number, after: number | undefined) =>
        after === undefined
          ? `${name} is down ${lives(lost)}.`
          : `${name} is down ${lives(lost)}, and this Department hears of it from ${losses(after)} on.`,
    },
    facts: {
      heading: 'What decides it',
      lives: 'Lives per employee',
      tracking: 'Survival tracking',
      reset: 'Lives come back',
      alertAfter: 'Alert after',
      alertAfterValue: (count: number) => losses(count),
      alertChannel: 'Alert goes to',
      methods: 'Reconstitution methods, in turn',
      next: 'next',
      form: 'Form to file',
      trackingAbsent: 'not in this configuration',
    },
  },

  leave: {
    title: 'The leave desk',
    lead: 'A request is approved while the days taken stay within the total.',
    sum: 'The leave of a year',
    base: 'Base',
    bonus: '+ bonus',
    total: '= total',
    carryOver: 'Unused days carry over',
    who: 'Who is asking',
    balance: (left: number, total: number) => `${left} of ${total} days left`,
    noTotal: 'No total is set, so nothing can be approved.',
    days: 'For how long',
    daysChoice: (days: number) => formatDays(days),
    request: 'Request leave',
    approved: (name: string, days: number, left: number, total: number) =>
      `${name} takes ${formatDays(days)}. ${left} of ${total} days are left.`,
    empty: 'No requests yet. The calendar is suspiciously empty.',
    /** Under an answer that a change of the configuration left behind. */
    outdated: 'The configuration changed since this answer. Ask again to see what it says now.',
    inactive: (application: string, status: string) =>
      `${application} approves no leave while this tenant is ${status.toLowerCase()}. On an active tenant a request is checked against the total above.`,
  },

  policy: {
    title: 'The policy at a glance',
    lead: 'What else the configuration says about working here. Nothing to press: it changes when the platform does.',
    cycle: 'Payroll cycle',
    payday: 'Payday',
    paydayValue: (day: number) => `day ${day} of the month`,
    currency: 'Paid in',
    reviews: 'Performance reviews',
    onboarding: 'Onboarding takes',
    checklist: 'Onboarding checklist',
    checklistCount: (count: number) => `${count} ${count === 1 ? 'item' : 'items'}`,
    seats: 'Seats',
    risk: 'Risk profile',
  },

  perks: {
    title: 'The perks',
    lead: (application: string) => `${application} counts no lives. It keeps its people with perks instead.`,
    relocation: 'Relocation',
    package: 'The package',
    includes: 'It includes',
    target: 'Relocations to make this quarter',
    dressCode: 'The dress code',
    dressDefault: 'By default',
    neckties: 'Neckties',
    shoes: 'Shoes',
    payroll: 'The payroll',
    currency: 'Paid in',
    bonus: 'Bonuses arrive as',
  },
} as const

/** A currency code with what it is in words, for the one that needs it: HammockHR pays in gold. */
export const currencyText = (code: string): string => (code === 'XAU' ? 'XAU (gold)' : code)

/**
 * What a screen reader is told when an action is done: the lines of the answer as its card shows them, as one
 * sentence for the live region of the layout. The message is the application's own.
 */
export const incidentSaid = (result: IncidentResult): string =>
  [
    hrTexts.roster.result.lost(result.name, result.livesLeft, result.livesLeft + result.livesLost),
    result.message,
    result.alert ? `${hrTexts.roster.alert.title(result.alertChannel)}.` : undefined,
  ]
    .filter((sentence) => sentence !== undefined)
    .join(' ')

export const leaveSaid = (result: LeaveResult): string =>
  `${result.message} ${hrTexts.leave.approved(result.name, result.days, result.leaveDaysLeft, result.totalDays)}`
