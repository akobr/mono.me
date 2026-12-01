import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp } from 'vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { useToast } from '@nuxt/ui/composables'
import type { Exhibition } from '@42for.net/2splatform.sdk'
import { useOnboardingEnd } from '@/composables/useOnboardingEnd'
import { mockAgreements } from '@/mock/agreements'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb } from '@/mock/db'
import { useSessionStore } from '@/stores/session'
import type { SignUpAnswer } from '@/utils/onboarding'
import { mountScreen } from '../../helpers'

// The end of the onboarding wizard as the organization form sees it (424-267, spec 3.6). The form maps every 409 of its
// submit to "This organization already exists…", so only a failed createAccount may reach it: a failed join must not,
// and neither may the refusal of agreements that changed since the page loaded them (424-279), nor of a sign-up without
// how the person signs up or their age (424-357).

const server = setupServer(...mockHandlers)
const requests: string[] = []
const mounted: { host: { unmount: () => void } }[] = []

beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  server.events.on('request:start', ({ request }) => {
    requests.push(`${request.method} ${new URL(request.url).pathname.replace(/^\/api\/v1/, '')}`)
  })
})
beforeEach(() => {
  requests.length = 0
  resetDb('new-user')
})
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  server.resetHandlers()
  document.body.innerHTML = ''
  createApp({}).runWithContext(() => useToast().clear())
})
afterAll(() => server.close())

const exhibition: Exhibition = { Organization: 'exhibition', Project: 'exhibition' }
const values = { organization: 'globex', project: 'portal', description: '' }
const conflict = () =>
  HttpResponse.json({ Message: 'The access point changed meanwhile.', ErrorCode: 'Conflict' }, { status: 409 })
const accountUrl = '*/api/v1/access/account'
const joinUrl = '*/api/v1/access/exhibition/join'
/** What a business sends: both versions, the capacity and the age (424-357). */
const agreed = {
  CustomerLicenseVersion: '0.1',
  DataProcessingVersion: '0.1',
  SignedUpAs: 'Business',
  AgeConfirmed: true,
}
/** What a private person sends: the CLA only. */
const consumerAgreed = { CustomerLicenseVersion: '0.1', SignedUpAs: 'Consumer', AgeConfirmed: true }
const asBusiness: SignUpAnswer = { signedUpAs: 'Business', ageConfirmed: true }
const asConsumer: SignUpAnswer = { signedUpAs: 'Consumer', ageConfirmed: true }
const signUpIncomplete = () =>
  HttpResponse.json(
    {
      Message: 'Say whether the account signs up as a business or as a private person.',
      ErrorCode: 'SignUpIncomplete',
    },
    { status: 400 },
  )

/** The bodies of the POSTs to the URL (null without one); the mock answers them as before. */
function bodiesOf(url: string) {
  const bodies: unknown[] = []
  server.use(
    http.post(url, async ({ request }) => {
      const text = await request.clone().text()
      bodies.push(text ? JSON.parse(text) : null)
    }),
  )
  return bodies
}

/** The deployment publishes new versions after the page loaded the agreements. */
function publish(customerLicense: string, dataProcessing: string) {
  const db = loadDb()
  db.agreements = {
    CustomerLicense: { ...db.agreements!.CustomerLicense, Version: customerLicense },
    DataProcessing: { ...db.agreements!.DataProcessing, Version: dataProcessing },
  }
  saveDb(db)
}

/**
 * The composable as the page has it: the guard loaded the agreements (`load: false` leaves them unknown), and the
 * person answered as a business unless the test answers otherwise.
 */
async function mountEnd(load = true, answer: SignUpAnswer = asBusiness) {
  let end!: ReturnType<typeof useOnboardingEnd>
  const Host = {
    setup() {
      end = useOnboardingEnd(
        () => exhibition,
        () => answer,
      )
      return () => null
    },
  }
  const view = await mountScreen(Host, {}, { path: '/onboarding', account: null })
  mounted.push(view)
  const session = useSessionStore()
  if (load) {
    await session.loadAgreements()
    requests.length = 0
  }
  return { end, router: view.router, session }
}

describe('useOnboardingEnd', () => {
  it('throws a failed createAccount for the form, joins nothing and is idle again', async () => {
    const { end, router, session } = await mountEnd()

    await expect(end.createOrganization({ ...values, organization: 'acme' }, true)).rejects.toMatchObject({
      status: 409,
      errorCode: 'AccessPointExists',
    })

    expect(end.state.value).toBe('idle')
    expect(end.joinError.value).toBeUndefined()
    expect(requests).toEqual(['POST /access/account'])
    expect(session.account).toBeNull()
    expect(router.currentRoute.value.path).toBe('/onboarding')
  })

  it('does not throw a failed join after the account was created, which the form would show as its own', async () => {
    server.use(http.post('*/api/v1/access/exhibition/join', conflict))
    const { end, router, session } = await mountEnd()

    await expect(end.createOrganization(values, true)).resolves.toBeUndefined()

    expect(end.state.value).toBe('joinFailed')
    expect(end.joinError.value).toMatchObject({ status: 409, message: 'The access point changed meanwhile.' })
    expect(end.exhibitionOnlyError.value).toBeUndefined()
    expect(requests).toEqual(['POST /access/account', 'POST /access/exhibition/join'])
    // The account stays out of the session until the wizard leaves.
    expect(session.account).toBeNull()
    expect(router.currentRoute.value.path).toBe('/onboarding')
  })

  // A navigation rejects when a guard throws or a page does not load. By then the session has the account, and the
  // guard would send every further step of the wizard to "/": a full load of the target ends the wizard instead.
  it('ends with a full load of the target when the last navigation fails', async () => {
    const replace = vi.spyOn(window.location, 'replace').mockImplementation(() => undefined)
    const { end, router, session } = await mountEnd()
    router.beforeEach((to) => {
      if (to.path !== '/onboarding') {
        throw new Error('The page did not load.')
      }
    })

    // Nothing is thrown for the form to show as its own.
    await expect(end.createOrganization(values, false)).resolves.toBeUndefined()

    expect(session.account?.AccessMap).toEqual({ globex: 'Owner', 'globex.portal': 'Owner' })
    expect(replace).toHaveBeenCalledExactlyOnceWith('/globex/portal/default/annotations')
    replace.mockRestore()
  })

  it('does nothing in a state that has no such way on', async () => {
    const { end, router } = await mountEnd()

    // idle has no failed join to try again or to leave.
    await end.retryJoin()
    await end.continueWithout()
    expect(requests).toEqual([])
    expect(router.currentRoute.value.path).toBe('/onboarding')

    // joinFailed is past the form and past "Continue with the exhibition only".
    server.use(http.post('*/api/v1/access/exhibition/join', conflict))
    await end.createOrganization(values, true)
    expect(end.state.value).toBe('joinFailed')
    requests.length = 0
    await end.createOrganization(values, true)
    await end.joinOnly()
    expect(requests).toEqual([])
    expect(end.state.value).toBe('joinFailed')
  })

  it('sends the versions of a business, the capacity and the age with createAccount and with the join', async () => {
    const accounts = bodiesOf(accountUrl)
    const joins = bodiesOf(joinUrl)
    const { end } = await mountEnd()

    await end.createOrganization(values, true)

    expect(accounts).toEqual([{ Organization: 'globex', Project: 'portal', ...agreed }])
    // The account exists by then, and the API records nothing for them; they go along anyway.
    expect(joins).toEqual([agreed])
    expect(loadDb().account?.Agreements).toEqual([{ ...agreed, AcceptedAt: expect.any(String), Path: 'Organization' }])
    expect(loadDb().account?.SignedUpAs).toBe('Business')
  })

  it('sends the same with the join of the exhibition only, which records them', async () => {
    const joins = bodiesOf(joinUrl)
    const { end } = await mountEnd()

    await end.joinOnly()

    expect(joins).toEqual([agreed])
    expect(loadDb().account?.Agreements).toEqual([{ ...agreed, AcceptedAt: expect.any(String), Path: 'Exhibition' }])
  })

  it('sends no DPA version for a private person, with createAccount and with the join', async () => {
    const accounts = bodiesOf(accountUrl)
    const joins = bodiesOf(joinUrl)
    const { end } = await mountEnd(true, asConsumer)

    await end.createOrganization(values, true)

    expect(accounts).toEqual([{ Organization: 'globex', Project: 'portal', ...consumerAgreed }])
    expect(joins).toEqual([consumerAgreed])
    expect(loadDb().account?.Agreements).toEqual([
      { ...consumerAgreed, AcceptedAt: expect.any(String), Path: 'Organization' },
    ])
    expect(loadDb().account?.SignedUpAs).toBe('Consumer')
  })

  it('sends no DPA version for a private person with the join of the exhibition only', async () => {
    const joins = bodiesOf(joinUrl)
    const { end } = await mountEnd(true, asConsumer)

    await end.joinOnly()

    expect(joins).toEqual([consumerAgreed])
    expect(loadDb().account?.Agreements).toEqual([
      { ...consumerAgreed, AcceptedAt: expect.any(String), Path: 'Exhibition' },
    ])
  })

  it.each([
    ['how the person signs up', { ageConfirmed: true }],
    ['the age', { signedUpAs: 'Business', ageConfirmed: false }],
    ['both', { ageConfirmed: false }],
  ] as [string, SignUpAnswer][])('sends nothing by either way to end without %s', async (_what, answer) => {
    const { end, router, session } = await mountEnd(true, answer)

    await expect(end.createOrganization(values, true)).resolves.toBeUndefined()
    await end.joinOnly()

    expect(requests).toEqual([])
    expect(end.state.value).toBe('idle')
    expect(session.account).toBeNull()
    expect(router.currentRoute.value.path).toBe('/onboarding')
  })

  it('sends no answers, no versions, and no body with the join, for a deployment that asks for none', async () => {
    const db = loadDb()
    db.agreements = null
    saveDb(db)
    const accounts = bodiesOf(accountUrl)
    const joins = bodiesOf(joinUrl)
    // Nobody is asked, so nothing is answered.
    const { end, session } = await mountEnd(true, { ageConfirmed: false })
    expect(session.agreementsStatus).toBe('none')

    await end.createOrganization(values, true)

    expect(accounts).toEqual([{ Organization: 'globex', Project: 'portal' }])
    expect(joins).toEqual([null])
    expect(loadDb().account?.Agreements).toEqual([])
  })

  it('shows a SignUpIncomplete of createAccount in the step: idle, nothing thrown for the form', async () => {
    server.use(http.post(accountUrl, signUpIncomplete))
    const { end, router, session } = await mountEnd()

    await expect(end.createOrganization(values, true)).resolves.toBeUndefined()

    expect(end.signUpError.value).toMatchObject({ status: 400, errorCode: 'SignUpIncomplete' })
    expect(end.state.value).toBe('idle')
    // Refused before the account was created: nothing is joined, read or loaded again.
    expect(requests).toEqual(['POST /access/account'])
    expect(session.account).toBeNull()
    expect(router.currentRoute.value.path).toBe('/onboarding')

    // The next try clears it.
    server.resetHandlers()
    await end.createOrganization(values, false)
    expect(end.signUpError.value).toBeUndefined()
    expect(router.currentRoute.value.path).toBe('/globex/portal/default/annotations')
  })

  it('shows a SignUpIncomplete of the join of the exhibition only, without asking for the account', async () => {
    server.use(http.post(joinUrl, signUpIncomplete))
    const { end } = await mountEnd()

    await end.joinOnly()

    expect(end.signUpError.value).toMatchObject({ status: 400, errorCode: 'SignUpIncomplete' })
    expect(end.exhibitionOnlyError.value).toBeUndefined()
    expect(end.accountUnknown.value).toBe(false)
    expect(end.state.value).toBe('idle')
    expect(requests).toEqual(['POST /access/exhibition/join'])
  })

  it('loads the agreements after a SignUpIncomplete of a page that knew of none, so it asks', async () => {
    const db = loadDb()
    db.agreements = null
    saveDb(db)
    const { end, session } = await mountEnd(true, { ageConfirmed: false })
    expect(session.agreementsStatus).toBe('none')
    // The deployment asks for agreements since the page loaded.
    const changed = loadDb()
    changed.agreements = mockAgreements()
    saveDb(changed)

    await end.createOrganization(values, false)

    expect(end.signUpError.value).toMatchObject({ errorCode: 'SignUpIncomplete' })
    expect(requests).toEqual(['POST /access/account', 'GET /access/agreements'])
    expect(session.agreementsStatus).toBe('ready')
    expect(loadDb().account).toBeNull()
  })

  it('reloads changed agreements, keeps the form idle and throws nothing for it to show as its own', async () => {
    const { end, router, session } = await mountEnd()
    publish('0.2', '0.1')

    await expect(end.createOrganization(values, true)).resolves.toBeUndefined()

    expect(end.agreementsChanged.value).toBe(true)
    expect(end.state.value).toBe('idle')
    // The refusal created nothing, so nothing is joined or read.
    expect(requests).toEqual(['POST /access/account', 'GET /access/agreements'])
    expect(session.agreements?.CustomerLicense.Version).toBe('0.2')
    expect(loadDb().account).toBeNull()
    expect(router.currentRoute.value.path).toBe('/onboarding')

    // The next try sends the new versions, and the message goes.
    const accounts = bodiesOf(accountUrl)
    await end.createOrganization(values, false)
    expect(end.agreementsChanged.value).toBe(false)
    expect(accounts).toEqual([{ Organization: 'globex', Project: 'portal', ...agreed, CustomerLicenseVersion: '0.2' }])
    expect(router.currentRoute.value.path).toBe('/globex/portal/default/annotations')
  })

  it('reloads changed agreements after the join of the exhibition only, without asking for the account', async () => {
    const { end, session } = await mountEnd()
    publish('0.1', '0.2')

    await end.joinOnly()

    expect(end.agreementsChanged.value).toBe(true)
    expect(end.state.value).toBe('idle')
    expect(end.exhibitionOnlyError.value).toBeUndefined()
    expect(end.accountUnknown.value).toBe(false)
    expect(requests).toEqual(['POST /access/exhibition/join', 'GET /access/agreements'])
    expect(session.agreements?.DataProcessing.Version).toBe('0.2')
  })

  it('creates nothing until the agreements are known', async () => {
    const { end } = await mountEnd(false)

    await end.createOrganization(values, true)
    await end.joinOnly()

    expect(requests).toEqual([])
    expect(end.state.value).toBe('idle')
  })
})
