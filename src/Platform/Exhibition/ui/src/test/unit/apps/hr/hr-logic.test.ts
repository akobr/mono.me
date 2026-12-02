import { describe, expect, it } from 'vitest'
import {
  formatDays,
  heartRow,
  heartsOf,
  initialsOf,
  leaveChoices,
  leaveOf,
  maxDrawnHearts,
  nextMethod,
  reconstitutionMeter,
  rulesOf,
} from '@/components/apps/hr/hr-logic'
import { currencyText, hrTexts } from '@/components/apps/hr/hr-texts'

// What the HR page works out from a tenant's settings and the visitor's state: the hearts, the days left, the meter
// of the day and the method whose turn it is. The application does the same sums; the page only draws them.

describe('the hearts of an employee', () => {
  it('are the lives of the configuration minus the lives lost', () => {
    expect(heartsOf({ survival: { livesPerEmployee: 9 } }, { livesLost: 0 })).toEqual({ lives: 9, left: 9 })
    expect(heartsOf({ survival: { livesPerEmployee: 9 } }, { livesLost: 2 })).toEqual({ lives: 9, left: 7 })
  })

  it('follow the configuration at once: three lives after nine-lives, with the losses of before', () => {
    expect(heartsOf({ survival: { livesPerEmployee: 3 } }, { livesLost: 2 })).toEqual({ lives: 3, left: 1 })
    // More was lost than there is now: nothing is left, and nothing goes below zero.
    expect(heartsOf({ survival: { livesPerEmployee: 3 } }, { livesLost: 5 })).toEqual({ lives: 3, left: 0 })
  })

  it('are none where nobody counts lives', () => {
    expect(heartsOf({ survival: undefined }, { livesLost: 0 })).toBeUndefined()
    expect(heartsOf({}, { livesLost: 3 })).toBeUndefined()
  })

  it('are no lives for a configuration that names no number, or a wrong one', () => {
    expect(heartsOf({ survival: {} }, { livesLost: 0 })).toEqual({ lives: 0, left: 0 })
    expect(heartsOf({ survival: { livesPerEmployee: -2 } }, { livesLost: 0 })).toEqual({ lives: 0, left: 0 })
    expect(heartsOf({ survival: { livesPerEmployee: 2.9 } }, { livesLost: 1 })).toEqual({ lives: 2, left: 1 })
  })

  it('are drawn whole first, then lost', () => {
    expect(heartRow({ lives: 3, left: 3 })).toEqual(['whole', 'whole', 'whole'])
    expect(heartRow({ lives: 3, left: 1 })).toEqual(['whole', 'lost', 'lost'])
    expect(heartRow({ lives: 3, left: 0 })).toEqual(['lost', 'lost', 'lost'])
    expect(heartRow({ lives: 0, left: 0 })).toEqual([])
  })

  it('are never a row longer than a card', () => {
    const row = heartRow({ lives: 500, left: 498 })

    expect(row).toHaveLength(maxDrawnHearts)
    expect(new Set(row)).toEqual(new Set(['whole']))
    expect(heartRow({ lives: 500, left: 4 }).filter((heart) => heart === 'whole')).toHaveLength(4)
    expect(heartRow({ lives: 500, left: 4 })).toHaveLength(maxDrawnHearts)
  })
})

describe('the leave of an employee', () => {
  it('is the total of the configuration minus the days taken', () => {
    expect(leaveOf({ leave: { totalDays: 27 } }, { leaveDaysTaken: 0 })).toEqual({
      taken: 0,
      total: 27,
      left: 27,
      share: 0,
    })
    expect(leaveOf({ leave: { totalDays: 30 } }, { leaveDaysTaken: 10 })).toMatchObject({ left: 20, share: 10 / 30 })
  })

  it('grows with the total: five more days after more-leave', () => {
    expect(leaveOf({ leave: { totalDays: 27 } }, { leaveDaysTaken: 27 }).left).toBe(0)
    expect(leaveOf({ leave: { totalDays: 32 } }, { leaveDaysTaken: 27 }).left).toBe(5)
  })

  it('never goes below zero when the total shrinks under what is taken', () => {
    expect(leaveOf({ leave: { totalDays: 5 } }, { leaveDaysTaken: 10 })).toEqual({
      taken: 10,
      total: 5,
      left: 0,
      share: 1,
    })
    expect(leaveOf({ leave: { totalDays: 0 } }, { leaveDaysTaken: 0 })).toMatchObject({ total: 0, left: 0, share: 0 })
    expect(leaveOf({ leave: { totalDays: -3 } }, { leaveDaysTaken: 0 })).toMatchObject({ total: 0, left: 0 })
  })

  it('says nothing without a total', () => {
    expect(leaveOf({ leave: {} }, { leaveDaysTaken: 4 })).toEqual({
      taken: 4,
      total: undefined,
      left: undefined,
      share: 0,
    })
  })

  it('is asked for in a few fixed spans, all of which the application takes', () => {
    expect(leaveChoices).toEqual([1, 5, 10, 30])
    expect(leaveChoices.every((days) => Number.isInteger(days) && days >= 1 && days <= 60)).toBe(true)
  })
})

describe('the reconstitutions of a day', () => {
  const methods = ['accordion-shake', 'inflate-with-bicycle-pump', 'peel-off-the-pavement']

  it('take the methods of the tenant in turn, by the count of the session', () => {
    expect([0, 1, 2, 3, 4].map((count) => nextMethod(methods, count))).toEqual([
      'accordion-shake',
      'inflate-with-bicycle-pump',
      'peel-off-the-pavement',
      'accordion-shake',
      'inflate-with-bicycle-pump',
    ])
  })

  it('have no method where the configuration lists none', () => {
    expect(nextMethod([], 2)).toBeUndefined()
    expect(nextMethod(undefined, 0)).toBeUndefined()
  })

  it('are counted against the limit of the tenant, one mark each', () => {
    expect(reconstitutionMeter({ reconstitution: { methods, maxPerDay: 3 } }, { reconstitutionsToday: 0 })).toEqual({
      used: 0,
      max: 3,
      full: false,
      marks: [false, false, false],
    })
    expect(reconstitutionMeter({ reconstitution: { methods, maxPerDay: 5 } }, { reconstitutionsToday: 2 })).toEqual({
      used: 2,
      max: 5,
      full: false,
      marks: [true, true, false, false, false],
    })
  })

  it('are full at the limit, and stay full beyond it', () => {
    const settings = { reconstitution: { methods, maxPerDay: 3 } }

    expect(reconstitutionMeter(settings, { reconstitutionsToday: 2 }).full).toBe(false)
    expect(reconstitutionMeter(settings, { reconstitutionsToday: 3 })).toMatchObject({
      full: true,
      marks: [true, true, true],
    })
    // A limit that a scenario lowered under the count of the session.
    expect(reconstitutionMeter(settings, { reconstitutionsToday: 5 })).toMatchObject({
      full: true,
      marks: [true, true, true],
    })
    expect(reconstitutionMeter({ reconstitution: { methods, maxPerDay: 0 } }, { reconstitutionsToday: 0 })).toEqual({
      used: 0,
      max: 0,
      full: true,
      marks: [],
    })
  })

  it('have no limit, and no marks, where the configuration sets none', () => {
    expect(reconstitutionMeter({ reconstitution: { methods } }, { reconstitutionsToday: 7 })).toEqual({
      used: 7,
      max: undefined,
      full: false,
      marks: [],
    })
    expect(reconstitutionMeter({}, { reconstitutionsToday: 1 })).toMatchObject({ max: undefined, full: false })
  })

  it('draw no marks for a limit too long to draw', () => {
    const meter = reconstitutionMeter({ reconstitution: { methods, maxPerDay: 400 } }, { reconstitutionsToday: 3 })

    expect(meter).toMatchObject({ used: 3, max: 400, full: false, marks: [] })
  })
})

describe('the settings that decide an action, as one text', () => {
  it('are the same while nothing changed, and differ once a value did', () => {
    const before = rulesOf({ livesPerEmployee: 9, enabled: true }, { maxPerDay: 3 })

    expect(rulesOf({ livesPerEmployee: 9, enabled: true }, { maxPerDay: 3 })).toBe(before)
    expect(rulesOf({ livesPerEmployee: 3, enabled: true }, { maxPerDay: 3 })).not.toBe(before)
    expect(rulesOf({ livesPerEmployee: 9, enabled: true }, { maxPerDay: 5 })).not.toBe(before)
    // A part that the tenant does not have is a part too.
    expect(rulesOf(undefined, undefined)).toBe(rulesOf(undefined, undefined))
    expect(rulesOf(undefined, { maxPerDay: 3 })).not.toBe(rulesOf({ maxPerDay: 3 }, undefined))
  })
})

describe('the words of the HR page', () => {
  it('say a span of days', () => {
    expect(formatDays(0.5)).toBe('half a day')
    expect(formatDays(1)).toBe('1 day')
    expect(formatDays(14)).toBe('14 days')
    expect(formatDays(0)).toBe('0 days')
    expect(formatDays(1.5)).toBe('1.5 days')
  })

  it('make two letters of a name', () => {
    expect(initialsOf('Ann Vill')).toBe('AV')
    expect(initialsOf('  perry   spective ')).toBe('PS')
    expect(initialsOf('Hank')).toBe('H')
    expect(initialsOf('Wile E. Visitor')).toBe('WE')
    expect(initialsOf('')).toBe('')
  })

  it('say that XAU is gold, and leave every other currency as its code', () => {
    expect(currencyText('XAU')).toBe('XAU (gold)')
    expect(currencyText('USD')).toBe('USD')
  })

  it('count lives, losses and items in the singular and the plural', () => {
    expect(hrTexts.roster.alert.text('Axel Rate', 1, 1)).toBe(
      'Axel Rate is down 1 life, and this Department hears of it from 1 loss on.',
    )
    expect(hrTexts.roster.alert.text('Axel Rate', 2, 2)).toBe(
      'Axel Rate is down 2 lives, and this Department hears of it from 2 losses on.',
    )
    expect(hrTexts.roster.alert.text('Axel Rate', 2, undefined)).toBe('Axel Rate is down 2 lives.')
    expect(hrTexts.roster.alert.title('#skates-launch-log')).toBe('Alert posted to #skates-launch-log')
    expect(hrTexts.roster.alert.title(undefined)).toBe('Alert raised')
    expect(hrTexts.policy.checklistCount(1)).toBe('1 item')
    expect(hrTexts.policy.checklistCount(7)).toBe('7 items')
  })

  it('have no exclamation mark', () => {
    const texts: string[] = []
    const collect = (value: unknown): void => {
      if (typeof value === 'string') {
        texts.push(value)
      } else if (typeof value === 'function') {
        // Every text that takes values is tried with plain ones.
        texts.push(String((value as (...values: unknown[]) => unknown)('Ann Vill', 'Disabled', '3', '4')))
      } else if (typeof value === 'object' && value !== null) {
        Object.values(value).forEach(collect)
      }
    }
    collect(hrTexts)

    expect(texts.length).toBeGreaterThan(50)
    expect(texts.filter((text) => text.includes('!'))).toEqual([])
  })
})
