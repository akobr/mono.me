import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, type SetupContext } from 'vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { useToast } from '@nuxt/ui/composables'
import type { Account, AgreementAcceptance } from '@42for.net/2splatform.sdk'
import type { AuthService } from '@/boot/auth'
import { setBootState } from '@/boot/state'
import { mockAgreements } from '@/mock/agreements'
import AccountPage from '@/pages/account.vue'
import { useSessionStore } from '@/stores/session'
import { formatDateTime } from '@/utils/dates'
import { mountScreen, settle } from '../../helpers'

// The Agreements card of the Account page (424-279): every acceptance of the account, newest first, with the versions,
// the capacity, the time and how; a line when the deployment asks for agreements and the account accepted none. How the
// account signed up (424-357): a private person switches to business after a confirmation that names the DPA, a business
// account asks the operator to become a private person's.

// the navbar needs the dashboard shell
vi.mock('@/components/shell/AppNavbar.vue', async () => {
  const vue = await import('vue')
  return {
    default: {
      name: 'AppNavbar',
      props: ['title'],
      setup:
        (props: { title?: string }, { slots }: SetupContext) =>
        () =>
          vue.h('header', { 'data-navbar': props.title }, slots.right?.()),
    },
  }
})

const agreementsUrl = '*/api/v1/access/agreements'
const acceptUrl = '*/api/v1/access/account/agreements'
/** Runs in the context of an app: the toasts are global state of Nuxt UI. */
const inApp = <T>(run: () => T): T => createApp({}).runWithContext(run)
const server = setupServer(http.get(agreementsUrl, () => HttpResponse.json(mockAgreements())))
/** Every request of a test, as "METHOD /path" below /api/v1. */
const requests: string[] = []
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  server.events.on('request:start', ({ request }) => {
    requests.push(`${request.method} ${new URL(request.url).pathname.replace(/^\/api\/v1/, '')}`)
  })
})
afterEach(() => {
  server.resetHandlers()
  mounted.splice(0).forEach((view) => view.host.unmount())
  document.body.innerHTML = ''
  inApp(() => useToast().clear())
})
afterAll(() => server.close())

const mounted: { host: { unmount: () => void } }[] = []

beforeEach(() => {
  const auth: AuthService = {
    kind: 'mock',
    getUser: () => ({ id: 'user_1', email: 'ada@example.com', name: 'Ada' }),
    getAccessToken: async () => 'token',
    signIn: vi.fn(async () => {}),
    signOut: vi.fn(async () => {}),
    consumeReturnTo: () => undefined,
    getAuthTime: async () => Date.now(),
    getStepUpReturn: () => undefined,
  }
  setBootState({ status: 'ready', auth })
})

const acceptance = (version: string, path: string, at: string): AgreementAcceptance => ({
  CustomerLicenseVersion: version,
  DataProcessingVersion: '0.1',
  AcceptedAt: at,
  Path: path,
  SignedUpAs: 'Business',
})
/** The acceptance of a private person: the CLA only. */
const consumerAcceptance = (version: string, path: string, at: string): AgreementAcceptance => ({
  CustomerLicenseVersion: version,
  AcceptedAt: at,
  Path: path,
  SignedUpAs: 'Consumer',
  AgeConfirmed: true,
})

/** The page with the account's record, after the guard loaded the agreements; SignedUpAs as the API computes it. */
async function mountAccount(record: AgreementAcceptance[]) {
  requests.length = 0
  const session = useSessionStore()
  await session.loadAgreements()
  const account: Account = { Id: 'user_1', AccessMap: { acme: 'Owner' }, Agreements: record }
  if (record.length > 0) {
    account.SignedUpAs = record.at(-1)!.SignedUpAs
  }
  const view = await mountScreen(AccountPage, {}, { path: '/account', account })
  mounted.push(view)
  await settle()
  requests.length = 0
  return session
}

const text = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
/** The card of the heading, or undefined. */
const card = (heading: string) =>
  [...document.body.querySelectorAll('h2')]
    .find((candidate) => text(candidate) === heading)
    ?.closest('[data-slot="root"]')
/** Each line of the card: an acceptance as its two lines, or the text of a line without one. */
const items = () =>
  [...(card('Agreements')?.querySelectorAll('li') ?? [])].map((item) =>
    item.children.length > 0 ? [...item.children].map(text) : [text(item)],
  )
const time = (at: string) => formatDateTime(new Date(at))
/** The paragraphs of the card's header and footer: how the account signed up, and what it may change. */
const notes = () =>
  [...(card('Agreements')?.querySelectorAll('p') ?? [])].filter((p) => !p.closest('li')).map((p) => text(p))
const cardButton = (label: string) =>
  [...(card('Agreements')?.querySelectorAll('button') ?? [])].find((candidate) => text(candidate) === label)
const dialog = () => document.body.querySelector<HTMLElement>('[role="dialog"]')
const dialogButton = (label: string) =>
  [...(dialog()?.querySelectorAll('button') ?? [])].find((candidate) => text(candidate) === label)
/** The documents the confirmation lists: each link and its version, apart. */
const dialogItems = () =>
  [...(dialog()?.querySelectorAll('li') ?? [])].map((item) => [...item.children].map(text).join(' '))
const dialogLinks = () =>
  [...(dialog()?.querySelectorAll('a') ?? [])].map((anchor) => [
    text(anchor),
    anchor.getAttribute('href'),
    anchor.getAttribute('target'),
  ])
/** The alerts of the confirmation, each as the texts of its title and description. */
const dialogAlerts = () =>
  [...(dialog()?.querySelectorAll('[role="alert"]') ?? [])].map((alert) =>
    [...alert.querySelectorAll('*')]
      .filter((element) => element.children.length === 0)
      .map(text)
      .filter(Boolean)
      .join(' '),
  )
const toasts = () => inApp(() => useToast().toasts.value.map((toast) => toast.title))
const eventually = (assertion: () => void) => vi.waitFor(assertion, { timeout: 5_000 })

async function click(element: HTMLElement | undefined) {
  expect(element).toBeTruthy()
  element!.click()
  await settle()
}

/** The API answers the switch as it would: the account with the new acceptance; the bodies it got. */
function acceptSwitch(record: AgreementAcceptance[]) {
  const bodies: unknown[] = []
  server.use(
    http.post(acceptUrl, async ({ request }) => {
      bodies.push(await request.json())
      const switched: AgreementAcceptance = {
        CustomerLicenseVersion: '0.1',
        DataProcessingVersion: '0.1',
        AcceptedAt: '2026-12-01T12:00:00Z',
        Path: 'SwitchToBusiness',
        SignedUpAs: 'Business',
      }
      return HttpResponse.json<Account>({
        Id: 'user_1',
        AccessMap: { acme: 'Owner' },
        Agreements: [...record, switched],
        SignedUpAs: 'Business',
      })
    }),
  )
  return bodies
}

describe('the Agreements card of the Account page', () => {
  it('lists every acceptance, newest first, with the versions, the time and how', async () => {
    const first = '2026-10-01T09:00:00Z'
    const second = '2026-11-02T10:30:00Z'
    const third = '2026-12-01T08:15:00Z'
    await mountAccount([
      acceptance('0.1', 'Organization', first),
      acceptance('0.2', 'Exhibition', second),
      acceptance('0.3', 'SignIn', third),
    ])

    expect(items()).toEqual([
      [
        'Customer License Agreement 0.3 and Data Processing Agreement 0.1 as a business',
        `Accepted ${time(third)} when you signed in`,
      ],
      [
        'Customer License Agreement 0.2 and Data Processing Agreement 0.1 as a business',
        `Accepted ${time(second)} when you joined the exhibition`,
      ],
      [
        'Customer License Agreement 0.1 and Data Processing Agreement 0.1 as a business',
        `Accepted ${time(first)} when you created your organization`,
      ],
    ])
  })

  it('says how only for a path it knows', async () => {
    const at = '2026-12-01T08:15:00Z'
    await mountAccount([acceptance('0.1', 'Support', at)])

    expect(items()).toEqual([
      ['Customer License Agreement 0.1 and Data Processing Agreement 0.1 as a business', `Accepted ${time(at)}`],
    ])
  })

  it('says that an account accepted nothing yet when the deployment asks for agreements', async () => {
    await mountAccount([])

    expect(items()).toEqual([["You haven't accepted the agreements yet."]])
    // It signed up in no capacity, and has nothing to switch.
    expect(notes()).toEqual([])
    expect(cardButton('Switch to business')).toBeUndefined()
  })

  it('has no card when the deployment asks for none and the account accepted nothing', async () => {
    server.use(http.get(agreementsUrl, () => new HttpResponse(null, { status: 404 })))
    await mountAccount([])

    expect(card('Memberships')).toBeTruthy()
    expect(card('Agreements')).toBeUndefined()
  })

  it('keeps the record of an account when the deployment asks for none any more', async () => {
    server.use(http.get(agreementsUrl, () => new HttpResponse(null, { status: 404 })))
    const at = '2026-10-01T09:00:00Z'
    await mountAccount([acceptance('0.1', 'Organization', at)])

    expect(items()).toEqual([
      [
        'Customer License Agreement 0.1 and Data Processing Agreement 0.1 as a business',
        `Accepted ${time(at)} when you created your organization`,
      ],
    ])
  })
})

describe('how the account signed up', () => {
  const at = '2026-11-01T09:00:00Z'

  it('says that a business account signed up as a business, which only the operator changes', async () => {
    await mountAccount([acceptance('0.1', 'Organization', at)])

    expect(notes()).toEqual([
      'You signed up as a business.',
      'To change to a private person, ask the operator of the platform.',
    ])
    expect(cardButton('Switch to business')).toBeUndefined()
  })

  it('says that a private person signed up as one, for the account and each acceptance, and offers the switch', async () => {
    await mountAccount([consumerAcceptance('0.1', 'Organization', at)])

    expect(notes()).toEqual(['You signed up as a private person.'])
    expect(items()).toEqual([
      ['Customer License Agreement 0.1 as a private person', `Accepted ${time(at)} when you created your organization`],
    ])
    expect(cardButton('Switch to business')).toBeTruthy()
  })

  it('sends a business nowhere while the deployment asks for no agreements', async () => {
    server.use(http.get(agreementsUrl, () => new HttpResponse(null, { status: 404 })))
    await mountAccount([acceptance('0.1', 'Organization', at)])

    expect(notes()).toEqual(['You signed up as a business.'])
  })

  it('offers no switch while the deployment asks for no agreements', async () => {
    server.use(http.get(agreementsUrl, () => new HttpResponse(null, { status: 404 })))
    await mountAccount([consumerAcceptance('0.1', 'Organization', at)])

    expect(notes()).toEqual(['You signed up as a private person.'])
    expect(cardButton('Switch to business')).toBeUndefined()
  })
})

describe('Switch to business', () => {
  const at = '2026-11-01T09:00:00Z'

  it('confirms with the DPA, its version and link, then signs up as a business with both versions', async () => {
    const record = [consumerAcceptance('0.1', 'Organization', at)]
    const bodies = acceptSwitch(record)
    const session = await mountAccount(record)

    await click(cardButton('Switch to business'))

    await eventually(() => expect(dialog()).toBeTruthy())
    expect(text(dialog())).toContain(
      'A business customer accepts the Data Processing Agreement too. Read it, then sign up as a business.',
    )
    expect(dialogItems()).toEqual(['Customer License Agreement Version 0.1', 'Data Processing Agreement Version 0.1'])
    expect(dialogLinks()).toEqual([
      ['Customer License Agreement', 'https://42for.software/legal/customer-license-agreement', '_blank'],
      ['Data Processing Agreement', 'https://42for.software/legal/data-processing-agreement', '_blank'],
    ])
    expect(text(dialog())).toContain(
      'Only the operator of the platform can change a business account back to a private person.',
    )
    // Nothing is sent before the confirmation.
    expect(requests).toEqual([])

    await click(dialogButton('Sign up as a business'))

    await eventually(() => expect(dialog()).toBeNull())
    expect(requests).toEqual(['POST /access/account/agreements'])
    expect(bodies).toEqual([{ CustomerLicenseVersion: '0.1', DataProcessingVersion: '0.1', SignedUpAs: 'Business' }])
    expect(session.account?.SignedUpAs).toBe('Business')
    expect(toasts()).toContain('You signed up as a business.')
    // The card follows the account in the session.
    expect(notes()).toEqual([
      'You signed up as a business.',
      'To change to a private person, ask the operator of the platform.',
    ])
    expect(items()[0]).toEqual([
      'Customer License Agreement 0.1 and Data Processing Agreement 0.1 as a business',
      `Accepted ${time('2026-12-01T12:00:00Z')} when you switched to business`,
    ])
  })

  it('sends nothing when it is cancelled', async () => {
    acceptSwitch([])
    await mountAccount([consumerAcceptance('0.1', 'Organization', at)])

    await click(cardButton('Switch to business'))
    await eventually(() => expect(dialog()).toBeTruthy())
    await click(dialogButton('Cancel'))

    await eventually(() => expect(dialog()).toBeNull())
    expect(requests).toEqual([])
    expect(useSessionStore().account?.SignedUpAs).toBe('Consumer')
  })

  it('closes when the deployment asks for no agreements any more, and offers no switch', async () => {
    await mountAccount([consumerAcceptance('0.1', 'Organization', at)])
    server.use(
      http.get(agreementsUrl, () => new HttpResponse(null, { status: 404 })),
      http.post(acceptUrl, () =>
        HttpResponse.json(
          { Message: 'The agreements changed.', ErrorCode: 'AgreementVersionsOutdated' },
          { status: 409 },
        ),
      ),
    )

    await click(cardButton('Switch to business'))
    await eventually(() => expect(dialog()).toBeTruthy())
    await click(dialogButton('Sign up as a business'))

    await eventually(() => expect(dialog()).toBeNull())
    expect(cardButton('Switch to business')).toBeUndefined()
  })

  it('closes after a 404 of the switch when the deployment asks for no agreements any more', async () => {
    await mountAccount([consumerAcceptance('0.1', 'Organization', at)])
    server.use(
      http.get(agreementsUrl, () => new HttpResponse(null, { status: 404 })),
      http.post(acceptUrl, () =>
        HttpResponse.json(
          { Message: 'The deployment asks for no agreements.', ErrorCode: 'NotFound' },
          { status: 404 },
        ),
      ),
    )

    await click(cardButton('Switch to business'))
    await eventually(() => expect(dialog()).toBeTruthy())
    await click(dialogButton('Sign up as a business'))

    await eventually(() => expect(dialog()).toBeNull())
    expect(cardButton('Switch to business')).toBeUndefined()
  })

  it('keeps a 404 of the switch in the confirmation while the deployment still asks for agreements', async () => {
    await mountAccount([consumerAcceptance('0.1', 'Organization', at)])
    server.use(
      http.post(acceptUrl, () =>
        HttpResponse.json({ Message: "The account 'user_1' doesn't exist.", ErrorCode: 'NotFound' }, { status: 404 }),
      ),
    )

    await click(cardButton('Switch to business'))
    await eventually(() => expect(dialog()).toBeTruthy())
    await click(dialogButton('Sign up as a business'))

    await eventually(() => expect(dialogAlerts().join(' ')).toContain("The account 'user_1' doesn't exist."))
    expect(dialog()).toBeTruthy()
  })

  it('shows agreements that changed while it was open, and signs up with the new versions', async () => {
    const record = [consumerAcceptance('0.1', 'Organization', at)]
    await mountAccount(record)
    const bodies: unknown[] = []
    const changed = mockAgreements()
    changed.DataProcessing.Version = '0.2'
    server.use(
      http.get(agreementsUrl, () => HttpResponse.json(changed)),
      http.post(acceptUrl, async ({ request }) => {
        const body = (await request.json()) as Record<string, unknown>
        bodies.push(body)
        return body.DataProcessingVersion === '0.2'
          ? HttpResponse.json<Account>({ Id: 'user_1', AccessMap: {}, Agreements: record, SignedUpAs: 'Business' })
          : HttpResponse.json(
              { Message: 'The agreements changed.', ErrorCode: 'AgreementVersionsOutdated' },
              { status: 409 },
            )
      }),
    )

    await click(cardButton('Switch to business'))
    await eventually(() => expect(dialog()).toBeTruthy())
    await click(dialogButton('Sign up as a business'))

    await eventually(() =>
      expect(dialogAlerts()).toEqual([
        'The agreements changed while this question was open. Read the new versions, then sign up again.',
      ]),
    )
    expect(requests).toEqual(['POST /access/account/agreements', 'GET /access/agreements'])
    expect(dialogItems()).toEqual(['Customer License Agreement Version 0.1', 'Data Processing Agreement Version 0.2'])

    await click(dialogButton('Sign up as a business'))

    await eventually(() => expect(dialog()).toBeNull())
    expect(bodies).toEqual([
      { CustomerLicenseVersion: '0.1', DataProcessingVersion: '0.1', SignedUpAs: 'Business' },
      { CustomerLicenseVersion: '0.1', DataProcessingVersion: '0.2', SignedUpAs: 'Business' },
    ])
  })

  it('shows any other failure in the confirmation and stays open', async () => {
    server.use(http.post(acceptUrl, () => HttpResponse.json({ Message: 'The database is down.' }, { status: 500 })))
    await mountAccount([consumerAcceptance('0.1', 'Organization', at)])

    await click(cardButton('Switch to business'))
    await eventually(() => expect(dialog()).toBeTruthy())
    await click(dialogButton('Sign up as a business'))

    await eventually(() => expect(dialogAlerts()).toEqual(['Signing up as a business failed The database is down.']))
    expect(dialog()).toBeTruthy()
    expect(useSessionStore().account?.SignedUpAs).toBe('Consumer')
  })
})
