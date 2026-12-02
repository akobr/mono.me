/**
 * Values of a backend as text. Everything a backend sends is drawn as text, never as markup; these helpers only
 * decide how a number, a list or a missing value reads.
 */

/** A value of a tenant's settings as one line of text. A missing value says so. */
export function formatValue(value: unknown): string {
  if (value === undefined) {
    return 'not set'
  }
  if (value === null) {
    return 'null'
  }
  if (typeof value === 'string') {
    return value === '' ? '""' : value
  }
  if (typeof value === 'number' || typeof value === 'boolean') {
    return String(value)
  }
  if (Array.isArray(value)) {
    return value.length === 0 ? 'none' : value.map((item) => formatValue(item)).join(', ')
  }
  return JSON.stringify(value)
}

/** How long ago, in the fewest words: "just now", "4 s ago", "2 min ago", "3 h ago". */
export function formatAgo(milliseconds: number): string {
  const seconds = Math.max(0, Math.round(milliseconds / 1000))
  if (seconds < 2) {
    return 'just now'
  }
  if (seconds < 90) {
    return `${seconds} s ago`
  }

  const minutes = Math.round(seconds / 60)
  return minutes < 90 ? `${minutes} min ago` : `${Math.round(minutes / 60)} h ago`
}

/** A span of seconds as a count: "1 second", "20 seconds". */
export const formatSeconds = (seconds: number): string => `${seconds} ${seconds === 1 ? 'second' : 'seconds'}`

/** A piece of a text that marks its bold parts with `**`, as the descriptions of the Solutions do. */
export interface TextPart {
  text: string
  bold: boolean
}

/** Splits a text at `**` into plain and bold parts, so a template can draw them as elements, not as markup. */
export function boldParts(text: string): TextPart[] {
  return text
    .split('**')
    .map((part, index) => ({ text: part, bold: index % 2 === 1 }))
    .filter((part) => part.text.length > 0)
}
