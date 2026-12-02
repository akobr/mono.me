import { describe, expect, it, vi } from 'vitest'
import {
  AppConfigError,
  getAppConfig,
  isLocalhost,
  loadAppConfig,
  setAppConfig,
  useAppConfigState,
} from '@/boot/app-config'
import { testConfig } from '../../config'

const json = (body: unknown) =>
  vi.fn(
    async () => new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } }),
  ) as unknown as typeof fetch

const offline = vi.fn(async () => {
  throw new TypeError('offline')
}) as unknown as typeof fetch

/** The file of a deployment (spec 5.1). */
const file = {
  apiBaseUrl: 'https://api.2s.42for.net/api',
  authApiHostname: '',
  authLocalStorageSession: true,
  adminUrl: 'https://app.2s.42for.net',
  directorUrl: 'https://director.example.com',
  apps: {
    cad: 'https://cad.example.com',
    crm: 'https://crm.example.com',
    hr: 'https://hr.example.com',
    social: 'https://social.example.com',
  },
  environmentName: 'production',
}

/** The variables of .env.development. */
const development = {
  DEV: true,
  MODE: 'development',
  VITE_API_BASE_URL: 'http://localhost:7071/api',
  VITE_ADMIN_URL: 'http://localhost:5173',
  VITE_DIRECTOR_URL: 'http://localhost:5360',
  VITE_APP_CAD_URL: 'http://localhost:5361',
  VITE_APP_CRM_URL: 'http://localhost:5362',
  VITE_APP_HR_URL: 'http://localhost:5363',
  VITE_APP_SOCIAL_URL: 'http://localhost:5364',
  VITE_ENVIRONMENT_NAME: 'local',
} as unknown as ImportMetaEnv

const production = { DEV: false, MODE: 'production' } as unknown as ImportMetaEnv

describe('loadAppConfig', () => {
  it('reads the file of a deployment', async () => {
    expect(await loadAppConfig(json(file), production)).toEqual({
      apiBaseUrl: 'https://api.2s.42for.net/api',
      authApiHostname: undefined,
      authLocalStorageSession: true,
      adminUrl: 'https://app.2s.42for.net',
      directorUrl: 'https://director.example.com',
      apps: {
        cad: 'https://cad.example.com',
        crm: 'https://crm.example.com',
        hr: 'https://hr.example.com',
        social: 'https://social.example.com',
      },
      environmentName: 'production',
    })
  })

  it('falls back to the VITE_* variables without a file', async () => {
    expect(await loadAppConfig(offline, development)).toEqual({
      apiBaseUrl: 'http://localhost:7071/api',
      authApiHostname: undefined,
      authLocalStorageSession: undefined,
      adminUrl: 'http://localhost:5173',
      directorUrl: 'http://localhost:5360',
      apps: {
        cad: 'http://localhost:5361',
        crm: 'http://localhost:5362',
        hr: 'http://localhost:5363',
        social: 'http://localhost:5364',
      },
      environmentName: 'local',
    })
  })

  it('prefers the file, member by member', async () => {
    const config = await loadAppConfig(
      json({
        directorUrl: 'https://director.example.com',
        apps: { hr: 'https://hr.example.com' },
        environmentName: ' ',
      }),
      { ...development, VITE_AUTH_API_HOSTNAME: 'auth.test' },
    )

    expect(config.directorUrl).toBe('https://director.example.com')
    expect(config.apps).toEqual({
      cad: 'http://localhost:5361',
      crm: 'http://localhost:5362',
      hr: 'https://hr.example.com',
      social: 'http://localhost:5364',
    })
    expect(config.apiBaseUrl).toBe('http://localhost:7071/api')
    expect(config.authApiHostname).toBe('auth.test')
    expect(config.environmentName).toBe('local')
  })

  it('keeps every address without a trailing slash', async () => {
    const config = await loadAppConfig(
      json({ ...file, apiBaseUrl: 'https://api.2s.42for.net/api/', adminUrl: 'https://app.2s.42for.net/' }),
      { ...production, VITE_DIRECTOR_URL: 'https://ignored.example.com/' } as ImportMetaEnv,
    )

    expect(config.apiBaseUrl).toBe('https://api.2s.42for.net/api')
    expect(config.adminUrl).toBe('https://app.2s.42for.net')
    expect(config.directorUrl).toBe('https://director.example.com')
  })

  it('resolves a relative address against the origin in development and in the mock', async () => {
    const mock = {
      DEV: false,
      MODE: 'e2e',
      VITE_API_BASE_URL: '/api',
      VITE_ADMIN_URL: '/mock/admin',
      VITE_DIRECTOR_URL: '/mock/director',
      VITE_APP_CAD_URL: '/mock/cad',
      VITE_APP_CRM_URL: '/mock/crm',
      VITE_APP_HR_URL: '/mock/hr',
      VITE_APP_SOCIAL_URL: '/mock/social',
    } as unknown as ImportMetaEnv

    const config = await loadAppConfig(json({}), mock)

    expect(config.apiBaseUrl).toBe(`${location.origin}/api`)
    expect(config.directorUrl).toBe(`${location.origin}/mock/director`)
    expect(config.apps.social).toBe(`${location.origin}/mock/social`)
    expect((await loadAppConfig(json({}), { ...mock, DEV: true, MODE: 'development' })).apps.cad).toBe(
      `${location.origin}/mock/cad`,
    )
  })

  it('refuses a relative address in a deployed build, naming the member', async () => {
    const failure = loadAppConfig(
      json({ ...file, directorUrl: '/director', apps: { ...file.apps, crm: 'crm' } }),
      production,
    )

    await expect(failure).rejects.toBeInstanceOf(AppConfigError)
    await expect(failure).rejects.toThrow(
      'Not an absolute URL: directorUrl (VITE_DIRECTOR_URL), apps.crm (VITE_APP_CRM_URL).',
    )
  })

  it('fails without a required address, naming every missing member', async () => {
    const failure = loadAppConfig(
      json({ apiBaseUrl: 'https://api.2s.42for.net/api', apps: { cad: 'https://cad.example.com' } }),
      production,
    )

    await expect(failure).rejects.toBeInstanceOf(AppConfigError)
    await expect(failure).rejects.toThrow(
      'Missing in /app-config.json: adminUrl (VITE_ADMIN_URL), directorUrl (VITE_DIRECTOR_URL), ' +
        'apps.crm (VITE_APP_CRM_URL), apps.hr (VITE_APP_HR_URL), apps.social (VITE_APP_SOCIAL_URL).',
    )
  })

  it('fails without anything, and a file that is not an object counts as none', async () => {
    await expect(loadAppConfig(offline, production)).rejects.toThrow('apiBaseUrl (VITE_API_BASE_URL)')
    await expect(loadAppConfig(json(['not', 'a', 'config']), production)).rejects.toBeInstanceOf(AppConfigError)
    await expect(loadAppConfig(json({ ...file, apps: 'cad' }), production)).rejects.toThrow(
      'apps.cad (VITE_APP_CAD_URL)',
    )
  })

  it('knows the hosts where AuthKit devMode is allowed', () => {
    expect(isLocalhost('localhost')).toBe(true)
    expect(isLocalhost('127.0.0.1')).toBe(true)
    expect(isLocalhost('exhibition.2s.42for.net')).toBe(false)
  })
})

describe('the configuration of the running app', () => {
  it('gives the loaded configuration', () => {
    setAppConfig({ config: testConfig })

    expect(getAppConfig()).toBe(testConfig)
    expect(useAppConfigState().value.error).toBeUndefined()
  })

  it('throws the reason while there is none', () => {
    setAppConfig({ error: 'Missing in /app-config.json: directorUrl (VITE_DIRECTOR_URL).' })

    expect(() => getAppConfig()).toThrow('Missing in /app-config.json: directorUrl (VITE_DIRECTOR_URL).')
    expect(useAppConfigState().value.error).toContain('directorUrl')
  })
})
