import type { HttpHandler } from 'msw'
import type { MockState } from './state'

declare global {
  /**
   * The hooks of the mock that tests and developers call from the page (window.exhibitionMock). A mock module adds
   * its own methods by declaring them here again (declaration merging) and returning them as its `methods`.
   */
  interface ExhibitionMock {
    /** Puts the mock into a state. The app reads the session when it starts, so load the page again after it. */
    setState: (state: MockState) => void
    /** Back to the state the mock was launched in; every module forgets what it keeps. Load the page again after it. */
    reset: () => void
  }

  interface Window {
    exhibitionMock?: ExhibitionMock
  }
}

/**
 * A part of the mock: the handlers of one backend, the methods it adds to window.exhibitionMock, and how it forgets
 * its data. Every file of app/mock/modules/ exports one as its default and is picked up by itself (all-modules.ts),
 * so a new backend's mock is a new file there:
 *
 *   // app/mock/modules/director.ts
 *   declare global {
 *     interface ExhibitionMock {
 *       startRunAsOther: (scenario: string) => void
 *     }
 *   }
 *
 *   export default defineMockModule({
 *     handlers: [http.get(`${director}/api/stage`, () => HttpResponse.json(stage()))],
 *     methods: { startRunAsOther: (scenario) => startRun(scenario, 'other') },
 *     reset: () => sessionStorage.removeItem(stageKey),
 *   })
 */
export interface MockModule {
  /** MSW handlers, matched before those of the modules whose files sort after this one. */
  handlers: HttpHandler[]
  methods?: Partial<ExhibitionMock>
  /** Called when a state starts fresh (`?mock-state=`, setState, reset): drop what the module keeps of the old one. */
  reset?: () => void
}

export const defineMockModule = (module: MockModule): MockModule => module
