import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import type { SetupContext } from 'vue'
import type { AgreementAcceptance } from '@42for.net/2splatform.sdk'
import type { AuthService } from '@/boot/auth'
import { setBootState } from '@/boot/state'
import { mockAgreements } from '@/mock/agreements'
import AccountPage from '@/pages/account.vue'
import { useSessionStore } from '@/stores/session'
import { formatDateTime } from '@/utils/dates'
import { mountScreen, settle } from '../../helpers'

// The Agreements card of the Account page (424-279): every acceptance of the account, newest first, with the versions,
// the time and how; a line when the deployment asks for agreements and the account accepted none.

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
const server = setupServer(http.get(agreementsUrl, () => HttpResponse.json(mockAgreements())))
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  mounted.splice(0).forEach((view) => view.host.unmount())
  document.body.innerHTML = ''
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
})

/** The page with the account's record, after the guard loaded the agreements. */
async function mountAccount(record: AgreementAcceptance[]) {
  const session = useSessionStore()
  await session.loadAgreements()
  const view = await mountScreen(
    AccountPage,
    {},
    { path: '/account', account: { Id: 'user_1', AccessMap: { acme: 'Owner' }, Agreements: record } },
  )
  mounted.push(view)
  await settle()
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
        'Customer License Agreement 0.3 and Data Processing Agreement 0.1',
        `Accepted ${time(third)} when you signed in`,
      ],
      [
        'Customer License Agreement 0.2 and Data Processing Agreement 0.1',
        `Accepted ${time(second)} when you joined the exhibition`,
      ],
      [
        'Customer License Agreement 0.1 and Data Processing Agreement 0.1',
        `Accepted ${time(first)} when you created your organization`,
      ],
    ])
  })

  it('says how only for a path it knows', async () => {
    const at = '2026-12-01T08:15:00Z'
    await mountAccount([acceptance('0.1', 'Support', at)])

    expect(items()).toEqual([
      ['Customer License Agreement 0.1 and Data Processing Agreement 0.1', `Accepted ${time(at)}`],
    ])
  })

  it('says that an account accepted nothing yet when the deployment asks for agreements', async () => {
    await mountAccount([])

    expect(items()).toEqual([["You haven't accepted the agreements yet."]])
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
        'Customer License Agreement 0.1 and Data Processing Agreement 0.1',
        `Accepted ${time(at)} when you created your organization`,
      ],
    ])
  })
})
