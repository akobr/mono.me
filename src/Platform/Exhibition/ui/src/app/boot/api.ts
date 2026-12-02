import { configureStoryteller } from '@42for.net/2splatform.sdk'
import type { AppConfig } from './app-config'

/** The longest a read of the 2S API may take (GET, HEAD), as in the admin UI. */
export const apiReadTimeoutMs = 30_000

/** The longest any other request may take: the join writes an account and a membership, with retries. */
export const apiWriteTimeoutMs = 120_000

/** The limit of a request by its method; the time a browser queues the request counts too. */
export function apiTimeoutMs({ method }: { method: string }): number {
  return method === 'GET' || method === 'HEAD' ? apiReadTimeoutMs : apiWriteTimeoutMs
}

export interface ApiHooks {
  /** The token of the signed-in person; undefined for a visitor, whose requests carry no Authorization header. */
  getAccessToken: (options: { forceRefresh: boolean }) => Promise<string | undefined> | string | undefined
  /**
   * A 401 that survived one forced refresh. The admin UI signs in again here; the exhibition never does: the session
   * ends with a notice, and only the buttons of the wizard start a sign-in.
   */
  onUnauthorized: () => void
}

/**
 * Configures the SDK fetcher for the three user calls of the exhibition (the account, the exhibition and its join)
 * and the anonymous discovery. Every request ends: one the API does not answer in time fails with a timeout.
 */
export function configureApi(config: AppConfig, hooks: ApiHooks): void {
  configureStoryteller({
    baseUrl: config.apiBaseUrl,
    getAccessToken: hooks.getAccessToken,
    onUnauthorized: hooks.onUnauthorized,
    timeoutMs: apiTimeoutMs,
  })
}
