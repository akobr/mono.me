import type { AppName } from './apps'

/**
 * The visitor's session with the applications: one GUID per tab, kept in sessionStorage and sent as
 * `X-Exhibition-Session`. An application keeps what the visitor did under it, in memory, for twenty quiet minutes.
 * Nothing personal is in it: a new tab is a new visitor.
 */

export const appSessionHeader = 'X-Exhibition-Session'

const sessionKey = '2s-exhibition:app-session'
const startedKey = '2s-exhibition:app-session-started'

const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

// For a browser that refuses sessionStorage: the session then lives as long as the page.
let fallback: string | undefined

function read(key: string): string | null {
  try {
    return sessionStorage.getItem(key)
  } catch {
    return null
  }
}

function write(key: string, value: string): void {
  try {
    sessionStorage.setItem(key, value)
  } catch {
    // no storage: nothing to keep
  }
}

/** The GUID of this tab's session, made at the first call. The applications refuse anything that is no GUID. */
export function appSessionId(): string {
  const stored = read(sessionKey)
  if (stored && guid.test(stored)) {
    return stored
  }

  fallback ??= crypto.randomUUID()
  write(sessionKey, fallback)
  return read(sessionKey) ?? fallback
}

const startedId = (app: AppName, tenant: string) => `${app}:${tenant}`

function startedTenants(): string[] {
  try {
    const stored: unknown = JSON.parse(read(startedKey) ?? '[]')
    return Array.isArray(stored) ? stored.filter((entry): entry is string => typeof entry === 'string') : []
  } catch {
    return []
  }
}

/** Whether this tab saw a started session in the tenant: an action was done there. */
export function sawSessionStarted(app: AppName, tenant: string): boolean {
  return startedTenants().includes(startedId(app, tenant))
}

/** Remembers, or forgets, that the tenant holds a started session of this tab. */
export function setSessionStarted(app: AppName, tenant: string, started: boolean): void {
  const id = startedId(app, tenant)
  const others = startedTenants().filter((entry) => entry !== id)
  write(startedKey, JSON.stringify(started ? [...others, id] : others))
}
