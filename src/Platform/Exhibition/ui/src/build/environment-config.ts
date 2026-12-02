// The configuration of one deployment: one build serves every environment, so the deploy step writes
// dist/app-config.json and fills the origins of the CSP in dist/staticwebapp.config.json from the variables of the
// GitHub environment (write-environment-config.ts). Kept free of I/O so the unit tests run it as it is.

/** The variables of the deploy step; GitHub passes an empty string for a variable that is not set. */
export interface EnvironmentVariables {
  API_BASE_URL?: string
  AUTH_API_HOSTNAME?: string
  /** "true" allows the deployment without AUTH_API_HOSTNAME: the refresh token lives in localStorage (a stopgap). */
  AUTH_LOCAL_STORAGE_SESSION?: string
  ADMIN_URL?: string
  DIRECTOR_URL?: string
  APP_CAD_URL?: string
  APP_CRM_URL?: string
  APP_HR_URL?: string
  APP_SOCIAL_URL?: string
  ENVIRONMENT_NAME?: string
}

/** The applications of the exhibition; app/utils/apps.ts has the same list, and a unit test keeps them equal. */
export const appNames = ['cad', 'crm', 'hr', 'social'] as const

export type AppName = (typeof appNames)[number]

/** The content of app-config.json, read by app/boot/app-config.ts. */
export interface AppConfigFile {
  apiBaseUrl: string
  authApiHostname?: string
  authLocalStorageSession?: boolean
  adminUrl: string
  directorUrl: string
  apps: Record<AppName, string>
  environmentName?: string
}

export type Placeholder =
  | '__API_ORIGIN__'
  | '__AUTH_HOSTNAME__'
  | '__DIRECTOR_ORIGIN__'
  | '__APP_CAD_ORIGIN__'
  | '__APP_CRM_ORIGIN__'
  | '__APP_HR_ORIGIN__'
  | '__APP_SOCIAL_ORIGIN__'

export interface EnvironmentConfig {
  appConfig: AppConfigFile
  /** The value of each placeholder of staticwebapp.config.json. */
  replacements: Record<Placeholder, string>
}

/** The host AuthKit uses without a custom AuthKit domain. */
export const DEFAULT_AUTH_HOSTNAME = 'api.workos.com'

const nonEmpty = (value: string | undefined) => value?.trim() || undefined

/** A required address of the deployment: an absolute https URL, kept without a trailing slash. */
interface Address {
  url: string
  origin: string
}

/** The variable is named in the errors as the GitHub environment names it, with VITE_; its value is not printed. */
function address(value: string | undefined, variable: string): Address {
  const text = nonEmpty(value)
  if (!text) {
    throw new Error(`VITE_${variable} is required.`)
  }

  let url: URL | undefined
  try {
    url = new URL(text)
  } catch {
    // not a URL
  }
  if (url?.protocol !== 'https:') {
    throw new Error(`VITE_${variable} must be an absolute https URL.`)
  }
  return { url: text.replace(/\/+$/, ''), origin: url.origin }
}

/**
 * The app-config.json of a deployment and the values of the CSP placeholders. The API, the admin UI, the Director and
 * the four applications are required, each an absolute https URL; the browser may connect to their origins and to
 * AuthKit, and to nothing else.
 */
export function environmentConfig(variables: EnvironmentVariables): EnvironmentConfig {
  const api = address(variables.API_BASE_URL, 'API_BASE_URL')
  const admin = address(variables.ADMIN_URL, 'ADMIN_URL')
  const director = address(variables.DIRECTOR_URL, 'DIRECTOR_URL')
  const cad = address(variables.APP_CAD_URL, 'APP_CAD_URL')
  const crm = address(variables.APP_CRM_URL, 'APP_CRM_URL')
  const hr = address(variables.APP_HR_URL, 'APP_HR_URL')
  const social = address(variables.APP_SOCIAL_URL, 'APP_SOCIAL_URL')

  const authApiHostname = nonEmpty(variables.AUTH_API_HOSTNAME)
  // Only without a custom AuthKit domain: the domain wins when both are set.
  const authLocalStorageSession = !authApiHostname && variables.AUTH_LOCAL_STORAGE_SESSION === 'true'
  if (!authApiHostname && !authLocalStorageSession) {
    throw new Error(
      'VITE_AUTH_API_HOSTNAME is required (or VITE_AUTH_LOCAL_STORAGE_SESSION=true without a custom AuthKit domain).',
    )
  }

  return {
    // JSON.stringify leaves out the undefined fields.
    appConfig: {
      apiBaseUrl: api.url,
      authApiHostname,
      authLocalStorageSession: authLocalStorageSession || undefined,
      adminUrl: admin.url,
      directorUrl: director.url,
      apps: { cad: cad.url, crm: crm.url, hr: hr.url, social: social.url },
      environmentName: nonEmpty(variables.ENVIRONMENT_NAME),
    },
    // The admin UI is a link, never a request: it has no place in connect-src.
    replacements: {
      __API_ORIGIN__: api.origin,
      __AUTH_HOSTNAME__: authApiHostname ?? DEFAULT_AUTH_HOSTNAME,
      __DIRECTOR_ORIGIN__: director.origin,
      __APP_CAD_ORIGIN__: cad.origin,
      __APP_CRM_ORIGIN__: crm.origin,
      __APP_HR_ORIGIN__: hr.origin,
      __APP_SOCIAL_ORIGIN__: social.origin,
    },
  }
}

/** Fills the placeholders of staticwebapp.config.json. */
export function applyReplacements(text: string, replacements: Record<Placeholder, string>): string {
  return Object.entries(replacements).reduce(
    (result, [placeholder, value]) => result.replaceAll(placeholder, value),
    text,
  )
}
