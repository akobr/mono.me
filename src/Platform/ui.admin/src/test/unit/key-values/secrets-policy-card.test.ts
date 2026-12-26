import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, h } from 'vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { useToast } from '@nuxt/ui/composables'
import type {
  KeyValuePolicy,
  KeyValuePolicyUpdate,
  MachineCredentialKind,
  MachineScope,
} from '@42for.net/2splatform.sdk'
import SecretsPolicyCard from '@/components/secrets/SecretsPolicyCard.vue'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, saveDb, type MockDb } from '@/mock/db'
import { policyOf } from '@/mock/key-values'
import { useKeyValuePolicy } from '@/queries/scope'
import { mountScreen, settle } from '../../helpers'

// "Only these machines get secrets" on the Allowed levels card (424-480), against the mock API: who gets secrets in
// words, the boxes that can't be ticked, the warning of a box without a kind, and the questions of Save.

const server = setupServer(...mockHandlers)
const mounted: { host: { unmount: () => void } }[] = []
/** The bodies of the policy updates of a test. */
const updates: KeyValuePolicyUpdate[] = []
server.events.on('request:start', async ({ request }) => {
  if (request.method === 'PUT' && request.url.endsWith('/key-values/policy')) {
    updates.push((await request.clone().json()) as KeyValuePolicyUpdate)
  }
})
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
beforeEach(() => {
  updates.length = 0
  // the toasts are shared by every app of the module
  createApp({}).runWithContext(() => useToast().clear())
})
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  server.resetHandlers()
  document.body.innerHTML = ''
})
afterAll(() => server.close())

const key = 'acme.billing'

function change(edit: (db: MockDb) => void) {
  const db = loadDb()
  edit(db)
  saveDb(db)
}

/** The project before the page opens: its enabled kinds, the ticked boxes, and the kinds the deployment turns off. */
function arrange(kinds: MachineCredentialKind[], ticked: ('Certificate' | 'Federated')[], off: MachineCredentialKind[] = []) {
  change((db) => {
    db.accessPoints[key]!.MachineAuthentication = { EnabledCredentialKinds: kinds, CredentialKind: kinds[0] }
    db.turnedOffCredentialKinds = off
    const policy = policyOf(db, key)
    policy.SecretDeliveryKinds = ticked
    policy.RequireMtlsForSecretDelivery = ticked.length > 0
  })
}

const addMachines = (...machines: [string, MachineCredentialKind, MachineScope][]) =>
  change((db) =>
    db.machines![key]!.push(
      ...machines.map(([id, kind, scope]) => ({ Id: id, CredentialKind: kind, Scopes: ['ConfigurationRead', scope] as MachineScope[] })),
    ),
  )

async function mountCard(role = 'Owner') {
  // As in Settings: the card gets the policy that the page reads.
  const Harness = {
    setup() {
      const policy = useKeyValuePolicy()
      return () =>
        policy.data.value
          ? h(SecretsPolicyCard, { policy: policy.data.value, editable: role === 'Owner' || role === 'Administrator' })
          : null
    },
  }
  const view = await mountScreen(Harness, {}, { path: '/acme/billing/settings', accessMap: { [key]: role } })
  mounted.push(view)
  await settle(8)
  return view
}

const group = () => document.querySelector<HTMLFieldSetElement>('[data-testid="secret-delivery"]')!
const summary = () =>
  [...document.querySelectorAll('[data-testid="secret-delivery-summary"] p')].map((line) => line.textContent?.trim())
function box(label: string) {
  const element = [...group().querySelectorAll('label')].find((entry) => entry.textContent?.trim() === label)
  return document.getElementById(element!.htmlFor) as HTMLButtonElement
}
const certificate = () => box('Machines with a certificate')
const federated = () => box('Federated machines')
const ticked = (element: HTMLElement) => element.getAttribute('aria-checked') === 'true'
/** The text that describes a box to a screen reader. */
const note = (element: HTMLElement) =>
  document
    .getElementById(element.getAttribute('aria-describedby') ?? '')
    ?.textContent?.replaceAll(/\s+/g, ' ')
    .trim()
const button = (label: string) =>
  [...document.querySelectorAll('button')].find((entry) => entry.textContent?.trim() === label)
const dialog = () => document.querySelector('[role="dialog"]')
const text = () => (document.body.textContent ?? '').replaceAll(/\s+/g, ' ')

async function click(element: HTMLElement | undefined) {
  element!.click()
  await settle(6)
}
const save = () => click(button('Save secrets policy'))

describe('the boxes', () => {
  it('are a named group that says who gets secrets now, and after the save', async () => {
    arrange(['ApiKey', 'Certificate', 'Federated'], ['Federated'])
    await mountCard()

    expect(group().tagName).toBe('FIELDSET')
    expect(group().querySelector('legend')?.textContent).toBe('Only these machines get secrets')
    expect(document.getElementById(group().getAttribute('aria-describedby')!)?.textContent).toContain(
      'With no box ticked, every machine with a Secrets scope gets secrets.',
    )
    expect(ticked(certificate())).toBe(false)
    expect(ticked(federated())).toBe(true)
    expect(summary()).toEqual([
      'Now only federated machines get secrets; machines with an API key and machines with a certificate do not.',
    ])

    await click(certificate())
    expect(summary()[1]).toBe(
      'After you save, only machines with a certificate and federated machines get secrets; machines with an API key do not.',
    )
    // back to what is stored: nothing to save
    await click(certificate())
    expect(summary()).toHaveLength(1)
    expect(button('Save secrets policy')!.disabled).toBe(true)
  })

  it('say that every machine gets secrets when nothing is ticked', async () => {
    arrange(['ApiKey', 'Federated'], [])
    await mountCard()

    expect(ticked(certificate()) || ticked(federated())).toBe(false)
    expect(summary()).toEqual(['Now every machine with a Secrets scope gets secrets.'])
  })

  it('point to Machine authentication for a box whose kinds the project does not enable', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountCard()

    expect(certificate().disabled).toBe(true)
    expect(note(certificate())).toBe(
      'No credential kind for them is enabled. Enable one first in Machine authentication.',
    )
    const link = [...group().querySelectorAll('a')].find((entry) => entry.textContent === 'Machine authentication')
    expect(link?.getAttribute('href')).toMatch(/#machine-authentication$/)
    expect(federated().disabled).toBe(false)
    expect(note(federated())).toBeUndefined()
  })

  it('do not advise a kind that the deployment does not offer', async () => {
    arrange(['ApiKey', 'Federated'], [], ['Certificate', 'CertificateAndApiKey'])
    await mountCard()

    expect(certificate().disabled).toBe(true)
    expect(note(certificate())).toBe('This deployment offers no credential kind for them.')
    expect(group().querySelector('a')).toBeNull()
  })

  it('keep a ticked box without a kind ticked, warn, and let it be unticked and ticked again', async () => {
    arrange(['ApiKey'], ['Certificate'], ['Certificate', 'CertificateAndApiKey'])
    await mountCard()

    expect(ticked(certificate())).toBe(true)
    expect(certificate().disabled).toBe(false)
    expect(note(certificate())).toBe(
      'This deployment offers no credential kind for them, so none of them gets secrets. You can untick the box.',
    )
    expect(summary()).toEqual(['Now no machine gets secrets: machines with an API key are left out.'])

    await click(certificate())
    expect(ticked(certificate())).toBe(false)
    expect(certificate().disabled).toBe(false)
    await click(certificate())
    expect(ticked(certificate())).toBe(true)
  })

  it('warn about a box whose last kind the project turned off, with the way back', async () => {
    arrange(['ApiKey'], ['Federated'])
    await mountCard()

    expect(note(federated())).toBe(
      'No credential kind for them is enabled, so none of them gets secrets. You can untick the box, or enable a kind in Machine authentication.',
    )
  })

  it('are read-only below Administrator, and a Reader sees no credential kinds', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    const requests: string[] = []
    server.events.on('request:start', ({ request }) => void requests.push(request.url))
    await mountCard('Reader')

    expect(certificate().disabled && federated().disabled).toBe(true)
    expect(note(certificate())).toBeUndefined()
    expect(summary()).toEqual(['Now only federated machines get secrets.'])
    expect(requests.some((url) => url.endsWith('/machine-authentication'))).toBe(false)
    expect(button('Save secrets policy')).toBeUndefined()
  })
})

describe('Save', () => {
  it('asks before more machines get secrets, and names the kinds that gain', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountCard()
    await click(federated())
    await save()

    expect(dialog()?.textContent).toContain('Give secrets to more machines?')
    expect(dialog()?.textContent).toContain(
      'Machines with an API key will read secrets with Secrets.Read and write them with Secrets.Write.',
    )
    expect(updates).toEqual([])

    await click(button('Give them secrets'))
    await vi.waitFor(() => expect(text()).toContain('Secrets policy saved'))
    // both members, so an older API can't misread the change
    expect(updates).toEqual([
      expect.objectContaining({ SecretDeliveryKinds: [], RequireMtlsForSecretDelivery: false, ExpectedVersion: 3 }),
    ])
    await settle(6)
    expect(summary()).toEqual(['Now every machine with a Secrets scope gets secrets.'])
    expect(button('Save secrets policy')!.disabled).toBe(true)
  })

  it('goes back to the stored boxes on Cancel, and keeps the other changes', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountCard()
    await click(document.querySelector<HTMLElement>('[aria-label="Allow Standard"]') ?? undefined)
    await click(federated())
    await save()
    await click(button('Cancel'))
    await vi.waitFor(() => expect(dialog()).toBeNull())

    expect(updates).toEqual([])
    expect(ticked(federated())).toBe(true)
    // the level is still a change to save
    expect(button('Save secrets policy')!.disabled).toBe(false)
  })

  it('says that nobody gains now when no other kind is enabled', async () => {
    arrange(['Federated'], ['Federated'])
    await mountCard()
    await click(federated())
    await save()

    expect(dialog()?.textContent).toContain(
      'No enabled credential kind gets secrets by this change, but machines of a kind that you enable later will.',
    )
  })

  it('names the machines that stop getting secrets, the first ones of many', async () => {
    arrange(['ApiKey', 'Federated'], [])
    addMachines(
      ...Array.from({ length: 8 }, (_, index) => [`mach-app-${index + 1}`, 'ApiKey', 'SecretsRead'] as [string, MachineCredentialKind, MachineScope]),
      ['mach-pipeline', 'Federated', 'SecretsRead'],
    )
    await mountCard()
    await click(federated())
    await save()

    expect(dialog()?.textContent).toContain('Stop giving secrets to some machines?')
    expect(dialog()?.textContent).toContain('mach-app-1, mach-app-2, mach-app-3, mach-app-4, mach-app-5 and 3 more.')
    expect(dialog()?.textContent).not.toContain('mach-pipeline')
    await click(button('Limit the secrets'))
    await vi.waitFor(() => expect(updates).toHaveLength(1))
    expect(updates[0]).toMatchObject({ SecretDeliveryKinds: ['Federated'], RequireMtlsForSecretDelivery: true })
  })

  it('asks nothing when no machine loses anything', async () => {
    arrange(['ApiKey', 'Federated'], [])
    await mountCard()
    await click(federated())
    await save()

    expect(dialog()).toBeNull()
    await vi.waitFor(() => expect(updates).toHaveLength(1))
  })

  it('still asks when the machines can not be read, and says so', async () => {
    arrange(['ApiKey', 'Federated'], [])
    server.use(http.get('*/access/machines', () => HttpResponse.json({ Message: 'Down.' }, { status: 503 })))
    await mountCard()
    await click(federated())
    await save()

    expect(dialog()?.textContent).toContain(
      "Machines may stop getting secrets. The list of machines could not be read, so this page can't name them.",
    )
  })

  it('names both sides when some machines gain and others lose', async () => {
    arrange(['Certificate', 'Federated'], ['Certificate'])
    addMachines(['mach-with-certificate', 'Certificate', 'SecretsWrite'])
    await mountCard()
    await click(certificate())
    await click(federated())
    await save()

    const question = dialog()?.textContent
    expect(question).toContain('Change which machines get secrets?')
    expect(question).toContain('Federated machines will read secrets')
    // the seeded machine of this kind reads secrets too
    expect(question).toContain('mach-billing-sync and mach-with-certificate')
    expect(button('Change the machines')).toBeTruthy()
  })

  it('sends the boxes with a change of the levels alone, without a question', async () => {
    arrange(['ApiKey'], ['Federated'])
    change((db) => {
      policyOf(db, key).AllowedProtections = ['Public', 'Standard', 'Hsm', 'Hyok']
    })
    await mountCard()
    // no pair is stored at Hyok in the seed's other views, so the level can go
    await click(document.querySelector<HTMLElement>('[aria-label^="Allow HYOK"], [aria-label^="Allow Hyok"]') ?? undefined)
    await save()

    expect(dialog()).toBeNull()
    await vi.waitFor(() => expect(updates).toHaveLength(1))
    // a box that lost its kind is sent as it is stored
    expect(updates[0]).toMatchObject({ SecretDeliveryKinds: ['Federated'], RequireMtlsForSecretDelivery: true })
  })

  it('shows what an older API stored instead of the picked boxes', async () => {
    arrange(['Certificate', 'Federated'], ['Certificate'])
    // An API from before the setting: it knows only the old member and drops the new one.
    let version = 3
    const answer = (): KeyValuePolicy => ({
      AllowedProtections: ['Public', 'Standard'],
      DefaultSecretProtection: 'Standard',
      RequireMtlsForSecretDelivery: true,
      Recipients: [],
      Version: version,
    })
    server.use(
      http.get('*/key-values/policy', () => HttpResponse.json(answer())),
      http.put('*/key-values/policy', () => {
        version++
        return HttpResponse.json(answer())
      }),
    )
    await mountCard()
    expect(ticked(certificate())).toBe(true)
    // no options in the answer: the enabled kinds decide what can be ticked
    expect(federated().disabled).toBe(false)

    await click(federated())
    await save()
    await click(button('Give them secrets'))
    await vi.waitFor(() => expect(text()).toContain('The API did not store the machines you picked'))
    expect(text()).toContain(
      'You picked only machines with a certificate and federated machines. Stored is only machines with a certificate.',
    )
    expect(text()).not.toContain('Secrets policy saved')
    await settle(6)
    expect(ticked(federated())).toBe(false)
  })

  it('shows the refusal of a box whose kind was turned off meanwhile, and reads the boxes again', async () => {
    arrange(['ApiKey', 'Federated'], [])
    await mountCard()
    change((db) => {
      db.accessPoints[key]!.MachineAuthentication = { EnabledCredentialKinds: ['ApiKey'], CredentialKind: 'ApiKey' }
    })
    await click(federated())
    await save()

    await vi.waitFor(() => expect(text()).toContain("The secrets can't be limited to federated machines"))
    await settle(6)
    // the pick stays, with the warning of the fresh options
    expect(note(federated())).toContain('No credential kind for them is enabled')
  })

  it('keeps the picked boxes when only the options change', async () => {
    arrange(['ApiKey', 'Federated'], [])
    const view = await mountCard()
    await click(federated())

    change((db) => {
      db.accessPoints[key]!.MachineAuthentication = {
        EnabledCredentialKinds: ['ApiKey', 'Certificate', 'Federated'],
        CredentialKind: 'ApiKey',
      }
    })
    await view.queryClient.invalidateQueries()
    await settle(8)

    expect(certificate().disabled).toBe(false)
    expect(ticked(federated())).toBe(true)
  })
})
