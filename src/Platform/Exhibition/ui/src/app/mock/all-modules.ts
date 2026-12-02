import type { MockModule } from './registry'
import { setMockState, type MockState } from './state'

// Every file of ./modules is a part of the mock. A new backend's mock is a new file there; nothing here changes.
const files = import.meta.glob<{ default: MockModule }>('./modules/*.ts', { eager: true })

/** The modules of the mock in the order of their file names, which is the matching order of their handlers. */
export const mockModules: readonly MockModule[] = Object.keys(files)
  .toSorted()
  .map((path) => files[path]!.default)

/** Every hand-written handler of the mock: the 2S API, and what the other modules add. */
export const mockHandlers = mockModules.flatMap((module) => module.handlers)

/** Every module forgets what it keeps. */
export function resetMockModules(): void {
  for (const module of mockModules) {
    module.reset?.()
  }
}

/**
 * The hooks of window.exhibitionMock: what every module adds, and the two that start a state fresh. `launch` is the
 * state the mock was launched in, which `reset` goes back to.
 */
export function createMockHooks(launch: MockState): ExhibitionMock {
  return {
    ...Object.assign({}, ...mockModules.map((module) => module.methods)),
    setState: (state) => {
      setMockState(state)
      resetMockModules()
    },
    reset: () => {
      setMockState(launch)
      resetMockModules()
    },
  } as ExhibitionMock
}
