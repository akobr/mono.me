import { afterEach, vi } from 'vitest'

/**
 * A stand-in for `fetch` whose answers a test writes itself and whose time a test moves: for the clients and the
 * polling, where the test decides when an answer comes, or that none does. (A test of a page uses the mock of the
 * SPA instead: `useMockBackends()` of test/mock-backends.ts.)
 *
 *   const backend = fakeBackends()
 *   backend.get('http://crm.test/', () => json({ app: 'crm', version: '1' }))
 *   backend.get('http://crm.test/api/tenants', () => json(tenants))
 *   backend.count('GET http://crm.test/api/tenants')
 */

/** A call that the code under test made. */
export interface FakeCall {
  method: string
  url: string
  headers: Headers
  /** The JSON body, parsed; undefined without one. */
  body: unknown
}

/** What a route answers: a response, a promise of one, or `never()` for a service that does not answer. */
export type FakeAnswer = (call: FakeCall) => Response | Promise<Response>

/** A JSON answer. */
export function json(body: unknown, status = 200, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
}

/** A problem document as the backends write it. */
export function problem(status: number, code: string, detail: string, extras: Record<string, unknown> = {}): Response {
  return new Response(JSON.stringify({ type: 'about:blank', title: 'Problem', status, code, detail, ...extras }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  })
}

/** No answer at all: the call hangs until its caller gives up. */
export const never = (): Promise<Response> => new Promise<Response>(() => {})

/** The network failed. */
export const networkFailure = (): Promise<Response> => Promise.reject(new TypeError('Failed to fetch'))

/** A promise that the test settles itself. */
export function deferred<T = Response>() {
  let resolve!: (value: T) => void
  let reject!: (reason: unknown) => void
  const promise = new Promise<T>((onResolve, onReject) => {
    resolve = onResolve
    reject = onReject
  })
  return { promise, resolve, reject }
}

export interface FakeBackends {
  /** Every call so far, the oldest first. */
  readonly calls: FakeCall[]
  /** Sets, or replaces, the answer of a route. */
  on(method: 'GET' | 'POST', url: string, answer: FakeAnswer): void
  get(url: string, answer: FakeAnswer): void
  post(url: string, answer: FakeAnswer): void
  /** How many calls a route got: `count('GET http://crm.test/api/tenants')`. */
  count(route: string): number
  /** The calls of a route. */
  callsOf(route: string): FakeCall[]
  /** Forgets the calls, not the routes. */
  clearCalls(): void
}

/**
 * Replaces `fetch` until the end of the test. A call of a route that the test did not set fails the way the network
 * does, and is listed among the calls.
 */
export function fakeBackends(): FakeBackends {
  const calls: FakeCall[] = []
  const routes = new Map<string, FakeAnswer>()
  const routeOf = (method: string, url: string) => `${method.toUpperCase()} ${url}`

  const fetchMock = async (input: RequestInfo | URL, init: RequestInit = {}): Promise<Response> => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
    const method = (init.method ?? 'GET').toUpperCase()
    const call: FakeCall = {
      method,
      url,
      headers: new Headers(init.headers),
      body: typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : undefined,
    }
    calls.push(call)

    const answer = routes.get(routeOf(method, url))
    if (!answer) {
      throw new TypeError(`Failed to fetch (the test has no route ${routeOf(method, url)})`)
    }

    // A call that is given up ends as the real fetch does.
    const signal = init.signal ?? undefined
    const aborted = new Promise<never>((_resolve, reject) => {
      const abort = () => reject(new DOMException('The operation was aborted.', 'AbortError'))
      if (signal?.aborted) {
        abort()
      } else {
        signal?.addEventListener('abort', abort, { once: true })
      }
    })

    return await Promise.race([Promise.resolve().then(() => answer(call)), aborted])
  }

  vi.stubGlobal('fetch', vi.fn(fetchMock))

  const backends: FakeBackends = {
    calls,
    on: (method, url, answer) => void routes.set(routeOf(method, url), answer),
    get: (url, answer) => backends.on('GET', url, answer),
    post: (url, answer) => backends.on('POST', url, answer),
    callsOf: (route) => calls.filter((call) => routeOf(call.method, call.url) === route),
    count: (route) => backends.callsOf(route).length,
    clearCalls: () => void calls.splice(0),
  }
  return backends
}

// A test that forgot nothing: the real fetch is back for the next one.
afterEach(() => {
  vi.unstubAllGlobals()
})
