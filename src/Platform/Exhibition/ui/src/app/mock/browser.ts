import { setupWorker } from 'msw/browser'
import { createMockHooks, mockHandlers, resetMockModules } from './all-modules'
import { applyStartState, launchState } from './state'

/**
 * Starts MSW in the browser with the handlers of every mock module, and puts the hooks of the mock on
 * window.exhibitionMock. Runs before the router starts, so the router never sees `?mock-state=` in the address.
 */
export async function startMockApi(): Promise<void> {
  const launch = launchState(import.meta.env.VITE_MOCK_STATE)

  if (applyStartState(launch)) {
    resetMockModules()
  }

  const worker = setupWorker(...mockHandlers)
  await worker.start({ onUnhandledRequest: 'bypass', quiet: true, serviceWorker: { url: '/mockServiceWorker.js' } })

  window.exhibitionMock = createMockHooks(launch)
}
