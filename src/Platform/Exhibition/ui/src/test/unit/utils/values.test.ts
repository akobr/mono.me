import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { announcementLifetimeMs, useAnnouncerStore } from '@/stores/announcer'
import { sawSessionStarted, setSessionStarted } from '@/utils/app-session'
import { createServerClock } from '@/utils/server-clock'
import { applicationName, companyName, departmentName, statusInfo, tenantTitle } from '@/utils/tenants'
import { boldParts, formatAgo, formatSeconds, formatValue } from '@/utils/values'
import { tenantOf, tenantsOf } from '../../answers'

// The small helpers of the shell: how a value, a time and a tenant read, the clock of a backend, and the live region.

describe('a value of a backend as text', () => {
  it.each([
    ['BOOM', 'BOOM'],
    ['', '""'],
    [27, '27'],
    [9.81, '9.81'],
    [0, '0'],
    [100_000_000_000, '100000000000'],
    [true, 'true'],
    [false, 'false'],
    [null, 'null'],
    [undefined, 'not set'],
    [['step', 'stl', 'dwg'], 'step, stl, dwg'],
    [[], 'none'],
    [[1, null, 'a'], '1, null, a'],
    [{ default: 'casual', shoes: 'optional' }, '{"default":"casual","shoes":"optional"}'],
    ['<img src=x onerror=alert(1)>', '<img src=x onerror=alert(1)>'],
  ])('%j reads %s', (value, text) => {
    expect(formatValue(value)).toBe(text)
  })
})

describe('a span of time', () => {
  it.each([
    [0, 'just now'],
    [1400, 'just now'],
    [1500, '2 s ago'],
    [4000, '4 s ago'],
    [89_000, '89 s ago'],
    [90_000, '2 min ago'],
    [45 * 60_000, '45 min ago'],
    [90 * 60_000, '2 h ago'],
    // A backend's clock that is a moment ahead of the answer is no time in the future.
    [-3000, 'just now'],
  ])('%i ms ago reads "%s"', (milliseconds, text) => {
    expect(formatAgo(milliseconds)).toBe(text)
  })

  it('counts seconds in words', () => {
    expect(formatSeconds(1)).toBe('1 second')
    expect(formatSeconds(25)).toBe('25 seconds')
  })
})

describe('the bold parts of a description', () => {
  it('are split off as parts, so a template draws them as elements', () => {
    expect(boldParts('**Customer Relationship Management.** Software that keeps every account.')).toEqual([
      { text: 'Customer Relationship Management.', bold: true },
      { text: ' Software that keeps every account.', bold: false },
    ])
    expect(boldParts('Plain.')).toEqual([{ text: 'Plain.', bold: false }])
    expect(boldParts('')).toEqual([])
    expect(boldParts('a **b** c **d**')).toEqual([
      { text: 'a ', bold: false },
      { text: 'b', bold: true },
      { text: ' c ', bold: false },
      { text: 'd', bold: true },
    ])
  })

  it('leave markup as the text it is', () => {
    expect(boldParts('**<script>alert(1)</script>**')).toEqual([{ text: '<script>alert(1)</script>', bold: true }])
  })
})

describe('how a tenant reads', () => {
  it('names the Company, the Application and the Department of every tenant of the exhibition', () => {
    const names = (['cad', 'crm', 'hr', 'social'] as const).flatMap((app) =>
      tenantsOf(app).tenants.map((tenant) =>
        [companyName(tenant), applicationName(tenant, app), departmentName(tenant)].join(' / '),
      ),
    )

    expect(names).toEqual([
      'Acme Corp / LooneyCAD / Anvil Logistics',
      'Acme Corp / BoomDesk / Rocket Skates',
      'Acme Corp / BoomDesk / Tunnel Painting R&D',
      'Globex / LairForce CRM / Talent Acquisition',
      'Acme Corp / ToonDayHR / Anvil Logistics',
      'Acme Corp / ToonDayHR / Rocket Skates',
      'Acme Corp / ToonDayHR / Tunnel Painting R&D',
      'Globex / HammockHR / Talent Acquisition',
      'Globex / ScorpioSlack / Doomsday Device UX',
      'Globex / ScorpioSlack / Talent Acquisition',
    ])
  })

  it('falls back to the segments of the key', () => {
    const bare = tenantOf('crm', 'exe.acme.crm.rocket-skates', (tenant) => {
      tenant.title = null
      tenant.company = 'initech'
      delete (tenant as { settings?: unknown }).settings
    })

    expect(companyName(bare)).toBe('Initech')
    expect(departmentName(bare)).toBe('Rocket Skates')
    expect(applicationName(bare, 'crm')).toBe('BoomDesk and LairForce CRM')
    expect(tenantTitle(bare)).toBe('exe.acme.crm.rocket-skates')
    expect(departmentName({ department: 'tunnel-painting', title: 'Something else entirely' })).toBe('Tunnel Painting')
  })

  it('has a label, an icon and a sentence for every status', () => {
    expect(Object.keys(statusInfo)).toEqual(['Active', 'Disabled', 'Scheduled', 'Expired'])
    for (const info of Object.values(statusInfo)) {
      expect(info.icon).toMatch(/^i-lucide-/)
      expect(info.sentence('BoomDesk')).toContain('BoomDesk')
    }
    expect(statusInfo.Expired.sentence('BoomDesk')).toBe(
      'This AppUsage has expired on the platform, so BoomDesk takes no work for this Department anymore.',
    )
  })
})

describe('the clock of a backend', () => {
  beforeEach(() => {
    vi.useFakeTimers({ now: Date.parse('2026-12-01T10:00:00Z') })
  })
  afterEach(() => {
    vi.useRealTimers()
  })

  it("is the time of its last answer plus what the page measured since, whatever the visitor's clock says", () => {
    const clock = createServerClock()
    expect(clock.now()).toBeUndefined()

    clock.sync('2031-05-05T05:05:05Z')
    expect(clock.now()).toBe(Date.parse('2031-05-05T05:05:05Z'))

    vi.advanceTimersByTime(4000)
    expect(clock.now()).toBe(Date.parse('2031-05-05T05:05:09Z'))

    // The visitor sets the clock of the computer back an hour: nothing moves.
    vi.setSystemTime(Date.parse('2026-12-01T09:00:00Z'))
    expect(clock.now()).toBe(Date.parse('2031-05-05T05:05:09Z'))

    clock.sync('not a time')
    expect(clock.now()).toBe(Date.parse('2031-05-05T05:05:09Z'))
  })
})

describe('the started sessions of a tab', () => {
  it('are remembered per application and tenant, with the tab', () => {
    expect(sawSessionStarted('crm', 'exe.acme.crm.rocket-skates')).toBe(false)

    setSessionStarted('crm', 'exe.acme.crm.rocket-skates', true)
    setSessionStarted('crm', 'exe.acme.crm.rocket-skates', true)
    setSessionStarted('hr', 'exe.acme.hr.rocket-skates', true)

    expect(sawSessionStarted('crm', 'exe.acme.crm.rocket-skates')).toBe(true)
    expect(sawSessionStarted('crm', 'exe.acme.crm.tunnel-painting')).toBe(false)
    expect(JSON.parse(sessionStorage.getItem('2s-exhibition:app-session-started')!)).toEqual([
      'crm:exe.acme.crm.rocket-skates',
      'hr:exe.acme.hr.rocket-skates',
    ])

    setSessionStarted('crm', 'exe.acme.crm.rocket-skates', false)
    expect(sawSessionStarted('crm', 'exe.acme.crm.rocket-skates')).toBe(false)
    expect(sawSessionStarted('hr', 'exe.acme.hr.rocket-skates')).toBe(true)
  })

  it('survive a broken entry', () => {
    sessionStorage.setItem('2s-exhibition:app-session-started', '{not json')
    expect(sawSessionStarted('crm', 'exe.acme.crm.rocket-skates')).toBe(false)

    sessionStorage.setItem('2s-exhibition:app-session-started', '{"a":1}')
    expect(sawSessionStarted('crm', 'exe.acme.crm.rocket-skates')).toBe(false)
  })
})

describe('the live region of the changes', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })
  afterEach(() => {
    vi.useRealTimers()
  })

  it('holds every sentence as its own entry, so two applications that change at once are both read', () => {
    const announcer = useAnnouncerStore()

    announcer.announce('2 values changed in BoomDesk.')
    announcer.announce('1 value changed in LooneyCAD.')
    announcer.announce('2 values changed in BoomDesk.')

    expect(announcer.messages.map((message) => message.text)).toEqual([
      '2 values changed in BoomDesk.',
      '1 value changed in LooneyCAD.',
      '2 values changed in BoomDesk.',
    ])
    expect(new Set(announcer.messages.map((message) => message.id)).size).toBe(3)
  })

  it('tidies a sentence away after a while', () => {
    const announcer = useAnnouncerStore()
    announcer.announce('first')
    vi.advanceTimersByTime(3000)
    announcer.announce('second')

    vi.advanceTimersByTime(announcementLifetimeMs - 3000)
    expect(announcer.messages.map((message) => message.text)).toEqual(['second'])

    vi.advanceTimersByTime(3000)
    expect(announcer.messages).toEqual([])
  })
})
