// @vitest-environment node
import { readFile } from 'node:fs/promises'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { beforeAll, describe, expect, it } from 'vitest'

// Only Azure Static Web Apps serves the CSP of public/staticwebapp.config.json; Playwright runs vite preview without
// it, so a wrong directive would show only after a deployment. The deploy step fills the placeholders.
const root = fileURLToPath(new URL('../../..', import.meta.url))

/** The sources of each directive of a policy. */
const directives = (policy: string) =>
  new Map(
    policy
      .split(';')
      .map((directive) => directive.trim().split(/\s+/))
      .map(([name, ...sources]): [string, string[]] => [name!, sources]),
  )

describe('Content-Security-Policy of the deployment', () => {
  let headers: Record<string, string>
  let csp: Map<string, string[]>

  beforeAll(async () => {
    const config = JSON.parse(await readFile(path.join(root, 'public/staticwebapp.config.json'), 'utf8')) as {
      globalHeaders: Record<string, string>
    }
    headers = config.globalHeaders
    csp = directives(headers['Content-Security-Policy']!)
  })

  it('lets the app connect to the API, the Director, the four applications and AuthKit, and to nothing else', () => {
    expect(csp.get('connect-src')).toEqual([
      "'self'",
      '__API_ORIGIN__',
      '__DIRECTOR_ORIGIN__',
      '__APP_CAD_ORIGIN__',
      '__APP_CRM_ORIGIN__',
      '__APP_HR_ORIGIN__',
      '__APP_SOCIAL_ORIGIN__',
      'https://api.workos.com',
      'https://__AUTH_HOSTNAME__',
    ])
  })

  it('has no telemetry host', () => {
    const policy = headers['Content-Security-Policy']!

    expect(policy).not.toContain('SENTRY')
    expect(policy).not.toContain('POSTHOG')
    expect(policy).not.toContain('sentry')
    expect(policy).not.toContain('posthog')
  })

  it('runs scripts and workers of the app only', () => {
    expect(csp.get('script-src')).toEqual(["'self'"])
    expect(csp.get('worker-src')).toEqual(["'self'"])
    expect(csp.get('default-src')).toEqual(["'self'"])
  })

  it('keeps the other directives and headers of the admin UI', () => {
    expect(csp.get('style-src')).toEqual(["'self'", "'unsafe-inline'"])
    expect(csp.get('img-src')).toEqual(["'self'", 'data:', 'https:'])
    expect(csp.get('font-src')).toEqual(["'self'"])
    expect(csp.get('frame-ancestors')).toEqual(["'none'"])
    expect(csp.get('base-uri')).toEqual(["'self'"])
    expect(csp.get('form-action')).toEqual(["'self'", 'https://__AUTH_HOSTNAME__'])
    expect(headers['Referrer-Policy']).toBe('strict-origin-when-cross-origin')
    expect(headers['X-Content-Type-Options']).toBe('nosniff')
    expect(headers['Cache-Control']).toBe('no-cache')
  })
})
