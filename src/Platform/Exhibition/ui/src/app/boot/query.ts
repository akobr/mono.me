import { QueryClient } from '@tanstack/vue-query'
import { isTimedOut } from '@42for.net/2splatform.sdk'

/** The HTTP status of a failure, whoever threw it: the SDK's StorytellerError or the error of a backend's client. */
function statusOf(error: unknown): number | undefined {
  const status = typeof error === 'object' && error !== null ? (error as { status?: unknown }).status : undefined
  return typeof status === 'number' ? status : undefined
}

/**
 * One retry for failed reads, but never for 4xx: those answers do not change on a second try. Never for a timeout
 * either: a second wait before the error is worse than the error's Retry.
 */
export function shouldRetry(failureCount: number, error: unknown): boolean {
  if (failureCount >= 1 || isTimedOut(error)) {
    return false
  }

  const status = statusOf(error)
  return !(status !== undefined && status >= 400 && status < 500)
}

/**
 * The query client of the pages. A page that polls sets its own interval; nothing refetches because a window got the
 * focus, so a visitor who comes back does not wake a sleeping application by accident.
 */
export function createQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        gcTime: 10 * 60_000,
        refetchOnWindowFocus: false,
        retry: shouldRetry,
      },
      mutations: { retry: false },
    },
  })
}
