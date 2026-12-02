import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { setupServer } from 'msw/node'
import {
  configureStoryteller,
  getAccount,
  getAuthConfiguration,
  getExhibition,
  joinExhibition,
} from '@42for.net/2splatform.sdk'
import { mockHandlers, mockModules, resetMockModules } from '@/mock/all-modules'
import { createMockAuth } from '@/mock/auth'
import {
  applyStartState,
  launchState,
  loadMockSession,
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
    await expect(joinExhibition()).rejects.toEqual(failure(401))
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

    const joined = await joinExhibition()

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
    const methods = Object.assign({}, ...mockModules.map((module) => module.methods)) as ExhibitionMock

    methods.failNextJoin(status)

    await expect(joinExhibition()).rejects.toEqual(failure(status))
    expect(loadMockSession().account).toBeNull()
    expect(await joinExhibition()).toMatchObject({ AccessMap: { 'fourth-wall.toons-and-tyrants': 'Reader' } })
  })

  it('answers 503 to every call while the platform is down, the discovery too', async () => {
    setMockState('member')
    asVisitor()
    const methods = Object.assign({}, ...mockModules.map((module) => module.methods)) as ExhibitionMock

    methods.platformDown()

    await expect(getAuthConfiguration()).rejects.toEqual(failure(503))
    await expect(getAccount()).rejects.toEqual(failure(503))
    await expect(getExhibition()).rejects.toEqual(failure(503))
    await expect(joinExhibition()).rejects.toEqual(failure(503))

    methods.platformDown(false)

    expect(await getAccount()).toMatchObject({ Name: 'Wile E. Visitor' })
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
