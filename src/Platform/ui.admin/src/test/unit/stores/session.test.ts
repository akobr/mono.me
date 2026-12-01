import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import type { AuthService } from '@/boot/auth'
import { setBootState } from '@/boot/state'
import { agreementsRetryMs, onSignOut, useSessionStore } from '@/stores/session'

const server = setupServer()
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

function auth(): AuthService {
  return {
    kind: 'mock',
    getUser: () => ({ id: 'user_1', email: 'ada@example.com', name: 'Ada' }),
    getAccessToken: async () => 'token',
    signIn: vi.fn(async () => {}),
    signOut: vi.fn(async () => {}),
    consumeReturnTo: () => undefined,
    getAuthTime: async () => Date.now(),
    getStepUpReturn: () => undefined,
  }
}

describe('session store', () => {
  it('reports API failures of the account as an error, not as a missing account', async () => {
    setBootState({ status: 'ready', auth: auth() })
    server.use(http.get('*/api/v1/access/account', () => HttpResponse.json({ Message: 'Down' }, { status: 503 })))

    const session = useSessionStore()
    await session.loadAccount()

    expect(session.accountStatus).toBe('error')
    expect(session.account).toBeNull()
  })

  it('shares one request between concurrent loads', async () => {
    setBootState({ status: 'ready', auth: auth() })
    let calls = 0
    server.use(http.get('*/api/v1/access/account', () => (calls++, HttpResponse.json({ Id: 'user_1', AccessMap: {} }))))

    const session = useSessionStore()
    await Promise.all([session.loadAccount(), session.loadAccount()])

    expect(calls).toBe(1)
    expect(session.accountStatus).toBe('ready')
  })

  it('runs the sign-out hooks, clears the account and the agreements and signs out to /login', async () => {
    const service = auth()
    setBootState({ status: 'ready', auth: service })
    server.use(http.get(agreementsUrl, () => HttpResponse.json(current)))
    const hook = vi.fn()
    const off = onSignOut(hook)

    const session = useSessionStore()
    session.setAccount({ Id: 'user_1', AccessMap: { acme: 'Owner' } })
    await session.loadAgreements()
    await session.signOut()
    off()

    expect(hook).toHaveBeenCalledOnce()
    expect(session.account).toBeNull()
    expect(session.agreements).toBeNull()
    expect(session.agreementsStatus).toBe('unknown')
    expect(service.signOut).toHaveBeenCalledWith(`${location.origin}/login`)
  })
})

// The agreements of the deployment (424-279): loaded once per session, and due while the account has not accepted
// the current versions of its capacity (424-357): both for a business, the CLA for a private person.
const agreementsUrl = '*/api/v1/access/agreements'
const current = {
  CustomerLicense: { Version: '0.2', Url: 'https://42for.software/legal/customer-license-agreement' },
  DataProcessing: { Version: '0.1', Url: 'https://42for.software/legal/data-processing-agreement' },
}
const acceptance = (customerLicense: string, dataProcessing: string) => ({
  CustomerLicenseVersion: customerLicense,
  DataProcessingVersion: dataProcessing,
  AcceptedAt: '2026-11-30T10:00:00Z',
  Path: 'Organization',
  SignedUpAs: 'Business',
})
/** The acceptance of a private person: the CLA only. */
const consumerAcceptance = (customerLicense: string) => ({
  CustomerLicenseVersion: customerLicense,
  AcceptedAt: '2026-11-30T10:00:00Z',
  Path: 'Organization',
  SignedUpAs: 'Consumer',
})

describe('the agreements of the session', () => {
  it('loads them once, sharing one request between concurrent loads', async () => {
    setBootState({ status: 'ready', auth: auth() })
    let calls = 0
    server.use(http.get(agreementsUrl, () => (calls++, HttpResponse.json(current))))

    const session = useSessionStore()
    await Promise.all([session.loadAgreements(), session.loadAgreements()])
    await session.loadAgreements()

    expect(calls).toBe(1)
    expect(session.agreementsStatus).toBe('ready')
    expect(session.agreements).toEqual(current)
  })

  it('reads a 404 as a deployment that asks for none', async () => {
    setBootState({ status: 'ready', auth: auth() })
    server.use(http.get(agreementsUrl, () => new HttpResponse(null, { status: 404 })))

    const session = useSessionStore()
    await session.loadAgreements()
    session.setAccount({ Id: 'user_1', AccessMap: {} })

    expect(session.agreementsStatus).toBe('none')
    expect(session.agreements).toBeNull()
    expect(session.agreementsError).toBeUndefined()
    expect(session.agreementsDue).toBe(false)
  })

  it('tries a failed load again on a later call, once the retry delay passed', async () => {
    setBootState({ status: 'ready', auth: auth() })
    let calls = 0
    server.use(
      http.get(agreementsUrl, () =>
        ++calls === 1 ? HttpResponse.json({ Message: 'Down' }, { status: 503 }) : HttpResponse.json(current),
      ),
    )
    const now = vi.spyOn(Date, 'now').mockReturnValue(1_000_000)
    try {
      const session = useSessionStore()
      await session.loadAgreements()
      expect(session.agreementsStatus).toBe('error')

      now.mockReturnValue(1_000_000 + agreementsRetryMs - 1)
      await session.loadAgreements()
      expect(calls).toBe(1)

      now.mockReturnValue(1_000_000 + agreementsRetryMs)
      await session.loadAgreements()
      expect(calls).toBe(2)
      expect(session.agreementsStatus).toBe('ready')
      expect(session.agreements).toEqual(current)
    } finally {
      now.mockRestore()
    }
  })

  it('keeps a failure until a forced load, which may find them', async () => {
    setBootState({ status: 'ready', auth: auth() })
    let calls = 0
    server.use(
      http.get(agreementsUrl, () =>
        ++calls === 1 ? HttpResponse.json({ Message: 'Down' }, { status: 503 }) : HttpResponse.json(current),
      ),
    )

    const session = useSessionStore()
    await session.loadAgreements()
    await session.loadAgreements()
    expect(calls).toBe(1)
    expect(session.agreementsStatus).toBe('error')
    expect(session.agreementsError).toMatchObject({ status: 503 })

    await session.loadAgreements(true)
    expect(calls).toBe(2)
    expect(session.agreementsStatus).toBe('ready')
    expect(session.agreementsError).toBeUndefined()
  })

  it('keeps the agreements it has when a forced load fails, with its error', async () => {
    setBootState({ status: 'ready', auth: auth() })
    let calls = 0
    server.use(
      http.get(agreementsUrl, () =>
        ++calls === 2 ? HttpResponse.json({ Message: 'Down' }, { status: 503 }) : HttpResponse.json(current),
      ),
    )
    const session = useSessionStore()
    session.setAccount({ Id: 'user_1', AccessMap: {} })
    await session.loadAgreements()

    await session.loadAgreements(true)

    // An open question stays open with what it shows.
    expect(session.agreementsStatus).toBe('ready')
    expect(session.agreements).toEqual(current)
    expect(session.agreementsError).toMatchObject({ status: 503 })
    expect(session.agreementsDue).toBe(true)

    await session.loadAgreements(true)
    expect(session.agreementsError).toBeUndefined()
  })

  it('reads a 404 of a forced load as agreements the deployment dropped', async () => {
    setBootState({ status: 'ready', auth: auth() })
    let calls = 0
    server.use(
      http.get(agreementsUrl, () =>
        ++calls === 2 ? new HttpResponse(null, { status: 404 }) : HttpResponse.json(current),
      ),
    )
    const session = useSessionStore()
    session.setAccount({ Id: 'user_1', AccessMap: {} })
    await session.loadAgreements()

    await session.loadAgreements(true)

    expect(session.agreementsStatus).toBe('none')
    expect(session.agreements).toBeNull()
    expect(session.agreementsDue).toBe(false)
  })

  it('keeps the agreements it has while a forced load waits for the answer', async () => {
    setBootState({ status: 'ready', auth: auth() })
    let release = () => {}
    const gate = new Promise<void>((resolve) => (release = resolve))
    let calls = 0
    server.use(
      http.get(agreementsUrl, async () => {
        if (++calls === 2) {
          await gate
          return HttpResponse.json({ ...current, CustomerLicense: { ...current.CustomerLicense, Version: '0.3' } })
        }
        return HttpResponse.json(current)
      }),
    )
    const session = useSessionStore()
    session.setAccount({ Id: 'user_1', AccessMap: {} })
    await session.loadAgreements()

    const reload = session.loadAgreements(true)
    await new Promise((resolve) => setTimeout(resolve, 10))
    // An open question stays open with what it shows.
    expect(session.agreementsStatus).toBe('ready')
    expect(session.agreements).toEqual(current)
    expect(session.agreementsDue).toBe(true)

    release()
    await reload
    expect(session.agreements?.CustomerLicense.Version).toBe('0.3')
  })

  it.each([
    ['an account that accepted nothing', [], undefined, true],
    [
      'an account that accepted the current versions',
      [acceptance('0.1', '0.1'), acceptance('0.2', '0.1')],
      'Business',
      false,
    ],
    ['an account that accepted earlier versions', [acceptance('0.1', '0.1')], 'Business', true],
    // Both in one acceptance: two acceptances of one current version each are not an acceptance of both.
    [
      'an account that accepted each current version apart',
      [acceptance('0.2', '0.0'), acceptance('0.1', '0.1')],
      'Business',
      true,
    ],
    // A private person accepts the CLA only (424-357).
    ['a private person who accepted the current CLA', [consumerAcceptance('0.2')], 'Consumer', false],
    ['a private person who accepted an earlier CLA', [consumerAcceptance('0.1')], 'Consumer', true],
  ])('decides whether to ask %s', async (_what, record, signedUpAs, due) => {
    setBootState({ status: 'ready', auth: auth() })
    server.use(http.get(agreementsUrl, () => HttpResponse.json(current)))

    const session = useSessionStore()
    await session.loadAgreements()
    session.setAccount({ Id: 'user_1', AccessMap: {}, Agreements: record, SignedUpAs: signedUpAs })

    expect(session.agreementsDue).toBe(due)
  })

  it('asks nothing before the account is loaded, nor of a user without one', async () => {
    setBootState({ status: 'ready', auth: auth() })
    server.use(
      http.get(agreementsUrl, () => HttpResponse.json(current)),
      http.get('*/api/v1/access/account', () => HttpResponse.json({ Message: 'No account.' }, { status: 404 })),
    )

    const session = useSessionStore()
    await session.loadAgreements()
    expect(session.agreementsDue).toBe(false)

    await session.loadAccount()
    expect(session.accountStatus).toBe('missing')
    expect(session.agreementsDue).toBe(false)
  })
})
