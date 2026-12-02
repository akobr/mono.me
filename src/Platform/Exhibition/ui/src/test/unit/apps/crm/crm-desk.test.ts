import { describe, expect, it } from 'vitest'
import {
  deskKind,
  formatAmount,
  formatMinutes,
  formatTicketNumber,
  keptTickets,
  nextTicketNumber,
  priorityLook,
  seismograph,
  seismographPoints,
  ticketCounter,
  ticketsFiled,
} from '@/components/apps/crm/crm-desk'

// What the CRM page works out itself: the number that the next ticket will get, how an amount reads, the look of a
// priority and the line of the seismograph. The application decides every outcome; the page only shows it ahead.

const numbered = (...numbers: string[]) => numbers.map((number) => ({ number }))

describe('the number of a ticket', () => {
  // The cases of the application's own test (Apps.Crm/test/TicketNumbersTests.cs): the page must number as it does.
  it.each([
    ['BOOM-000000', 1, 'BOOM-000001'],
    ['BOOM-000000', 42, 'BOOM-000042'],
    ['KABOOM-000000', 7, 'KABOOM-000007'],
    ['HIRE-000000', 123_456, 'HIRE-123456'],
    ['HIRE-000000', 1_234_567, 'HIRE-1234567'],
    ['TKT-000', 5, 'TKT-005'],
    ['0000', 12, '0012'],
    ['#000000/A', 3, '#000003/A'],
    ['B00M-000000', 9, 'B00M-000009'],
    ['2026-0000-acme', 15, '2026-0015-acme'],
  ])('%s with the counter %i is %s: the last zeros are the counter', (format, counter, expected) => {
    expect(formatTicketNumber(format, 'IGNORED', counter)).toBe(expected)
  })

  it.each([
    [undefined, 'BOOM', 'BOOM-000004'],
    ['BOOM-', 'BOOM', 'BOOM-000004'],
    ['', 'HIRE', 'HIRE-000004'],
    [undefined, undefined, 'TICKET-000004'],
    ['no counter here', ' ', 'TICKET-000004'],
  ])('a format without zeros (%s, prefix %s) is the prefix and six digits', (format, prefix, expected) => {
    expect(formatTicketNumber(format, prefix, 4)).toBe(expected)
  })
})

describe('the counter of a session', () => {
  it('is the last run of digits of a number', () => {
    expect(ticketCounter('BOOM-000001')).toBe(1)
    expect(ticketCounter('KABOOM-000042')).toBe(42)
    expect(ticketCounter('HIRE-1234567')).toBe(1_234_567)
    expect(ticketCounter('#000003/A')).toBe(3)
  })

  it("stands where the tenant's format has its zeros, whatever digits follow", () => {
    expect(ticketCounter('2026-0015-v2', '2026-0000-v2')).toBe(15)
    // A number of another format (a ticket of before a scenario) falls back to its last digits.
    expect(ticketCounter('BOOM-000007', 'KABOOM-000000')).toBe(7)
    expect(ticketCounter('KABOOM-000008', 'BOOM-000000')).toBe(8)
  })

  it('is undefined for a number without digits, or one beyond counting', () => {
    expect(ticketCounter('BOOM')).toBeUndefined()
    expect(ticketCounter('')).toBeUndefined()
    expect(ticketCounter('BOOM-99999999999999999999')).toBeUndefined()
  })

  it('is read from the newest ticket, which carries it', () => {
    expect(ticketsFiled([])).toBe(0)
    expect(ticketsFiled(numbered('BOOM-000001', 'BOOM-000002'))).toBe(2)
    // The list keeps ten; the application counted on.
    expect(ticketsFiled(numbered('BOOM-000004', 'BOOM-000013'))).toBe(13)
    // A number that says nothing leaves the length of the list.
    expect(ticketsFiled(numbered('first', 'second', 'third'))).toBe(3)
  })

  it('keeps ten tickets, as the application', () => {
    expect(keptTickets).toBe(10)
  })
})

describe('the number of the next ticket', () => {
  const boom = { prefix: 'BOOM', numberFormat: 'BOOM-000000' }
  const kaboom = { prefix: 'KABOOM', numberFormat: 'KABOOM-000000' }

  it('is the first of the format for a session without tickets', () => {
    expect(nextTicketNumber(boom, [])).toBe('BOOM-000001')
    expect(nextTicketNumber({ prefix: 'HIRE', numberFormat: 'HIRE-000000' }, [])).toBe('HIRE-000001')
  })

  it('counts on from the newest ticket', () => {
    expect(nextTicketNumber(boom, numbered('BOOM-000001', 'BOOM-000002'))).toBe('BOOM-000003')
  })

  it('counts on when a scenario changes the format: BOOM-000001, then KABOOM-000002', () => {
    expect(nextTicketNumber(kaboom, numbered('BOOM-000001'))).toBe('KABOOM-000002')
    // And back, when the scenario is put back.
    expect(nextTicketNumber(boom, numbered('BOOM-000001', 'KABOOM-000002'))).toBe('BOOM-000003')
  })

  it('uses the prefix where the format names no counter', () => {
    expect(nextTicketNumber({ prefix: 'LAIR' }, numbered('LAIR-000009'))).toBe('LAIR-000010')
    expect(nextTicketNumber({}, [])).toBe('TICKET-000001')
  })
})

describe('the kind of a desk', () => {
  it('follows the parts of the settings, not a name', () => {
    expect(deskKind({ customers: { singleCustomerMode: true } })).toBe('incidents')
    expect(deskKind({ ransom: { currency: 'XAU' } })).toBe('candidates')
    expect(deskKind({ threats: { tectonicDisruption: false } })).toBe('candidates')
    expect(deskKind({})).toBe('plain')
  })
})

describe('an amount', () => {
  it('is written with separators', () => {
    expect(formatAmount(23)).toBe('23')
    expect(formatAmount(1234)).toBe('1,234')
    expect(formatAmount(4.2)).toBe('4.2')
    expect(formatAmount(100_000_000_000)).toBe('100,000,000,000')
  })

  it('is never written in exponent form, however large the ransom gets', () => {
    expect(String(1e21)).toBe('1e+21')
    expect(formatAmount(1e21)).toBe('1,000,000,000,000,000,000,000')
    expect(formatAmount(Number.MAX_SAFE_INTEGER)).toBe('9,007,199,254,740,991')
    expect(formatAmount(1e21)).not.toMatch(/e/i)
  })

  it('says so when it is no number', () => {
    expect(formatAmount(Number.NaN)).toBe('not a number')
    expect(formatAmount(Number.POSITIVE_INFINITY)).toBe('not a number')
  })

  it('counts minutes in words', () => {
    expect(formatMinutes(1)).toBe('1 minute')
    expect(formatMinutes(60)).toBe('60 minutes')
    expect(formatMinutes(0)).toBe('0 minutes')
    expect(formatMinutes(1440)).toBe('1,440 minutes')
  })
})

describe('the look of a priority', () => {
  it('has an icon for every priority, so the color is never the only signal', () => {
    expect(priorityLook('critical')).toEqual({ color: 'error', icon: 'i-lucide-flame' })
    expect(priorityLook('high')).toEqual({ color: 'warning', icon: 'i-lucide-chevrons-up' })
    expect(priorityLook('normal')).toEqual({ color: 'neutral', icon: 'i-lucide-equal' })
    expect(priorityLook('low')).toEqual({ color: 'info', icon: 'i-lucide-chevrons-down' })
  })

  it('tells critical from high: the scenario slow-skates is that step', () => {
    expect(priorityLook('critical')).not.toEqual(priorityLook('high'))
  })

  it('takes any word of a configuration', () => {
    expect(priorityLook('CRITICAL')).toEqual(priorityLook('critical'))
    expect(priorityLook('whenever')).toEqual({ color: 'neutral', icon: 'i-lucide-tag' })
    expect(priorityLook('')).toEqual({ color: 'neutral', icon: 'i-lucide-tag' })
  })
})

describe('the line of the seismograph', () => {
  const pointsOf = (magnitude: number) =>
    seismographPoints(magnitude)
      .split(' ')
      .map((point) => point.split(',').map(Number) as [number, number])
  const swing = (magnitude: number) => {
    const heights = pointsOf(magnitude).map(([, y]) => y)
    return Math.max(...heights) - Math.min(...heights)
  }

  it('runs across the whole paper and stays on it', () => {
    const points = pointsOf(4.2)

    expect(points).toHaveLength(seismograph.samples + 1)
    expect(points[0]![0]).toBe(0)
    expect(points.at(-1)![0]).toBe(seismograph.width)
    for (const [x, y] of points) {
      expect(x).toBeGreaterThanOrEqual(0)
      expect(x).toBeLessThanOrEqual(seismograph.width)
      expect(y).toBeGreaterThanOrEqual(1)
      expect(y).toBeLessThanOrEqual(seismograph.height - 1)
    }
  })

  it('is the same line for the same magnitude', () => {
    expect(seismographPoints(4.2)).toBe(seismographPoints(4.2))
  })

  it('swings wider for a stronger tremor', () => {
    expect(swing(4.2)).toBeGreaterThan(swing(0) * 3)
    expect(swing(9)).toBeGreaterThan(swing(4.2))
  })

  it('is calm before the tremor arrives', () => {
    const middle = seismograph.height / 2
    const before = pointsOf(9).filter(([x]) => x < seismograph.width * 0.3)

    expect(before.length).toBeGreaterThan(10)
    for (const [, y] of before) {
      expect(Math.abs(y - middle)).toBeLessThan(3)
    }
  })

  it('draws a calm line for a magnitude that is no number, and keeps a huge one on the paper', () => {
    expect(seismographPoints(Number.NaN)).toBe(seismographPoints(0))
    expect(seismographPoints(-3)).toBe(seismographPoints(0))
    expect(seismographPoints(400)).toBe(seismographPoints(10))
  })
})
