import { describe, expect, it } from 'vitest'
import { tenantsAnswerSchema } from '@/api/app-schemas'
import {
  crmActions,
  crmSettingsSchema,
  crmStateSchema,
  tectonicResultSchema,
  ticketResultSchema,
} from '@/components/apps/crm/crm-schemas'
import { crmPaths } from '@/components/apps/crm/crm-texts'
import crmTenants from '@/mock/fixtures/crm.tenants.json'
import { flattenValues } from '@/utils/changes'
import { mismatchOf } from '../../../fixtures'

// The contract of the CRM application as the page reads it. The fixture is the real application's answer of
// GET /api/tenants (its .NET tests write it), so a schema that refuses a member of it, or would drop one, has
// parted from the application. The answers of the actions are the ones its report prints.

const rocketSkates = 'exe.acme.crm.rocket-skates'
const tunnelPainting = 'exe.acme.crm.tunnel-painting'
const lairForce = 'exe.globex.crm.talent-acquisition'

const tenants = tenantsAnswerSchema.parse(crmTenants).tenants
const raw = (key: string) => crmTenants.tenants.find((tenant) => tenant.key === key)!
const settingsOf = (key: string) => crmSettingsSchema.parse(raw(key).settings)

describe('the settings of a CRM tenant', () => {
  it.each(tenants.map((tenant) => tenant.key))('%s fits the schema, with no member dropped', (key) => {
    expect(mismatchOf(crmSettingsSchema, raw(key).settings)).toBeUndefined()
    expect(mismatchOf(crmStateSchema, raw(key).state)).toBeUndefined()
  })

  it('has the three tenants of the Solution', () => {
    expect(tenants.map((tenant) => tenant.key)).toEqual([rocketSkates, tunnelPainting, lairForce])
  })

  it('reads BoomDesk with a customer of record, and without a ransom or a threat', () => {
    const settings = settingsOf(rocketSkates)

    expect(settings.tickets).toEqual({
      prefix: 'BOOM',
      numberFormat: 'BOOM-000000',
      categories: ['failed-to-stop', 'ignition-stuck', 'reached-orbit'],
      queue: 'propulsion-incidents',
      escalateTo: 'Rhoda Rocket',
      priority: 'critical',
      autoCloseAfterMinutes: 3,
      autoReply: "We're sorry the product did not work as expected. Have you considered ordering a bigger one?",
      digest: 'hourly',
    })
    expect(settings.customers).toEqual({ singleCustomerMode: true, customerOfRecord: 'A. Coyote, Super Genius' })
    expect(settings.ransom).toBeUndefined()
    expect(settings.threats).toBeUndefined()
    expect(settings.seats).toBe(23)
    expect(settings.support.responseMinutes).toBe(60)
  })

  it('reads a BoomDesk tenant that closes nothing by itself', () => {
    const settings = settingsOf(tunnelPainting)

    expect(settings.tickets.priority).toBe('normal')
    expect(settings.tickets.autoCloseAfterMinutes).toBeUndefined()
    expect(settings.tickets.queue).toBe('illusion-incidents')
  })

  it('reads LairForce CRM with a ransom and a threat, and without what only BoomDesk has', () => {
    const settings = settingsOf(lairForce)

    expect(settings.tickets).toEqual({
      prefix: 'HIRE',
      numberFormat: 'HIRE-000000',
      categories: ['spotted', 'charmed', 'relocated', 'hammock-assigned'],
      priority: 'normal',
      digest: 'realtime',
    })
    expect(settings.customers).toBeUndefined()
    // Beyond 32 bits, and still the number it is.
    expect(settings.ransom).toEqual({ currency: 'XAU', defaultAmount: 100_000_000_000 })
    expect(Number.isSafeInteger(settings.ransom!.defaultAmount)).toBe(true)
    expect(settings.threats).toEqual({ tectonicDisruption: true })
  })

  it('takes a tenant whose document names next to nothing', () => {
    const bare = {
      application: {},
      branding: { primaryColor: '#2F6FDE' },
      support: {},
      features: [],
      tickets: { categories: [], priority: 'normal' },
    }

    expect(crmSettingsSchema.safeParse(bare).success).toBe(true)
    // An object of the document without its members: both are optional.
    expect(crmSettingsSchema.safeParse({ ...bare, customers: {}, ransom: {} }).success).toBe(true)
  })

  it('refuses settings of another shape, so the page says that it disagrees', () => {
    const settings = raw(rocketSkates).settings

    expect(crmSettingsSchema.safeParse({ ...settings, tickets: undefined }).success).toBe(false)
    expect(
      crmSettingsSchema.safeParse({ ...settings, tickets: { ...settings.tickets, categories: 'failed-to-stop' } })
        .success,
    ).toBe(false)
    expect(crmSettingsSchema.safeParse({ ...settings, ransom: { defaultAmount: '100000000000' } }).success).toBe(false)
    expect(crmSettingsSchema.safeParse({ ...settings, threats: { tectonicDisruption: 'yes' } }).success).toBe(false)
  })

  it('names beside its parts only paths that the settings have', () => {
    const known = new Set(tenants.flatMap((tenant) => [...flattenValues(tenant.settings).keys()]))

    for (const path of Object.values(crmPaths)) {
      expect(known, path).toContain(path)
    }
  })
})

describe('the state of a visitor in a CRM tenant', () => {
  it('starts without a ticket', () => {
    expect(crmStateSchema.parse(raw(rocketSkates).state)).toEqual({ startedAt: null, tickets: [] })
  })

  it('keeps tickets with their number, category, priority and time', () => {
    const state = {
      startedAt: '2026-12-01T10:00:00Z',
      tickets: [
        { number: 'BOOM-000001', category: 'failed-to-stop', priority: 'critical', createdAt: '2026-12-01T10:00:00Z' },
      ],
    }

    expect(mismatchOf(crmStateSchema, state)).toBeUndefined()
    expect(crmStateSchema.safeParse({ startedAt: null }).success).toBe(false)
    expect(
      crmStateSchema.safeParse({ ...state, tickets: [{ ...state.tickets[0], createdAt: 'yesterday' }] }).success,
    ).toBe(false)
  })
})

describe('the answers of the two actions', () => {
  it('are named as the routes of the application', () => {
    expect(crmActions).toEqual({ tickets: 'tickets', tectonics: 'tectonic-disruption' })
  })

  it('a ticket of BoomDesk has everything the configuration decided', () => {
    // The answer of the real application, as its report prints it.
    const result = {
      number: 'BOOM-000001',
      category: 'failed-to-stop',
      priority: 'critical',
      queue: 'propulsion-incidents',
      escalateTo: 'Rhoda Rocket',
      respondWithinMinutes: 60,
      autoReply: "We're sorry the product did not work as expected. Have you considered ordering a bigger one?",
    }

    expect(mismatchOf(ticketResultSchema, result)).toBeUndefined()
  })

  it('a ticket of LairForce CRM has no queue, nobody to escalate to and no reply', () => {
    const result = { number: 'HIRE-000001', category: 'charmed', priority: 'normal', respondWithinMinutes: 5 }

    expect(mismatchOf(ticketResultSchema, result)).toBeUndefined()
    expect(ticketResultSchema.parse(result).queue).toBeUndefined()
  })

  it('a ticket without its number is no ticket', () => {
    expect(ticketResultSchema.safeParse({ category: 'charmed', priority: 'normal' }).success).toBe(false)
  })

  it('a tectonic disruption answers a magnitude, a distance and a sentence', () => {
    const result = {
      magnitude: 4.2,
      platesMovedCentimeters: 4,
      message: 'The plates moved four centimeters. Nobody was hurt, and everybody got the message.',
    }

    expect(mismatchOf(tectonicResultSchema, result)).toBeUndefined()
    expect(tectonicResultSchema.safeParse({ ...result, magnitude: '4.2' }).success).toBe(false)
  })
})
