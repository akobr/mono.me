import { afterAll, afterEach, beforeAll, beforeEach } from 'vitest'
import { setupServer, type SetupServer } from 'msw/node'
import { setAppConfig, type AppConfig } from '@/boot/app-config'
import { createMockHooks, mockHandlers, resetMockModules } from '@/mock/all-modules'
import { createMockAuth } from '@/mock/auth'
import { setMockState, type MockState } from '@/mock/state'
import { testConfig } from './config'
import { bootSession } from './helpers'

/**
 * The mock of the SPA (app/mock: the 2S API, the Director and the four applications) as the backends of a unit
 * test, in msw/node: the same handlers that answer in the browser of `npm run dev:mock` and of the e2e tests. A
 * test of a page or of a component that calls a backend uses it, so the test sees what the browser will see.
 *
 *   const server = useMockBackends('member')   // at the top of a test file
 *
 * The mock keeps what it knows in sessionStorage, which the test setup empties after every test, and it reads the
 * clock when it answers, so a test may use fake timers (`vi.useFakeTimers({ toFake: ['Date'] })` keeps the timers of
 * msw real and only moves the clock).
 */

/** The addresses of the mock's backends, as .env.e2e names them; the 2S API stays where every test has it. */
export const mockConfig: AppConfig = {
  ...testConfig,
  directorUrl: 'http://mock.test/mock/director',
  apps: {
    cad: 'http://mock.test/mock/cad',
    crm: 'http://mock.test/mock/crm',
    hr: 'http://mock.test/mock/hr',
    social: 'http://mock.test/mock/social',
  },
  environmentName: 'mock',
}

/**
 * Starts the mock for every test of the file, with the visitor in `state`, and points the app at it. Returns the
 * msw server, for a test that overrides a route with `server.use(...)`.
 */
export function useMockBackends(state: MockState = 'signed-out'): SetupServer {
  const server = setupServer(...mockHandlers)

  beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
  // After the beforeEach of test/setup.ts, which sets the plain test configuration.
  beforeEach(() => {
    setAppConfig({ config: mockConfig })
    setMockState(state)
  })
  afterEach(() => {
    server.resetHandlers()
    resetMockModules()
  })
  afterAll(() => server.close())

  return server
}

/** The hooks that the mock puts on `window.exhibitionMock` in the browser: `mockHooks().setHold(3)`. */
export const mockHooks = (): ExhibitionMock => createMockHooks('signed-out')

/**
 * Boots the session of the SPA with the mock's fake sign-in: the visitor of the mock's state, with the token the
 * mock Director takes. Without it nobody is signed in to the SPA, whatever the state of the mock says.
 */
export const bootMockSession = () => bootSession(createMockAuth())
