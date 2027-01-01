import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp } from 'vue'
import { useToast } from '@nuxt/ui/composables'
import { QueryClient } from '@tanstack/vue-query'
import { delay, http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import {
  configureStoryteller,
  getMachineAuthentication,
  getOrganizationFeatures,
  getStorytellerConfig,
  type KeyValuePolicyUpdate,
  type MachineAuthenticationPolicy,
  type MachineCredentialKind,
} from '@42for.net/2splatform.sdk'
import { getGetMachineAuthenticationQueryKey, getGetOrganizationFeaturesQueryKey } from '@42for.net/2splatform.sdk/vue-query'
import { mockHandlers } from '@/mock/all-handlers'
import { createSeed, loadDb, saveDb, type MockDb } from '@/mock/db'
import type { MockPlan } from '@/mock/features'
import { policyOf } from '@/mock/key-values'
import SettingsPage from '@/pages/[org]/[project]/settings.vue'
import { useContextStore } from '@/stores/context'
import { formatDate } from '@/utils/dates'
import { mountScreen, setShowNotOffered, settle } from '../../helpers'

// Machine authentication in Settings and the secrets of the project (424-480): saving without the last credential kind
// of the machines that get secrets asks what happens to them, and no answer and no failure ever opens them by accident.

// the navbar needs the dashboard shell; the page is tested without it
vi.mock('@/components/shell/AppNavbar.vue', () => ({ default: { name: 'AppNavbar', render: () => null } }))

const server = setupServer(...mockHandlers)
const mounted: { host: { unmount: () => void } }[] = []
/** The requests to the two settings of a test, in their order: "GET policy", "PUT machine-authentication", … */
const requests: string[] = []
const kindUpdates: MachineAuthenticationPolicy[] = []
const policyUpdates: KeyValuePolicyUpdate[] = []
server.events.on('request:start', async ({ request }) => {
  const name = new URL(request.url).pathname.split('/').at(-1)!
  if (name !== 'policy' && name !== 'machine-authentication') {
    return
  }
  requests.push(`${request.method} ${name}`)
  if (request.method === 'PUT') {
    const body: unknown = await request.clone().json()
    if (name === 'policy') {
      policyUpdates.push(body as KeyValuePolicyUpdate)
    } else {
      kindUpdates.push(body as MachineAuthenticationPolicy)
    }
  }
})
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
// the toasts are shared by every app of the module
beforeEach(() => createApp({}).runWithContext(() => useToast().clear()))
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  server.resetHandlers()
  setShowNotOffered(undefined)
  for (const list of [requests, kindUpdates, policyUpdates]) {
    list.length = 0
  }
  document.body.innerHTML = ''
})
afterAll(() => server.close())

const key = 'acme.billing'
const accessMap = createSeed('default').account!.AccessMap as Record<string, string>

function change(edit: (db: MockDb) => void) {
  const db = loadDb()
  edit(db)
  saveDb(db)
}

function setDelivery(db: MockDb, ticked: ('Certificate' | 'Federated')[]) {
  const policy = policyOf(db, key)
  policy.SecretDeliveryKinds = ticked
  policy.RequireMtlsForSecretDelivery = ticked.length > 0
  policy.Version = policy.Version! + 1
}

/** The project before the page opens: its enabled kinds, the ticked boxes, and the kinds the deployment turns off. */
function arrange(
  kinds: MachineCredentialKind[],
  ticked: ('Certificate' | 'Federated')[],
  off: MachineCredentialKind[] = [],
) {
  change((db) => {
    db.accessPoints[key]!.MachineAuthentication = { EnabledCredentialKinds: kinds, CredentialKind: kinds[0] }
    db.turnedOffCredentialKinds = off
    setDelivery(db, ticked)
  })
}

async function mountSettings(access = accessMap, hash = '', queryClient?: QueryClient) {
  const view = await mountScreen(
    SettingsPage,
    {},
    {
      path: `/acme/billing/settings${hash}`,
      scope: { org: 'acme', project: 'billing', view: 'default' },
      accessMap: access,
      queryClient,
    },
  )
  mounted.push(view)
  useContextStore().set({ org: 'acme', project: 'billing' })
  await settle(10)
  requests.length = 0
  return view
}

const card = () => document.getElementById('machine-authentication')!
const kindBox = (kind: MachineCredentialKind) =>
  document.getElementById(
    [...card().querySelectorAll('label')].find((entry) => entry.textContent?.trim() === kind)!.htmlFor,
  ) as HTMLButtonElement
const isTicked = (kind: MachineCredentialKind) => kindBox(kind).getAttribute('aria-checked') === 'true'
/** The text that describes a kind to a screen reader. */
const note = (kind: MachineCredentialKind) =>
  document.getElementById(kindBox(kind).getAttribute('aria-describedby') ?? '')?.textContent?.trim()
const button = (label: string) =>
  [...document.querySelectorAll('button')].find((entry) => entry.textContent?.trim() === label)
const dialog = () => document.querySelector('[role="dialog"]')
const clean = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
const text = () => clean(document.body)
const stored = () => {
  const db = loadDb()
  return {
    kinds: db.accessPoints[key]!.MachineAuthentication!.EnabledCredentialKinds,
    delivery: policyOf(db, key).SecretDeliveryKinds,
  }
}

async function click(element: HTMLElement | undefined) {
  element!.click()
  await settle(8)
}

/** The writes run out of time after this many milliseconds, the reads never. */
const limitWrites = (milliseconds: number) =>
  configureStoryteller({
    ...getStorytellerConfig(),
    timeoutMs: ({ method }) => (method === 'PUT' ? milliseconds : undefined),
  })

/** Unticks these kinds and saves the machine policy. */
async function saveWithout(...kinds: MachineCredentialKind[]) {
  for (const kind of kinds) {
    await click(kindBox(kind))
  }
  await click(button('Save machine policy'))
}

describe('turning off the last kind of the only machines that get secrets', () => {
  it('names every kind that would gain, and changes nothing before the answer or on Cancel', async () => {
    arrange(['ApiKey', 'ClientCredentials', 'Federated'], ['Federated'])
    await mountSettings()
    await saveWithout('Federated')

    const question = clean(dialog())
    expect(question).toContain('No kind for federated machines is left')
    expect(question).toContain(
      'This project gives its secrets only to federated machines. You turn off the last credential kind for federated machines.',
    )
    expect(question).toContain(
      'Machines with an API key and machines with client credentials will read secrets with Secrets.Read and write them with Secrets.Write.',
    )
    expect(button('Open secrets to every machine') && button('Keep them closed')).toBeTruthy()
    // the answer that opens nothing has the focus
    await vi.waitFor(() => expect(document.activeElement).toBe(button('Keep them closed')))

    await click(button('Cancel'))
    await vi.waitFor(() => expect(dialog()).toBeNull())
    expect(kindUpdates).toEqual([])
    expect(policyUpdates).toEqual([])
    expect(stored()).toEqual({ kinds: ['ApiKey', 'ClientCredentials', 'Federated'], delivery: ['Federated'] })
    // the picks stay for another try
    expect(kindBox('Federated').getAttribute('aria-checked')).toBe('false')
  })

  it('takes a dismissal as Cancel', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountSettings()
    await saveWithout('Federated')
    dialog()!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }))
    await vi.waitFor(() => expect(dialog()).toBeNull())
    await settle(6)

    expect(kindUpdates).toEqual([])
    expect(button('Save machine policy')!.disabled).toBe(false)
  })

  it('opens the secrets after the kinds are saved, on the policy read again in between', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountSettings()
    await saveWithout('Federated')
    // someone saves the allowed levels while the question is open
    change((db) => (policyOf(db, key).Version = 9))
    await click(button('Open secrets to every machine'))
    await vi.waitFor(() => expect(text()).toContain('Machine policy saved'))

    expect(requests.slice(0, 4)).toEqual(['GET policy', 'PUT machine-authentication', 'GET policy', 'PUT policy'])
    expect(kindUpdates[0]).toMatchObject({ EnabledCredentialKinds: ['ApiKey'], CredentialKind: 'ApiKey' })
    expect(policyUpdates).toEqual([
      { SecretDeliveryKinds: [], RequireMtlsForSecretDelivery: false, ExpectedVersion: 9 },
    ])
    expect(stored()).toEqual({ kinds: ['ApiKey'], delivery: [] })
    await settle(8)
    expect(text()).toContain('Now every machine with a Secrets scope gets secrets.')
  })

  it('keeps the secrets closed when asked to, and the setting then warns', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountSettings()
    await saveWithout('Federated')
    await click(button('Keep them closed'))
    await vi.waitFor(() => expect(text()).toContain('Machine policy saved'))
    await settle(8)

    expect(policyUpdates).toEqual([])
    expect(stored()).toEqual({ kinds: ['ApiKey'], delivery: ['Federated'] })
    // the key/value policy was read again: its options changed with the kinds
    expect(text()).toContain('No credential kind for them is enabled, so none of them gets secrets.')
    expect(text()).toContain('Now no machine gets secrets: machines with an API key are left out.')
  })

  it('unticks only the box without a kind while another one is left', async () => {
    arrange(['ApiKey', 'Certificate', 'Federated'], ['Certificate', 'Federated'])
    await mountSettings()
    await saveWithout('Federated')

    const question = clean(dialog())
    expect(question).toContain('Nothing opens to other machines, whichever you choose.')
    expect(question).toContain(
      'only machines with a certificate get secrets; machines with an API key do not.',
    )
    expect(question).not.toContain('Open secrets to every machine')
    expect(button('Keep it ticked')).toBeTruthy()

    await click(button('Untick the box'))
    await vi.waitFor(() => expect(policyUpdates).toHaveLength(1))
    expect(policyUpdates[0]).toMatchObject({ SecretDeliveryKinds: ['Certificate'], RequireMtlsForSecretDelivery: true })
    expect(stored()).toEqual({ kinds: ['ApiKey', 'Certificate'], delivery: ['Certificate'] })
  })

  it('keeps the other box ticked when asked to', async () => {
    arrange(['ApiKey', 'Certificate', 'Federated'], ['Certificate', 'Federated'])
    await mountSettings()
    await saveWithout('Federated')
    await click(button('Keep it ticked'))
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))
    await settle(8)

    expect(policyUpdates).toEqual([])
    expect(stored().delivery).toEqual(['Certificate', 'Federated'])
  })

  it('asks also when someone else enabled the kind and ticked its box since the page read them', async () => {
    arrange(['ApiKey'], [])
    await mountSettings()
    change((db) => {
      db.accessPoints[key]!.MachineAuthentication = {
        EnabledCredentialKinds: ['ApiKey', 'Federated'],
        CredentialKind: 'ApiKey',
      }
      setDelivery(db, ['Federated'])
    })
    await click(kindBox('ClientCredentials'))
    await click(button('Save machine policy'))

    expect(clean(dialog())).toContain('No kind for federated machines is left')
    expect(kindUpdates).toEqual([])
    await click(button('Keep them closed'))
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))
    expect(stored()).toEqual({ kinds: ['ApiKey', 'ClientCredentials'], delivery: ['Federated'] })
  })
})

describe('when the second save does not go through', () => {
  const failedTitle = 'The credential kinds were saved, but not which machines get secrets'

  async function open(before?: () => void) {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountSettings()
    await saveWithout('Federated')
    before?.()
    await click(button('Open secrets to every machine'))
  }

  it('says that the secrets stay closed, and what to do', async () => {
    await open(() =>
      server.use(http.put('*/key-values/policy', () => HttpResponse.json({ Message: 'Not now.' }, { status: 409 }))),
    )
    await vi.waitFor(() => expect(text()).toContain(failedTitle))

    const alert = clean(card().querySelector('[role="alert"]'))
    expect(alert).toContain('Not now.')
    expect(alert).toContain(
      'No machine gets secrets now. To change it, untick "Federated machines" in the Secrets section and save.',
    )
    expect(button('Go to the Secrets section') ?? card().querySelector('a[href$="#secrets"]')).toBeTruthy()
    expect(stored()).toEqual({ kinds: ['ApiKey'], delivery: ['Federated'] })
    // a new save starts without the old notice
    await click(button('Save machine policy'))
    expect(text()).not.toContain(failedTitle)
  })

  it('claims nothing about the secrets when someone else saved the policy right before the change', async () => {
    await open(() =>
      server.use(
        http.put('*/key-values/policy', () => {
          change((db) => setDelivery(db, []))
          return HttpResponse.json({ Message: 'Changed.', ErrorCode: 'PolicyVersionMismatch' }, { status: 409 })
        }),
      ),
    )
    await vi.waitFor(() => expect(text()).toContain(failedTitle))

    const alert = clean(card().querySelector('[role="alert"]'))
    expect(alert).toContain('Someone else changed the secrets policy at the same time, so it stays as they saved it.')
    expect(alert).toContain('Check "Only these machines get secrets" in the Secrets section.')
    expect(alert).not.toContain('No machine gets secrets now')
    await vi.waitFor(() => expect(text()).toContain('Now every machine with a Secrets scope gets secrets.'))
  })

  it.each([
    ['the API fails', () => HttpResponse.json({ Message: 'Down.' }, { status: 503 })],
    ['the connection breaks', () => HttpResponse.error()],
  ])('says the same when the policy can not be read again because %s', async (_, answer) => {
    // only the read of the second save fails: the page can still read the policy afterwards
    await open(() => server.use(http.get('*/key-values/policy', answer, { once: true })))
    await vi.waitFor(() => expect(text()).toContain(failedTitle))
    expect(clean(card().querySelector('[role="alert"]'))).toContain('No machine gets secrets now.')
    expect(policyUpdates).toEqual([])
  })

  it.each([
    ['the API failed', () => HttpResponse.json({ Message: 'Down.' }, { status: 500 }), 'Down.'],
    ['the connection broke', () => HttpResponse.error(), 'is not reachable'],
    ['the API was too slow', () => delay('infinite'), 'did not answer within 0.2 s'],
  ])('claims nothing about the secrets when %s after the change was sent', async (_, answer, message) => {
    await open(() => {
      limitWrites(200)
      server.use(
        http.put('*/key-values/policy', async () => {
          change((db) => setDelivery(db, []))
          return (await answer()) as Response
        }),
      )
    })
    await vi.waitFor(() =>
      expect(text()).toContain('The credential kinds were saved; which machines get secrets may have changed or not'),
    )

    const alert = clean(card().querySelector('[role="alert"]'))
    expect(alert).toContain(message)
    expect(alert).toContain('Check "Only these machines get secrets" in the Secrets section.')
    expect(alert).not.toContain('No machine gets secrets now')
    // the setting is read again and shows what the API stored
    await vi.waitFor(() => expect(text()).toContain('Now every machine with a Secrets scope gets secrets.'))
  })

  it('leaves a setting alone that someone else changed meanwhile', async () => {
    await open(() => change((db) => setDelivery(db, ['Certificate'])))
    await vi.waitFor(() => expect(text()).toContain('Someone else changed which machines get secrets'))

    expect(text()).toContain('the setting stays as it is now: secrets for only machines with a certificate')
    expect(policyUpdates).toEqual([])
  })

  it('has nothing left to do when someone else already opened the secrets', async () => {
    await open(() => change((db) => setDelivery(db, [])))
    await vi.waitFor(() => expect(text()).toContain('Machine policy saved'))

    expect(policyUpdates).toEqual([])
    expect(card().querySelector('[role="alert"]')).toBeNull()
  })

  it('asks for nothing more when the kinds themselves were refused', async () => {
    await open(() =>
      server.use(
        http.put('*/machine-authentication', () => HttpResponse.json({ Message: 'Not now.' }, { status: 400 })),
      ),
    )
    await vi.waitFor(() => expect(text()).toContain('The policy was not saved'))

    expect(policyUpdates).toEqual([])
    expect(stored()).toEqual({ kinds: ['ApiKey', 'Federated'], delivery: ['Federated'] })
    expect(card().querySelector('[role="alert"]')).toBeNull()
  })

  it.each([
    ['is lost', () => HttpResponse.error(), 'The API gave no answer; the policy may have been saved'],
    ['comes too late', () => delay('infinite'), 'The API did not answer in time; the change may have been saved'],
  ])('shows the stored kinds and what to check when the answer about the kinds %s', async (_, answer, title) => {
    await open(() => {
      limitWrites(200)
      server.use(
        http.put('*/machine-authentication', async () => {
          change((db) => {
            db.accessPoints[key]!.MachineAuthentication = {
              EnabledCredentialKinds: ['ApiKey'],
              CredentialKind: 'ApiKey',
            }
          })
          return (await answer()) as Response
        }),
      )
    })
    await vi.waitFor(() => expect(text()).toContain(title))

    expect(text()).not.toContain('The policy was not saved')
    expect(policyUpdates).toEqual([])
    const alert = clean(card().querySelector('[role="alert"]'))
    expect(alert).toContain('Check which machines get secrets')
    expect(alert).toContain('the setting "Only these machines get secrets" was not changed')
    // both cards show what is stored now
    await vi.waitFor(() =>
      expect(text()).toContain('Now no machine gets secrets: machines with an API key are left out.'),
    )
    expect(kindBox('Federated').getAttribute('aria-checked')).toBe('false')
  })

  it('shows the stored kinds also when the save was lost on its way and changed nothing', async () => {
    await open(() => server.use(http.put('*/machine-authentication', () => HttpResponse.error())))
    await vi.waitFor(() =>
      expect(text()).toContain('The API gave no answer; the policy may have been saved'),
    )

    expect(stored().kinds).toEqual(['ApiKey', 'Federated'])
    await vi.waitFor(() => expect(kindBox('Federated').getAttribute('aria-checked')).toBe('true'))
  })
})

describe('a save whose answer is lost', () => {
  it('leaves the picks of another project alone that is shown meanwhile', async () => {
    arrange(['ApiKey', 'Federated'], [])
    change((db) => {
      db.accessPoints['acme.shipping']!.MachineAuthentication = {
        EnabledCredentialKinds: ['ApiKey'],
        CredentialKind: 'ApiKey',
      }
    })
    await mountSettings({ ...accessMap, 'acme.shipping': 'Administrator' })
    let lose = () => {}
    const lost = new Promise<void>((resolve) => (lose = resolve))
    server.use(
      http.put('*/machine-authentication', async () => {
        await lost
        return HttpResponse.error()
      }),
    )
    await saveWithout('Federated')
    useContextStore().set({ org: 'acme', project: 'shipping' })
    await settle(10)
    expect(kindBox('Federated').getAttribute('aria-checked')).toBe('false')
    await click(kindBox('Federated'))

    lose()
    await vi.waitFor(() => expect(text()).toContain('The API gave no answer; the policy may have been saved'))
    await settle(10)
    expect(kindBox('Federated').getAttribute('aria-checked')).toBe('true')
  })

  it('keeps the form with its notice when the kinds can not be read again', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountSettings()
    await saveWithout('Federated')
    server.use(
      http.put('*/machine-authentication', () => HttpResponse.error()),
      http.get('*/machine-authentication', () => HttpResponse.error()),
    )
    await click(button('Open secrets to every machine'))

    await vi.waitFor(() => expect(button('Retry')).toBeDefined(), { timeout: 5000 })
    expect(clean(card())).toContain('Check which machines get secrets')
    expect(button('Save machine policy')).toBeDefined()
  })
})

describe('the secrets when the API is gone after a save', () => {
  it('keeps the card with its message next to the failed read', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountSettings()
    server.use(
      http.put('*/key-values/policy', () => HttpResponse.error()),
      http.get('*/key-values/policy', () => HttpResponse.error()),
    )
    const secrets = () => document.getElementById('secrets')!
    await click(secrets().querySelector<HTMLElement>('[role="checkbox"][aria-checked="true"]') ?? undefined)
    await click(button('Save secrets policy'))
    await click(button('Give them secrets'))

    await vi.waitFor(() => expect(button('Retry')).toBeDefined(), { timeout: 5000 })
    expect(clean(secrets().querySelector('[data-testid="secret-delivery"]'))).toContain('Only these machines get secrets')
    const alerts = [...secrets().querySelectorAll('[role="alert"]')].map((entry) => clean(entry)).join()
    expect(alerts).toContain('is not reachable')
  })
})

describe('without a question', () => {
  it('saves the kinds when the setting is not concerned', async () => {
    arrange(['ApiKey', 'Federated'], [])
    await mountSettings()
    await saveWithout('Federated')
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))

    expect(dialog()).toBeNull()
    expect(policyUpdates).toEqual([])
  })

  it('does not ask about a box that had no kind before', async () => {
    arrange(['ApiKey', 'Federated'], ['Certificate'])
    await mountSettings()
    await saveWithout('Federated')
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))

    expect(dialog()).toBeNull()
    expect(stored().delivery).toEqual(['Certificate'])
  })

  it('does not guess when the policy can not be read: it saves the kinds and says what to check', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountSettings()
    server.use(http.get('*/key-values/policy', () => HttpResponse.json({ Message: 'Down.' }, { status: 503 })))
    await saveWithout('Federated')
    await vi.waitFor(() => expect(text()).toContain('Check which machines get secrets'))

    expect(dialog()).toBeNull()
    expect(kindUpdates).toHaveLength(1)
    expect(policyUpdates).toEqual([])
    expect(stored().delivery).toEqual(['Federated'])
  })

  it('warns about nothing when the policy can not be read and no box loses a kind the page knew', async () => {
    arrange(['ApiKey', 'Federated'], ['Federated'])
    await mountSettings()
    server.use(http.get('*/key-values/policy', () => HttpResponse.json({ Message: 'Down.' }, { status: 503 }), { once: true }))
    // the box of certificates has no kind, before and after this save
    await click(kindBox('ClientCredentials'))
    await click(button('Save machine policy'))
    await vi.waitFor(() => expect(text()).toContain('Machine policy saved'))

    expect(requests[0]).toBe('GET policy')
    expect(kindUpdates).toHaveLength(1)
    expect(card().querySelector('[role="alert"]')).toBeNull()
  })

  it('has no notice about the secrets when the answer about the kinds is lost and nothing was asked', async () => {
    arrange(['ApiKey', 'Federated'], [])
    await mountSettings()
    server.use(http.put('*/machine-authentication', () => HttpResponse.error()))
    await saveWithout('Federated')
    await vi.waitFor(() => expect(text()).toContain('The API gave no answer; the policy may have been saved'))

    expect(card().querySelector('[role="alert"]')).toBeNull()
  })

  it('understands an API from before the setting by its old member', async () => {
    arrange(['ApiKey', 'Certificate'], ['Certificate'])
    server.use(
      http.get('*/key-values/policy', () =>
        HttpResponse.json({ AllowedProtections: ['Public', 'Standard'], RequireMtlsForSecretDelivery: true, Version: 3 }),
      ),
    )
    await mountSettings()
    await saveWithout('Certificate')

    expect(clean(dialog())).toContain('No kind for machines with a certificate is left')
  })
})

describe('a project whose kinds the deployment turned off', () => {
  it('says that no machine gets in, and never saves a kind that nobody picked', async () => {
    arrange(['Certificate'], ['Certificate'], ['Certificate', 'CertificateAndApiKey'])
    await mountSettings()

    expect(clean(card())).toContain('No credential kind is enabled')
    expect(clean(card())).toContain('No machine can be created in this project or sign in to it with any kind')
    expect(isTicked('ApiKey')).toBe(false)
    expect(clean(card())).toContain('Enable at least one kind that this deployment offers.')
    expect(button('Save machine policy')!.disabled).toBe(true)
    expect(text()).toContain('Now no machine gets secrets: the project enables no credential kind for its machines.')

    // the first picked kind becomes the default; the closed secrets need no question
    await click(kindBox('Federated'))
    await click(button('Save machine policy'))
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))
    // the kind that the project keeps goes along, so no save loses it (424-458)
    expect(kindUpdates[0]).toMatchObject({
      EnabledCredentialKinds: ['Federated'],
      TurnedOffCredentialKinds: ['Certificate'],
      CredentialKind: 'Federated',
    })
    expect(stored().kinds).toEqual(['Certificate', 'Federated'])
    expect(dialog()).toBeNull()
  })

  it('keeps such a kind ticked and out of reach, and the save keeps it with its certificate lifetime', async () => {
    arrange(['ApiKey', 'Certificate'], [], ['Certificate'])
    change((db) => (db.accessPoints[key]!.MachineAuthentication!.CertificateLifetimeDays = 90))
    await mountSettings()

    expect(isTicked('Certificate')).toBe(true)
    expect(kindBox('Certificate').disabled).toBe(true)
    expect(note('Certificate')).toBe(
      "This deployment turned it off, so its machines don't work now. The project keeps it, and they work again once it is offered again.",
    )
    // it is off for the deployment, so the project can't have it
    expect(kindBox('CertificateAndApiKey').disabled).toBe(false)
    expect(clean(card())).not.toContain('No credential kind is enabled')

    await click(kindBox('Certificate'))
    await click(kindBox('Federated'))
    await click(button('Save machine policy'))
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))
    expect(kindUpdates[0]).toEqual({
      EnabledCredentialKinds: ['ApiKey', 'Federated'],
      TurnedOffCredentialKinds: ['Certificate'],
      CredentialKind: 'ApiKey',
      CertificateLifetimeDays: 90,
    })
    await settle(8)
    expect(isTicked('Certificate')).toBe(true)
    expect(isTicked('Federated')).toBe(true)
  })

  it('asks about the secrets when the last kind goes that still works', async () => {
    // Certificate is kept, but no machine of it gets in, so nobody else is left to get the secrets
    arrange(['ApiKey', 'Certificate', 'CertificateAndApiKey'], ['Certificate'], ['Certificate'])
    await mountSettings()
    await saveWithout('CertificateAndApiKey')

    expect(clean(dialog())).toContain('No kind for machines with a certificate is left')
  })

  it('counts a kind that is offered again since the page read it, because the save keeps it', async () => {
    arrange(['ApiKey', 'Certificate', 'Federated'], ['Certificate', 'Federated'], ['Federated'])
    await mountSettings()
    change((db) => (db.turnedOffCredentialKinds = []))
    await saveWithout('Certificate')

    const question = clean(dialog())
    expect(question).toContain('No kind for machines with a certificate is left')
    expect(question).toContain('only federated machines get secrets; machines with an API key do not.')
    await click(button('Keep it ticked'))
    await vi.waitFor(() =>
      expect(text()).toContain('Only federated machines get secrets; machines with an API key do not.'),
    )
    expect(stored()).toEqual({ kinds: ['ApiKey', 'Federated'], delivery: ['Certificate', 'Federated'] })
  })

  it('asks nothing about the box of such a kind, and asks when the kinds can not be read again', async () => {
    arrange(['ApiKey', 'Certificate', 'Federated'], ['Federated'], ['Federated'])
    await mountSettings()
    change((db) => (db.turnedOffCredentialKinds = []))
    server.use(http.get('*/machine-authentication', () => HttpResponse.error(), { once: true }))
    await saveWithout('Certificate')
    expect(clean(dialog())).toContain('No kind for federated machines is left')
    await click(button('Cancel'))

    await click(button('Save machine policy'))
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))
    expect(dialog()).toBeNull()
    expect(stored()).toEqual({ kinds: ['ApiKey', 'Federated'], delivery: ['Federated'] })
  })

  it('does not bring back such a kind that somebody took out since the page read it, nor count it', async () => {
    arrange(['ApiKey', 'Certificate', 'Federated'], ['Certificate', 'Federated'], ['Federated'])
    await mountSettings()
    change((db) => {
      db.turnedOffCredentialKinds = []
      db.accessPoints[key]!.MachineAuthentication!.EnabledCredentialKinds = ['ApiKey', 'Certificate']
    })
    await saveWithout('Certificate')

    expect(clean(dialog())).not.toContain('only federated machines get secrets')
    await click(button('Keep it ticked'))
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))
    expect(stored().kinds).toEqual(['ApiKey'])
  })
})

describe('the kinds by the deployment and the plan of the organization (424-458)', () => {
  const plan = (value: MockPlan) => change((db) => (db.plans = { acme: value }))
  const today = () => new Date().toISOString()
  /** The last day of the machines of a feature that the organization never had. */
  const lastDay = (introducedAt: string) => formatDate(new Date(Date.parse(introducedAt) + 60 * 86_400_000))
  const notIncluded = "The plan of the organization doesn't include it."

  it('can not be enabled without the plan or the deployment, and says why', async () => {
    arrange(['ApiKey', 'Federated'], [], ['ClientCredentials'])
    plan({ Plan: 'CommercialStarter', IntroducedAt: today() })
    await mountSettings()

    for (const kind of ['Certificate', 'CertificateAndApiKey'] as const) {
      expect(kindBox(kind).disabled).toBe(true)
      expect(isTicked(kind)).toBe(false)
      expect(note(kind)).toBe(notIncluded)
    }
    expect(kindBox('ClientCredentials').disabled).toBe(true)
    expect(note('ClientCredentials')).toBe("This deployment doesn't offer it.")
    for (const kind of ['ApiKey', 'Federated'] as const) {
      expect(kindBox(kind).disabled).toBe(false)
      expect(note(kind)).toBeUndefined()
    }
  })

  it('leave the project once turned off, and say until when their machines work', async () => {
    arrange(['ApiKey', 'Federated'], [])
    const introducedAt = today()
    plan({ IntroducedAt: introducedAt })
    await mountSettings()

    expect(isTicked('Federated')).toBe(true)
    expect(kindBox('Federated').disabled).toBe(false)
    expect(note('Federated')).toBe(
      `${notIncluded} Existing machines work until ${lastDay(introducedAt)}. If you turn it off and save, you can't turn it on again.`,
    )

    // until the save it can be ticked again
    await click(kindBox('Federated'))
    expect(kindBox('Federated').disabled).toBe(false)
    await click(kindBox('Federated'))
    expect(isTicked('Federated')).toBe(true)

    await saveWithout('Federated')
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))
    await settle(8)
    expect(isTicked('Federated')).toBe(false)
    expect(kindBox('Federated').disabled).toBe(true)
    expect(note('Federated')).toBe(notIncluded)
  })

  it('say that their machines stopped once the day has passed', async () => {
    arrange(['ApiKey', 'Federated'], [])
    const introducedAt = '2025-01-01T12:00:00Z'
    plan({ IntroducedAt: introducedAt })
    await mountSettings()

    expect(note('Federated')).toContain(`Existing machines stopped working on ${lastDay(introducedAt)}.`)
  })

  it('are saved again with another change, also without the plan', async () => {
    arrange(['ApiKey', 'Certificate', 'Federated'], [])
    plan({ IntroducedAt: today() })
    await mountSettings()
    await click(kindBox('ClientCredentials'))
    await click(button('Save machine policy'))
    await vi.waitFor(() => expect(text()).toContain('Machine policy saved'))

    expect(stored().kinds).toEqual(['ApiKey', 'Certificate', 'ClientCredentials', 'Federated'])
  })

  it('make a kind the default that a new machine can have', async () => {
    arrange(['ApiKey', 'Certificate', 'Federated'], [])
    plan({ Plan: 'CommercialStarter', IntroducedAt: today() })
    await mountSettings()
    await click(kindBox('ApiKey'))
    await click(button('Save machine policy'))
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))

    expect(kindUpdates[0]).toMatchObject({
      EnabledCredentialKinds: ['Certificate', 'Federated'],
      CredentialKind: 'Federated',
    })
  })

  it('keep the saved default pickable after it was ticked again', async () => {
    arrange(['Federated', 'ApiKey', 'Certificate'], [])
    plan({ IntroducedAt: today() })
    const view = await mountSettings()
    const select = () =>
      view.host
        .findAllComponents({ name: 'Select' })
        .find((entry) => (entry.props('items') as { value?: string }[]).some((item) => item.value === 'ApiKey'))!
    const disabled = () =>
      (select().props('items') as { value: string; disabled?: boolean }[]).filter((item) => item.disabled).map((item) => item.value)
    expect(select().props('modelValue')).toBe('Federated')

    await click(kindBox('Federated'))
    expect(select().props('modelValue')).toBe('ApiKey')
    await click(kindBox('Federated'))
    // the plan has neither: only the saved default can be the default again
    expect(disabled()).toEqual(['Certificate'])

    select().vm.$emit('update:modelValue', 'Federated')
    await settle(4)
    await click(button('Save machine policy'))
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))
    expect(kindUpdates[0]).toMatchObject({ CredentialKind: 'Federated' })
  })

  it('show what changed when the API refuses one that could be enabled before', async () => {
    arrange(['ApiKey'], [])
    await mountSettings()
    expect(kindBox('Federated').disabled).toBe(false)
    await click(kindBox('Federated'))
    plan({ IntroducedAt: today() })
    await click(button('Save machine policy'))

    await vi.waitFor(() => expect(text()).toContain('The policy was not saved'))
    expect(text()).toContain("The plan of the organization 'acme' doesn't include federated machines")
    await vi.waitFor(() => expect(note('Federated')).toBe(notIncluded))
    // the pick stays, and can be taken back
    expect(isTicked('Federated')).toBe(true)
    await click(kindBox('Federated'))
    expect(kindBox('Federated').disabled).toBe(true)
  })

  it.each([
    ['is not there', () => HttpResponse.json({ Message: 'No.' }, { status: 404 })],
    ['fails', () => HttpResponse.json({ Message: 'Down.' }, { status: 500 })],
    [
      'names a state that this build does not know',
      () =>
        HttpResponse.json({
          Organization: 'acme',
          MachineCredentialKinds: [{ Name: 'Federated', State: 'Paused', IsAddOn: false }],
        }),
    ],
  ])('are as free as before when the answer about the features %s', async (_, answer) => {
    arrange(['ApiKey'], [])
    server.use(http.get('*/features', answer))
    await mountSettings()

    for (const kind of ['ApiKey', 'Certificate', 'CertificateAndApiKey', 'ClientCredentials', 'Federated'] as const) {
      expect(kindBox(kind).disabled).toBe(false)
      expect(note(kind)).toBeUndefined()
    }
  })
})

describe('a deployment that leaves out what it does not offer (424-607)', () => {
  const certificates: MachineCredentialKind[] = ['Certificate', 'CertificateAndApiKey']
  /** The hosted platform: three of the five kinds are turned off. */
  const hosted: MachineCredentialKind[] = [...certificates, 'ClientCredentials']
  const notOffered = "This deployment doesn't offer it."
  const shownKinds = () =>
    [...card().querySelectorAll('label')]
      .map((entry) => entry.textContent?.trim() ?? '')
      .filter((name) => ['ApiKey', 'Certificate', 'CertificateAndApiKey', 'ClientCredentials', 'Federated'].includes(name))
  const secrets = () => document.getElementById('secrets')!
  const levels = () =>
    [...secrets().querySelectorAll('[aria-label^="Allow "]')].map((entry) => entry.getAttribute('aria-label')!.slice(6))
  const heading = (name: string) =>
    [...document.querySelectorAll('h2, h3')].some((entry) => clean(entry).startsWith(name))

  it.each([true, undefined])('shows everything with the reason while the setting is %s', async (show) => {
    setShowNotOffered(show)
    arrange(['ApiKey', 'Federated'], [], hosted)
    change((db) => {
      db.turnedOffProtections = ['Byok', 'Hyok']
      policyOf(db, key).AllowedProtections = ['Public', 'Standard']
    })
    await mountSettings()

    expect(shownKinds()).toHaveLength(5)
    expect(note('ClientCredentials')).toBe(notOffered)
    expect(heading('Certificate authority')).toBe(true)
    expect(text()).toContain('Machines with a certificate')
    expect(levels()).toEqual(expect.arrayContaining(['BYOK', 'HYOK']))
    expect(heading('Bring your own key')).toBe(true)
    expect(heading('Recipients (HYOK)')).toBe(true)
  })

  it('shows only what it offers, without the settings that belong to the rest', async () => {
    setShowNotOffered(false)
    arrange(['ApiKey', 'Federated'], [], hosted)
    change((db) => {
      db.turnedOffProtections = ['Hsm', 'Byok', 'Hyok']
      const policy = policyOf(db, key)
      Object.assign(policy, { AllowedProtections: ['Public', 'Standard'], Hsm: undefined, Byok: undefined, Recipients: [] })
    })
    await mountSettings()

    expect(shownKinds()).toEqual(['ApiKey', 'Federated'])
    expect(levels()).not.toEqual(expect.arrayContaining(['HSM']))
    expect(levels()).not.toEqual(expect.arrayContaining(['BYOK']))
    expect(levels()).not.toEqual(expect.arrayContaining(['HYOK']))
    for (const name of ['Certificate authority', 'Bring your own key', 'Recipients (HYOK)']) {
      expect(heading(name)).toBe(false)
    }
    expect(text()).not.toContain('Machines with a certificate')
    expect(text()).toContain('Federated machines')
    expect(text()).not.toContain(notOffered)

    // and still saves what it shows
    await saveWithout('Federated')
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))
    expect(kindUpdates[0]!.EnabledCredentialKinds).toEqual(['ApiKey'])
  })

  it('shows what it offers again, without a change of the setting', async () => {
    setShowNotOffered(false)
    arrange(['ApiKey'], [], ['Certificate', 'CertificateAndApiKey', 'Federated'])
    const view = await mountSettings()
    expect(shownKinds()).toEqual(['ApiKey', 'ClientCredentials'])
    expect(document.querySelector('[data-testid="secret-delivery"]')).toBeNull()

    change((db) => (db.turnedOffCredentialKinds = []))
    await view.queryClient.invalidateQueries()
    await vi.waitFor(() => expect(shownKinds()).toHaveLength(5))
    expect(heading('Certificate authority')).toBe(true)
    await vi.waitFor(() => expect(text()).toContain('Machines with a certificate'))
  })

  it.each(certificates)('keeps the certificate authority while it offers %s', async (kind) => {
    setShowNotOffered(false)
    arrange(['ApiKey'], [], hosted.filter((entry) => entry !== kind))
    await mountSettings()

    expect(shownKinds()).toContain(kind)
    expect(heading('Certificate authority')).toBe(true)
  })

  it('keeps what the project uses, with its warning', async () => {
    setShowNotOffered(false)
    arrange(['ApiKey', 'Certificate'], ['Certificate'], [...certificates, 'Federated'])
    change((db) => {
      db.turnedOffProtections = ['Hsm', 'Byok', 'Hyok']
      // billing allows HSM and HYOK, and has an HSM key and a recipient
      policyOf(db, key).AllowedProtections = ['Public', 'Standard', 'Hsm', 'Hyok']
    })
    await mountSettings()

    expect(shownKinds()).toEqual(['ApiKey', 'Certificate', 'ClientCredentials'])
    expect(isTicked('Certificate')).toBe(true)
    expect(note('Certificate')).toContain("This deployment turned it off, so its machines don't work now.")
    expect(heading('Certificate authority')).toBe(true)
    // the ticked box of the secrets stays, the other one goes
    expect(text()).toContain('Machines with a certificate')
    expect(secrets().textContent).not.toContain('Federated machines')
    expect(levels()).toEqual(expect.arrayContaining(['HSM', 'HYOK']))
    expect(levels()).not.toContain('BYOK')
    expect(heading('Bring your own key')).toBe(false)
    expect(heading('Recipients (HYOK)')).toBe(true)
  })

  it('keeps a kind that was unticked until that is saved', async () => {
    setShowNotOffered(false)
    // an API from before TurnedOffCredentialKinds names a kind it turned off with the enabled ones
    arrange(['ApiKey', 'Federated'], [])
    server.use(
      http.get('*/features', () =>
        HttpResponse.json({
          Organization: 'acme',
          MachineCredentialKinds: [{ Name: 'Federated', State: 'NotOffered', IsAddOn: false }],
          SecretProtections: [],
        }),
      ),
    )
    await mountSettings()
    await click(kindBox('Federated'))
    expect(isTicked('Federated')).toBe(false)
    expect(shownKinds()).toContain('Federated')

    await saveWithout()
    await vi.waitFor(() => expect(kindUpdates).toHaveLength(1))
    await vi.waitFor(() => expect(shownKinds()).not.toContain('Federated'))
  })

  it('keeps what the plan of the organization does not include', async () => {
    setShowNotOffered(false)
    arrange(['ApiKey'], [], ['ClientCredentials'])
    change((db) => {
      db.plans = { acme: { Plan: 'CommercialStarter', IntroducedAt: new Date().toISOString() } }
      policyOf(db, key).AllowedProtections = ['Public', 'Standard']
    })
    await mountSettings()

    expect(shownKinds()).toEqual(['ApiKey', 'Certificate', 'CertificateAndApiKey', 'Federated'])
    expect(note('Certificate')).toBe("The plan of the organization doesn't include it.")
    expect(levels()).toEqual(expect.arrayContaining(['HSM', 'BYOK', 'HYOK']))
    expect(heading('Certificate authority')).toBe(true)
  })

  it('shows nothing that it takes away again while the features load', async () => {
    setShowNotOffered(false)
    arrange(['ApiKey', 'Federated'], [], hosted)
    let answer = () => {}
    const asked = new Promise<void>((resolve) => (answer = resolve))
    server.use(
      http.get('*/features', async () => {
        await asked
        // the handler of the mock answers
        return undefined
      }),
    )
    await mountSettings()
    expect(shownKinds()).toEqual([])
    expect(levels()).toEqual([])
    expect(heading('Certificate authority')).toBe(false)
    expect(text()).not.toContain('Machines with a certificate')

    answer()
    await vi.waitFor(() => expect(shownKinds()).toEqual(['ApiKey', 'Federated']))
    await vi.waitFor(() => expect(levels().length).toBeGreaterThan(0))
    expect(heading('Certificate authority')).toBe(false)
  })

  it.each([404, 500])('shows everything when the features answer %i', async (status) => {
    setShowNotOffered(false)
    arrange(['ApiKey', 'Federated'], [], hosted)
    let asked = 0
    server.use(
      http.get('*/features', () => {
        asked++
        return HttpResponse.json({ Message: 'No.' }, { status })
      }),
    )
    await mountSettings()

    expect(shownKinds()).toHaveLength(5)
    expect(heading('Certificate authority')).toBe(true)
    expect(text()).toContain('Machines with a certificate')
    // the cards ask again when they appear, and the page doesn't take them away for that
    await settle(10)
    expect(asked).toBeLessThan(5)
  })

  it('shows nothing that it takes away again after another page failed to read the features and the kinds', async () => {
    setShowNotOffered(false)
    arrange(['ApiKey', 'Federated'], [], hosted)
    let down = true
    const answer = async () => {
      if (down) {
        return HttpResponse.json({ Message: 'Down.' }, { status: 500 })
      }
      await delay(50)
      return undefined
    }
    server.use(http.get('*/features', answer), http.get('*/machine-authentication', answer))
    const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
    await expect(
      queryClient.fetchQuery({
        queryKey: getGetOrganizationFeaturesQueryKey(key),
        queryFn: () => getOrganizationFeatures(key),
      }),
    ).rejects.toThrow('Down.')
    await expect(
      queryClient.fetchQuery({
        queryKey: getGetMachineAuthenticationQueryKey(key),
        queryFn: () => getMachineAuthentication(key),
      }),
    ).rejects.toThrow('Down.')

    down = false
    const seen = new Set<boolean>()
    const watcher = new MutationObserver(() => seen.add(heading('Certificate authority')))
    watcher.observe(document.body, { childList: true, subtree: true })
    await mountSettings(accessMap, '', queryClient)
    await vi.waitFor(() => expect(shownKinds()).toEqual(['ApiKey', 'Federated']))
    watcher.disconnect()
    expect([...seen]).toEqual([false])
  })

  // Only an Administrator has the card with the kinds; for a Contributor they decide about the certificate authority.
  it.each([
    [true, 'Contributor', ['secrets']],
    [false, 'Contributor', []],
    [true, 'Owner', []],
  ])('with the setting %s, a %s whose kinds do not load scrolls to %j', async (show, role, expected) => {
    setShowNotOffered(show)
    arrange(['ApiKey'], [], hosted)
    let answer = () => {}
    const asked = new Promise<void>((resolve) => (answer = resolve))
    server.use(
      http.get('*/machine-authentication', async () => {
        await asked
        return undefined
      }),
    )
    const scrolls: string[] = []
    const original = HTMLElement.prototype.scrollIntoView
    HTMLElement.prototype.scrollIntoView = function (this: HTMLElement) {
      scrolls.push(this.id)
    }
    try {
      await mountSettings({ ...accessMap, [key]: role }, '#secrets')
      await settle(20)
      expect(scrolls).toEqual(expected)

      answer()
      await vi.waitFor(() => expect(scrolls).toEqual(['secrets']))
    } finally {
      HTMLElement.prototype.scrollIntoView = original
    }
  })

  it.each([
    ['Contributor', true],
    // may not read the kinds of the project, so the features decide alone
    ['Reader', false],
  ])('shows a %s the certificate authority of a project that has a certificate kind: %s', async (role, shown) => {
    setShowNotOffered(false)
    arrange(['ApiKey', 'Certificate'], [], hosted)
    await mountSettings({ ...accessMap, [key]: role })
    expect(heading('Certificate authority')).toBe(shown)
  })

  it('shows the certificate authority when the kinds of the project can not be read', async () => {
    setShowNotOffered(false)
    arrange(['ApiKey'], [], hosted)
    server.use(http.get('*/machine-authentication', () => HttpResponse.json({ Message: 'Down.' }, { status: 500 })))
    await mountSettings()
    await vi.waitFor(() => expect(heading('Certificate authority')).toBe(true))
  })
})
