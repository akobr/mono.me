import type { z } from 'zod'
import { firstIssue } from '@/api/http'

/**
 * The first place where two JSON values differ, as a path (`tenants.0.settings.tickets.prefix`), or undefined when
 * they are the same. A member that only one side has counts.
 */
export function firstDifference(expected: unknown, actual: unknown, path = ''): string | undefined {
  const at = path || '(the whole value)'

  if (Array.isArray(expected) || Array.isArray(actual)) {
    if (!Array.isArray(expected) || !Array.isArray(actual)) {
      return `${at}: one side is a list, the other is not`
    }
    if (expected.length !== actual.length) {
      return `${at}: ${expected.length} items against ${actual.length}`
    }
    for (const [index, item] of expected.entries()) {
      const difference = firstDifference(item, actual[index], path ? `${path}.${index}` : String(index))
      if (difference) {
        return difference
      }
    }
    return undefined
  }

  if (typeof expected === 'object' && expected !== null && typeof actual === 'object' && actual !== null) {
    const left = expected as Record<string, unknown>
    const right = actual as Record<string, unknown>
    for (const key of new Set([...Object.keys(left), ...Object.keys(right)])) {
      const member = path ? `${path}.${key}` : key
      if (!(key in right)) {
        return `${member}: the schema does not know this member`
      }
      if (!(key in left)) {
        return `${member}: the schema made a member that the answer does not have`
      }
      const difference = firstDifference(left[key], right[key], member)
      if (difference) {
        return difference
      }
    }
    return undefined
  }

  return Object.is(expected, actual)
    ? undefined
    : `${at}: ${JSON.stringify(expected)} against ${JSON.stringify(actual)}`
}

/**
 * Where an answer of a backend does not fit a schema of the SPA, or undefined when it fits: the path of the first
 * issue, or of the first member that the schema would drop. A fixture is a backend's real answer, so a mismatch
 * means that the schema (or the mock that answers the fixture) parted from the backend.
 */
export function mismatchOf(schema: z.ZodType, answer: unknown): string | undefined {
  const parsed = schema.safeParse(answer)
  return parsed.success ? firstDifference(answer, parsed.data) : firstIssue(parsed.error)
}
