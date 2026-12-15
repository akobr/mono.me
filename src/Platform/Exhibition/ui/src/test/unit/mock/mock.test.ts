import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { setupServer } from 'msw/node'
import {
  configureStoryteller,
  getAccount,
  getAgreements,
  getAuthConfiguration,
  getExhibition,
  joinExhibition,
  type AgreementAcceptanceRequest,
} from '@42for.net/2splatform.sdk'
import { mockHandlers, mockModules, resetMockModules } from '@/mock/all-modules'
import { createMockAuth } from '@/mock/auth'
import {
  applyStartState,
  launchState,
  loadMockSession,
  mockAgreements,
  mockExhibition,
  mockStates,
  sessionOf,
  setMockState,
  updateMockSession,
} from '@/mock/state'
import { testConfig } from '../../config'

// The mock of spec 5.7, the part of the 2S API: its states, the handlers of the calls the exhibition makes, and
// the fake sign-in. The handlers run here in Node as they do in the browser's service worker.

const server = setupServer(...mockHandlers)
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterAll(() => server.close())

/** The SDK as the mock's visitor: the token of the mock sign-in, or none. */
function asVisitor() {
  const auth = createMockAuth()
  configureStoryteller({ baseUrl: testConfig.apiBaseUrl, getAccessToken: () => auth.getAccessToken() })
  return auth
}

const failure = (status: number) => expect.objectContaining({ status })

/** The hooks that the modules add to window.exhibitionMock. */
const hooks = () => Object.assign({}, ...mockModules.map((module) => module.methods)) as ExhibitionMock

/** What the wizard sends with a join that creates the account, for the versions of the mock. */
const asBusiness = (version = '0.1'): AgreementAcceptanceRequest => ({
  CustomerLicenseVersion: version,
  DataProcessingVersion: version,
  SignedUpAs: 'Business',
  AgeConfirmed: true,
})
const asPrivatePerson = (version = '0.1'): AgreementAcceptanceRequest => ({
  CustomerLicenseVersion: version,
  SignedUpAs: 'Consumer',
  AgeConfirmed: true,
})

describe('the states of the mock', () => {
  it('are signed out, signed in, member and closed', () => {
    expect(mockStates).toEqual(['signed-out', 'signed-in', 'member', 'closed'])
    expect(sessionOf('signed-out')).toEqual({ signedIn: false, account: null, offered: true })
    expect(sessionOf('signed-in')).toEqual({ signedIn: true, account: null, offered: true })
    expect(sessionOf('member')).toMatchObject({
      signedIn: true,
      offered: true,
      account: { Name: 'Wile E. Visitor', AccessMap: { 'fourth-wall.toons-and-tyrants': 'Reader' } },
    })
    expect(sessionOf('closed')).toEqual({ signedIn: true, account: null, offered: false })
  })

  it('start signed out', () => {
    expect(loadMockSession()).toEqual(sessionOf('signed-out'))
    expect(launchState(undefined)).toBe('signed-out')
    expect(launchState('nope')).toBe('signed-out')
    expect(launchState('member')).toBe('member')
  })

  it('are picked by ?mock-state= at a page load, which then leaves the address', () => {
    history.replaceState(null, '', '/?step=account&mock-state=member&then=/scenarios/kaboom&error=a%20b#top')

    expect(applyStartState('signed-out')).toBe(true)

    expect(loadMockSession()).toEqual(sessionOf('member'))
    // The rest of the address stays as it was typed.
    expect(`${location.pathname}${location.search}${location.hash}`).toBe(
      '/?step=account&then=/scenarios/kaboom&error=a%20b#top',
    )

    history.replaceState(null, '', '/apps?mock-state=closed')
    applyStartState('signed-out')
    expect(`${location.pathname}${location.search}`).toBe('/apps')
    history.replaceState(null, '', '/')
  })

  it('keep what the visitor did over a reload', () => {
    expect(applyStartState('signed-out')).toBe(true)
    updateMockSession((session) => {
      session.signedIn = true
    })

    expect(applyStartState('signed-out')).toBe(false)

    expect(loadMockSession().signedIn).toBe(true)
  })

  it('start again when the mock is launched in another state, and ignore an unknown name', () => {
    applyStartState('signed-out')

    expect(applyStartState('closed')).toBe(true)
    expect(loadMockSession()).toEqual(sessionOf('closed'))

    history.replaceState(null, '', '/?mock-state=nope')
    expect(applyStartState('closed')).toBe(false)
    expect(location.search).toBe('')
    expect(loadMockSession()).toEqual(sessionOf('closed'))
  })
})

describe('the mock 2S API', () => {
  afterEach(() => resetMockModules())

  it('answers the discovery to anyone', async () => {
    asVisitor()

    expect(await getAuthConfiguration()).toMatchObject({ Provider: 'AuthKit', ClientId: 'client_mock' })
  })

  it('answers 401 to a visitor who is signed out, for each user call', async () => {
    asVisitor()

    await expect(getAccount()).rejects.toEqual(failure(401))
    await expect(getExhibition()).rejects.toEqual(failure(401))
    await expect(getAgreements()).rejects.toEqual(failure(401))
    await expect(joinExhibition(asBusiness())).rejects.toEqual(failure(401))
    expect(loadMockSession().account).toBeNull()
  })

  it('answers 401 without a token, whatever the state', async () => {
    setMockState('member')
    configureStoryteller({ baseUrl: testConfig.apiBaseUrl })

    await expect(getAccount()).rejects.toEqual(failure(401))
  })

  it('knows no account of a signed-in visitor, offers the exhibition, and joins it', async () => {
    setMockState('signed-in')
    asVisitor()

    await expect(getAccount()).rejects.toEqual(failure(404))
    expect(await getExhibition()).toEqual(mockExhibition)

    const joined = await joinExhibition(asBusiness())

    expect(joined).toMatchObject({
      Name: 'Wile E. Visitor',
      AccessMap: { 'fourth-wall.toons-and-tyrants': 'Reader' },
    })
    expect(await getAccount()).toEqual(joined)
  })

  it('gives a member their account, and keeps it over another join', async () => {
    setMockState('member')
    asVisitor()

    const account = await getAccount()

    expect(account.AccessMap).toEqual({ 'fourth-wall.toons-and-tyrants': 'Reader' })
    expect(await joinExhibition()).toEqual(account)
  })

  it('answers 404 for a closed exhibition, and creates nothing', async () => {
    setMockState('closed')
    asVisitor()

    await expect(getExhibition()).rejects.toEqual(failure(404))
    await expect(joinExhibition()).rejects.toEqual(failure(404))
    await expect(getAccount()).rejects.toEqual(failure(404))
  })

  it.each([409, 500])('fails the next join with %s on request, once', async (status) => {
    setMockState('signed-in')
    asVisitor()
    hooks().failNextJoin(status)

    await expect(joinExhibition(asBusiness())).rejects.toEqual(failure(status))
    expect(loadMockSession().account).toBeNull()
    expect(await joinExhibition(asBusiness())).toMatchObject({
      AccessMap: { 'fourth-wall.toons-and-tyrants': 'Reader' },
    })
  })

  it('answers 503 to every call while the platform is down, the discovery too', async () => {
    setMockState('member')
    asVisitor()
    const methods = hooks()

    methods.platformDown()

    await expect(getAuthConfiguration()).rejects.toEqual(failure(503))
    await expect(getAccount()).rejects.toEqual(failure(503))
    await expect(getExhibition()).rejects.toEqual(failure(503))
    await expect(getAgreements()).rejects.toEqual(failure(503))
    await expect(joinExhibition()).rejects.toEqual(failure(503))

    methods.platformDown(false)

    expect(await getAccount()).toMatchObject({ Name: 'Wile E. Visitor' })
  })

  it('has the agreements of production: the version 0.1 of both, and the three addresses', async () => {
    setMockState('signed-in')
    asVisitor()

    expect(await getAgreements()).toEqual({
      CustomerLicense: { Version: '0.1', Url: 'https://42for.software/legal/customer-license-agreement' },
      DataProcessing: { Version: '0.1', Url: 'https://42for.software/legal/data-processing-agreement' },
      PrivacyPolicyUrl: 'https://42for.software/legal/privacy-policy',
    })
    expect(mockAgreements()).toEqual(await getAgreements())
  })

  it('answers the agreements to a member too, as the API does: only the wizard decides whom it asks', async () => {
    setMockState('member')
    asVisitor()

    expect(await getAgreements()).toEqual(mockAgreements())
  })

  it.each<[string, AgreementAcceptanceRequest | undefined]>([
    ['no body', undefined],
    ['the versions alone', { CustomerLicenseVersion: '0.1', DataProcessingVersion: '0.1' }],
    ['no age', { ...asBusiness(), AgeConfirmed: undefined }],
    ['an age that is not confirmed', { ...asBusiness(), AgeConfirmed: false }],
    ['a capacity it does not know', { ...asBusiness(), SignedUpAs: 'business' }],
  ])('refuses a join that would create the account with %s: 400 SignUpIncomplete', async (_what, body) => {
    setMockState('signed-in')
    asVisitor()

    await expect(joinExhibition(body)).rejects.toMatchObject({
      status: 400,
      errorCode: 'SignUpIncomplete',
      message:
        'Say whether the account signs up as a business or as a private person (SignedUpAs: Business or Consumer), and confirm that the person is at least 18 (AgeConfirmed: true).',
    })
    expect(loadMockSession().account).toBeNull()
  })

  it.each<[string, AgreementAcceptanceRequest]>([
    ['an older Customer License Agreement', { ...asBusiness(), CustomerLicenseVersion: '0.0' }],
    ['an older Data Processing Agreement', { ...asBusiness(), DataProcessingVersion: '0.0' }],
    ['no Data Processing Agreement', { ...asBusiness(), DataProcessingVersion: undefined }],
    ['no version at all', { SignedUpAs: 'Business', AgeConfirmed: true }],
  ])('refuses a business that names %s: 409 AgreementVersionsOutdated', async (_what, body) => {
    setMockState('signed-in')
    asVisitor()

    await expect(joinExhibition(body)).rejects.toMatchObject({
      status: 409,
      errorCode: 'AgreementVersionsOutdated',
      message:
        'The agreements changed, or the request did not name them. The current ones are the Customer License Agreement 0.1 and the Data Processing Agreement 0.1: review them (GET v1/access/agreements) and send their versions.',
    })
    expect(loadMockSession().account).toBeNull()
  })

  it('refuses a private person who names an older Customer License Agreement, with their own message', async () => {
    setMockState('signed-in')
    asVisitor()

    await expect(joinExhibition(asPrivatePerson('0.0'))).rejects.toMatchObject({
      status: 409,
      errorCode: 'AgreementVersionsOutdated',
      message:
        'The agreements changed, or the request did not name them. The current one for a private person is the Customer License Agreement 0.1: review it (GET v1/access/agreements) and send its version.',
    })
  })

  it('records the acceptance of a business on the account it creates', async () => {
    setMockState('signed-in')
    asVisitor()

    const account = await joinExhibition(asBusiness())

    expect(account.SignedUpAs).toBe('Business')
    expect(account.Agreements).toEqual([
      {
        CustomerLicenseVersion: '0.1',
        DataProcessingVersion: '0.1',
        AcceptedAt: expect.stringMatching(/^\d{4}-\d{2}-\d{2}T/),
        Path: 'Exhibition',
        SignedUpAs: 'Business',
        AgeConfirmed: true,
      },
    ])
    expect(await getAccount()).toEqual(account)
  })

  it('records the Customer License Agreement alone for a private person, whatever else they sent', async () => {
    setMockState('signed-in')
    asVisitor()

    const account = await joinExhibition({ ...asPrivatePerson(), DataProcessingVersion: '0.0' })

    expect(account.SignedUpAs).toBe('Consumer')
    expect(account.Agreements).toEqual([
      {
        CustomerLicenseVersion: '0.1',
        AcceptedAt: expect.any(String),
        Path: 'Exhibition',
        SignedUpAs: 'Consumer',
        AgeConfirmed: true,
      },
    ])
  })

  it('reads no acceptance for an account that exists, and records none', async () => {
    setMockState('member')
    asVisitor()

    const account = await joinExhibition({ CustomerLicenseVersion: '0.0', SignedUpAs: 'nobody' })

    expect(account.Agreements).toBeUndefined()
    expect(account.SignedUpAs).toBeUndefined()
    expect(account.AccessMap).toEqual({ 'fourth-wall.toons-and-tyrants': 'Reader' })
  })

  it('changes the current versions on request, so the versions of an open page are outdated', async () => {
    setMockState('signed-in')
    asVisitor()

    hooks().changeAgreements()

    expect(await getAgreements()).toEqual(mockAgreements('0.2'))
    await expect(joinExhibition(asBusiness('0.1'))).rejects.toMatchObject({
      status: 409,
      errorCode: 'AgreementVersionsOutdated',
      message: expect.stringContaining('the Customer License Agreement 0.2 and the Data Processing Agreement 0.2'),
    })
    expect(loadMockSession().account).toBeNull()

    expect((await joinExhibition(asBusiness('0.2'))).Agreements).toMatchObject([
      { CustomerLicenseVersion: '0.2', DataProcessingVersion: '0.2' },
    ])
  })

  it('asks for no agreements on request: 404, and a join without a body creates the account', async () => {
    setMockState('signed-in')
    asVisitor()

    hooks().changeAgreements(null)

    await expect(getAgreements()).rejects.toEqual(failure(404))
    const account = await joinExhibition()
    expect(account.AccessMap).toEqual({ 'fourth-wall.toons-and-tyrants': 'Reader' })
    expect(account.Agreements).toBeUndefined()
  })

  it('starts with the version 0.1 again in a fresh state', async () => {
    setMockState('signed-in')
    hooks().changeAgreements('0.7')

    setMockState('signed-in')
    asVisitor()

    expect((await getAgreements()).CustomerLicense.Version).toBe('0.1')
  })

  it('fails the next join on request before it reads the acceptance', async () => {
    setMockState('signed-in')
    asVisitor()

    hooks().failNextJoin(500)

    await expect(joinExhibition()).rejects.toEqual(failure(500))
    await expect(joinExhibition()).rejects.toMatchObject({ status: 400, errorCode: 'SignUpIncomplete' })
  })

  it('is one module per file, with the handlers of all of them', () => {
    // The 2S API, the Director and the applications bring handlers; the actions of one application bring none of
    // their own (defineMockActions): the routes of the applications look them up.
    expect(mockModules.length).toBeGreaterThanOrEqual(3)
    expect(mockHandlers.length).toBeGreaterThanOrEqual(3)
    expect(mockHandlers).toHaveLength(mockModules.reduce((count, module) => count + module.handlers.length, 0))
  })
})

describe('the mock sign-in', () => {
  it('knows nobody while signed out', async () => {
    const auth = createMockAuth()

    expect(auth.kind).toBe('mock')
    expect(auth.getUser()).toBeNull()
    expect(await auth.getAccessToken()).toBeUndefined()
  })

  it('is Wile E. Visitor in every signed-in state', async () => {
    setMockState('signed-in')
    const auth = createMockAuth()

    expect(auth.getUser()).toEqual({
      id: 'user_01MOCKWILEEVISITOR',
      email: 'wile.e.visitor@acme.example',
      name: 'Wile E. Visitor',
    })
    expect(await auth.getAccessToken()).toBe('mock-access-token')
  })

  it('ends a session for a reload too, as AuthKit does', async () => {
    setMockState('member')
    const auth = createMockAuth()
    expect(auth.getUser()).not.toBeNull()

    await auth.endSession()

    // What a reload of the page would find: nobody is signed in, to the SPA and to the mock 2S API alike.
    expect(createMockAuth().getUser()).toBeNull()
    expect(await auth.getAccessToken()).toBeUndefined()
    expect(loadMockSession().signedIn).toBe(false)
  })

  it('gives the return path of a sign-in once, and only a path of this origin', () => {
    const auth = createMockAuth()

    sessionStorage.setItem('2s-exhibition:mock-return-to', '/?step=account&then=/scenarios/kaboom')
    expect(auth.consumeReturnTo()).toBe('/?step=account&then=/scenarios/kaboom')
    expect(auth.consumeReturnTo()).toBeUndefined()

    sessionStorage.setItem('2s-exhibition:mock-return-to', 'https://evil.example/')
    expect(auth.consumeReturnTo()).toBeUndefined()
  })
})
