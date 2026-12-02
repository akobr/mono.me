import { describe, expect, it } from 'vitest'
import { tenantsAnswerSchema, type TenantView } from '@/api/app-schemas'
import crmTenants from '@/mock/fixtures/crm.tenants.json'
import socialTenants from '@/mock/fixtures/social.tenants.json'
import {
  changesAnnouncement,
  compareTenants,
  compareValues,
  flattenValues,
  markLifetimeMs,
  nextMarks,
  sameValue,
  valueAt,
  watchedValues,
  type ValueMarks,
} from '@/utils/changes'
import type { LooseSettings } from '../../answers'

// What changed between two polls of a tenant (spec 5.5, "What the platform says"), on the real answers of the
// applications.

const crm = tenantsAnswerSchema.parse(crmTenants).tenants
const social = tenantsAnswerSchema.parse(socialTenants).tenants
const rocketSkates = crm.find((tenant) => tenant.key === 'exe.acme.crm.rocket-skates')!
const doomsday = social.find((tenant) => tenant.key === 'exe.globex.social.doomsday-ux')!

/** A copy of a tenant with other settings: a JSON round trip, as a second poll is. */
function changed(tenant: TenantView, change: (settings: LooseSettings, tenant: TenantView) => void): TenantView {
  const copy = JSON.parse(JSON.stringify(tenant)) as TenantView
  change(copy.settings as LooseSettings, copy)
  return copy
}

describe('sameValue', () => {
  it('compares numbers by value, as JSON reads them', () => {
    expect(sameValue(27, JSON.parse('27.0'))).toBe(true)
    expect(sameValue(9.81, JSON.parse('9.810'))).toBe(true)
    expect(sameValue(0, JSON.parse('-0'))).toBe(true)
    expect(sameValue(27, 28)).toBe(false)
    expect(sameValue(27, '27')).toBe(false)
  })

  it('compares an array as a whole: the same items in the same order', () => {
    expect(sameValue(['a', 'b'], ['a', 'b'])).toBe(true)
    expect(sameValue(['a', 'b'], ['b', 'a'])).toBe(false)
    expect(sameValue(['a'], ['a', 'b'])).toBe(false)
    expect(sameValue([{ id: 1 }], [{ id: 1 }])).toBe(true)
    expect(sameValue([], {})).toBe(false)
  })

  it('compares objects by their members, whatever their order', () => {
    expect(sameValue({ a: 1, b: [2] }, { b: [2], a: 1 })).toBe(true)
    expect(sameValue({ a: 1 }, { a: 1, b: undefined })).toBe(false)
    expect(sameValue(null, undefined)).toBe(false)
    expect(sameValue(null, null)).toBe(true)
  })
})

describe('the values of a tenant', () => {
  it('are its status and the leaves of its settings by path, an array being one value', () => {
    const values = watchedValues(rocketSkates)

    expect([...values.keys()].slice(0, 4)).toEqual([
      'status',
      'application.name',
      'application.version',
      'application.url',
    ])
    expect(values.get('status')).toBe('Active')
    expect(values.get('tickets.prefix')).toBe('BOOM')
    expect(values.get('tickets.categories')).toEqual(['failed-to-stop', 'ignition-stuck', 'reached-orbit'])
    expect(values.get('features')).toEqual(rocketSkates.settings!.features)
    expect(values.has('tickets')).toBe(false)
  })

  it('are only the status for a tenant that was never read', () => {
    expect([...watchedValues({ status: 'Active', settings: undefined })]).toEqual([['status', 'Active']])
  })

  it('are read by path, with the status as a reserved one', () => {
    expect(valueAt(rocketSkates, 'tickets.prefix')).toBe('BOOM')
    expect(valueAt(rocketSkates, 'status')).toBe('Active')
    expect(valueAt(rocketSkates, 'tickets.nothing')).toBeUndefined()
    expect(valueAt(rocketSkates, 'tickets.prefix.length')).toBeUndefined()
    expect(valueAt(rocketSkates, '__proto__.constructor')).toBeUndefined()
    expect(valueAt(undefined, 'tickets.prefix')).toBeUndefined()
  })

  it('flatten nothing out of a value that is no object', () => {
    expect([...flattenValues(undefined)]).toEqual([])
    expect([...flattenValues({ a: { b: 1 }, c: [1, 2], d: null })]).toEqual([
      ['a.b', 1],
      ['c', [1, 2]],
      ['d', null],
    ])
  })
})

describe('the comparison of two polls', () => {
  it('finds nothing in the same answer read twice', () => {
    expect(
      compareTenants(
        rocketSkates,
        changed(rocketSkates, () => {}),
      ),
    ).toEqual([])
  })

  it('names the changed paths with the old and the new value', () => {
    const next = changed(rocketSkates, (settings) => {
      settings.tickets.prefix = 'KABOOM'
      settings.tickets.numberFormat = 'KABOOM-000000'
    })

    expect(compareTenants(rocketSkates, next)).toEqual([
      { path: 'tickets.prefix', old: 'BOOM', new: 'KABOOM' },
      { path: 'tickets.numberFormat', old: 'BOOM-000000', new: 'KABOOM-000000' },
    ])
  })

  it('takes an array as one value', () => {
    const next = changed(rocketSkates, (settings) => {
      settings.tickets.categories = [...settings.tickets.categories, 'left-the-atmosphere']
    })

    expect(compareTenants(rocketSkates, next)).toEqual([
      {
        path: 'tickets.categories',
        old: ['failed-to-stop', 'ignition-stuck', 'reached-orbit'],
        new: ['failed-to-stop', 'ignition-stuck', 'reached-orbit', 'left-the-atmosphere'],
      },
    ])
  })

  it('takes the status as the path "status"', () => {
    const next = changed(rocketSkates, (_settings, tenant) => {
      tenant.status = 'Disabled'
    })

    expect(compareTenants(rocketSkates, next)).toEqual([{ path: 'status', old: 'Active', new: 'Disabled' }])
  })

  it('names a path that appeared and one that went away', () => {
    const next = changed(rocketSkates, (settings) => {
      delete settings.tickets.autoReply
      settings.tickets.sla = 'gold'
    })

    expect(compareTenants(rocketSkates, next)).toEqual([
      { path: 'tickets.sla', old: undefined, new: 'gold' },
      { path: 'tickets.autoReply', old: valueAt(rocketSkates, 'tickets.autoReply'), new: undefined },
    ])
  })

  it('leaves the countdown of social out: it ends seven days after every read', () => {
    const next = changed(doomsday, (settings) => {
      settings.countdown.endsAt = '2026-12-08T10:00:03Z'
    })
    expect(compareTenants(doomsday, next)).toEqual([])

    const renamed = changed(next, (settings) => {
      settings.countdown.title = 'West Coast takeover'
    })
    expect(compareTenants(doomsday, renamed)).toEqual([
      { path: 'countdown.title', old: 'East Coast takeover', new: 'West Coast takeover' },
    ])
  })

  it('leaves out any path that the caller names as volatile', () => {
    const next = changed(rocketSkates, (settings) => {
      settings.seats = 24
      settings.tickets.prefix = 'KABOOM'
    })

    expect(compareTenants(rocketSkates, next, ['seats'])).toEqual([
      { path: 'tickets.prefix', old: 'BOOM', new: 'KABOOM' },
    ])
    expect(compareValues(new Map([['a', 1]]), new Map([['a', 2]]), ['a'])).toEqual([])
  })
})

describe('the marks', () => {
  const change = { path: 'tickets.prefix', old: 'BOOM', new: 'KABOOM' }

  it('live ten seconds', () => {
    expect(markLifetimeMs).toBe(10_000)

    const marks = nextMarks({}, [change], 1000)
    expect(marks).toEqual({ 'tickets.prefix': { ...change, until: 11_000 } })

    // A poll without a change keeps a mark until its time is over.
    expect(nextMarks(marks, [], 10_999)).toEqual(marks)
    expect(nextMarks(marks, [], 11_000)).toEqual({})
  })

  it('start again when the value changes again, with the newer old value', () => {
    const marks: ValueMarks = nextMarks({}, [change], 0)
    const back = { path: 'tickets.prefix', old: 'KABOOM', new: 'BOOM' }

    expect(nextMarks(marks, [back], 4000)).toEqual({ 'tickets.prefix': { ...back, until: 14_000 } })
  })
})

describe('the announcement of a poll', () => {
  it('is one sentence per application', () => {
    expect(changesAnnouncement([{ application: 'BoomDesk', count: 3 }])).toBe('3 values changed in BoomDesk.')
    expect(changesAnnouncement([{ application: 'LooneyCAD', count: 1 }])).toBe('1 value changed in LooneyCAD.')
  })

  it('names both Applications of one backend', () => {
    expect(
      changesAnnouncement([
        { application: 'BoomDesk', count: 2 },
        { application: 'LairForce CRM', count: 1 },
      ]),
    ).toBe('2 values changed in BoomDesk, 1 in LairForce CRM.')
  })

  it('is nothing when nothing changed', () => {
    expect(changesAnnouncement([])).toBeUndefined()
    expect(changesAnnouncement([{ application: 'BoomDesk', count: 0 }])).toBeUndefined()
  })
})
