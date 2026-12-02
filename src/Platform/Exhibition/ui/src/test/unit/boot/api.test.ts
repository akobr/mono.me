import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { getAccount, getAuthConfiguration, getStorytellerConfig } from '@42for.net/2splatform.sdk'
import { apiReadTimeoutMs, apiTimeoutMs, apiWriteTimeoutMs, configureApi } from '@/boot/api'
import { shouldRetry } from '@/boot/query'
import { useSessionStore } from '@/stores/session'
import { testConfig } from '../../config'
import { api, fakeAuth } from '../../helpers'

// The SDK as the exhibition configures it (spec 5.3): a visitor's requests are anonymous, and a 401 never starts a
// sign-in.

const server = setupServer()
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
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

describe('the SDK of the exhibition', () => {
  it('talks to the API of the configuration, with a limit for every request', () => {
    wireApi()

    const config = getStorytellerConfig()
    expect(config.baseUrl).toBe('http://api.test/api')
    expect(config.timeoutMs).toBe(apiTimeoutMs)
    expect(apiTimeoutMs({ method: 'GET' })).toBe(apiReadTimeoutMs)
    expect(apiTimeoutMs({ method: 'HEAD' })).toBe(apiReadTimeoutMs)
    expect(apiTimeoutMs({ method: 'POST' })).toBe(apiWriteTimeoutMs)
    expect(apiReadTimeoutMs).toBe(30_000)
    expect(apiWriteTimeoutMs).toBe(120_000)
  })

  it('sends the discovery of a visitor without a token', async () => {
    const seen: (string | null)[] = []
    server.use(
      http.get(`${api}/auth/configuration`, ({ request }) => {
        seen.push(request.headers.get('Authorization'))
        return HttpResponse.json({ Provider: 'AuthKit', ClientId: 'client_test' })
      }),
    )
    const auth = fakeAuth(null)
    const session = wireApi()
    await session.boot(async () => auth)

    await getAuthConfiguration()

    expect(seen).toEqual([null])
    expect(auth.getAccessToken).not.toHaveBeenCalled()
  })

  it('never signs a visitor in, whatever answers 401', async () => {
    const seen: (string | null)[] = []
    server.use(
      http.get(`${api}/access/account`, ({ request }) => {
        seen.push(request.headers.get('Authorization'))
        return new HttpResponse(null, { status: 401 })
      }),
    )
    const auth = fakeAuth(null)
    const session = wireApi()
    await session.boot(async () => auth)

    // No page makes a user call for a visitor; if one did, the 401 would be its own failure and nothing more.
    await expect(getAccount()).rejects.toMatchObject({ status: 401 })

    expect(seen).toEqual([null, null])
    expect(session.status).toBe('signedOut')
    expect(session.notice).toBeUndefined()
    expect(auth.signIn).not.toHaveBeenCalled()
    expect(auth.signUp).not.toHaveBeenCalled()
  })

  it('sends no token while the sign-in still boots', async () => {
    const session = wireApi()
    const auth = fakeAuth()
    void session.boot(() => new Promise(() => {}))

    expect(session.status).toBe('loading')
    expect(await session.getAccessToken({ forceRefresh: true })).toBeUndefined()
    expect(auth.getAccessToken).not.toHaveBeenCalled()
  })
})

describe('the retries of a query', () => {
  const failure = (status: number) => Object.assign(new Error(`status ${status}`), { status })

  it('tries a failed read once more, but never a 4xx', () => {
    expect(shouldRetry(0, failure(502))).toBe(true)
    expect(shouldRetry(0, new TypeError('offline'))).toBe(true)
    expect(shouldRetry(1, failure(502))).toBe(false)
    expect(shouldRetry(0, failure(404))).toBe(false)
    expect(shouldRetry(0, failure(429))).toBe(false)
  })

  it('reads the status of any client, the SDK and the backends alike', () => {
    expect(shouldRetry(0, { status: 409, code: 'StageBusy' })).toBe(false)
    expect(shouldRetry(0, { status: 503, code: 'PlatformUnavailable' })).toBe(true)
    expect(shouldRetry(0, vi.fn())).toBe(true)
  })
})
