import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { appClient } from '@/api/apps'
import type { ActionAnswer } from '@/api/app-schemas'
import type { BackendError } from '@/api/errors'
import {
  crmActions,
  crmSettingsSchema,
  crmStateSchema,
  tectonicResultSchema,
  ticketResultSchema,
  type CrmSettings,
  type CrmState,
} from '@/components/apps/crm/crm-schemas'
import { mockActionsOf, type MockActionContext, type MockActionOutcome } from '@/mock/apps'
import { crmMockActions } from '@/mock/modules/crm'
import { startMockRun } from '@/mock/stage'
import { tenantOf } from '../../../answers'
import { mismatchOf } from '../../../fixtures'
import { mockHooks, useMockBackends } from '../../../mock-backends'

// The two actions of the mock application "crm" (app/mock/modules/crm.ts), through the client of the SPA. They
// follow the rules and the sentences of the real application (Apps.Crm/src/CrmApp.cs), so the mock, the page and
// the e2e tests agree with it: the number in the tenant's format, the ten tickets a session keeps, the refusals.

const t0 = Date.parse('2026-12-01T10:00:00Z')
const rocketSkates = 'exe.acme.crm.rocket-skates'
const tunnelPainting = 'exe.acme.crm.tunnel-painting'
const lairForce = 'exe.globex.crm.talent-acquisition'

useMockBackends()

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'], now: t0 + 7000 })
})
afterEach(() => {
  vi.useRealTimers()
})

const crm = () => appClient('crm')
const file = (tenant: string, category: unknown) => crm().postAction(tenant, crmActions.tickets, { category })
const adjust = (tenant: string) => crm().postAction(tenant, crmActions.tectonics)

const failure = (call: Promise<unknown>) =>
  call.then(
    () => undefined,
    (error: BackendError) => error,
  )

/** The result of a done filing, checked member for member against the page's schema. */
function ticketOf(answer: ActionAnswer) {
  expect(answer.outcome).toBe('Done')
  const result = (answer as Extract<ActionAnswer, { outcome: 'Done' }>).result
  expect(mismatchOf(ticketResultSchema, result)).toBeUndefined()
  return ticketResultSchema.parse(result)
}

const refusalOf = (answer: ActionAnswer) =>
  answer.outcome === 'Refused' ? answer.reason : `not refused: ${answer.outcome}`

function stateOf(answer: ActionAnswer) {
  expect(mismatchOf(crmStateSchema, answer.state)).toBeUndefined()
  return crmStateSchema.parse(answer.state)
}

describe('the mock of crm', () => {
  it('has the two actions of the application', () => {
    expect(mockActionsOf('crm')).toEqual(expect.arrayContaining(['tickets', 'tectonic-disruption']))
  })
})

describe('a ticket in the mock of crm', () => {
  it('gets the first number of the tenant, and everything else from its settings', async () => {
    const answer = await file(rocketSkates, 'failed-to-stop')

    // The answer of the real application, as its report prints it.
    expect(ticketOf(answer)).toEqual({
      number: 'BOOM-000001',
      category: 'failed-to-stop',
      priority: 'critical',
      queue: 'propulsion-incidents',
      escalateTo: 'Rhoda Rocket',
      respondWithinMinutes: 60,
      autoReply: "We're sorry the product did not work as expected. Have you considered ordering a bigger one?",
    })
    expect(stateOf(answer)).toEqual({
      startedAt: '2026-12-01T10:00:07Z',
      tickets: [
        { number: 'BOOM-000001', category: 'failed-to-stop', priority: 'critical', createdAt: '2026-12-01T10:00:07Z' },
      ],
    })
    expect(answer.now).toBe('2026-12-01T10:00:07Z')
  })

  it('follows each tenant: another queue and priority next door, no queue or reply at LairForce CRM', async () => {
    expect(ticketOf(await file(tunnelPainting, 'paint-still-wet'))).toMatchObject({
      number: 'BOOM-000001',
      priority: 'normal',
      queue: 'illusion-incidents',
      escalateTo: 'Vincent van Gopher',
    })

    const candidate = ticketOf(await file(lairForce, 'charmed'))
    expect(candidate).toEqual({
      number: 'HIRE-000001',
      category: 'charmed',
      priority: 'normal',
      respondWithinMinutes: 5,
    })
    // Absent, not null: the tenant has none of them.
    expect(Object.keys(candidate)).not.toContain('queue')
  })

  it('counts per session and tenant, the oldest first', async () => {
    await file(rocketSkates, 'failed-to-stop')
    await file(tunnelPainting, 'paint-still-wet')
    const second = await file(rocketSkates, 'reached-orbit')

    expect(ticketOf(second).number).toBe('BOOM-000002')
    expect(stateOf(second).tickets.map((ticket) => `${ticket.number} ${ticket.category}`)).toEqual([
      'BOOM-000001 failed-to-stop',
      'BOOM-000002 reached-orbit',
    ])

    // The tenants of the page read the same state.
    const tenants = (await crm().getTenants()).tenants
    expect(crmStateSchema.parse(tenants.find((tenant) => tenant.key === rocketSkates)!.state).tickets).toHaveLength(2)
    expect(crmStateSchema.parse(tenants.find((tenant) => tenant.key === tunnelPainting)!.state).tickets).toHaveLength(1)
    expect(crmStateSchema.parse(tenants.find((tenant) => tenant.key === lairForce)!.state).tickets).toHaveLength(0)
  })

  it('keeps the last ten, and counts on past them', async () => {
    let answer!: ActionAnswer
    for (let index = 0; index < 12; index++) {
      answer = await file(lairForce, 'spotted')
    }

    const numbers = stateOf(answer).tickets.map((ticket) => ticket.number)
    expect(numbers).toHaveLength(10)
    expect(numbers[0]).toBe('HIRE-000003')
    expect(numbers.at(-1)).toBe('HIRE-000012')
    expect(ticketOf(await file(lairForce, 'charmed')).number).toBe('HIRE-000013')
  })

  it('numbers KABOOM while the scenario kaboom is applied, and the earlier ticket keeps its number', async () => {
    await file(rocketSkates, 'failed-to-stop')

    // Another visitor renamed the tickets ten seconds ago.
    startMockRun('kaboom', 'other', Date.now() - 10_000)
    const renamed = await file(rocketSkates, 'ignition-stuck')

    expect(ticketOf(renamed).number).toBe('KABOOM-000002')
    expect(stateOf(renamed).tickets.map((ticket) => ticket.number)).toEqual(['BOOM-000001', 'KABOOM-000002'])
    // LairForce CRM keeps its own prefix.
    expect(ticketOf(await file(lairForce, 'spotted')).number).toBe('HIRE-000001')
  })

  it('drops to the priority high while the scenario slow-skates is applied, in Rocket Skates only', async () => {
    startMockRun('slow-skates', 'other', Date.now() - 10_000)

    expect(ticketOf(await file(rocketSkates, 'reached-orbit')).priority).toBe('high')
    expect(ticketOf(await file(tunnelPainting, 'paint-still-wet')).priority).toBe('normal')
  })

  it('takes only a category of the tenant: anything else is an invalid input, and no ticket', async () => {
    const detail = "A ticket takes a category: one of tickets.categories of this tenant's settings."

    for (const category of ['paint-still-wet', 'FAILED-TO-STOP', '', 7, null, undefined]) {
      const error = await failure(file(rocketSkates, category))
      expect(error, String(category)).toMatchObject({ status: 400, code: 'InvalidInput', detail })
    }
    expect(await failure(crm().postAction(rocketSkates, crmActions.tickets))).toMatchObject({ status: 400 })

    const tenants = (await crm().getTenants()).tenants
    expect(crmStateSchema.parse(tenants[0]!.state)).toEqual({ startedAt: null, tickets: [] })
  })

  it('files nothing for a tenant that is disabled: contract-over closes the desk of Rocket Skates', async () => {
    startMockRun('contract-over', 'other', Date.now() - 10_000)

    expect(await failure(file(rocketSkates, 'failed-to-stop'))).toMatchObject({
      status: 409,
      code: 'TenantInactive',
      tenantStatus: 'Disabled',
    })
    // The Department next door still has its desk.
    expect(ticketOf(await file(tunnelPainting, 'paint-still-wet')).number).toBe('BOOM-000001')
  })

  it('starts anew when the application forgot the visitor', async () => {
    await file(rocketSkates, 'failed-to-stop')
    mockHooks().forgetAppSessions()

    expect(ticketOf(await file(rocketSkates, 'failed-to-stop')).number).toBe('BOOM-000001')
  })
})

describe('a tectonic disruption in the mock of crm', () => {
  it('moves the plates of LairForce CRM, which has the threat enabled', async () => {
    const answer = await adjust(lairForce)

    expect(answer.outcome).toBe('Done')
    const result = (answer as Extract<ActionAnswer, { outcome: 'Done' }>).result
    expect(mismatchOf(tectonicResultSchema, result)).toBeUndefined()
    expect(result).toEqual({
      magnitude: 4.2,
      platesMovedCentimeters: 4,
      message: 'The plates moved four centimeters. Nobody was hurt, and everybody got the message.',
    })
    // A done action starts the session, and files nothing.
    expect(stateOf(answer)).toEqual({ startedAt: '2026-12-01T10:00:07Z', tickets: [] })
  })

  it('is refused by BoomDesk, which has no such setting: a refusal, not an error', async () => {
    const answer = await adjust(rocketSkates)

    expect(refusalOf(answer)).toBe('This desk files tickets about things that fall. It does not move tectonic plates.')
    // A refusal starts no session.
    expect(stateOf(answer)).toEqual({ startedAt: null, tickets: [] })
  })

  it('leaves the tickets of the session as they are', async () => {
    await file(lairForce, 'charmed')

    expect(stateOf(await adjust(lairForce)).tickets.map((ticket) => ticket.number)).toEqual(['HIRE-000001'])
  })

  it('is refused where the configuration switches the threat off', () => {
    // No scenario of the catalog switches it off, so the action is asked directly, with the settings changed.
    const tenant = tenantOf('crm', lairForce, (changed) => {
      changed.settings.threats = { tectonicDisruption: false }
    })
    const context: MockActionContext<CrmSettings, CrmState> = {
      app: 'crm',
      tenant,
      settings: crmSettingsSchema.parse(tenant.settings),
      state: { startedAt: null, tickets: [] },
      body: {},
      now: '2026-12-01T10:00:07Z',
      setState: () => {},
      done: (result, state): MockActionOutcome => ({ kind: 'done', result, state }),
      refused: (reason): MockActionOutcome => ({ kind: 'refused', reason }),
      invalid: (detail): MockActionOutcome => ({ kind: 'invalid', detail }),
    }

    expect(crmMockActions[crmActions.tectonics]!(context)).toEqual({
      kind: 'refused',
      reason: 'Tectonic disruption is switched off for this team. Try a friendly letter first.',
    })
  })
})
