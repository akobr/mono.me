import type { Account, CurrentAgreements, Exhibition } from '@42for.net/2splatform.sdk'

/**
 * The states of the mock: who the visitor is to the 2S API. `?mock-state=<name>` in the address picks one at a page
 * load; the tab then keeps it, with what the visitor did since (a sign-in, a join), in sessionStorage.
 * build/mock-state.ts has the same list for `npm run dev:mock -- --state=<name>`; a unit test keeps them equal.
 */
export const mockStates = ['signed-out', 'signed-in', 'member', 'closed'] as const

export type MockState = (typeof mockStates)[number]

export const defaultMockState: MockState = 'signed-out'

export const isMockState = (value: unknown): value is MockState =>
  typeof value === 'string' && (mockStates as readonly string[]).includes(value)

/** The fake visitor of the mock sign-in. */
export const mockVisitor = {
  id: 'user_01MOCKWILEEVISITOR',
  email: 'wile.e.visitor@acme.example',
  name: 'Wile E. Visitor',
} as const

/** The exhibition as production configures it, with the description of the data set's project. */
export const mockExhibition: Required<Exhibition> = {
  Organization: 'fourth-wall',
  Project: 'toons-and-tyrants',
  Description:
    'Toons & Tyrants: Fourth Wall Software delivers CRM, HR, CAD and Social solutions to Acme Corp and Globex.',
}

export const mockExhibitionKey = `${mockExhibition.Organization}.${mockExhibition.Project}`

/** The version of both agreements that the mock starts with, as production's. */
export const mockAgreementsVersion = '0.1'

/** The agreements of the mock at a version, with the addresses that production names. */
export const mockAgreements = (version: string = mockAgreementsVersion): Required<CurrentAgreements> => ({
  CustomerLicense: { Version: version, Url: 'https://42for.software/legal/customer-license-agreement' },
  DataProcessing: { Version: version, Url: 'https://42for.software/legal/data-processing-agreement' },
  PrivacyPolicyUrl: 'https://42for.software/legal/privacy-policy',
})

/** What the mock 2S API knows about the visitor. */
export interface MockSession {
  signedIn: boolean
  /** The account of the visitor; null until a join creates it (GET v1/access/account answers 404). */
  account: Account | null
  /** False: the exhibition is closed, and both of its routes answer 404. */
  offered: boolean
  /** The status the next join answers instead of joining; cleared by that join. */
  joinFailure?: number
  /** The current version of both agreements; null: the mock asks for none. Without it, mockAgreementsVersion. */
  agreementsVersion?: string | null
  /** True: the platform is down, and every call of the mock 2S API answers 503, the discovery too. */
  down?: boolean
}

const memberAccount = (): Account => ({
  Id: mockVisitor.id,
  UserName: mockVisitor.email,
  Name: mockVisitor.name,
  AccessMap: { [mockExhibitionKey]: 'Reader' },
})

/** The session a state starts with. */
export function sessionOf(state: MockState): MockSession {
  switch (state) {
    case 'signed-out':
      return { signedIn: false, account: null, offered: true }
    case 'signed-in':
      return { signedIn: true, account: null, offered: true }
    case 'member':
      return { signedIn: true, account: memberAccount(), offered: true }
    case 'closed':
      return { signedIn: true, account: null, offered: false }
  }
}

const sessionKey = '2s-exhibition:mock-session'
const launchKey = '2s-exhibition:mock-launch'

export function loadMockSession(): MockSession {
  try {
    const stored = JSON.parse(sessionStorage.getItem(sessionKey) ?? 'null') as MockSession | null
    if (stored && typeof stored.signedIn === 'boolean') {
      return stored
    }
  } catch {
    // a broken entry: start over
  }
  return sessionOf(defaultMockState)
}

export function saveMockSession(session: MockSession): void {
  sessionStorage.setItem(sessionKey, JSON.stringify(session))
}

/** Changes the stored session in place. */
export function updateMockSession(change: (session: MockSession) => void): MockSession {
  const session = loadMockSession()
  change(session)
  saveMockSession(session)
  return session
}

export function setMockState(state: MockState): void {
  saveMockSession(sessionOf(state))
}

/** The state of the launch (`npm run dev:mock -- --state=<name>`, VITE_MOCK_STATE); anything else is the default. */
export const launchState = (value: unknown): MockState => (isMockState(value) ? value : defaultMockState)

/**
 * Picks the state of a page load, once: a valid `?mock-state=<name>` first, then the state of the launch when the tab
 * has none yet or last started with another launch (a restart with another option takes effect at the next reload),
 * else the tab's own session with what the visitor did. The parameter leaves the address, so a reload, or the return
 * of a sign-in, does not start the state again. Returns true when a state started fresh.
 */
export function applyStartState(launch: MockState, address: URL = new URL(location.href)): boolean {
  const asked = address.searchParams.get('mock-state')
  const previousLaunch = sessionStorage.getItem(launchKey)
  sessionStorage.setItem(launchKey, launch)

  // Only the parameter goes: the rest of the query stays as it was typed, not as URLSearchParams would write it again.
  const query = address.search.slice(1).split('&')
  const kept = query.filter((part) => part !== 'mock-state' && !part.startsWith('mock-state='))
  if (kept.length !== query.length) {
    const search = kept.length > 0 ? `?${kept.join('&')}` : ''
    history.replaceState(history.state, '', `${address.pathname}${search}${address.hash}`)
  }

  if (isMockState(asked)) {
    setMockState(asked)
    return true
  }

  if (sessionStorage.getItem(sessionKey) === null || previousLaunch !== launch) {
    setMockState(launch)
    return true
  }

  return false
}
