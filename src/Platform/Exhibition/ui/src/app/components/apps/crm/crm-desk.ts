import type { CrmSettings, CrmTicket, CrmTicketSettings } from './crm-schemas'

/**
 * The few rules of the CRM desk that the page works out itself: the number that the next ticket will get, how an
 * amount and a priority read, and the line of the seismograph. The application decides every outcome; these only
 * show ahead what it will decide, and the mock uses them to answer as the application does.
 */

/** How many tickets of a session a tenant keeps, as the application. */
export const keptTickets = 10

const defaultPrefix = 'TICKET'
const defaultDigits = 6

/** Where the counter stands in a number format: its last run of zeros. */
function counterRun(numberFormat: string): { start: number; length: number } | undefined {
  const end = numberFormat.lastIndexOf('0')
  if (end === -1) {
    return undefined
  }

  let start = end
  while (start > 0 && numberFormat[start - 1] === '0') {
    start--
  }
  return { start, length: end - start + 1 }
}

/**
 * The number of a ticket in the format of the tenant, as the application writes it (TicketNumbers.cs): the last run
 * of zeros of `BOOM-000000` is the counter and everything around it stays; a counter with more digits than zeros
 * gets longer. A format without a zero says nothing about the counter: the prefix and six digits.
 */
export function formatTicketNumber(
  numberFormat: string | undefined,
  prefix: string | undefined,
  counter: number,
): string {
  const run = numberFormat === undefined ? undefined : counterRun(numberFormat)
  if (numberFormat !== undefined && run) {
    return (
      numberFormat.slice(0, run.start) +
      String(counter).padStart(run.length, '0') +
      numberFormat.slice(run.start + run.length)
    )
  }

  const name = prefix === undefined || prefix.trim() === '' ? defaultPrefix : prefix
  return `${name}-${String(counter).padStart(defaultDigits, '0')}`
}

const digitsOnly = /^\d+$/
const lastDigits = /(\d+)\D*$/

function toCounter(digits: string | undefined): number | undefined {
  const counter = digits === undefined ? Number.NaN : Number.parseInt(digits, 10)
  return Number.isSafeInteger(counter) ? counter : undefined
}

/**
 * The counter of a ticket's number. A number in the tenant's format of now has it where the format has its zeros;
 * any other number (a ticket filed before a scenario changed the format) has it as its last run of digits.
 * Undefined for a number without digits.
 */
export function ticketCounter(number: string, numberFormat?: string): number | undefined {
  const run = numberFormat === undefined ? undefined : counterRun(numberFormat)
  if (numberFormat !== undefined && run) {
    const head = numberFormat.slice(0, run.start)
    const tail = numberFormat.slice(run.start + run.length)
    const middle = number.slice(head.length, number.length - tail.length)

    if (number.startsWith(head) && number.endsWith(tail) && digitsOnly.test(middle)) {
      return toCounter(middle)
    }
  }

  return toCounter(lastDigits.exec(number)?.[1])
}

/**
 * How many tickets the session filed in the tenant. The application counts on when the format changes and when a
 * ticket leaves the list of ten, but it does not answer its count: the newest ticket carries it in its number.
 */
export function ticketsFiled(tickets: readonly Pick<CrmTicket, 'number'>[], numberFormat?: string): number {
  const newest = tickets.at(-1)
  return newest ? (ticketCounter(newest.number, numberFormat) ?? tickets.length) : 0
}

/** The number that the next ticket of the session gets with the settings of now. */
export function nextTicketNumber(
  settings: Pick<CrmTicketSettings, 'numberFormat' | 'prefix'>,
  tickets: readonly Pick<CrmTicket, 'number'>[],
): string {
  return formatTicketNumber(settings.numberFormat, settings.prefix, ticketsFiled(tickets, settings.numberFormat) + 1)
}

/**
 * What kind of desk a tenant has, by the parts its Application has: BoomDesk files product incidents for its
 * customer of record, LairForce CRM files candidates beside a ransom and a threat.
 */
export type DeskKind = 'incidents' | 'candidates' | 'plain'

export function deskKind(settings: Pick<CrmSettings, 'customers' | 'ransom' | 'threats'>): DeskKind {
  if (settings.customers) {
    return 'incidents'
  }
  return settings.ransom || settings.threats ? 'candidates' : 'plain'
}

const amountFormat = new Intl.NumberFormat('en-US', { maximumFractionDigits: 2 })

/**
 * An amount with separators: 100000000000 reads 100,000,000,000. It is never written in exponent form, however
 * large the ransom gets.
 */
export function formatAmount(value: number): string {
  return Number.isFinite(value) ? amountFormat.format(value) : 'not a number'
}

/** A span of minutes as a count: "1 minute", "60 minutes". */
export const formatMinutes = (minutes: number): string =>
  `${formatAmount(minutes)} ${minutes === 1 ? 'minute' : 'minutes'}`

/** How a priority shows: a color and an icon beside its word, so the color is never the only signal. */
export interface PriorityLook {
  color: 'error' | 'warning' | 'info' | 'neutral'
  icon: string
}

// Literal names: the icon bundle is built by scanning the source.
const priorityLooks = new Map<string, PriorityLook>([
  ['critical', { color: 'error', icon: 'i-lucide-flame' }],
  ['urgent', { color: 'error', icon: 'i-lucide-flame' }],
  ['high', { color: 'warning', icon: 'i-lucide-chevrons-up' }],
  ['normal', { color: 'neutral', icon: 'i-lucide-equal' }],
  ['low', { color: 'info', icon: 'i-lucide-chevrons-down' }],
])

/** The look of a priority. The word comes from the configuration, so any other one gets the plain look. */
export const priorityLook = (priority: string): PriorityLook =>
  priorityLooks.get(priority.toLowerCase()) ?? { color: 'neutral', icon: 'i-lucide-tag' }

/** The drawing area of the seismograph, in the units of its SVG. */
export const seismograph = { width: 320, height: 72, samples: 96 } as const

/**
 * The line of the seismograph for a tremor of a magnitude, as the points of an SVG polyline. The needle trembles a
 * little all the time; a third of the way in the tremor arrives, sharp in and slow out. A magnitude of 10 fills the
 * paper, and the scale is a root, so a tremor of 4 already shows. The same magnitude always draws the same line.
 */
export function seismographPoints(magnitude: number): string {
  const { width, height, samples } = seismograph
  const strength = Number.isFinite(magnitude) ? Math.sqrt(Math.min(Math.max(magnitude, 0), 10) / 10) : 0
  const middle = height / 2
  const reach = (middle - 4) * strength
  const arrival = 0.3
  const points: string[] = []

  for (let index = 0; index <= samples; index++) {
    const at = index / samples
    const rest = Math.sin(index * 1.7) * 1.1 + Math.sin(index * 0.6) * 0.7
    const since = at - arrival
    const swell = since < 0 ? 0 : Math.exp(-since * 6) * Math.min(1, since * 30)
    const y = Math.min(height - 1, Math.max(1, middle - rest - Math.sin(index * 2.4) * reach * swell))

    points.push(`${(at * width).toFixed(1)},${y.toFixed(1)}`)
  }

  return points.join(' ')
}
