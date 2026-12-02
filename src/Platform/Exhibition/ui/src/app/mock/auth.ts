import { signInState, type AuthService, type SignInOptions } from '@/boot/auth'
import { safeReturnTo } from '@/utils/return-to'
import { loadMockSession, mockVisitor, updateMockSession } from './state'

const returnToKey = '2s-exhibition:mock-return-to'

/**
 * Fake sign-in for the e2e mode. Whether the visitor is signed in is the mock's session (app/mock/state.ts), which
 * the mock 2S API reads too. Signing in and signing up go through /callback like the real redirect, and both make
 * the same visitor, Wile E. Visitor, who has no account until the join creates one.
 */
export function createMockAuth(): AuthService {
  const signedIn = () => loadMockSession().signedIn

  const redirect = async (options?: SignInOptions) => {
    updateMockSession((session) => {
      session.signedIn = true
    })
    sessionStorage.setItem(returnToKey, signInState(options).returnTo)
    location.assign('/callback')
  }

  return {
    kind: 'mock',
    getUser: () => (signedIn() ? { ...mockVisitor } : null),
    getAccessToken: async () => (signedIn() ? 'mock-access-token' : undefined),
    signIn: redirect,
    signUp: redirect,
    signOut: async (target) => {
      updateMockSession((session) => {
        session.signedIn = false
      })
      location.assign(target)
    },
    // As AuthKit: the session is gone for a reload too, and the page stays where it is.
    endSession: async () => {
      updateMockSession((session) => {
        session.signedIn = false
      })
    },
    consumeReturnTo: () => {
      const value = sessionStorage.getItem(returnToKey)
      sessionStorage.removeItem(returnToKey)
      return safeReturnTo(value)
    },
  }
}
