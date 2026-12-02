/**
 * The time of a backend, kept between its answers. Every answer carries `now`; the page adds only what its own
 * steady clock measured since, so a visitor whose clock is wrong still reads "4 s ago" right (spec 3.2).
 */
export interface ServerClock {
  /** Takes the `now` of an answer that just arrived. */
  sync(now: string): void
  /** The backend's time in milliseconds since the epoch, or undefined before the first answer. */
  now(): number | undefined
}

/** The page's own steady clock in milliseconds: it only ever measures a span. */
export const steadyNow = (): number => performance.now()

export function createServerClock(): ServerClock {
  let serverAt: number | undefined
  let steadyAt = 0

  return {
    sync(now) {
      const parsed = Date.parse(now)
      if (!Number.isNaN(parsed)) {
        serverAt = parsed
        steadyAt = steadyNow()
      }
    },
    now: () => (serverAt === undefined ? undefined : serverAt + (steadyNow() - steadyAt)),
  }
}
