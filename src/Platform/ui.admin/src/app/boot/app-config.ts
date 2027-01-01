export interface AppConfig {
  /** API root including "/api", for example https://api.2s.42for.net/api. */
  apiBaseUrl: string
  /** Custom AuthKit domain (refresh token in an HttpOnly cookie). Required on every host except localhost. */
  authApiHostname?: string
  /**
   * Allows a deployed environment without a custom AuthKit domain: the refresh token then lives in localStorage
   * (AuthKit devMode), where a script injected into the page could read it. A deliberate stopgap until the custom
   * domain exists; ignored when authApiHostname is set.
   */
  authLocalStorageSession?: boolean
  environmentName: string
  /**
   * Sentry DSN of the admin UI project; no error reporting without it. Missing: the platform may set it
   * (boot/client-configuration.ts), as the two PostHog settings. Empty: turned off, whatever the platform says.
   */
  sentryDsn?: string
  /** PostHog project token (phc_…); no product analytics without it. */
  posthogProjectToken?: string
  /** PostHog API host; startTelemetry takes the EU cloud when nobody sets it. */
  posthogHost?: string
  /**
   * Whether the settings of a project and the plan of an organization show what the deployment doesn't offer (424-607).
   * Missing: the platform may say so (boot/client-configuration.ts), and without its answer they do (boot/state.ts).
   */
  showNotOffered?: boolean
  /** Written by the deployment (the commit SHA); the Sentry release. */
  release?: string
}

export const defaultPostHogHost = 'https://eu.i.posthog.com'

export class AppConfigError extends Error {}

type Fetch = typeof globalThis.fetch

export const nonEmpty = (value: unknown): string | undefined =>
  typeof value === 'string' && value.trim().length > 0 ? value.trim() : undefined

/** A telemetry setting: the first value that is not blank, '' when one is set but blank (off), undefined when unset. */
const telemetrySetting = (...values: unknown[]): string | undefined =>
  values.map(nonEmpty).find((value) => value !== undefined) ??
  (values.some((value) => typeof value === 'string') ? '' : undefined)

/** A switch: the first value that is a boolean, or its text as a variable has it; anything else is not set. */
function switchSetting(...values: unknown[]): boolean | undefined {
  const text = values
    .filter((value) => typeof value === 'boolean' || typeof value === 'string')
    .map((value) => String(value).trim().toLowerCase())
    .find((value) => /^(true|false)$/.test(value))
  return text === undefined ? undefined : text === 'true'
}

/**
 * Loads /app-config.json, written per environment by the deployment, so one build serves every environment.
 * VITE_* variables (.env.development, .env.local) are the fallback for local development.
 */
export async function loadAppConfig(
  fetchImpl: Fetch = globalThis.fetch,
  env: ImportMetaEnv = import.meta.env,
): Promise<AppConfig> {
  let file: Record<string, unknown> = {}

  try {
    const response = await fetchImpl('/app-config.json', { cache: 'no-store' })
    if (response.ok && (response.headers.get('content-type') ?? '').includes('json')) {
      file = (await response.json()) as Record<string, unknown>
    }
  } catch {
    // no file: rely on the build-time variables
  }

  const apiBaseUrl = nonEmpty(file.apiBaseUrl) ?? nonEmpty(env.VITE_API_BASE_URL)
  if (!apiBaseUrl) {
    throw new AppConfigError('The API address is not configured (apiBaseUrl in /app-config.json or VITE_API_BASE_URL).')
  }

  return {
    // A relative value ("/api") means the same origin as the app, for example behind a reverse proxy.
    apiBaseUrl: new URL(apiBaseUrl, location.origin).href.replace(/\/+$/, ''),
    authApiHostname: nonEmpty(file.authApiHostname) ?? nonEmpty(env.VITE_AUTH_API_HOSTNAME),
    authLocalStorageSession: file.authLocalStorageSession === true || env.VITE_AUTH_LOCAL_STORAGE_SESSION === 'true' || undefined,
    environmentName: nonEmpty(file.environmentName) ?? nonEmpty(env.VITE_ENVIRONMENT_NAME) ?? 'unknown',
    sentryDsn: telemetrySetting(file.sentryDsn, env.VITE_SENTRY_DSN),
    posthogProjectToken: telemetrySetting(file.posthogProjectToken, env.VITE_POSTHOG_PROJECT_TOKEN),
    posthogHost: telemetrySetting(file.posthogHost, env.VITE_POSTHOG_HOST),
    showNotOffered: switchSetting(file.showNotOffered, env.VITE_SHOW_NOT_OFFERED),
    release: nonEmpty(file.release),
  }
}

/**
 * The hosted production environment, environmentName "production" in any case: the sidebar footer shows the version
 * of the app there instead of the name of the environment (424-367).
 */
export const isProductionEnvironment = (config: AppConfig | undefined): boolean =>
  config?.environmentName.trim().toLowerCase() === 'production'

export const isLocalhost = (hostname: string = location.hostname) =>
  hostname === 'localhost' || hostname === '127.0.0.1' || hostname === '[::1]'
