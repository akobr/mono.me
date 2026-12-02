import type { TenantView } from '@/api/app-schemas'

/**
 * What changed between two polls of a tenant (spec 5.5, "What the platform says"). The settings are compared as a
 * flat list of paths: objects are walked, an array is one value, a number is compared by value. The tenant's status
 * is one more path, `status`, which no setting may use.
 */

/** The reserved path of the tenant's status among the paths of its settings. */
export const statusPath = 'status'

/**
 * Paths that move with every read and so are no change: the countdown of social ends seven days after each read.
 * A caller adds its own.
 */
export const volatilePaths: readonly string[] = ['countdown.endsAt']

/** How long a changed value stays marked. */
export const markLifetimeMs = 10_000

const isObject = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value)

/** Whether two values of a backend are the same: deep for arrays and objects, by value for everything else. */
export function sameValue(left: unknown, right: unknown): boolean {
  if (left === right) {
    return true
  }
  if (Array.isArray(left) && Array.isArray(right)) {
    return left.length === right.length && left.every((item, index) => sameValue(item, right[index]))
  }
  if (isObject(left) && isObject(right)) {
    const keys = Object.keys(left)
    return (
      keys.length === Object.keys(right).length && keys.every((key) => key in right && sameValue(left[key], right[key]))
    )
  }
  return false
}

/** The leaves of a settings object by path (`tickets.prefix`), in the order of the document. An array is a leaf. */
export function flattenValues(value: unknown, prefix = '', into = new Map<string, unknown>()): Map<string, unknown> {
  if (!isObject(value)) {
    if (prefix) {
      into.set(prefix, value)
    }
    return into
  }

  for (const [key, member] of Object.entries(value)) {
    flattenValues(member, prefix ? `${prefix}.${key}` : key, into)
  }
  return into
}

/** Every value of a tenant that can change: its status first, then its settings. */
export function watchedValues(tenant: Pick<TenantView, 'status' | 'settings'>): Map<string, unknown> {
  return flattenValues(tenant.settings, '', new Map<string, unknown>([[statusPath, tenant.status]]))
}

/** The value at a path of a tenant: `status`, or a member of its settings. Undefined when it is absent. */
export function valueAt(tenant: Pick<TenantView, 'status' | 'settings'> | undefined, path: string): unknown {
  if (!tenant) {
    return undefined
  }
  if (path === statusPath) {
    return tenant.status
  }

  let value: unknown = tenant.settings
  for (const segment of path.split('.')) {
    if (!isObject(value) || !Object.hasOwn(value, segment)) {
      return undefined
    }
    value = value[segment]
  }
  return value
}

/** A value that differs between two polls. `old` or `new` is undefined for a path that appeared or went away. */
export interface ValueChange {
  path: string
  old: unknown
  new: unknown
}

/** The paths whose values differ, in the order of the newer list, then the paths that went away. */
export function compareValues(
  previous: ReadonlyMap<string, unknown>,
  next: ReadonlyMap<string, unknown>,
  volatile: Iterable<string> = volatilePaths,
): ValueChange[] {
  const skipped = new Set(volatile)
  const changes: ValueChange[] = []

  for (const [path, value] of next) {
    if (!skipped.has(path) && !sameValue(previous.get(path), value)) {
      changes.push({ path, old: previous.get(path), new: value })
    }
  }
  for (const [path, value] of previous) {
    if (!skipped.has(path) && !next.has(path)) {
      changes.push({ path, old: value, new: undefined })
    }
  }

  return changes
}

/** What changed in a tenant between two polls: its settings and its status. */
export function compareTenants(
  previous: Pick<TenantView, 'status' | 'settings'>,
  next: Pick<TenantView, 'status' | 'settings'>,
  volatile: Iterable<string> = volatilePaths,
): ValueChange[] {
  return compareValues(watchedValues(previous), watchedValues(next), volatile)
}

/** A changed value while it is marked: the old value stands beside the new one until `until`. */
export interface ValueMark extends ValueChange {
  /** When the mark ends, on the clock that set it (milliseconds). */
  until: number
}

/** The marks of a tenant by path. */
export type ValueMarks = Readonly<Record<string, ValueMark>>

/** The marks after a poll: the ones that are still alive, and one per change of this poll for `markLifetimeMs`. */
export function nextMarks(current: ValueMarks, changes: readonly ValueChange[], now: number): ValueMarks {
  const marks: Record<string, ValueMark> = {}

  for (const mark of Object.values(current)) {
    if (mark.until > now) {
      marks[mark.path] = mark
    }
  }
  for (const change of changes) {
    marks[change.path] = { ...change, until: now + markLifetimeMs }
  }

  return marks
}

/** The changes of one poll per Application, for the announcement. */
export interface ChangeCount {
  application: string
  count: number
}

/**
 * The one sentence a poll announces: "3 values changed in BoomDesk." Two Applications of one backend share it:
 * "2 values changed in BoomDesk, 1 in LairForce CRM." Undefined when nothing changed.
 */
export function changesAnnouncement(counts: readonly ChangeCount[]): string | undefined {
  const changed = counts.filter((entry) => entry.count > 0)
  const [first, ...others] = changed
  if (!first) {
    return undefined
  }

  const head = `${first.count} ${first.count === 1 ? 'value' : 'values'} changed in ${first.application}`
  return `${[head, ...others.map((entry) => `${entry.count} in ${entry.application}`)].join(', ')}.`
}
