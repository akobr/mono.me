import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import type { SetupContext } from 'vue'
import { RouterView } from 'vue-router'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { routes } from 'vue-router/auto-routes'
import type { MachineAccess, MachineAccessCreate, MachineCredentialKind } from '@42for.net/2splatform.sdk'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb, type MockDb } from '@/mock/db'
import type { MockPlan } from '@/mock/features'
import { formatDate } from '@/utils/dates'
import { credentialKindDescriptions } from '@/utils/machines'
import { mountScreen, settle } from '../../helpers'

// The credential kinds of machines by the deployment and the plan of the organization (424-458): New machine offers no
// kind that a new machine can't have and says why, and the machines of a kind that left the plan show their last day.

// the navbar needs the dashboard shell; the stand-in shows what the page puts on its right
vi.mock('@/components/shell/AppNavbar.vue', async () => {
  const vue = await import('vue')
  return {
    default: {
      name: 'AppNavbar',
      setup:
        (_: object, { slots }: SetupContext) =>
        () =>
          vue.h('header', {}, slots.right?.()),
    },
  }
})

const server = setupServer(...mockHandlers)
const mounted: { host: { unmount: () => void } }[] = []
/** The machines that were asked for. */
const created: MachineAccessCreate[] = []
server.events.on('request:start', async ({ request }) => {
  if (request.method === 'POST' && request.url.endsWith('/access/machines')) {
    created.push((await request.clone().json()) as MachineAccessCreate)
  }
})
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  server.resetHandlers()
  created.length = 0
  document.body.innerHTML = ''
})
afterAll(() => server.close())

const key = 'acme.billing'
const notIncluded = "The plan of the organization doesn't include it."
const today = () => new Date().toISOString()
const free = (introducedAt = today()): MockPlan => ({ IntroducedAt: introducedAt })
/** The last day of the machines of a feature that ended then. */
const lastDay = (endedAt: string) => formatDate(new Date(Date.parse(endedAt) + 60 * 86_400_000))

function change(edit: (db: MockDb) => void) {
  const db = loadDb()
  edit(db)
  saveDb(db)
}

/** The enabled kinds of the project (the first is the default) and one machine of each of the given kinds. */
function arrange(
  kinds: MachineCredentialKind[],
  machines: MachineCredentialKind[],
  edit: (db: MockDb) => void = () => {},
) {
  const db = resetDb('default')
  db.accessPoints[key]!.MachineAuthentication = { EnabledCredentialKinds: kinds, CredentialKind: kinds[0] }
  db.machines![key] = machines.map(
    (kind): MachineAccess => ({ Id: `mach-${kind.toLowerCase()}`, CredentialKind: kind, Scopes: ['AnnotationRead'] }),
  )
  edit(db)
  saveDb(db)
}

async function mountPage(path = '/acme/billing/machines', role = 'Owner') {
  const view = await mountScreen(
    RouterView,
    {},
    { path, scope: { org: 'acme', project: 'billing', view: 'default' }, accessMap: { [key]: role }, routes },
  )
  mounted.push(view)
  await settle(10)
  return view
}

const button = (label: string) =>
  [...document.querySelectorAll('button')].find((entry) => entry.textContent?.trim() === label)
const clean = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
const dialog = () => document.querySelector('[role="dialog"]')
const notices = () => [...document.querySelectorAll('[data-testid="machine-plan-notice"]')].map((entry) => clean(entry))

async function click(element: HTMLElement | undefined) {
  element!.click()
  await settle(8)
}

describe('New machine', () => {
  async function openDialog(role?: string) {
    const view = await mountPage(undefined, role)
    await click(button('New machine'))
    const select = () => view.host.findComponent({ name: 'Select' })
    return {
      /** The text that describes the select to a screen reader, which gets no reason from the list. */
      description: () =>
        clean(document.getElementById(select().find('[role="combobox"]').attributes('aria-describedby') ?? '')),
      kind: () => select().props('modelValue') as unknown,
      /** Each kind of the list with why it can't be picked, or true. */
      kinds: () =>
        Object.fromEntries(
          (select().props('items') as { value: string; disabled?: boolean; description?: string }[]).map((item) => [
            item.value,
            item.disabled ? item.description : true,
          ]),
        ),
    }
  }

  it('offers no kind that left the plan, and preselects one that it can have', async () => {
    arrange(['Certificate', 'ApiKey', 'Federated'], [], (db) => {
      db.plans = { acme: { Plan: 'CommercialStarter', IntroducedAt: today() } }
    })
    const { kind, kinds, description } = await openDialog()

    expect(kinds()).toEqual({ ApiKey: true, Certificate: notIncluded, Federated: true })
    expect(kind()).toBe('ApiKey')
    expect(description()).toBe(`${credentialKindDescriptions.ApiKey}Certificate: ${notIncluded}`)
    await click(button('Create'))
    await vi.waitFor(() => expect(created).toHaveLength(1))
    expect(created[0]).toMatchObject({ CredentialKind: 'ApiKey' })
  })

  it('moves on from the default once it knows that no new machine can have it', async () => {
    arrange(['Federated', 'ApiKey'], [], (db) => (db.plans = { acme: free() }))
    let answer = () => {}
    const asked = new Promise<void>((resolve) => (answer = resolve))
    server.use(
      http.get('*/features', async () => {
        await asked
        // the next handler answers
        return undefined
      }),
    )
    const { kind, kinds } = await openDialog()
    expect(kind()).toBe('Federated')

    answer()
    await vi.waitFor(() => expect(kind()).toBe('ApiKey'))
    expect(kinds()).toEqual({ ApiKey: true, Federated: notIncluded })
  })

  it.each([
    ['Owner', 'Enable another kind in Settings, under Machine authentication.'],
    ['Contributor', 'Ask an Administrator of the project to enable another one.'],
  ])('creates nothing when no enabled kind can be used, and tells a %s what helps', async (role, advice) => {
    arrange(['Federated'], [], (db) => (db.plans = { acme: free() }))
    await openDialog(role)

    expect(clean(dialog())).toContain('No new machine can have an enabled credential kind')
    // once, in the alert
    expect(clean(dialog()).split(`Federated: ${notIncluded}`)).toHaveLength(2)
    expect(clean(dialog())).toContain(advice)
    expect(button('Create')!.disabled).toBe(true)
  })

  it('shows the refusal of the API and offers the kind no more when the plan changed meanwhile', async () => {
    arrange(['Certificate', 'ApiKey'], [])
    const { kind, kinds } = await openDialog()
    expect(kind()).toBe('Certificate')
    change((db) => (db.plans = { acme: free() }))
    await click(button('Create'))

    await vi.waitFor(() =>
      expect(clean(dialog())).toContain("The plan of the organization 'acme' doesn't include machines with a certificate"),
    )
    await vi.waitFor(() => expect(kind()).toBe('ApiKey'))
    expect(kinds()).toEqual({ ApiKey: true, Certificate: notIncluded })
  })

  it.each([404, 500])('offers every enabled kind when the features answer %i', async (status) => {
    arrange(['Federated', 'ApiKey'], [], (db) => (db.plans = { acme: free() }))
    server.use(http.get('*/features', () => HttpResponse.json({ Message: 'No.' }, { status })))
    const { kind, kinds } = await openDialog()

    expect(kinds()).toEqual({ ApiKey: true, Federated: true })
    expect(kind()).toBe('Federated')
    expect(clean(dialog())).not.toContain('No new machine can have')
  })
})

describe('the notice about machines whose kind left the plan', () => {
  const recent = today()
  const past = '2025-01-01T12:00:00Z'

  it('names each kind that a machine has, with the last day of its machines', async () => {
    arrange(['ApiKey', 'Certificate', 'CertificateAndApiKey', 'Federated'], ['ApiKey', 'Certificate', 'Federated'], (db) => {
      db.plans = { acme: { ...free(past), EndedAt: { FederatedMachines: recent } } }
    })
    await mountPage()

    expect(notices()).toEqual([
      `The plan of the organization doesn't include machines with a certificateThese machines stopped working on ${lastDay(past)}. To change the plan, ask the operator of the platform.`,
      `The plan of the organization doesn't include federated machinesThese machines work until ${lastDay(recent)}, then they stop. To change the plan, ask the operator of the platform.`,
    ])
  })

  it('is on the detail of such a machine, and of no other', async () => {
    arrange(['ApiKey', 'Federated'], ['ApiKey', 'Federated'], (db) => (db.plans = { acme: free(recent) }))
    await mountPage('/acme/billing/machines/mach-federated')
    // the list next to it says the same about its machines
    expect(
      notices().some((notice) => notice.includes(`This machine works until ${lastDay(recent)}, then it stops.`)),
    ).toBe(true)

    mounted.splice(0).forEach((view) => view.host.unmount())
    await mountPage('/acme/billing/machines/mach-apikey')
    expect(notices().some((notice) => notice.includes('This machine'))).toBe(false)
  })

  it.each<[string, MachineCredentialKind[], MachineCredentialKind[], ((db: MockDb) => void)?]>([
    ['no machine has the kind', ['ApiKey', 'Federated'], ['ApiKey']],
    ['the project does not enable the kind, so its machines are stopped anyway', ['ApiKey'], ['Federated']],
    ['the deployment turned the kind off', ['ApiKey', 'Federated'], ['Federated'], (db) => (db.turnedOffCredentialKinds = ['Federated'])],
    ['no plan decides', ['ApiKey', 'Federated'], ['Federated'], (db) => (db.plans = {})],
  ])('is not there when %s', async (_, kinds, machines, edit) => {
    arrange(kinds, machines, (db) => {
      db.plans = { acme: free() }
      edit?.(db)
    })
    await mountPage()

    expect(document.querySelector('table')?.textContent).toContain('mach-')
    expect(notices()).toEqual([])
  })

  it.each([404, 500])('is not there when the features answer %i', async (status) => {
    arrange(['ApiKey', 'Federated'], ['Federated'], (db) => (db.plans = { acme: free() }))
    server.use(http.get('*/features', () => HttpResponse.json({ Message: 'No.' }, { status })))
    await mountPage()

    expect(notices()).toEqual([])
  })
})

describe('a kind that the deployment turned off', () => {
  it('can not be reset: the message of the API says why', async () => {
    arrange(['ApiKey', 'Federated'], ['ApiKey'], (db) => (db.turnedOffCredentialKinds = ['ApiKey']))
    await mountPage()
    await click(button('Reset'))
    await click(button('Reset credentials'))

    await vi.waitFor(() => expect(document.body.textContent).toContain('Reset failed'))
    expect(document.body.textContent).toContain("This deployment doesn't offer machines with an API key (ApiKey).")
  })
})

describe('the shared certificates', () => {
  const section = () => clean(document.getElementById('shared-certificates'))

  it('can not be issued without the plan, and say until when they sign in', async () => {
    const introducedAt = today()
    arrange(['ApiKey', 'CertificateAndApiKey'], [], (db) => (db.plans = { acme: free(introducedAt) }))
    await mountPage()

    expect(button('Issue certificate')!.disabled).toBe(true)
    expect(section()).toContain('No new shared certificate can be issued')
    expect(section()).toContain(`${notIncluded} Existing machines work until ${lastDay(introducedAt)}.`)
  })

  it('say that the deployment turned them off, not the project', async () => {
    arrange(['ApiKey', 'CertificateAndApiKey'], [], (db) => (db.turnedOffCredentialKinds = ['CertificateAndApiKey']))
    await mountPage()

    expect(button('Issue certificate')!.disabled).toBe(true)
    expect(section()).toContain('Shared certificates are turned off')
    expect(section()).not.toContain('enable the kind in Settings')
  })

  it('do not point to Settings, where the plan disables the kind', async () => {
    arrange(['ApiKey'], [], (db) => (db.plans = { acme: free() }))
    await mountPage()

    expect(section()).toContain('Shared certificates are disabled')
    expect(section()).toContain(`does not enable. ${notIncluded} New ones can't be issued`)
    expect(section()).not.toContain('enable the kind in Settings')
  })

  it('can be issued while nothing limits them', async () => {
    arrange(['ApiKey', 'CertificateAndApiKey'], [])
    await mountPage()

    expect(button('Issue certificate')!.disabled).toBe(false)
    expect(section()).not.toContain('can be issued')
  })
})
