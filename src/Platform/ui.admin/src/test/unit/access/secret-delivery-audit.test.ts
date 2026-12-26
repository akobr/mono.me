import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import type { AccessAuditEntry } from '@42for.net/2splatform.sdk'
import AccessAuditChange from '@/components/access/AccessAuditChange.vue'
import AuditTrail from '@/components/monitor/AuditTrail.vue'
import { mockHandlers } from '@/mock/all-handlers'
import { mountScreen, settle } from '../../helpers'

// Both audits name the machines that get secrets in words (424-480), also in the records from before the setting knew
// federated machines, which hold only the old member.

const server = setupServer(...mockHandlers)
const mounted: { host: { unmount: () => void } }[] = []
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  server.resetHandlers()
  document.body.innerHTML = ''
})
afterAll(() => server.close())

const words = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()

/** A policy as the access audit stores it. */
const stored = (machines: { SecretDeliveryKinds?: string[]; RequireMtlsForSecretDelivery?: boolean }) =>
  JSON.stringify({ AllowedProtections: ['Public', 'Standard'], DefaultSecretProtection: 'Standard', ...machines })

describe('the change of a secrets policy in the access audit', () => {
  /** The full values of a record: the term and definitions of each part. */
  async function openValues(entry: Partial<AccessAuditEntry>) {
    mounted.push(await mountScreen(AccessAuditChange, { entry: { Id: '1', Action: 'KeyValuePolicyChanged', ...entry } }))
    document.querySelector<HTMLButtonElement>('button[aria-label="Show the full values"]')!.click()
    await vi.waitFor(() => expect(document.querySelector('dl')).toBeTruthy())
    return Object.fromEntries(
      [...document.querySelectorAll('dl > div')].map((part) => [
        words(part.querySelector('dt')),
        [...part.querySelectorAll('dd')].map(words),
      ]),
    )
  }

  it('says who got secrets before and after', async () => {
    const values = await openValues({
      OldValue: stored({ SecretDeliveryKinds: [], RequireMtlsForSecretDelivery: false }),
      NewValue: stored({ SecretDeliveryKinds: ['Certificate', 'Federated'], RequireMtlsForSecretDelivery: true }),
    })

    expect(values['Machines that get secrets']).toEqual([
      'Before: every machine with a Secrets scope',
      'After: only machines with a certificate and federated machines',
    ])
    // the values themselves stay below, as they are stored
    expect(values.After?.[0]).toContain('"RequireMtlsForSecretDelivery": true')
  })

  it('reads a record from before the setting, which has only the old member', async () => {
    const values = await openValues({
      OldValue: stored({ RequireMtlsForSecretDelivery: true }),
      NewValue: stored({ RequireMtlsForSecretDelivery: false }),
    })

    expect(values['Machines that get secrets']).toEqual([
      'Before: only machines with a certificate',
      'After: every machine with a Secrets scope',
    ])
    expect(values.Before?.[0]).toContain('"RequireMtlsForSecretDelivery": true')
  })

  it('says that nothing changed for the machines when the rest of the policy did', async () => {
    const machines = { SecretDeliveryKinds: ['Federated'], RequireMtlsForSecretDelivery: true }
    const values = await openValues({ OldValue: stored(machines), NewValue: stored(machines) })

    expect(values['Machines that get secrets']).toEqual(['Unchanged: only federated machines'])
  })

  it('says nothing about them for a cut value and for another action', async () => {
    const cut = `${stored({ SecretDeliveryKinds: ['Federated'] }).slice(0, -5)}…`
    expect(await openValues({ OldValue: cut, NewValue: cut })).not.toHaveProperty('Machines that get secrets')

    mounted.splice(0).forEach((view) => view.host.unmount())
    document.body.innerHTML = ''
    const other = stored({ SecretDeliveryKinds: ['Federated'] })
    expect(
      await openValues({ Action: 'MachineAuthenticationPolicyChanged', OldValue: other, NewValue: other }),
    ).not.toHaveProperty('Machines that get secrets')
  })
})

describe('the change of a secrets policy in the audit of Monitor', () => {
  async function details(items: object[]) {
    server.use(http.get('*/api/v1/:org/:project/key-values/audit', () => HttpResponse.json({ Items: items })))
    mounted.push(
      await mountScreen(
        AuditTrail,
        {},
        {
          path: '/acme/billing/monitor',
          scope: { org: 'acme', project: 'billing', view: 'default' },
          accessMap: { 'acme.billing': 'Owner' },
        },
      ),
    )
    await settle(6)
    await vi.waitFor(() => expect(document.querySelectorAll('tbody tr')).toHaveLength(items.length))
    return [...document.querySelectorAll('tbody tr')].map((row) => words(row.querySelectorAll('td')[1]))
  }

  it('says it in words, and leaves the detail of every other record alone', async () => {
    const event = (Detail: string, Operation = 'PolicyChange') => ({ Time: '2026-12-20T10:00:00Z', Operation, Detail })

    expect(
      await details([
        event('default=Standard, machines=Federated'),
        event('default=Standard, machines=any'),
        event('default=Standard, mtls=True'),
        event('machines=Federated', 'Rotate'),
      ]),
    ).toEqual([
      'PolicyChange default=Standard, secrets only for federated machines',
      'PolicyChange default=Standard, secrets for every machine with a Secrets scope',
      'PolicyChange default=Standard, secrets only for machines with a certificate',
      'Rotate machines=Federated',
    ].map((detail) => detail.replace(' ', '')))
  })
})
