import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, h } from 'vue'
import { delay, http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { useToast } from '@nuxt/ui/composables'
import {
  configureStoryteller,
  getStorytellerConfig,
  type KeyValuePolicy,
  type KeyValuePolicyUpdate,
  type MachineCredentialKind,
  type MachineScope,
} from '@42for.net/2splatform.sdk'
import SecretsPolicyCard from '@/components/secrets/SecretsPolicyCard.vue'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, saveDb, type MockDb } from '@/mock/db'
import type { MockPlan } from '@/mock/features'
import { policyOf } from '@/mock/key-values'
import { useKeyValuePolicy } from '@/queries/scope'
import { useContextStore } from '@/stores/context'
import { mountScreen, setShowNotOffered, settle } from '../../helpers'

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
  setShowNotOffered(undefined)
  document.body.innerHTML = ''
})
afterAll(() => server.close())

const key = 'acme.billing'
const otherKey = 'acme.shipping'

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
  const view = await mountScreen(Harness, {}, { path: '/acme/billing/settings', accessMap: { [key]: role, [otherKey]: role } })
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
/** The messages that a screen reader announces at once. */
const alerts = () => [...document.querySelectorAll('[role="alert"]')].map((alert) => alert.textContent?.trim())

/** The policy as the API answers it, with members of a newer API. */
function answerPolicy(edit: (policy: Record<string, unknown>) => void) {
  server.use(
    http.get('*/key-values/policy', () => {
      const policy: Record<string, unknown> = {
        AllowedProtections: ['Public', 'Standard', 'Hsm'],
        DefaultSecretProtection: 'Standard',
        SecretDeliveryKinds: [],
        RequireMtlsForSecretDelivery: false,
        SecretDeliveryOptions: [
          { Kind: 'Certificate', Availability: 'Available' },
          { Kind: 'Federated', Availability: 'Available' },
        ],
        Recipients: [],
        Version: 3,
      }
      edit(policy)
      return HttpResponse.json(policy)
    }),
  )
}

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

  it('tell a Reader the same as the warning when a ticked box has no kind', async () => {
    arrange(['ApiKey', 'Federated'], ['Certificate'], ['Certificate', 'CertificateAndApiKey'])
    await mountCard('Reader')

    expect(note(certificate())).toBe(
      'This deployment offers no credential kind for them, so none of them gets secrets.',
    )
    expect(summary()).toEqual(['Now no machine gets secrets.'])
  })

  it('leave the box without a kind out of the sentence of a Reader', async () => {
    arrange(['ApiKey', 'Federated'], ['Certificate', 'Federated'])
    await mountCard('Reader')

    expect(summary()).toEqual(['Now only federated machines get secrets.'])
  })

  it('never say that every machine gets secrets for a limit of a newer API, and leave it alone', async () => {
    answerPolicy((policy) => {
      policy.SecretDeliveryKinds = ['Passkey']
      policy.RequireMtlsForSecretDelivery = true
    })
    await mountCard()

    expect(summary()).toEqual([
      'Now the secrets are limited to machines that this version of the page does not know. Reload the page to see and change the limit.',
    ])
    expect(certificate().disabled && federated().disabled).toBe(true)

    // another change neither opens the secrets nor asks
    await click(document.querySelector<HTMLElement>('[aria-label="Allow HSM"]') ?? undefined)
    await save()
    expect(dialog()).toBeNull()
    await vi.waitFor(() => expect(updates).toHaveLength(1))
    expect(updates[0]).not.toHaveProperty('SecretDeliveryKinds')
    expect(updates[0]).not.toHaveProperty('RequireMtlsForSecretDelivery')
  })

  it('give no wrong advice for a reason of a newer API', async () => {
    answerPolicy((policy) => {
      policy.SecretDeliveryKinds = ['Federated']
      policy.RequireMtlsForSecretDelivery = true
      policy.SecretDeliveryOptions = [
        { Kind: 'Certificate', Availability: 'NotInPlan' },
        { Kind: 'Federated', Availability: 'NotInPlan' },
      ]
    })
    await mountCard()

    expect(certificate().disabled).toBe(true)
    expect(note(certificate())).toBe("These machines can't be chosen in this project now.")
    expect(federated().disabled).toBe(false)
    expect(note(federated())).toBe("These machines can't be chosen in this project now. You can untick the box.")
    expect(group().querySelector('a')).toBeNull()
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

  it('names the machines of a kind that someone else enabled since the page read the kinds', async () => {
    arrange(['Federated'], [])
    addMachines(['mach-app', 'ApiKey', 'SecretsRead'])
    await mountCard()
    change((db) => {
      db.accessPoints[key]!.MachineAuthentication = {
        EnabledCredentialKinds: ['ApiKey', 'Federated'],
        CredentialKind: 'ApiKey',
      }
    })
    await click(federated())
    await save()

    expect(dialog()?.textContent).toContain('Stop giving secrets to some machines?')
    expect(dialog()?.textContent).toContain('mach-app')
    expect(updates).toEqual([])
  })

  it('leaves no machine out of the question when the enabled kinds can not be read', async () => {
    arrange(['Federated'], [])
    addMachines(['mach-app', 'ApiKey', 'SecretsRead'])
    await mountCard()
    server.use(http.get('*/machine-authentication', () => HttpResponse.json({ Message: 'Down.' }, { status: 503 })))
    await click(federated())
    await save()

    await vi.waitFor(() => expect(dialog()?.textContent).toContain('mach-app'))
    expect(updates).toEqual([])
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

  it('saves what was picked at the click: nothing can be picked while it reads the machines', async () => {
    arrange(['ApiKey', 'Federated'], [])
    addMachines(['mach-app', 'ApiKey', 'SecretsRead'])
    let answer = () => {}
    const machinesRead = new Promise<void>((resolve) => (answer = resolve))
    server.use(
      http.get('*/access/machines', async () => {
        await machinesRead
        return HttpResponse.json(loadDb().machines![key])
      }),
    )
    await mountCard()
    await click(federated())
    await save()

    expect(dialog()).toBeNull()
    expect(button('Save secrets policy')!.disabled).toBe(true)
    expect(document.querySelector<HTMLButtonElement>('[aria-label="Allow Standard"]')!.disabled).toBe(true)
    expect(document.querySelector<HTMLButtonElement>('[role="combobox"]')!.disabled).toBe(true)
    expect(federated().disabled).toBe(true)
    // a change of mind meanwhile would not be in the question
    await click(federated())

    answer()
    await vi.waitFor(() => expect(dialog()?.textContent).toContain('mach-app'))
    await click(button('Limit the secrets'))
    await vi.waitFor(() => expect(updates).toHaveLength(1))
    expect(updates[0]).toMatchObject({ SecretDeliveryKinds: ['Federated'], RequireMtlsForSecretDelivery: true })
    await vi.waitFor(() => expect(text()).toContain('Secrets policy saved'))
    await settle(4)
    expect(federated().disabled).toBe(false)
  })

  describe('answered after the card moved to another project', () => {
    const show = async (project: string) => {
      useContextStore().set({ org: 'acme', project })
      await settle(8)
    }

    /** Both policies are read, so the card stays; the question about billing is open over the card of shipping. */
    async function askAndMove() {
      arrange(['ApiKey', 'Federated'], ['Federated'])
      change((db) => (policyOf(db, otherKey).Version = policyOf(db, key).Version))
      await mountCard()
      await show('shipping')
      await show('billing')
      await click(federated())
      await save()
      expect(dialog()?.textContent).toContain('Give secrets to more machines?')
      await show('shipping')
    }

    it('saves to the project of the question, with its own levels', async () => {
      await askAndMove()
      await click(button('Give them secrets'))
      await vi.waitFor(() => expect(updates).toHaveLength(1))

      expect(updates[0]).toMatchObject({
        AllowedProtections: ['Public', 'Standard', 'Hsm', 'Hyok'],
        SecretDeliveryKinds: [],
      })
      await vi.waitFor(() => expect(policyOf(loadDb(), key).SecretDeliveryKinds).toEqual([]))
      expect(policyOf(loadDb(), otherKey).AllowedProtections).toEqual(['Public', 'Standard'])
      await vi.waitFor(() => expect(text()).toContain('Secrets policy of acme/billing saved'))
    })

    it('reports a refusal with the name of its project, and leaves the card alone', async () => {
      await askAndMove()
      change((db) => (policyOf(db, key).Version = 9))
      await click(button('Give them secrets'))
      await vi.waitFor(() => expect(text()).toContain('The secrets policy of acme/billing was not saved'))

      expect(alerts().join()).not.toContain('The policy changed meanwhile')
      expect(text()).not.toContain('The policy changed meanwhile')
    })

    it('does not touch the picks of the other project on Cancel', async () => {
      change((db) => {
        db.accessPoints[otherKey]!.MachineAuthentication = {
          EnabledCredentialKinds: ['ApiKey', 'Federated'],
          CredentialKind: 'ApiKey',
        }
      })
      await askAndMove()
      await click(federated())
      expect(ticked(federated())).toBe(true)
      await click(button('Cancel'))
      await vi.waitFor(() => expect(dialog()).toBeNull())

      expect(ticked(federated())).toBe(true)
      expect(updates).toEqual([])
    })
  })

  it('leaves the machines out of a change of the levels alone, and asks nothing', async () => {
    arrange(['ApiKey'], ['Federated'])
    change((db) => {
      policyOf(db, key).AllowedProtections = ['Public', 'Standard', 'Hsm']
    })
    await mountCard()
    // the seed has a recipient, so the level can be allowed
    await click(document.querySelector<HTMLElement>('[aria-label="Allow HYOK"]') ?? undefined)
    await save()

    expect(dialog()).toBeNull()
    await vi.waitFor(() => expect(updates).toHaveLength(1))
    expect(updates[0]).toMatchObject({ AllowedProtections: ['Public', 'Standard', 'Hsm', 'Hyok'] })
    // the API keeps what it has, also for a box that lost its kind
    expect(updates[0]).not.toHaveProperty('SecretDeliveryKinds')
    expect(updates[0]).not.toHaveProperty('RequireMtlsForSecretDelivery')
    await vi.waitFor(() => expect(text()).toContain('Secrets policy saved'))
    expect(policyOf(loadDb(), key).SecretDeliveryKinds).toEqual(['Federated'])
  })

  it.each([
    ['is lost', () => HttpResponse.error(), 'is not reachable'],
    ['comes too late', () => delay('infinite'), 'did not answer within 0.2 s'],
  ])('reads the policy again when the answer %s, because the change may be stored', async (_, answer, message) => {
    configureStoryteller({
      ...getStorytellerConfig(),
      timeoutMs: ({ method }) => (method === 'PUT' ? 200 : undefined),
    })
    arrange(['ApiKey', 'Federated'], ['Federated'])
    server.use(
      http.put('*/key-values/policy', async () => {
        change((db) => {
          const policy = policyOf(db, key)
          policy.SecretDeliveryKinds = []
          policy.RequireMtlsForSecretDelivery = false
          policy.Version = policy.Version! + 1
        })
        return (await answer()) as Response
      }),
    )
    await mountCard()
    await click(federated())
    await save()
    await click(button('Give them secrets'))

    await vi.waitFor(() => expect(alerts().join()).toContain(message))
    // what the page says about now is what the API stored; the message stays next to it
    await vi.waitFor(() => expect(summary()).toEqual(['Now every machine with a Secrets scope gets secrets.']))
    expect(alerts().join()).toContain(message)
  })

  it('keeps the picks of a save that the API refused because the policy changed', async () => {
    arrange(['ApiKey', 'Federated'], [])
    await mountCard()
    await click(federated())
    change((db) => (policyOf(db, key).Version = 9))
    await save()

    await vi.waitFor(() =>
      expect(alerts()).toEqual(['The policy changed meanwhile; reload the page and try again.']),
    )
    await settle(6)
    expect(ticked(federated())).toBe(true)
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
    expect(alerts().join()).toContain('The API did not store the machines you picked')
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
    // the pick stays, with the warning of the fresh options and the sentence of the fresh kinds
    expect(note(federated())).toContain('No credential kind for them is enabled')
    expect(summary()[1]).toBe('After you save, no machine gets secrets: machines with an API key are left out.')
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

// The levels by the deployment and the plan of the organization (424-458).
describe('Allowed levels', () => {
  const plan = (value: MockPlan) => change((db) => (db.plans = { acme: value }))
  const free = () => plan({ IntroducedAt: new Date().toISOString() })
  const level = (label: string) => document.querySelector<HTMLButtonElement>(`[aria-label="Allow ${label}"]`)!
  const isOn = (label: string) => level(label).getAttribute('aria-checked') === 'true'
  const notIncluded = "The plan of the organization doesn't include it."
  const keepsWorking = `${notIncluded} Its secrets keep working, but no new secret can have it.`
  const notAgain = "If you turn it off and save, you can't turn it on again."

  it('can not be allowed without the plan or the deployment, and says why', async () => {
    change((db) => {
      policyOf(db, key).AllowedProtections = ['Public', 'Standard']
      db.turnedOffProtections = ['Hyok']
    })
    plan({ Plan: 'CommercialBusiness', IntroducedAt: new Date().toISOString() })
    await mountCard()

    expect(level('HSM').disabled).toBe(true)
    expect(note(level('HSM'))).toBe(
      "The plan of the organization doesn't include it, but the operator of the platform can add it.",
    )
    expect(level('HYOK').disabled).toBe(true)
    expect(note(level('HYOK'))).toBe("This deployment doesn't offer it.")
    expect(level('BYOK').disabled).toBe(false)
    expect(note(level('BYOK'))).toBeUndefined()
  })

  it('stay allowed without the plan until someone switches them off', async () => {
    free()
    await mountCard()
    // billing allows HSM and HYOK
    expect([isOn('HSM'), isOn('HYOK'), isOn('BYOK')]).toEqual([true, true, false])
    expect(level('HSM').disabled).toBe(false)
    expect(note(level('HSM'))).toBe(`${keepsWorking} ${notAgain}`)
    expect(note(level('BYOK'))).toBe(notIncluded)

    // until the save it can be switched on again
    await click(level('HYOK'))
    expect(level('HYOK').disabled).toBe(false)
    await click(level('HYOK'))
    expect(isOn('HYOK')).toBe(true)

    change((db) => (db.keyValues = {}))
    await click(level('HYOK'))
    await save()
    expect(updates[0]!.AllowedProtections).toEqual(['Public', 'Standard', 'Hsm'])
  })

  it('keep the saved default pickable after another one was picked, also without the plan', async () => {
    change((db) => (policyOf(db, key).DefaultSecretProtection = 'Hsm'))
    free()
    const view = await mountCard()
    const select = () => view.host.findComponent({ name: 'Select' })
    const disabled = () =>
      (select().props('items') as { value: string; disabled?: boolean }[]).filter((item) => item.disabled).map((item) => item.value)
    expect(select().props('modelValue')).toBe('Hsm')
    expect(disabled()).toEqual(['Hyok'])

    select().vm.$emit('update:modelValue', 'Standard')
    await settle(4)
    expect(select().props('modelValue')).toBe('Standard')
    expect(disabled()).toEqual(['Hyok'])
  })

  it('are saved unchanged with something else', async () => {
    free()
    change((db) => (db.turnedOffProtections = ['Hyok']))
    await mountCard()
    expect(note(level('HYOK'))).toBe(
      `This deployment doesn't offer it. Its secrets are kept, but none can be read or written now. ${notAgain}`,
    )
    await click(federated())
    await save()
    await click(button('Give them secrets'))

    await vi.waitFor(() => expect(updates).toHaveLength(1))
    expect(updates[0]!.AllowedProtections).toEqual(['Public', 'Standard', 'Hsm', 'Hyok'])
    await vi.waitFor(() => expect(text()).toContain('Secrets policy saved'))
  })

  it('warn a reader of what works, and tell only an Administrator what to do', async () => {
    free()
    await mountCard('Reader')

    expect(note(level('HSM'))).toBe(keepsWorking)
    expect(note(level('BYOK'))).toBeUndefined()
    expect(level('BYOK').disabled).toBe(true)
  })

  it('show what changed when the API refuses one that could be allowed before', async () => {
    await mountCard()
    await click(level('BYOK'))
    free()
    await save()

    await vi.waitFor(() => expect(alerts().join()).toContain("doesn't include the protection level 'Byok'"))
    await vi.waitFor(() => expect(note(level('BYOK'))).toBe(notIncluded))
    await click(level('BYOK'))
    expect(level('BYOK').disabled).toBe(true)
  })

  it.each([404, 500])('are as free as before when the features answer %i', async (status) => {
    server.use(http.get('*/features', () => HttpResponse.json({ Message: 'No.' }, { status })))
    await mountCard()

    for (const label of ['Standard', 'HSM', 'BYOK', 'HYOK']) {
      expect(level(label).disabled).toBe(false)
      expect(note(level(label))).toBeUndefined()
    }
  })
})

describe('a deployment that leaves out what it does not offer (424-607)', () => {
  const plan = (value: MockPlan) => change((db) => (db.plans = { acme: value }))
  const levels = () =>
    [...document.querySelectorAll('[aria-label^="Allow "]')].map((entry) => entry.getAttribute('aria-label')!.slice(6))
  const labels = () => [...(group()?.querySelectorAll('label') ?? [])].map((entry) => entry.textContent?.trim())
  const allow = (...allowed: NonNullable<KeyValuePolicy['AllowedProtections']>) =>
    change((db) => (policyOf(db, key).AllowedProtections = allowed))

  it('has no row of a level that the project does not allow, and no such default', async () => {
    setShowNotOffered(false)
    allow('Public', 'Standard')
    change((db) => (db.turnedOffProtections = ['Byok', 'Hyok']))
    const view = await mountCard()

    expect(levels()).toContain('HSM')
    expect(levels()).not.toContain('BYOK')
    expect(levels()).not.toContain('HYOK')
    const items = view.host.findComponent({ name: 'Select' }).props('items') as { value: string }[]
    expect(items.map((item) => item.value)).not.toContain('Byok')
  })

  it('keeps a level that the project allows, and its row until the change is saved', async () => {
    setShowNotOffered(false)
    // no secret of the project has BYOK, so the level can go
    allow('Public', 'Standard', 'Byok')
    change((db) => (db.turnedOffProtections = ['Byok', 'Hyok']))
    await mountCard()
    expect(levels()).toContain('BYOK')
    expect(levels()).not.toContain('HYOK')
    const byok = () => document.querySelector<HTMLButtonElement>('[aria-label="Allow BYOK"]')!
    expect(note(byok())).toContain("This deployment doesn't offer it. Its secrets are kept")

    await click(byok())
    expect(levels()).toContain('BYOK')
    await save()
    await vi.waitFor(() => expect(levels()).not.toContain('BYOK'))
    expect(updates[0]!.AllowedProtections).toEqual(['Public', 'Standard'])
  })

  it('has no box of machines that no project can have, and keeps one that only the project lacks', async () => {
    setShowNotOffered(false)
    arrange(['ApiKey'], [], ['Certificate', 'CertificateAndApiKey'])
    await mountCard()

    expect(labels()).toEqual(['Federated machines'])
    expect(note(federated())).toContain('Machine authentication')
  })

  it('keeps a ticked box with its warning until it is unticked and saved', async () => {
    setShowNotOffered(false)
    arrange(['ApiKey', 'Federated'], ['Certificate'], ['Certificate', 'CertificateAndApiKey'])
    await mountCard()
    expect(labels()).toEqual(['Machines with a certificate', 'Federated machines'])
    expect(ticked(certificate())).toBe(true)
    expect(group().textContent).toContain('This deployment offers no credential kind for them')

    await click(certificate())
    expect(labels()).toContain('Machines with a certificate')
    await save()
    await click(button('Give them secrets'))
    await vi.waitFor(() => expect(labels()).toEqual(['Federated machines']))
  })

  it('has nothing to choose without any box, unless a newer API limits the secrets', async () => {
    setShowNotOffered(false)
    const none = { Certificate: 'NotOffered', Federated: 'NotOffered' }
    const options = Object.entries(none).map(([Kind, Availability]) => ({ Kind, Availability }))
    answerPolicy((policy) => (policy.SecretDeliveryOptions = options))
    await mountCard()
    expect(group()).toBeNull()
    expect(levels()).toContain('Standard')

    mounted.splice(0).forEach((view) => view.host.unmount())
    answerPolicy((policy) => {
      policy.SecretDeliveryOptions = options
      policy.SecretDeliveryKinds = ['Attested']
      policy.RequireMtlsForSecretDelivery = true
    })
    await mountCard()
    expect(group()).not.toBeNull()
  })

  it('keeps a level that the plan does not include', async () => {
    setShowNotOffered(false)
    allow('Public', 'Standard')
    plan({ Plan: 'CommercialStarter', IntroducedAt: new Date().toISOString() })
    await mountCard()

    expect(levels()).toEqual(expect.arrayContaining(['HSM', 'BYOK', 'HYOK']))
  })
})
