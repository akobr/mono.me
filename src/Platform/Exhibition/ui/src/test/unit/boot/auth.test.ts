import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AuthConfiguration } from '@42for.net/2splatform.sdk'
import {
  AuthUnavailableError,
  authConfigurationCacheMs,
  createAuth,
  loadAuthConfiguration,
  signInState,
} from '@/boot/auth'
import { testConfig } from '../../config'

// The discovery's request, for the reads the cache does not answer.
const discovery = vi.hoisted(() => ({
  get: vi.fn(async (): Promise<unknown> => ({ Provider: 'AuthKit', ClientId: 'client_test' })),
}))
vi.mock('@42for.net/2splatform.sdk', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@42for.net/2splatform.sdk')>()),
  getAuthConfiguration: discovery.get,
}))

const host = vi.hoisted(() => ({ local: true }))
vi.mock('@/boot/app-config', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@/boot/app-config')>()),
  isLocalhost: () => host.local,
}))

// authkit-js is mocked: createClient resolves a fake client, and its error classes stay classes, so the service's
// instanceof checks work.
const authkit = vi.hoisted(() => {
  class NoSessionError extends Error {}
  class LoginRequiredError extends Error {}

  const client = {
    getUser: vi.fn((): unknown => null),
    getAccessToken: vi.fn(async (_options?: unknown) => 'token'),
    signIn: vi.fn(async (_options?: unknown) => {}),
    signUp: vi.fn(async (_options?: unknown) => {}),
    signOut: vi.fn((_options?: unknown) => {}),
  }

  interface Options {
    apiHostname?: string
    devMode?: boolean
    redirectUri?: string
    onRedirectCallback?: (params: { state?: unknown }) => void
    onRefreshFailure?: (args: { signIn: () => Promise<void> }) => void
  }

  // The client id and the options of the last createClient.
  const created: { clientId?: string; options?: Options } = {}

  return {
    NoSessionError,
    LoginRequiredError,
    client,
    created,
    createClient: vi.fn(async (clientId: string, options: Options) => {
      created.clientId = clientId
      created.options = options
      return client
    }),
  }
})

vi.mock('@workos-inc/authkit-js', () => ({
  createClient: authkit.createClient,
  NoSessionError: authkit.NoSessionError,
  LoginRequiredError: authkit.LoginRequiredError,
}))

const user = {
  id: 'user_1',
  email: 'wile@acme.example',
  firstName: 'Wile E.',
  lastName: 'Visitor',
  profilePictureUrl: null,
}

const hooks = () => ({ onSessionLost: vi.fn() })

beforeEach(() => {
  host.local = true
  discovery.get.mockClear()
  discovery.get.mockImplementation(async () => ({ Provider: 'AuthKit', ClientId: 'client_test' }))
  authkit.createClient.mockClear()
  authkit.client.getUser.mockReset().mockReturnValue(null)
  authkit.client.getAccessToken.mockReset().mockResolvedValue('token')
  authkit.client.signIn.mockClear()
  authkit.client.signUp.mockClear()
  authkit.client.signOut.mockReset()
})

describe('the state of a sign-in', () => {
  it('carries a same-origin path', () => {
    expect(signInState({ returnTo: '/?step=account&then=/scenarios/kaboom' })).toEqual({
      returnTo: '/?step=account&then=/scenarios/kaboom',
    })
    expect(signInState({ returnTo: '/apps/crm?tenant=exe.acme.crm.rocket-skates' })).toEqual({
      returnTo: '/apps/crm?tenant=exe.acme.crm.rocket-skates',
    })
  })

  it('falls back to the wizard for anything else', () => {
    expect(signInState()).toEqual({ returnTo: '/' })
    expect(signInState({ returnTo: 'https://evil.example/' })).toEqual({ returnTo: '/' })
    expect(signInState({ returnTo: '//evil.example' })).toEqual({ returnTo: '/' })
    expect(signInState({ returnTo: 'javascript:alert(1)' })).toEqual({ returnTo: '/' })
  })
})

describe('the discovery', () => {
  it('is asked once per tab and kept in sessionStorage', async () => {
    const first = await loadAuthConfiguration(testConfig)
    const second = await loadAuthConfiguration(testConfig)

    expect(first).toEqual({ Provider: 'AuthKit', ClientId: 'client_test' })
    expect(second).toEqual(first)
    expect(discovery.get).toHaveBeenCalledOnce()
  })

  it('is asked again once the cached one is too old, or broken', async () => {
    const now = vi.spyOn(Date, 'now')
    now.mockReturnValue(1_000_000)
    await loadAuthConfiguration(testConfig)

    now.mockReturnValue(1_000_000 + authConfigurationCacheMs)
    await loadAuthConfiguration(testConfig)
    expect(discovery.get).toHaveBeenCalledTimes(2)

    sessionStorage.setItem(`2s-exhibition:auth-configuration:${testConfig.apiBaseUrl}`, '{broken')
    await loadAuthConfiguration(testConfig)
    expect(discovery.get).toHaveBeenCalledTimes(3)
  })
})

describe('createAuth', () => {
  it('creates the AuthKit client of the API with the callback of this origin', async () => {
    await createAuth(testConfig, hooks())

    expect(authkit.created.clientId).toBe('client_test')
    expect(authkit.created.options).toMatchObject({
      redirectUri: `${location.origin}/callback`,
      devMode: true,
      apiHostname: undefined,
    })
  })

  it('uses the custom AuthKit domain on a deployed host', async () => {
    host.local = false

    await createAuth({ ...testConfig, authApiHostname: 'auth.42for.net' }, hooks())

    expect(authkit.created.options).toMatchObject({ apiHostname: 'auth.42for.net', devMode: false })
  })

  it('keeps the session in localStorage on a deployed host only when its configuration opts in', async () => {
    host.local = false

    await createAuth({ ...testConfig, authLocalStorageSession: true }, hooks())
    expect(authkit.created.options).toMatchObject({ apiHostname: undefined, devMode: true })

    authkit.createClient.mockClear()
    await expect(createAuth(testConfig, hooks())).rejects.toBeInstanceOf(AuthUnavailableError)
    await expect(createAuth(testConfig, hooks())).rejects.toThrow('authApiHostname is missing')
    expect(authkit.createClient).not.toHaveBeenCalled()
  })

  it('is unavailable for another provider, without a client ID, and when the API does not answer', async () => {
    discovery.get.mockImplementation(async (): Promise<AuthConfiguration> => ({ Provider: 'Keycloak' }))
    await expect(createAuth(testConfig, hooks())).rejects.toThrow(
      'This platform signs people in with Keycloak, which the exhibition does not support.',
    )

    sessionStorage.clear()
    discovery.get.mockImplementation(async (): Promise<AuthConfiguration> => ({ Provider: 'AuthKit' }))
    await expect(createAuth(testConfig, hooks())).rejects.toBeInstanceOf(AuthUnavailableError)

    sessionStorage.clear()
    discovery.get.mockImplementation(async () => {
      throw new Error('The platform is asleep.')
    })
    await expect(createAuth(testConfig, hooks())).rejects.toThrow('The platform is asleep.')
    expect(authkit.createClient).not.toHaveBeenCalled()
  })

  it('ends the session when a refresh fails, and never signs in again by itself', async () => {
    const sessionHooks = hooks()
    await createAuth(testConfig, sessionHooks)
    const signIn = vi.fn(async () => {})

    authkit.created.options!.onRefreshFailure!({ signIn })

    expect(sessionHooks.onSessionLost).toHaveBeenCalledOnce()
    expect(signIn).not.toHaveBeenCalled()
    expect(authkit.client.signIn).not.toHaveBeenCalled()
  })

  it('signs in and signs up with a safe return path as the state', async () => {
    const auth = await createAuth(testConfig, hooks())

    await auth.signIn({ returnTo: '/?step=account&then=/scenarios/kaboom' })
    await auth.signUp({ returnTo: 'https://evil.example/' })
    await auth.signUp()

    expect(authkit.client.signIn).toHaveBeenCalledExactlyOnceWith({
      state: { returnTo: '/?step=account&then=/scenarios/kaboom' },
    })
    expect(authkit.client.signUp.mock.calls).toEqual([[{ state: { returnTo: '/' } }], [{ state: { returnTo: '/' } }]])
  })

  it('returns to the path of the state, read once, and ignores a hostile one', async () => {
    const auth = await createAuth(testConfig, hooks())

    authkit.created.options!.onRedirectCallback!({ state: { returnTo: '/?step=account' } })
    expect(auth.consumeReturnTo()).toBe('/?step=account')
    expect(auth.consumeReturnTo()).toBeUndefined()

    authkit.created.options!.onRedirectCallback!({ state: { returnTo: '//evil.example/path' } })
    expect(auth.consumeReturnTo()).toBeUndefined()
    authkit.created.options!.onRedirectCallback!({ state: null })
    expect(auth.consumeReturnTo()).toBeUndefined()
  })

  it('gives the visitor no token and does not ask AuthKit for one', async () => {
    const auth = await createAuth(testConfig, hooks())

    expect(auth.getUser()).toBeNull()
    expect(await auth.getAccessToken()).toBeUndefined()
    expect(await auth.getAccessToken({ forceRefresh: true })).toBeUndefined()
    expect(authkit.client.getAccessToken).not.toHaveBeenCalled()
  })

  it('gives the signed-in person their name and token', async () => {
    authkit.client.getUser.mockReturnValue(user)
    const auth = await createAuth(testConfig, hooks())

    expect(auth.getUser()).toEqual({
      id: 'user_1',
      email: 'wile@acme.example',
      name: 'Wile E. Visitor',
      pictureUrl: undefined,
    })
    expect(await auth.getAccessToken({ forceRefresh: true })).toBe('token')
    expect(authkit.client.getAccessToken).toHaveBeenCalledExactlyOnceWith({ forceRefresh: true })
  })

  it('gives no token when AuthKit asks for a login, and passes any other failure on', async () => {
    authkit.client.getUser.mockReturnValue(user)
    const auth = await createAuth(testConfig, hooks())

    authkit.client.getAccessToken.mockRejectedValueOnce(new authkit.LoginRequiredError())
    expect(await auth.getAccessToken()).toBeUndefined()

    authkit.client.getAccessToken.mockRejectedValueOnce(new Error('The network is down.'))
    await expect(auth.getAccessToken()).rejects.toThrow('The network is down.')
  })

  it('signs out through AuthKit, back to the given address', async () => {
    const auth = await createAuth(testConfig, hooks())

    await auth.signOut('http://localhost:5183/')

    expect(authkit.client.signOut).toHaveBeenCalledExactlyOnceWith({ returnTo: 'http://localhost:5183/' })
  })

  it('passes a failure of the sign-out on, except a missing session', async () => {
    const auth = await createAuth(testConfig, hooks())

    authkit.client.signOut.mockImplementationOnce(() => {
      throw new Error('The sign-out failed.')
    })
    await expect(auth.signOut('http://localhost:5183/')).rejects.toThrow('The sign-out failed.')
  })

  it('ends a session where the visitor is: AuthKit forgets it, and the page does not leave', async () => {
    const auth = await createAuth(testConfig, hooks())
    authkit.client.signOut.mockResolvedValueOnce(undefined as never)

    await auth.endSession()

    expect(authkit.client.signOut).toHaveBeenCalledExactlyOnceWith({ navigate: false })
  })

  it('has nothing to end after a refresh that failed, and passes any other failure on', async () => {
    const auth = await createAuth(testConfig, hooks())

    authkit.client.signOut.mockRejectedValueOnce(new authkit.NoSessionError() as never)
    await expect(auth.endSession()).resolves.toBeUndefined()

    authkit.client.signOut.mockRejectedValueOnce(new Error('The sign-out failed.') as never)
    await expect(auth.endSession()).rejects.toThrow('The sign-out failed.')
  })
})
