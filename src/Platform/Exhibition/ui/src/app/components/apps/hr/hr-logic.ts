import type { HrEmployee, HrSettings, HrState } from './hr-schemas'

/**
 * What the page works out from a tenant's settings and the visitor's state, as the application itself does. Nothing
 * of it is kept: the hearts and the days left follow the settings of the last poll, so a scenario that changes a
 * value changes the page without an action.
 */

/** The lives of an employee: `left` whole hearts of `lives`. */
export interface Hearts {
  lives: number
  left: number
}

/**
 * The hearts of an employee, or undefined where nobody counts lives (HammockHR has no survival settings). The state
 * has only the lives lost; how many there are is the tenant's configuration at this moment.
 */
export function heartsOf(
  settings: Pick<HrSettings, 'survival'>,
  employee: Pick<HrEmployee, 'livesLost'>,
): Hearts | undefined {
  if (!settings.survival) {
    return undefined
  }

  // A configuration that names no number of lives gives none.
  const lives = Math.max(Math.floor(settings.survival.livesPerEmployee ?? 0), 0)
  return { lives, left: Math.max(lives - employee.livesLost, 0) }
}

/** No row is longer than this: the schema of ToonDayHR allows nine lives, and a card is a phone wide. */
export const maxDrawnHearts = 12

/** The row of hearts as it is drawn: the whole ones first, then the lost ones. */
export function heartRow(hearts: Hearts): ('whole' | 'lost')[] {
  const whole = Math.min(hearts.left, maxDrawnHearts)
  const lost = Math.min(hearts.lives - hearts.left, maxDrawnHearts - whole)
  return [...Array<'whole'>(whole).fill('whole'), ...Array<'lost'>(lost).fill('lost')]
}

/** Where an employee stands against the leave of the tenant. Without a total nothing can be said, or approved. */
export interface LeaveBalance {
  taken: number
  total: number | undefined
  left: number | undefined
  /** The part of the total that is taken, from 0 to 1, for a bar. */
  share: number
}

export function leaveOf(
  settings: Pick<HrSettings, 'leave'>,
  employee: Pick<HrEmployee, 'leaveDaysTaken'>,
): LeaveBalance {
  const taken = employee.leaveDaysTaken
  if (settings.leave.totalDays === undefined) {
    return { taken, total: undefined, left: undefined, share: 0 }
  }

  const total = Math.max(settings.leave.totalDays, 0)
  // Never below zero: a total that shrinks under what is taken leaves nothing, and takes nothing back.
  return { taken, total, left: Math.max(total - taken, 0), share: total > 0 ? Math.min(taken / total, 1) : 0 }
}

/** The days a visitor may ask for. The application takes 1 to 60; no tenant of the exhibition approves 60. */
export const leaveChoices = [1, 5, 10, 30] as const

/**
 * The method of the next reconstitution: the methods of the tenant take turns by the count of the session. Undefined
 * for a tenant whose configuration lists none.
 */
export function nextMethod(methods: readonly string[] | undefined, reconstitutionsToday: number): string | undefined {
  return methods && methods.length > 0 ? methods[reconstitutionsToday % methods.length] : undefined
}

/** The reconstitutions of the session against the limit of a day. */
export interface DayMeter {
  used: number
  /** The limit of the tenant; undefined when its configuration sets none. */
  max: number | undefined
  /** The limit is reached: the next incident is refused. */
  full: boolean
  /** One mark per reconstitution of the day, the used ones first; empty without a limit, or with one too long to draw. */
  marks: boolean[]
}

/** No meter is longer than this. */
export const maxDrawnMarks = 12

export function reconstitutionMeter(
  settings: Pick<HrSettings, 'reconstitution'>,
  state: Pick<HrState, 'reconstitutionsToday'>,
): DayMeter {
  const used = state.reconstitutionsToday
  const max = settings.reconstitution?.maxPerDay
  if (max === undefined) {
    return { used, max, full: false, marks: [] }
  }

  const drawn = Math.max(Math.floor(max), 0)
  return {
    used,
    max,
    full: used >= max,
    marks: drawn <= maxDrawnMarks ? Array.from({ length: drawn }, (_, index) => index < used) : [],
  }
}

/**
 * The settings that decide an action, as one text to compare: the answer of an action is of its moment, and the page
 * says so once a scenario changed one of them under it.
 */
export const rulesOf = (...settings: unknown[]): string => JSON.stringify(settings)

/** A span of days in words: "half a day", "1 day", "14 days". */
export function formatDays(days: number): string {
  if (days === 0.5) {
    return 'half a day'
  }
  return `${days} ${days === 1 ? 'day' : 'days'}`
}

/** Two letters of a name for a badge: "AV" of Ann Vill. */
export function initialsOf(name: string): string {
  return name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((word) => word[0]!.toUpperCase())
    .join('')
}
