import { nonEmpty, type AppConfig } from './app-config'

// The contract of the internal endpoint, as in Storyteller/Abstractions.Access/src/Clients/ClientsContract.cs (a unit
// test compares them). The key is in this bundle and in a public repository, so it protects nothing: it only keeps casual
// callers out, and the endpoint answers nothing but values anybody may read.
export const clientConfigurationRoute = 'internal/v1/clients/configuration'
export const clientKeyHeader = 'X-2S-Client-Key'
export const clientKey = '2s-client-e424f6210d0ab1435c3a1d64116a8af8'

/** How long a tab keeps an answer, like the sign-in discovery (boot/auth.ts). */
export const clientConfigurationCacheMs = 5 * 60_000

/** How long the first render may wait for the answer; the request runs next to the sign-in. */
export const clientConfigurationTimeoutMs = 3_000

/** Where a tab keeps the answer of an API; the address of the API follows. */
export const clientConfigurationCacheKey = '2s-admin:client-configuration:'

/** What the platform says about this app. A missing setting: nothing, the app uses its own value. Empty: turned off. */
export interface ClientConfiguration {
  SentryDsn?: string
  PostHogProjectToken?: string
  PostHogHost?: string
  ShowNotOffered?: boolean
}

/** The answer in sessionStorage, with when it was read (milliseconds since the epoch). */
interface CachedClientConfiguration {
  storedAt: number
  configuration: ClientConfiguration
}

/**
 * Fills the settings the deployment leaves unset, each on its own: /app-config.json and VITE_* win, then the platform,
 * then, for telemetry, the defaults of a local run (VITE_DEFAULT_*, .env.development). Without a missing setting there is
 * no request. Never rejects: a platform that does not answer says nothing.
 */
export async function withClientConfiguration(
  config: AppConfig,
  env: ImportMetaEnv = import.meta.env,
): Promise<AppConfig> {
  const settings = [config.sentryDsn, config.posthogProjectToken, config.posthogHost, config.showNotOffered]
  if (settings.every((value) => value !== undefined)) {
    return config
  }

  const platform = await loadClientConfiguration(config.apiBaseUrl)

  return {
    ...config,
    sentryDsn: config.sentryDsn ?? platform.SentryDsn ?? nonEmpty(env.VITE_DEFAULT_SENTRY_DSN),
    posthogProjectToken:
      config.posthogProjectToken ?? platform.PostHogProjectToken ?? nonEmpty(env.VITE_DEFAULT_POSTHOG_PROJECT_TOKEN),
    posthogHost: config.posthogHost ?? platform.PostHogHost ?? nonEmpty(env.VITE_DEFAULT_POSTHOG_HOST),
    showNotOffered: config.showNotOffered ?? platform.ShowNotOffered,
  }
}

async function loadClientConfiguration(apiBaseUrl: string): Promise<ClientConfiguration> {
  const key = `${clientConfigurationCacheKey}${apiBaseUrl}`

  try {
    const cached = cachedConfiguration(key, Date.now())
    if (cached) {
      return cached
    }

    // Not the SDK: the endpoint is outside the public API. No token goes along. no-cache asks with the entity tag, so
    // the copy in sessionStorage is the only one that ages.
    const response = await fetch(`${apiBaseUrl}/${clientConfigurationRoute}`, {
      headers: { [clientKeyHeader]: clientKey },
      credentials: 'omit',
      cache: 'no-cache',
      signal: AbortSignal.timeout(clientConfigurationTimeoutMs),
    })

    // An older API without the endpoint, or a newer one with another key, says nothing, which is an answer to keep.
    if (!response.ok && response.status !== 401 && response.status !== 404) {
      return {}
    }

    const configuration = response.ok ? settingsOf(await response.json()) : {}
    keepConfiguration(key, { storedAt: Date.now(), configuration })
    return configuration
  } catch {
    // Offline, a timeout, no JSON: the app starts with its own values.
    return {}
  }
}

/** A storage that is full or denied only means that the next page load asks again. */
function keepConfiguration(key: string, cached: CachedClientConfiguration): void {
  try {
    sessionStorage.setItem(key, JSON.stringify(cached))
  } catch {
    // The answer counts all the same.
  }
}

function cachedConfiguration(key: string, now: number): ClientConfiguration | undefined {
  try {
    const cached = JSON.parse(sessionStorage.getItem(key) ?? 'null') as Partial<CachedClientConfiguration> | null
    const age = typeof cached?.storedAt === 'number' ? now - cached.storedAt : Number.NaN
    return age >= 0 && age < clientConfigurationCacheMs ? cached?.configuration : undefined
  } catch {
    return undefined
  }
}

/** The AdminUi member of the answer; a value of another type is no setting. */
function settingsOf(answer: unknown): ClientConfiguration {
  const settings = (answer as { AdminUi?: Record<string, unknown> } | null)?.AdminUi
  const text = (value: unknown) => (typeof value === 'string' ? value.trim() : undefined)

  return {
    SentryDsn: text(settings?.SentryDsn),
    PostHogProjectToken: text(settings?.PostHogProjectToken),
    PostHogHost: text(settings?.PostHogHost),
    ShowNotOffered: typeof settings?.ShowNotOffered === 'boolean' ? settings.ShowNotOffered : undefined,
  }
}
