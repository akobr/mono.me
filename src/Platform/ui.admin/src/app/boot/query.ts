import { MutationCache, QueryCache, QueryClient } from '@tanstack/vue-query'
import { isStorytellerError, isTimedOut } from '@42for.net/2splatform.sdk'
import { reportApiError } from './api-errors'
import { markDeletedContext } from './deleted-target'

/**
 * One retry for failed reads, but never for 4xx: those answers do not change on a second try. Never for a timeout
 * either: a second wait before the error is worse than the error's Retry.
 */
export function shouldRetry(failureCount: number, error: unknown): boolean {
  if (failureCount >= 1 || isTimedOut(error)) {
    return false
  }

  return !(isStorytellerError(error) && error.status >= 400 && error.status < 500)
}

export function createQueryClient(): QueryClient {
  return new QueryClient({
    queryCache: new QueryCache({
      onError: (error, query) => {
        // A read into a deleted organization, project or view (424-390), silent or not: its page gives way to the
        // deleted target. A 404 is never reported globally either way.
        markDeletedContext(error)
        if (!query.meta?.silent) {
          reportApiError(error)
        }
      },
    }),
    mutationCache: new MutationCache({
      onError: (error) => reportApiError(error),
    }),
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
