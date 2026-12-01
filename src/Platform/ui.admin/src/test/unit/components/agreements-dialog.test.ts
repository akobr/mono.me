import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { getAccount, type CurrentAgreements } from '@42for.net/2splatform.sdk'
import type { AuthService } from '@/boot/auth'
import { setBootState } from '@/boot/state'
import AgreementsDialog from '@/components/shell/AgreementsDialog.vue'
import DefaultLayout from '@/layouts/DefaultLayout.vue'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, mockUser, resetDb, saveDb, type MockDb } from '@/mock/db'
import { useSessionStore } from '@/stores/session'
import { mountScreen, settle } from '../../helpers'

// The one-time question of the agreements (424-279): open while the account has not accepted the current versions, with
// both documents, their links and versions; it can't be dismissed, accepts the versions it shows, and shows agreements
// that changed again. It asks in the account's capacity (424-357): a private person the CLA, with the Privacy Policy as
// a link only.

const server = setupServer(...mockHandlers)
/** Every request of a test, as "METHOD /path" below /api/v1. */
const requests: string[] = []
const mounted: { host: { unmount: () => void } }[] = []
let auth: AuthService

beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  server.events.on('request:start', ({ request }) => {
    requests.push(`${request.method} ${new URL(request.url).pathname.replace(/^\/api\/v1/, '')}`)
  })
})
beforeEach(() => {
  requests.length = 0
  auth = {
    kind: 'mock',
    getUser: () => mockUser,
    getAccessToken: async () => 'token',
    signIn: vi.fn(async () => {}),
    signOut: vi.fn(async () => {}),
    consumeReturnTo: () => undefined,
    getAuthTime: async () => Date.now(),
    getStepUpReturn: () => undefined,
  }
  setBootState({ status: 'ready', auth })
  resetDb('default')
})
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  server.resetHandlers()
  document.body.innerHTML = ''
})
afterAll(() => server.close())

const agreementsUrl = '*/api/v1/access/agreements'
const acceptUrl = '*/api/v1/access/account/agreements'

/** Changes the data of the default dataset. */
function change(edit: (db: MockDb) => void) {
  const db = loadDb()
  edit(db)
  saveDb(db)
}

/** The account of the default dataset signed up as a private person, who accepted CLA 0.1. */
const asConsumer = () =>
  change((db) => {
    db.account!.Agreements = [
      {
        CustomerLicenseVersion: '0.1',
        AcceptedAt: '2026-11-01T10:00:00Z',
        Path: 'Organization',
        SignedUpAs: 'Consumer',
        AgeConfirmed: true,
      },
    ]
    db.account!.SignedUpAs = 'Consumer'
  })

/** New versions of the agreements, with the same links. */
const publish = (customerLicense: string, dataProcessing: string, extra: Partial<CurrentAgreements> = {}) =>
  change((db) => {
    db.agreements = {
      CustomerLicense: { ...db.agreements!.CustomerLicense, Version: customerLicense },
      DataProcessing: { ...db.agreements!.DataProcessing, Version: dataProcessing },
      ...extra,
    }
  })

/** The session as the guard leaves it (the account and the agreements), with the dialog mounted. */
async function mountDialog(component: typeof AgreementsDialog | typeof DefaultLayout = AgreementsDialog) {
  const session = useSessionStore()
  session.setAccount(await getAccount())
  await session.loadAgreements()
  requests.length = 0
  const view = await mountScreen(component, {}, { path: '/orgs', account: session.account })
  mounted.push(view)
  await settle()
  return session
}

const text = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
const dialogs = () => [...document.body.querySelectorAll<HTMLElement>('[role="dialog"]')]
const dialog = () => dialogs()[0]
/** The accessible name of the dialog: its title. */
const nameOf = (element: HTMLElement | undefined) =>
  text(document.getElementById(element?.getAttribute('aria-labelledby') ?? ''))
const button = (label: string) =>
  [...(dialog()?.querySelectorAll('button') ?? [])].find((candidate) => text(candidate) === label)
const links = () =>
  [...(dialog()?.querySelectorAll('a') ?? [])].map((anchor) => [
    text(anchor),
    anchor.getAttribute('href'),
    anchor.getAttribute('target'),
    anchor.getAttribute('rel'),
  ])
/** Each document: its link and its version, apart. */
const items = () => [...(dialog()?.querySelectorAll('li') ?? [])].map((item) => [...item.children].map(text).join(' '))
/** The alerts of the dialog, each as the texts of its title and description. */
const alerts = () =>
  [...(dialog()?.querySelectorAll('[role="alert"]') ?? [])].map((alert) =>
    [...alert.querySelectorAll('*')]
      .filter((element) => element.children.length === 0)
      .map(text)
      .filter(Boolean)
      .join(' '),
  )
const eventually = (assertion: () => void) => vi.waitFor(assertion, { timeout: 5_000 })

async function click(element: HTMLElement | undefined) {
  expect(element).toBeTruthy()
  element!.click()
  await settle()
}

describe('the agreements dialog', () => {
  it('asks an account that accepted nothing, with both documents, their links and versions', async () => {
    change((db) => (db.account!.Agreements = []))
    await mountDialog()

    expect(dialogs()).toHaveLength(1)
    expect(nameOf(dialog())).toBe('Accept the agreements')
    expect(text(dialog())).toContain('Before you continue, read and accept the agreements of the 2S Platform.')
    expect(links()).toEqual([
      ['Customer License Agreement', 'https://42for.software/legal/customer-license-agreement', '_blank', 'noopener'],
      ['Data Processing Agreement', 'https://42for.software/legal/data-processing-agreement', '_blank', 'noopener'],
    ])
    expect(items()).toEqual(['Customer License Agreement Version 0.1', 'Data Processing Agreement Version 0.1'])
    expect(button('Accept and continue')).toBeTruthy()
    expect(button('Sign out')).toBeTruthy()
  })

  it('cannot be dismissed: no Close, and Escape leaves it open', async () => {
    change((db) => (db.account!.Agreements = []))
    await mountDialog()

    expect(button('Close')).toBeUndefined()
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }))
    dialog()?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }))
    await settle()

    expect(dialogs()).toHaveLength(1)
    expect(useSessionStore().agreementsDue).toBe(true)
  })

  it('tells an account that accepted earlier versions that they changed, and from when a version applies', async () => {
    publish('0.2', '0.1', {})
    change((db) => {
      db.agreements!.CustomerLicense.EffectiveFrom = '2999-01-15'
      db.agreements!.DataProcessing.EffectiveFrom = '2020-01-01'
    })
    await mountDialog()

    expect(nameOf(dialog())).toBe('Our agreements changed')
    expect(text(dialog())).toContain(
      'New versions of the agreements apply to your account. Read them, then accept them to continue.',
    )
    // A date that has come needs no word.
    expect(items()).toEqual([
      'Customer License Agreement Version 0.2, applies from 2999-01-15',
      'Data Processing Agreement Version 0.1',
    ])
  })

  it('accepts the versions it shows, puts the account in the session and closes', async () => {
    publish('0.2', '0.2')
    const bodies: unknown[] = []
    server.use(
      http.post(acceptUrl, async ({ request }) => {
        bodies.push(await request.clone().json())
      }),
    )
    const session = await mountDialog()

    await click(button('Accept and continue'))

    await eventually(() => expect(dialogs()).toHaveLength(0))
    expect(requests).toEqual(['POST /access/account/agreements'])
    // In the account's capacity: a business.
    expect(bodies).toEqual([{ CustomerLicenseVersion: '0.2', DataProcessingVersion: '0.2', SignedUpAs: 'Business' }])
    expect(session.account?.Agreements).toEqual([
      expect.objectContaining({ CustomerLicenseVersion: '0.1', DataProcessingVersion: '0.1', Path: 'Organization' }),
      {
        CustomerLicenseVersion: '0.2',
        DataProcessingVersion: '0.2',
        AcceptedAt: expect.any(String),
        Path: 'SignIn',
        SignedUpAs: 'Business',
      },
    ])
    expect(session.agreementsDue).toBe(false)
  })

  it('accepts as a business for an account that accepted nothing, as an invited one', async () => {
    change((db) => {
      db.account!.Agreements = []
      delete db.account!.SignedUpAs
    })
    const bodies: unknown[] = []
    server.use(
      http.post(acceptUrl, async ({ request }) => {
        bodies.push(await request.clone().json())
      }),
    )
    const session = await mountDialog()
    expect(items()).toEqual(['Customer License Agreement Version 0.1', 'Data Processing Agreement Version 0.1'])

    await click(button('Accept and continue'))

    await eventually(() => expect(dialogs()).toHaveLength(0))
    expect(bodies).toEqual([{ CustomerLicenseVersion: '0.1', DataProcessingVersion: '0.1', SignedUpAs: 'Business' }])
    expect(session.account?.SignedUpAs).toBe('Business')
  })

  it('asks a private person for the CLA, with the Privacy Policy as a link only, and accepts it as one', async () => {
    asConsumer()
    publish('0.2', '0.1', { PrivacyPolicyUrl: 'https://42for.software/legal/privacy-policy' })
    const bodies: unknown[] = []
    server.use(
      http.post(acceptUrl, async ({ request }) => {
        bodies.push(await request.clone().json())
      }),
    )
    const session = await mountDialog()

    expect(nameOf(dialog())).toBe('Our agreements changed')
    expect(links()).toEqual([
      ['Customer License Agreement', 'https://42for.software/legal/customer-license-agreement', '_blank', 'noopener'],
      ['Privacy Policy', 'https://42for.software/legal/privacy-policy', '_blank', 'noopener'],
    ])
    // The Privacy Policy is read, not accepted: it has no version.
    expect(items()).toEqual(['Customer License Agreement Version 0.2', 'Privacy Policy'])
    expect(text(dialog())).not.toContain('Data Processing Agreement')

    await click(button('Accept and continue'))

    await eventually(() => expect(dialogs()).toHaveLength(0))
    expect(requests).toEqual(['POST /access/account/agreements'])
    expect(bodies).toEqual([{ CustomerLicenseVersion: '0.2', SignedUpAs: 'Consumer' }])
    expect(session.account?.Agreements?.at(-1)).toEqual({
      CustomerLicenseVersion: '0.2',
      AcceptedAt: expect.any(String),
      Path: 'SignIn',
      SignedUpAs: 'Consumer',
    })
    expect(session.account?.SignedUpAs).toBe('Consumer')
    expect(session.agreementsDue).toBe(false)
  })

  it('lists the CLA alone for a private person when the deployment names no privacy policy', async () => {
    asConsumer()
    publish('0.2', '0.1')
    await mountDialog()

    expect(items()).toEqual(['Customer License Agreement Version 0.2'])
  })

  it('asks again as a business when the private person switched to business meanwhile', async () => {
    asConsumer()
    publish('0.2', '0.1')
    const session = await mountDialog()
    // Another tab switched the account to business, with versions that are not the current ones any more.
    change((db) => {
      db.account!.Agreements!.push({
        CustomerLicenseVersion: '0.1',
        DataProcessingVersion: '0.1',
        AcceptedAt: '2026-11-15T10:00:00Z',
        Path: 'SwitchToBusiness',
        SignedUpAs: 'Business',
      })
      db.account!.SignedUpAs = 'Business'
    })

    await click(button('Accept and continue'))

    await eventually(() => expect(session.account?.SignedUpAs).toBe('Business'))
    await eventually(() =>
      expect(items()).toEqual(['Customer License Agreement Version 0.2', 'Data Processing Agreement Version 0.1']),
    )
    expect(requests).toEqual(['POST /access/account/agreements', 'GET /access/account'])
    expect(alerts()).toEqual([])
  })

  it('asks a private person nothing for a new DPA, which they do not accept', async () => {
    asConsumer()
    publish('0.1', '0.2')
    await mountDialog()

    expect(dialogs()).toHaveLength(0)
  })

  it('shows agreements that changed again while it was open, and accepts the new versions', async () => {
    publish('0.2', '0.2')
    const session = await mountDialog()
    publish('0.3', '0.2')

    await click(button('Accept and continue'))

    await eventually(() =>
      expect(alerts()).toEqual([
        'The agreements changed again while this question was open. Read the new versions, then accept them.',
      ]),
    )
    expect(requests).toEqual(['POST /access/account/agreements', 'GET /access/agreements'])
    expect(items()).toEqual(['Customer License Agreement Version 0.3', 'Data Processing Agreement Version 0.2'])
    expect(session.account?.Agreements).toHaveLength(1)

    await click(button('Accept and continue'))

    await eventually(() => expect(dialogs()).toHaveLength(0))
    expect(session.account?.Agreements?.at(-1)).toMatchObject({
      CustomerLicenseVersion: '0.3',
      DataProcessingVersion: '0.2',
      Path: 'SignIn',
    })
  })

  it('takes its title when it opens, so an acceptance does not change it while it closes', async () => {
    change((db) => (db.account!.Agreements = []))
    const session = await mountDialog()

    // The account gets an entry while the question is open (here of other versions, so it stays open to be seen): the
    // title still says what the question asked, as it does while it closes after an acceptance.
    session.setAccount({
      ...session.account!,
      Agreements: [
        {
          CustomerLicenseVersion: '0.0',
          DataProcessingVersion: '0.0',
          AcceptedAt: '2026-12-01T00:00:00Z',
          Path: 'SignIn',
          SignedUpAs: 'Business',
        },
      ],
    })
    await settle()

    expect(dialogs()).toHaveLength(1)
    expect(nameOf(dialog())).toBe('Accept the agreements')
  })

  it('stays open with the versions it shows when the reload after a change fails, and says why', async () => {
    publish('0.2', '0.2')
    const session = await mountDialog()
    publish('0.3', '0.2')
    server.use(http.get(agreementsUrl, () => HttpResponse.json({ Message: 'The API is down.' }, { status: 503 })))

    await click(button('Accept and continue'))

    await eventually(() => expect(alerts()).toEqual(['Accepting the agreements failed The API is down.']))
    expect(dialogs()).toHaveLength(1)
    expect(items()).toEqual(['Customer License Agreement Version 0.2', 'Data Processing Agreement Version 0.2'])
    expect(session.agreementsDue).toBe(true)
  })

  it('shows any other failure in the dialog and stays open', async () => {
    change((db) => (db.account!.Agreements = []))
    server.use(http.post(acceptUrl, () => HttpResponse.json({ Message: 'The database is down.' }, { status: 500 })))
    await mountDialog()

    await click(button('Accept and continue'))

    await eventually(() => expect(alerts()).toEqual(['Accepting the agreements failed The database is down.']))
    expect(dialogs()).toHaveLength(1)
    expect(button('Accept and continue')?.disabled).toBe(false)
  })

  it('signs out', async () => {
    change((db) => (db.account!.Agreements = []))
    await mountDialog()

    await click(button('Sign out'))

    expect(auth.signOut).toHaveBeenCalledWith(`${location.origin}/login`)
    expect(requests).toEqual([])
    await eventually(() => expect(dialogs()).toHaveLength(0))
  })

  it('asks nothing of an account that accepted the current versions', async () => {
    await mountDialog()

    expect(dialogs()).toHaveLength(0)
  })

  it('asks nothing when the deployment asks for none, or when the agreements did not load', async () => {
    change((db) => {
      db.account!.Agreements = []
      db.agreements = null
    })
    await mountDialog()
    expect(useSessionStore().agreementsStatus).toBe('none')
    expect(dialogs()).toHaveLength(0)

    mounted.splice(0).forEach((view) => view.host.unmount())
    await useSessionStore().signOut()
    resetDb('default')
    change((db) => (db.account!.Agreements = []))
    server.use(http.get(agreementsUrl, () => HttpResponse.json({ Message: 'Down' }, { status: 503 })))
    await mountDialog()
    expect(useSessionStore().agreementsStatus).toBe('error')
    expect(dialogs()).toHaveLength(0)
  })

  it('opens over the shell of every page, which mounts it', async () => {
    change((db) => (db.account!.Agreements = []))
    await mountDialog(DefaultLayout)

    expect(dialogs().map(nameOf)).toEqual(['Accept the agreements'])
  })
})
