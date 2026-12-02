import { shallowRef } from 'vue'
import { appNames, type AppName } from '@/utils/apps'

export interface AppConfig {
  /** The root of the 2S API including "/api", for example https://api.2s.42for.net/api. */
  apiBaseUrl: string
  /** Custom AuthKit domain (refresh token in an HttpOnly cookie). Required on every host except localhost. */
  authApiHostname?: string
  /**
   * Allows a deployed environment without a custom AuthKit domain: the refresh token then lives in localStorage
   * (AuthKit devMode), where a script injected into the page could read it. A deliberate stopgap until the custom
   * domain exists; ignored when authApiHostname is set.
   */
  authLocalStorageSession?: boolean
  /** The admin UI, for links only. */
  adminUrl: string
  /** The Director: the catalog of scenarios, the stage and the runs. */
  directorUrl: string
  /** The four application backends. */
  apps: Record<AppName, string>
  environmentName: string
}

export class AppConfigError extends Error {}

type Fetch = typeof globalThis.fetch

const nonEmpty = (value: unknown): string | undefined =>
  typeof value === 'string' && value.trim().length > 0 ? value.trim() : undefined

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value)

const isAbsolute = (value: string) => /^https?:\/\//i.test(value)

/**
 * Loads /app-config.json, written per environment by the deployment, so one build serves every environment.
 * VITE_* variables (.env.development, .env.e2e, .env.local) are the fallback for local development and the mock.
 *
 * The API, the admin UI, the Director and the four applications are required. A relative value ("/api") means the
 * origin of the app, and is allowed only where `allowRelative` says so: in development and in the mock, never in a
 * deployed build, whose addresses are absolute. Every address is kept without a trailing slash.
 */
export async function loadAppConfig(
  fetchImpl: Fetch = globalThis.fetch,
  env: ImportMetaEnv = import.meta.env,
  allowRelative: boolean = env.DEV === true || env.MODE === 'e2e',
): Promise<AppConfig> {
  let file: Record<string, unknown> = {}

  try {
    const response = await fetchImpl('/app-config.json', { cache: 'no-store' })
    if (response.ok && (response.headers.get('content-type') ?? '').includes('json')) {
      const body: unknown = await response.json()
      file = isRecord(body) ? body : {}
    }
  } catch {
    // no file: rely on the build-time variables
  }

  const apps = isRecord(file.apps) ? file.apps : {}
  const variables = env as unknown as Record<string, unknown>
  const missing: string[] = []
  const relative: string[] = []

  /** A required address: the member of the file first, then the variable that stands in for it in development. */
  const address = (member: string, fromFile: unknown, variable: string): string => {
    const value = nonEmpty(fromFile) ?? nonEmpty(variables[variable])

    if (!value) {
      missing.push(`${member} (${variable})`)
      return ''
    }
    if (!isAbsolute(value) && !allowRelative) {
      relative.push(`${member} (${variable})`)
      return ''
    }

    return new URL(value, location.origin).href.replace(/\/+$/, '')
  }

  const apiBaseUrl = address('apiBaseUrl', file.apiBaseUrl, 'VITE_API_BASE_URL')
  const adminUrl = address('adminUrl', file.adminUrl, 'VITE_ADMIN_URL')
  const directorUrl = address('directorUrl', file.directorUrl, 'VITE_DIRECTOR_URL')
  const appUrls = Object.fromEntries(
    appNames.map((app) => [app, address(`apps.${app}`, apps[app], `VITE_APP_${app.toUpperCase()}_URL`)]),
  ) as Record<AppName, string>

  if (missing.length > 0 || relative.length > 0) {
    throw new AppConfigError(
      [
        missing.length > 0 ? `Missing in /app-config.json: ${missing.join(', ')}.` : undefined,
        relative.length > 0 ? `Not an absolute URL: ${relative.join(', ')}.` : undefined,
      ]
        .filter(Boolean)
        .join(' '),
    )
  }

  return {
    apiBaseUrl,
    authApiHostname: nonEmpty(file.authApiHostname) ?? nonEmpty(env.VITE_AUTH_API_HOSTNAME),
    authLocalStorageSession:
      file.authLocalStorageSession === true || env.VITE_AUTH_LOCAL_STORAGE_SESSION === 'true' || undefined,
    adminUrl,
    directorUrl,
    apps: appUrls,
    environmentName: nonEmpty(file.environmentName) ?? nonEmpty(env.VITE_ENVIRONMENT_NAME) ?? 'unknown',
  }
}

export const isLocalhost = (hostname: string = location.hostname) =>
  hostname === 'localhost' || hostname === '127.0.0.1' || hostname === '[::1]'

/** The loaded configuration, or why there is none: the app shows that instead of its pages. */
export type AppConfigState = { config: AppConfig; error?: undefined } | { config?: undefined; error: string }

const state = shallowRef<AppConfigState>({ error: 'The application has not started yet.' })

export function setAppConfig(value: AppConfigState): void {
  state.value = value
}

/** The configuration as a ref, for the one screen that shows a missing one. */
export function useAppConfigState() {
  return state
}

/**
 * The configuration of the deployment: the addresses of the 2S API, the admin UI, the Director and the applications.
 * The app renders its pages only with one, so a page, a store or a client may call this at any time.
 */
export function getAppConfig(): AppConfig {
  if (!state.value.config) {
    throw new AppConfigError(state.value.error)
  }

  return state.value.config
}
