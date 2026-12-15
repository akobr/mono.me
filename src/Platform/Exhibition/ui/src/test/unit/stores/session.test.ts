import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { configureApi } from '@/boot/api'
import { onSignOut, useSessionStore } from '@/stores/session'
import { testConfig } from '../../config'
import { accountOf, agreements, api, bootSession, fakeAuth, handlers, refusal, settle } from '../../helpers'

// The session of spec 5.3: the states of the sign-in, the user calls that only a signed-in person makes (the
// agreements only for one without an account), and a session that ends without a redirect.

/** Every request the tests did not expect fails them: a visitor must cause none. */
const requests: string[] = []
const server = setupServer()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  server.events.on('request:start', ({ request }) =>
    requests.push(`${request.method} ${new URL(request.url).pathname}`),
  )
})
afterEach(() => {
  server.resetHandlers()
  requests.length = 0
})
afterAll(() => server.close())

/** The SDK as main.ts configures it: the token and the 401 go through the session. */
function wireApi() {
  const session = useSessionStore()
  configureApi(testConfig, {
    getAccessToken: (options) => session.getAccessToken(options),
    onUnauthorized: () => session.expire(),
  })
  return session
}

describe('the states of the session', () => {
  it('is loading until the sign-in has booted', async () => {
    const session = useSessionStore()
    let ready!: () => void
    const booted = session.boot(
      () =>
        new Promise((resolve) => {
          ready = () => resolve(fakeAuth(null))
        }),
    )

    expect(session.status).toBe('loading')
    expect(session.isSignedIn).toBe(false)

    ready()
    await booted
    expect(session.status).toBe('signedOut')
  })

  it('is unavailable when the API or AuthKit failed, with the reason, and boots again on Retry', async () => {
    const session = useSessionStore()
    const factory = vi
      .fn()
      .mockRejectedValueOnce(new Error('The platform is asleep.'))
      .mockResolvedValueOnce(fakeAuth(null))

    await session.boot(factory)
    expect(session.status).toBe('unavailable')
    expect(session.unavailableReason).toBe('The platform is asleep.')
    expect(session.isSignedIn).toBe(false)

    const retried = session.retry()
    expect(session.status).toBe('loading')
    await retried
    expect(session.status).toBe('signedOut')
    expect(session.unavailableReason).toBeUndefined()
    expect(factory).toHaveBeenCalledTimes(2)
  })

  it('shares one boot between concurrent calls', async () => {
    const session = useSessionStore()
    const factory = vi.fn(async () => fakeAuth(null))

    await Promise.all([session.boot(factory), session.boot(), session.retry()])

    expect(factory).toHaveBeenCalledOnce()
  })

  it('refuses to boot without a factory', async () => {
    await expect(useSessionStore().boot()).rejects.toThrow('no auth factory')
  })
})

describe('a visitor who is signed out', () => {
  it('asks the 2S API for nothing', async () => {
    const session = wireApi()
    await session.boot(async () => fakeAuth(null))

    await session.loadMembership()
    await session.loadAccount()
    await session.loadExhibition()

    expect(session.status).toBe('signedOut')
    expect(session.membership).toBe('unknown')
    expect(session.exhibitionState).toBe('unknown')
    expect(session.canStart).toBe(false)
    expect(requests).toEqual([])
  })

  it('cannot join, and has no token', async () => {
    const session = await bootSession(fakeAuth(null))

    await expect(session.join()).rejects.toThrow('Joining the exhibition needs a sign-in.')
    expect(await session.getAccessToken()).toBeUndefined()
    expect(requests).toEqual([])
  })

  it('gets the admin UI itself as the link of the header', async () => {
    const session = await bootSession(fakeAuth(null))

    expect(session.adminHome).toBe('http://admin.test')
    expect(session.adminLinks).toBeUndefined()
    expect(session.adminLinkTo('annotations')).toBeUndefined()
  })
})

describe('a person who is signed in', () => {
  it('has no account yet: the account is missing', async () => {
    server.use(handlers.account(404), handlers.agreements(), handlers.exhibition())

    const session = await bootSession()

    expect(session.status).toBe('signedIn')
    expect(session.user?.name).toBe('Wile E. Visitor')
    expect(session.accountState).toBe('missing')
    expect(session.membership).toBe('missing')
    expect(session.isMember).toBe(false)
    expect(session.canStart).toBe(false)
    expect(session.exhibition).toEqual({
      organization: 'fourth-wall',
      project: 'toons-and-tyrants',
      description: 'Toons & Tyrants: the demo project.',
    })
    // The join would create the account, so the session asks whether the deployment has agreements: it has none.
    expect(session.agreementsState).toBe('none')
    expect(session.asksAgreements).toBe(false)
    expect(requests.toSorted()).toEqual([
      'GET /api/v1/access/account',
      'GET /api/v1/access/agreements',
      'GET /api/v1/access/exhibition',
    ])
  })

  it('has an account without the exhibition: not a member', async () => {
    server.use(handlers.account(accountOf({ 'acme.billing': 'Owner', 'fourth-wall': 'Reader' })), handlers.exhibition())

    const session = await bootSession()

    expect(session.accountState).toBe('ready')
    expect(session.membership).toBe('notMember')
    expect(session.isMember).toBe(false)
    expect(session.canStart).toBe(false)
  })

  it.each(['Reader', 'Contributor', 'Owner'] as const)('is a member with the role %s on the project', async (role) => {
    server.use(handlers.account(accountOf({ 'fourth-wall.toons-and-tyrants': role })), handlers.exhibition())

    const session = await bootSession()

    expect(session.membership).toBe('member')
    expect(session.isMember).toBe(true)
    expect(session.canStart).toBe(true)
  })

  it('is no member with the role None', async () => {
    server.use(handlers.account(accountOf({ 'fourth-wall.toons-and-tyrants': 'None' })), handlers.exhibition())

    expect((await bootSession()).membership).toBe('notMember')
  })

  it('finds the exhibition closed: its 404 asks for no membership', async () => {
    server.use(handlers.account(404), handlers.agreements(), handlers.exhibition(404))

    const session = await bootSession()

    expect(session.exhibitionState).toBe('closed')
    expect(session.exhibition).toBeNull()
    expect(session.exhibitionError).toBeUndefined()
    expect(session.isMember).toBe(false)
    expect(session.canStart).toBe(true)
    expect(session.adminLinks).toBeUndefined()
    expect(session.adminHome).toBe('http://admin.test')
  })

  it('keeps a failure of the account or the exhibition apart from a 404, with Retry', async () => {
    server.use(handlers.account(503), handlers.exhibition(500))

    const session = await bootSession()

    expect(session.accountState).toBe('error')
    expect(session.exhibitionState).toBe('error')
    expect(session.membership).toBe('unknown')
    expect(session.canStart).toBe(false)
    expect(session.accountError).toMatchObject({ status: 503 })
    expect(session.exhibitionError).toMatchObject({ status: 500 })

    server.use(handlers.account(accountOf()), handlers.exhibition())
    await session.loadAccount()
    await session.loadExhibition()

    expect(session.membership).toBe('member')
    expect(session.accountError).toBeUndefined()
    expect(session.exhibitionError).toBeUndefined()
  })

  it('sends its token with the user calls', async () => {
    const seen: (string | null)[] = []
    server.use(
      http.get(`${api}/access/account`, ({ request }) => {
        seen.push(request.headers.get('Authorization'))
        return HttpResponse.json(accountOf())
      }),
      handlers.exhibition(),
    )
    const session = wireApi()

    await session.boot(async () => fakeAuth())

    expect(seen).toEqual(['Bearer test-token'])
    expect(await session.getAccessToken()).toBe('test-token')
  })
})

describe('the agreements', () => {
  it('are read for a person without an account, and the session then asks for them', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())

    const session = await bootSession()

    expect(session.agreementsState).toBe('ready')
    expect(session.agreements).toEqual(agreements)
    expect(session.agreementsError).toBeUndefined()
    expect(session.asksAgreements).toBe(true)
    expect(requests.toSorted()).toEqual([
      'GET /api/v1/access/account',
      'GET /api/v1/access/agreements',
      'GET /api/v1/access/exhibition',
    ])
  })

  it.each([
    ['a member', accountOf()],
    ['a person with an account who is no member', accountOf({ 'acme.billing': 'Owner' })],
  ])('are not read for %s: the join accepts nothing for them', async (_who, account) => {
    server.use(handlers.account(account), handlers.exhibition())

    const session = await bootSession()

    expect(session.agreementsState).toBe('unknown')
    expect(session.agreements).toBeNull()
    expect(session.asksAgreements).toBe(false)
    expect(requests.toSorted()).toEqual(['GET /api/v1/access/account', 'GET /api/v1/access/exhibition'])
  })

  it('are not read when the account did not load: nobody knows yet whether the join creates it', async () => {
    server.use(handlers.account(503), handlers.exhibition())

    const session = await bootSession()

    expect(session.agreementsState).toBe('unknown')
    expect(requests.toSorted()).toEqual(['GET /api/v1/access/account', 'GET /api/v1/access/exhibition'])
  })

  it('are none in a deployment that answers 404, which is no failure', async () => {
    server.use(handlers.account(404), handlers.agreements(404), handlers.exhibition())

    const session = await bootSession()

    expect(session.agreementsState).toBe('none')
    expect(session.agreements).toBeNull()
    expect(session.agreementsError).toBeUndefined()
    expect(session.asksAgreements).toBe(false)
  })

  it('keep a failure apart from a 404, and load on Retry', async () => {
    server.use(handlers.account(404), handlers.agreements(503), handlers.exhibition())

    const session = await bootSession()

    expect(session.agreementsState).toBe('error')
    expect(session.agreements).toBeNull()
    expect(session.agreementsError).toMatchObject({ status: 503 })
    expect(session.asksAgreements).toBe(false)

    server.use(handlers.agreements(agreements))
    await session.loadAgreements(true)

    expect(session.agreementsState).toBe('ready')
    expect(session.agreementsError).toBeUndefined()
    expect(session.asksAgreements).toBe(true)
  })

  it('are read once: another load asks the API for nothing, a forced one does', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()
    requests.length = 0

    await session.loadAgreements()
    expect(requests).toEqual([])

    await session.loadAgreements(true)
    expect(requests).toEqual(['GET /api/v1/access/agreements'])
  })

  it('share one read between those who ask at once', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()
    requests.length = 0

    await Promise.all([session.loadAgreements(true), session.loadAgreements(true)])

    expect(requests).toEqual(['GET /api/v1/access/agreements'])
  })

  it('keep what they have when a forced load fails, with the failure', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()
    server.use(handlers.agreements(500))

    await session.loadAgreements(true)

    expect(session.agreementsState).toBe('ready')
    expect(session.agreements).toEqual(agreements)
    expect(session.agreementsError).toMatchObject({ status: 500 })
    expect(session.asksAgreements).toBe(true)
  })

  it('go when a forced load finds that the deployment asks for none any more', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()
    server.use(handlers.agreements(404))

    await session.loadAgreements(true)

    expect(session.agreementsState).toBe('none')
    expect(session.agreements).toBeNull()
    expect(session.asksAgreements).toBe(false)
  })

  it('are forgotten with the person', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()

    await session.signOut()

    expect(session.agreements).toBeNull()
    expect(session.agreementsState).toBe('unknown')
    expect(session.asksAgreements).toBe(false)
  })

  it('are not asked of a visitor who is signed out', async () => {
    const session = await bootSession(fakeAuth(null))

    await session.loadAgreements(true)

    expect(session.agreementsState).toBe('unknown')
    expect(requests).toEqual([])
  })
})

describe('the links to the admin UI', () => {
  it('lead a member to the exhibition and to its stage', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())

    const session = await bootSession()

    expect(session.adminLinks).toEqual({
      exhibition: 'http://admin.test/fourth-wall/toons-and-tyrants/default/annotations',
      stage: 'http://admin.test/fourth-wall/toons-and-tyrants/stage/annotations',
    })
    expect(session.adminHome).toBe('http://admin.test/fourth-wall/toons-and-tyrants/stage/annotations')
    expect(session.adminLinkTo('modeling/compare?key=usg.acme.crm&to=default')).toBe(
      'http://admin.test/fourth-wall/toons-and-tyrants/stage/modeling/compare?key=usg.acme.crm&to=default',
    )
    expect(session.adminLinkTo('graph', 'default')).toBe(
      'http://admin.test/fourth-wall/toons-and-tyrants/default/graph',
    )
  })

  it('follow the view of the stage that the Director names', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    const session = await bootSession()

    session.setStageView('rehearsal')

    expect(session.stageView).toBe('rehearsal')
    expect(session.adminLinks?.stage).toBe('http://admin.test/fourth-wall/toons-and-tyrants/rehearsal/annotations')
    expect(session.adminLinks?.exhibition).toBe('http://admin.test/fourth-wall/toons-and-tyrants/default/annotations')
  })

  it('lead someone who is not a member to the admin UI itself', async () => {
    server.use(handlers.account(404), handlers.agreements(), handlers.exhibition())

    const session = await bootSession()

    expect(session.adminHome).toBe('http://admin.test')
    expect(session.adminLinks?.stage).toBe('http://admin.test/fourth-wall/toons-and-tyrants/stage/annotations')
  })
})

describe('the join', () => {
  it('takes the account that the API answers, without asking for it again', async () => {
    server.use(handlers.account(404), handlers.agreements(), handlers.exhibition())
    const session = await bootSession()
    requests.length = 0
    server.use(handlers.join(accountOf()))

    expect(await session.join()).toBe('joined')

    expect(session.accountState).toBe('ready')
    expect(session.account).toEqual(accountOf())
    expect(session.membership).toBe('member')
    expect(session.canStart).toBe(true)
    expect(requests).toEqual(['POST /api/v1/access/exhibition/join'])
  })

  it('finds the exhibition closed by a 404', async () => {
    server.use(handlers.account(404), handlers.agreements(), handlers.exhibition())
    const session = await bootSession()
    server.use(handlers.join(404))

    expect(await session.join()).toBe('closed')

    expect(session.exhibitionState).toBe('closed')
    expect(session.exhibition).toBeNull()
    expect(session.accountState).toBe('missing')
    expect(session.canStart).toBe(true)
  })

  it.each([409, 500])('throws a %s for the page to show, and changes nothing', async (status) => {
    server.use(handlers.account(404), handlers.agreements(), handlers.exhibition())
    const session = await bootSession()
    server.use(handlers.join(status))

    await expect(session.join()).rejects.toMatchObject({ status })

    expect(session.exhibitionState).toBe('offered')
    expect(session.membership).toBe('missing')
  })
})

describe('the join that creates the account', () => {
  it('sends the acceptance of a business: both versions, the capacity and the age', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()
    const sent: unknown[] = []
    server.use(handlers.join(accountOf(), sent))

    expect(await session.join({ signedUpAs: 'Business', ageConfirmed: true })).toBe('joined')

    expect(sent).toEqual([
      { CustomerLicenseVersion: '0.3', DataProcessingVersion: '0.2', SignedUpAs: 'Business', AgeConfirmed: true },
    ])
    expect(session.membership).toBe('member')
    // The account exists now: nothing is left to ask.
    expect(session.asksAgreements).toBe(false)
  })

  it('sends the acceptance of a private person: the Customer License Agreement alone', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()
    const sent: unknown[] = []
    server.use(handlers.join(accountOf(), sent))

    expect(await session.join({ signedUpAs: 'Consumer', ageConfirmed: true })).toBe('joined')

    expect(sent).toEqual([{ CustomerLicenseVersion: '0.3', SignedUpAs: 'Consumer', AgeConfirmed: true }])
  })

  it('sends no body for an account that exists, whatever the answer: the API accepts nothing for it', async () => {
    server.use(handlers.account(accountOf({ 'acme.billing': 'Owner' })), handlers.exhibition())
    const session = await bootSession()
    const sent: unknown[] = []
    server.use(handlers.join(accountOf(), sent))

    expect(await session.join({ signedUpAs: 'Business', ageConfirmed: true })).toBe('joined')

    expect(sent).toEqual([null])
  })

  it('sends no body in a deployment without agreements', async () => {
    server.use(handlers.account(404), handlers.agreements(), handlers.exhibition())
    const session = await bootSession()
    const sent: unknown[] = []
    server.use(handlers.join(accountOf(), sent))

    expect(await session.join({ signedUpAs: 'Business', ageConfirmed: true })).toBe('joined')

    expect(sent).toEqual([null])
  })

  it.each([
    ['no answer', undefined],
    ['no capacity', { ageConfirmed: true }],
    ['no age', { signedUpAs: 'Business', ageConfirmed: false }],
  ] as const)('invents nothing for %s: the request has no body, and the API refuses it', async (_what, answer) => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()
    const sent: unknown[] = []
    server.use(handlers.join(refusal(400, 'SignUpIncomplete', 'Say how you sign up.'), sent))

    await expect(session.join(answer)).rejects.toMatchObject({ status: 400, message: 'Say how you sign up.' })

    expect(sent).toEqual([null])
    expect(session.membership).toBe('missing')
    expect(session.asksAgreements).toBe(true)
  })

  it('loads the agreements again when the API refuses the versions, and creates nothing', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()
    const next = { ...agreements, CustomerLicense: { ...agreements.CustomerLicense, Version: '0.4' } }
    server.use(handlers.agreements(next), handlers.join(refusal(409, 'AgreementVersionsOutdated')))
    requests.length = 0

    expect(await session.join({ signedUpAs: 'Business', ageConfirmed: true })).toBe('agreementsChanged')

    expect(session.agreements).toEqual(next)
    expect(session.agreementsError).toBeUndefined()
    expect(session.membership).toBe('missing')
    expect(session.exhibitionState).toBe('offered')
    expect(requests).toEqual(['POST /api/v1/access/exhibition/join', 'GET /api/v1/access/agreements'])

    // The next join names the versions that are current now.
    const sent: unknown[] = []
    server.use(handlers.join(accountOf(), sent))
    expect(await session.join({ signedUpAs: 'Business', ageConfirmed: true })).toBe('joined')
    expect(sent).toEqual([
      { CustomerLicenseVersion: '0.4', DataProcessingVersion: '0.2', SignedUpAs: 'Business', AgeConfirmed: true },
    ])
  })

  it('keeps the versions it showed, with the failure, when that load fails', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()
    server.use(handlers.agreements(503), handlers.join(refusal(409, 'AgreementVersionsOutdated')))

    expect(await session.join({ signedUpAs: 'Consumer', ageConfirmed: true })).toBe('agreementsChanged')

    expect(session.agreements).toEqual(agreements)
    expect(session.agreementsError).toMatchObject({ status: 503 })
  })

  it('takes another 409 of the join as a failure, not as agreements that changed', async () => {
    server.use(handlers.account(404), handlers.agreements(agreements), handlers.exhibition())
    const session = await bootSession()
    server.use(handlers.join(refusal(409, 'Conflict')))
    requests.length = 0

    await expect(session.join({ signedUpAs: 'Business', ageConfirmed: true })).rejects.toMatchObject({ status: 409 })

    expect(requests).toEqual(['POST /api/v1/access/exhibition/join'])
  })

  it('learns from SignUpIncomplete that the deployment has agreements now, and throws the refusal', async () => {
    server.use(handlers.account(404), handlers.agreements(), handlers.exhibition())
    const session = await bootSession()
    expect(session.asksAgreements).toBe(false)
    server.use(handlers.agreements(agreements), handlers.join(refusal(400, 'SignUpIncomplete')))

    await expect(session.join()).rejects.toMatchObject({ status: 400 })

    expect(session.membership).toBe('missing')
    expect(session.agreements).toEqual(agreements)
    expect(session.asksAgreements).toBe(true)
  })

  it('learns from SignUpIncomplete that an account it knew is gone', async () => {
    server.use(handlers.account(accountOf({ 'acme.billing': 'Owner' })), handlers.exhibition())
    const session = await bootSession()
    expect(session.membership).toBe('notMember')
    server.use(handlers.agreements(agreements), handlers.join(refusal(400, 'SignUpIncomplete')))

    await expect(session.join()).rejects.toMatchObject({ status: 400 })

    expect(session.account).toBeNull()
    expect(session.accountState).toBe('missing')
    expect(session.membership).toBe('missing')
    expect(session.asksAgreements).toBe(true)
  })
})

describe('a session that ends', () => {
  it('signs out with a notice after a 401 of the API, and never starts a sign-in', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    const auth = fakeAuth()
    const session = wireApi()
    await session.boot(async () => auth)
    expect(session.isMember).toBe(true)
    const hook = vi.fn()
    const off = onSignOut(hook)

    server.use(handlers.account(401))
    await session.loadAccount()
    off()

    expect(session.status).toBe('signedOut')
    expect(session.notice).toBe('sessionEnded')
    expect(session.user).toBeNull()
    expect(session.account).toBeNull()
    expect(session.accountState).toBe('unknown')
    expect(session.exhibition).toBeNull()
    expect(session.isMember).toBe(false)
    expect(await session.getAccessToken()).toBeUndefined()
    expect(hook).toHaveBeenCalledOnce()
    // The SDK tried once more with a fresh token, and that was all.
    expect(auth.getAccessToken).toHaveBeenLastCalledWith({ forceRefresh: true })
    expect(auth.signIn).not.toHaveBeenCalled()
    expect(auth.signUp).not.toHaveBeenCalled()
    expect(auth.signOut).not.toHaveBeenCalled()
  })

  it('ends the session at AuthKit too, so a reload does not sign the same person in again', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    const auth = fakeAuth()
    const session = await bootSession(auth)

    // A 401 that survived a refresh: of the 2S API, or of the Director. The AuthKit client still holds the session.
    session.expire()

    expect(session.notice).toBe('sessionEnded')
    expect(auth.endSession).toHaveBeenCalledOnce()
    // The page stays where it is: no redirect to AuthKit's sign-out.
    expect(auth.signOut).not.toHaveBeenCalled()

    // Once per session that ended.
    session.expire()
    expect(auth.endSession).toHaveBeenCalledOnce()
  })

  it('is signed out all the same when AuthKit cannot be told', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    const auth = fakeAuth()
    auth.endSession.mockRejectedValueOnce(new Error('AuthKit is away.'))
    const session = await bootSession(auth)

    session.expire()
    await settle()

    expect(session.status).toBe('signedOut')
    expect(session.notice).toBe('sessionEnded')
  })

  it('signs out with a notice after a 401 of the join, and the page gets the failure', async () => {
    server.use(handlers.account(404), handlers.agreements(), handlers.exhibition())
    const auth = fakeAuth()
    const session = wireApi()
    await session.boot(async () => auth)
    server.use(handlers.join(401))

    await expect(session.join()).rejects.toMatchObject({ status: 401 })

    expect(session.status).toBe('signedOut')
    expect(session.notice).toBe('sessionEnded')
    expect(auth.signIn).not.toHaveBeenCalled()
  })

  it('signs out with a notice when AuthKit reports a failed refresh', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    const auth = fakeAuth()
    const session = useSessionStore()
    let sessionLost!: () => void
    await session.boot(async (hooks) => {
      sessionLost = hooks.onSessionLost
      return auth
    })

    sessionLost()

    expect(session.status).toBe('signedOut')
    expect(session.notice).toBe('sessionEnded')
    expect(auth.signIn).not.toHaveBeenCalled()

    session.dismissNotice()
    expect(session.notice).toBeUndefined()
  })

  it('changes nothing for a visitor: a 401 without a session is not a session that ended', async () => {
    const session = await bootSession(fakeAuth(null))

    session.expire()

    expect(session.status).toBe('signedOut')
    expect(session.notice).toBeUndefined()
  })

  it('drops an answer that arrives after the person left', async () => {
    let answer!: () => void
    server.use(
      http.get(`${api}/access/account`, async () => {
        await new Promise<void>((resolve) => {
          answer = resolve
        })
        return HttpResponse.json(accountOf())
      }),
      handlers.exhibition(),
    )
    const session = useSessionStore()
    const booted = session.boot(async () => fakeAuth())
    await vi.waitFor(() => expect(answer).toBeDefined())

    session.expire()
    answer()
    await booted

    expect(session.status).toBe('signedOut')
    expect(session.account).toBeNull()
    expect(session.accountState).toBe('unknown')
  })
})

describe('signing in and out', () => {
  it('passes the return path to the sign-in and the sign-up of AuthKit', async () => {
    const auth = fakeAuth(null)
    const session = await bootSession(auth)

    await session.signIn('/?step=account')
    await session.signUp('/?step=account&then=/scenarios/kaboom')

    expect(auth.signIn).toHaveBeenCalledExactlyOnceWith({ returnTo: '/?step=account' })
    expect(auth.signUp).toHaveBeenCalledExactlyOnceWith({ returnTo: '/?step=account&then=/scenarios/kaboom' })
  })

  it('does nothing while the sign-in is unavailable', async () => {
    const session = useSessionStore()
    await session.boot(async () => {
      throw new Error('down')
    })

    await expect(session.signIn('/')).resolves.toBeUndefined()
    await expect(session.signUp('/')).resolves.toBeUndefined()
  })

  it('runs the sign-out hooks, forgets the person and returns to the wizard', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    const auth = fakeAuth()
    const session = await bootSession(auth)
    const hook = vi.fn()
    const off = onSignOut(hook)

    await session.signOut()
    off()

    expect(hook).toHaveBeenCalledOnce()
    expect(session.status).toBe('signedOut')
    expect(session.user).toBeNull()
    expect(session.account).toBeNull()
    expect(session.notice).toBeUndefined()
    expect(auth.signOut).toHaveBeenCalledExactlyOnceWith(`${location.origin}/`)
  })

  it('gives the return path of the completed sign-in once', async () => {
    const session = await bootSession(fakeAuth(null, '/?step=account'))

    expect(session.consumeReturnTo()).toBe('/?step=account')
    expect(session.consumeReturnTo()).toBeUndefined()
  })
})
