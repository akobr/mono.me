import { createClient, LoginRequiredError, NoSessionError, type User } from '@workos-inc/authkit-js'
import { getAuthConfiguration, type AuthConfiguration } from '@42for.net/2splatform.sdk'
import { isLocalhost, type AppConfig } from './app-config'
import { safeReturnTo } from '@/utils/return-to'

export interface AuthUser {
  id: string
  email: string
  name: string
  pictureUrl?: string
}

export interface SignInOptions {
  /** Same-origin path to return to after the redirect. */
  returnTo?: string
}

export interface AuthService {
  readonly kind: 'authkit' | 'mock'
  getUser(): AuthUser | null
  getAccessToken(options?: { forceRefresh?: boolean }): Promise<string | undefined>
  /** Redirects to the sign-in of AuthKit. Only the buttons of the wizard call it. */
  signIn(options?: SignInOptions): Promise<void>
  /** Redirects to the sign-up of AuthKit: a new account, which sets up an authenticator app. */
  signUp(options?: SignInOptions): Promise<void>
  signOut(returnTo: string): Promise<void>
  /**
   * Ends the session where the visitor is, without leaving the page: what this browser keeps of it goes, the refresh
   * stops, and AuthKit is told. For a session that the exhibition ended itself (a 401 that survived a refresh): the
   * client would otherwise still hold it, and a reload would sign the same person in again.
   */
  endSession(): Promise<void>
  /** The returnTo of the completed redirect, read once by the /callback page. */
  consumeReturnTo(): string | undefined
}

export interface AuthHooks {
  /**
   * The session ended behind the visitor's back: a refresh of the token failed for good. The exhibition says so and
   * goes on signed out; it never redirects to the sign-in by itself.
   */
  onSessionLost: () => void
}

/** Why the sign-in cannot work in this deployment, in words a visitor can read. */
export class AuthUnavailableError extends Error {}

/** The state of a sign-in: where to return. */
export interface SignInState {
  returnTo: string
}

/** The state of a sign-in with these options: a same-origin path, or the wizard. */
export function signInState(options: SignInOptions = {}): SignInState {
  return { returnTo: safeReturnTo(options.returnTo) ?? '/' }
}

const configurationCacheKey = (apiBaseUrl: string) => `2s-exhibition:auth-configuration:${apiBaseUrl}`

/** How long a tab keeps the discovery, so a reload does not ask a sleeping API again. */
export const authConfigurationCacheMs = 5 * 60_000

/** The discovery in sessionStorage, with when it was read (milliseconds since the epoch). */
interface CachedAuthConfiguration {
  storedAt: number
  configuration: AuthConfiguration
}

/** The cached discovery while younger than authConfigurationCacheMs; anything else (a bad entry) is none. */
function cachedConfiguration(key: string, now: number): AuthConfiguration | undefined {
  try {
    const cached = JSON.parse(sessionStorage.getItem(key) ?? 'null') as Partial<CachedAuthConfiguration> | null
    const age = typeof cached?.storedAt === 'number' ? now - cached.storedAt : Number.NaN
    return age >= 0 && age < authConfigurationCacheMs ? cached?.configuration : undefined
  } catch {
    return undefined
  }
}

/** GET v1/auth/configuration (anonymous), cached in sessionStorage for authConfigurationCacheMs. */
export async function loadAuthConfiguration(config: AppConfig): Promise<AuthConfiguration> {
  const key = configurationCacheKey(config.apiBaseUrl)
  const cached = cachedConfiguration(key, Date.now())

  if (cached) {
    return cached
  }

  const configuration = await getAuthConfiguration()
  sessionStorage.setItem(key, JSON.stringify({ storedAt: Date.now(), configuration } satisfies CachedAuthConfiguration))
  return configuration
}

export const toAuthUser = (user: User): AuthUser => ({
  id: user.id,
  email: user.email,
  name: [user.firstName, user.lastName].filter(Boolean).join(' ') || user.email,
  pictureUrl: user.profilePictureUrl ?? undefined,
})

/**
 * Creates the AuthKit client with the client id of the API's discovery: the exhibition signs people in with the admin
 * UI's WorkOS application. It runs in the background of a mounted app, so a visitor who never signs in waits for
 * nothing; a failure (the API does not answer, another provider, a deployment without an AuthKit domain) is thrown and
 * leaves the sign-in unavailable, with Retry.
 *
 * Without a custom AuthKit domain the refresh token lives in localStorage (devMode), so that is allowed on localhost,
 * and on a deployed host only when its configuration opts in with authLocalStorageSession (a stopgap until the custom
 * domain exists).
 */
export async function createAuth(config: AppConfig, hooks: AuthHooks): Promise<AuthService> {
  const configuration = await loadAuthConfiguration(config)

  if (configuration.Provider !== 'AuthKit') {
    throw new AuthUnavailableError(
      `This platform signs people in with ${configuration.Provider ?? 'an unknown provider'}, which the exhibition does not support.`,
    )
  }

  if (!configuration.ClientId) {
    throw new AuthUnavailableError('The platform reports AuthKit without a client ID.')
  }

  const local = isLocalhost()
  const localStorageSession = !local && !config.authApiHostname && config.authLocalStorageSession === true

  if (!local && !config.authApiHostname && !localStorageSession) {
    throw new AuthUnavailableError(
      'authApiHostname is missing in /app-config.json. Deployed environments must use a custom AuthKit domain, ' +
        'or opt in to a localStorage session with authLocalStorageSession.',
    )
  }

  let returnTo: string | undefined

  const client = await createClient(configuration.ClientId, {
    apiHostname: local ? undefined : config.authApiHostname,
    devMode: local || localStorageSession,
    redirectUri: `${location.origin}/callback`,
    onRedirectCallback: ({ state }) => {
      returnTo = safeReturnTo(state?.returnTo)
    },
    // The admin UI signs in again here. A visitor of the exhibition may be in the middle of an application that
    // needs no account, so the session only ends.
    onRefreshFailure: () => hooks.onSessionLost(),
  })

  const getAccessToken = async (options?: { forceRefresh?: boolean }) => {
    if (!client.getUser()) {
      return undefined
    }

    try {
      return await client.getAccessToken({ forceRefresh: options?.forceRefresh })
    } catch (error) {
      if (error instanceof LoginRequiredError) {
        return undefined
      }
      throw error
    }
  }

  return {
    kind: 'authkit',
    getUser: () => {
      const user = client.getUser()
      return user ? toAuthUser(user) : null
    },
    getAccessToken,
    signIn: (options) => client.signIn({ state: signInState(options) }),
    signUp: (options) => client.signUp({ state: signInState(options) }),
    signOut: async (target) => {
      try {
        client.signOut({ returnTo: target })
      } catch (error) {
        if (!(error instanceof NoSessionError)) {
          throw error
        }
        location.assign(target)
      }
    },
    endSession: async () => {
      try {
        await client.signOut({ navigate: false })
      } catch (error) {
        // A refresh that failed already took the session away: there is nothing left to end.
        if (!(error instanceof NoSessionError)) {
          throw error
        }
      }
    },
    consumeReturnTo: () => {
      const value = returnTo
      returnTo = undefined
      return value
    },
  }
}
