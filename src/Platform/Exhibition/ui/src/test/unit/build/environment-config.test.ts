// @vitest-environment node
import { readFile } from 'node:fs/promises'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { beforeAll, describe, expect, it } from 'vitest'
import {
  appNames,
  applyReplacements,
  environmentConfig,
  type EnvironmentVariables,
} from '../../../build/environment-config.ts'
import { appNames as appNamesOfTheApp } from '@/utils/apps'

// The deploy step writes app-config.json and the CSP origins of each environment from the variables of the GitHub
// environment (build/write-environment-config.ts); GitHub passes an empty string for a variable that is not set.
const root = fileURLToPath(new URL('../../..', import.meta.url))

const deployment: EnvironmentVariables = {
  API_BASE_URL: 'https://api.2s.42for.net/api',
  AUTH_API_HOSTNAME: '',
  AUTH_LOCAL_STORAGE_SESSION: 'true',
  ADMIN_URL: 'https://app.2s.42for.net',
  DIRECTOR_URL: 'https://prod-2sx-director-ca.example.azurecontainerapps.io',
  APP_CAD_URL: 'https://prod-2sx-cad-ca.example.azurecontainerapps.io',
  APP_CRM_URL: 'https://prod-2sx-crm-ca.example.azurecontainerapps.io',
  APP_HR_URL: 'https://prod-2sx-hr-ca.example.azurecontainerapps.io',
  APP_SOCIAL_URL: 'https://prod-2sx-social-ca.example.azurecontainerapps.io',
  ENVIRONMENT_NAME: 'production',
}

/** The app-config.json the step writes. */
const appConfigJson = (variables: EnvironmentVariables) =>
  JSON.stringify(environmentConfig(variables).appConfig, null, 2)

describe('environment configuration of a deployment', () => {
  it('writes the file of the spec: the API, the session, the admin UI, the Director and the four applications', () => {
    expect(JSON.parse(appConfigJson(deployment))).toEqual({
      apiBaseUrl: 'https://api.2s.42for.net/api',
      authLocalStorageSession: true,
      adminUrl: 'https://app.2s.42for.net',
      directorUrl: 'https://prod-2sx-director-ca.example.azurecontainerapps.io',
      apps: {
        cad: 'https://prod-2sx-cad-ca.example.azurecontainerapps.io',
        crm: 'https://prod-2sx-crm-ca.example.azurecontainerapps.io',
        hr: 'https://prod-2sx-hr-ca.example.azurecontainerapps.io',
        social: 'https://prod-2sx-social-ca.example.azurecontainerapps.io',
      },
      environmentName: 'production',
    })
    expect(Object.keys(JSON.parse(appConfigJson(deployment)))).toEqual([
      'apiBaseUrl',
      'authLocalStorageSession',
      'adminUrl',
      'directorUrl',
      'apps',
      'environmentName',
    ])
  })

  it('has no telemetry member', () => {
    const text = appConfigJson(deployment)

    expect(text).not.toMatch(/sentry|posthog|release/i)
  })

  it('names the same applications as the app', () => {
    expect(appNames).toEqual(appNamesOfTheApp)
  })

  it('stores every address without a trailing slash', () => {
    const { appConfig } = environmentConfig({
      ...deployment,
      API_BASE_URL: 'https://api.2s.42for.net/api/',
      ADMIN_URL: 'https://app.2s.42for.net//',
      DIRECTOR_URL: ' https://director.example.com/ ',
      APP_HR_URL: 'https://hr.example.com/',
    })

    expect(appConfig.apiBaseUrl).toBe('https://api.2s.42for.net/api')
    expect(appConfig.adminUrl).toBe('https://app.2s.42for.net')
    expect(appConfig.directorUrl).toBe('https://director.example.com')
    expect(appConfig.apps.hr).toBe('https://hr.example.com')
  })

  it('leaves an empty environment name out', () => {
    expect(JSON.parse(appConfigJson({ ...deployment, ENVIRONMENT_NAME: '' }))).not.toHaveProperty('environmentName')
  })

  it.each([
    'API_BASE_URL',
    'ADMIN_URL',
    'DIRECTOR_URL',
    'APP_CAD_URL',
    'APP_CRM_URL',
    'APP_HR_URL',
    'APP_SOCIAL_URL',
  ] as const)('fails without %s', (variable) => {
    expect(() => environmentConfig({ ...deployment, [variable]: '' })).toThrow(`VITE_${variable} is required.`)
    expect(() => environmentConfig({ ...deployment, [variable]: undefined })).toThrow(`VITE_${variable} is required.`)
  })

  it.each(['http://director.example.com', 'director.example.com', '/mock/director', 'not a URL'])(
    'fails for the address %s, which is not an absolute https URL, without printing it',
    (value) => {
      for (const variable of ['API_BASE_URL', 'ADMIN_URL', 'DIRECTOR_URL', 'APP_SOCIAL_URL'] as const) {
        const failure = () => environmentConfig({ ...deployment, [variable]: value })

        expect(failure).toThrow(`VITE_${variable} must be an absolute https URL.`)
        expect(failure).not.toThrow(value)
      }
    },
  )

  it('writes the AuthKit domain, which wins over the localStorage session', () => {
    const variables = { ...deployment, AUTH_API_HOSTNAME: 'auth.42for.net' }
    const { appConfig, replacements } = environmentConfig(variables)

    expect(appConfig.authApiHostname).toBe('auth.42for.net')
    expect(appConfig.authLocalStorageSession).toBeUndefined()
    expect(JSON.parse(appConfigJson(variables))).not.toHaveProperty('authLocalStorageSession')
    expect(replacements).toMatchObject({ __AUTH_HOSTNAME__: 'auth.42for.net' })
  })

  it('allows no AuthKit domain only with a localStorage session, and the CSP then names the WorkOS API', () => {
    expect(environmentConfig(deployment).replacements).toMatchObject({ __AUTH_HOSTNAME__: 'api.workos.com' })
    expect(() => environmentConfig({ ...deployment, AUTH_LOCAL_STORAGE_SESSION: 'false' })).toThrow(
      'VITE_AUTH_LOCAL_STORAGE_SESSION=true',
    )
    expect(() => environmentConfig({ ...deployment, AUTH_LOCAL_STORAGE_SESSION: '' })).toThrow(
      'VITE_AUTH_API_HOSTNAME is required',
    )
  })

  it('allows the origin of each backend, without its path, and not the admin UI', () => {
    const { replacements } = environmentConfig(deployment)

    expect(replacements).toEqual({
      __API_ORIGIN__: 'https://api.2s.42for.net',
      __AUTH_HOSTNAME__: 'api.workos.com',
      __DIRECTOR_ORIGIN__: 'https://prod-2sx-director-ca.example.azurecontainerapps.io',
      __APP_CAD_ORIGIN__: 'https://prod-2sx-cad-ca.example.azurecontainerapps.io',
      __APP_CRM_ORIGIN__: 'https://prod-2sx-crm-ca.example.azurecontainerapps.io',
      __APP_HR_ORIGIN__: 'https://prod-2sx-hr-ca.example.azurecontainerapps.io',
      __APP_SOCIAL_ORIGIN__: 'https://prod-2sx-social-ca.example.azurecontainerapps.io',
    })
    expect(Object.values(replacements)).not.toContain('https://app.2s.42for.net')
  })

  describe('public/staticwebapp.config.json', () => {
    let text: string

    beforeAll(async () => {
      text = await readFile(path.join(root, 'public/staticwebapp.config.json'), 'utf8')
    })

    const csp = (configured: string) =>
      (JSON.parse(configured) as { globalHeaders: Record<string, string> }).globalHeaders['Content-Security-Policy']!

    it('has a value for every placeholder', () => {
      const placeholders = new Set(text.match(/__[A-Z]+(?:_[A-Z]+)*__/g))

      expect([...placeholders].toSorted()).toEqual(Object.keys(environmentConfig(deployment).replacements).toSorted())
    })

    it.each([
      ['with a localStorage session', deployment],
      ['with an AuthKit domain', { ...deployment, AUTH_API_HOSTNAME: 'auth.42for.net' }],
    ])('leaves no placeholder %s', (_name, variables) => {
      const configured = applyReplacements(text, environmentConfig(variables).replacements)

      expect(configured).not.toContain('__')
      expect(() => JSON.parse(configured) as unknown).not.toThrow()
    })

    it('fills connect-src with the six backends and AuthKit', () => {
      const configured = applyReplacements(
        text,
        environmentConfig({ ...deployment, AUTH_API_HOSTNAME: 'auth.42for.net' }).replacements,
      )

      expect(csp(configured)).toContain(
        "connect-src 'self' https://api.2s.42for.net https://prod-2sx-director-ca.example.azurecontainerapps.io " +
          'https://prod-2sx-cad-ca.example.azurecontainerapps.io https://prod-2sx-crm-ca.example.azurecontainerapps.io ' +
          'https://prod-2sx-hr-ca.example.azurecontainerapps.io https://prod-2sx-social-ca.example.azurecontainerapps.io ' +
          'https://api.workos.com https://auth.42for.net;',
      )
      expect(csp(configured)).toContain("form-action 'self' https://auth.42for.net")
      expect(csp(configured)).toContain("script-src 'self';")
    })
  })
})
