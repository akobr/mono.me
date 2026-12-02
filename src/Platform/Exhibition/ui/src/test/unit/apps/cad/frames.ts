import { vi } from 'vitest'
import { nextTick } from 'vue'

/**
 * The animation frames of a test: the browser's `requestAnimationFrame` in the hands of the test, so a scene plays
 * exactly as far as the test lets it, however long the real clock takes.
 *
 *   const frames = useFrames()      // in a beforeEach, or at the start of a test
 *   await frames.run(3000)          // three seconds of frames, sixty a second
 */
export interface Frames {
  /** How many callbacks wait for the next frame. */
  readonly waiting: number
  /** Hands out frames for this many milliseconds of the browser's clock, then lets the page render. */
  run(milliseconds: number, stepMs?: number): Promise<void>
}

export function useFrames(): Frames {
  let now = 1000
  let nextId = 1
  const queue = new Map<number, FrameRequestCallback>()

  vi.stubGlobal('requestAnimationFrame', (callback: FrameRequestCallback) => {
    queue.set(nextId, callback)
    return nextId++
  })
  vi.stubGlobal('cancelAnimationFrame', (id: number) => {
    queue.delete(id)
  })

  /** One frame: everything that waits is called with the time of the frame. */
  function frame(): void {
    const callbacks = [...queue.values()]
    queue.clear()
    for (const callback of callbacks) {
      callback(now)
    }
  }

  return {
    get waiting() {
      return queue.size
    },
    async run(milliseconds, stepMs = 1000 / 60) {
      const end = now + milliseconds
      // The first frame of a scene only starts its clock.
      frame()
      while (now < end) {
        now = Math.min(end, now + stepMs)
        frame()
      }
      await nextTick()
    },
  }
}

/** Sets what the system says about motion: `prefers-reduced-motion: reduce`, or no preference. */
export function preferReducedMotion(reduce: boolean): void {
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: reduce && query.includes('prefers-reduced-motion: reduce'),
    media: query,
    onchange: null,
    addEventListener: () => {},
    removeEventListener: () => {},
    addListener: () => {},
    removeListener: () => {},
    dispatchEvent: () => false,
  }))
}
