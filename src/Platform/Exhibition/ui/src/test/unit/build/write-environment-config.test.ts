// @vitest-environment node
import { execFile } from 'node:child_process'
import { access, copyFile, mkdir, mkdtemp, readFile, rm } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { promisify } from 'node:util'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'

// The deploy job runs build/write-environment-config.ts with Node's type stripping, which neither Vitest nor vue-tsc
// uses: syntax Node cannot strip (an enum, a namespace, a parameter property) or an import without its .ts extension
// would fail only on main, after the build. This runs the script as the step does, on a copy of the CSP file.
const root = fileURLToPath(new URL('../../..', import.meta.url))
const script = path.join(root, 'build/write-environment-config.ts')
const run = promisify(execFile)

// GitHub passes an empty string for a variable that is not set.
const variables = {
  API_BASE_URL: 'https://api.2s.42for.net/api',
  AUTH_API_HOSTNAME: '',
  AUTH_LOCAL_STORAGE_SESSION: 'true',
  ADMIN_URL: 'https://app.2s.42for.net',
  DIRECTOR_URL: 'https://director.example.com',
  APP_CAD_URL: 'https://cad.example.com',
  APP_CRM_URL: 'https://crm.example.com',
  APP_HR_URL: 'https://hr.example.com',
  APP_SOCIAL_URL: 'https://social.example.com',
  ENVIRONMENT_NAME: 'production',
}

describe('the environment configuration step of the deployment', () => {
  let cwd: string

  /** Runs the script with Node in a folder with dist/staticwebapp.config.json, as the deploy step does. */
  const writeEnvironmentConfig = (overrides: Partial<typeof variables> = {}) =>
    run(process.execPath, [script], { cwd, env: { ...process.env, ...variables, ...overrides } })

  beforeEach(async () => {
    cwd = await mkdtemp(path.join(tmpdir(), '2s-exhibition-environment-'))
    await mkdir(path.join(cwd, 'dist'))
    await copyFile(path.join(root, 'public/staticwebapp.config.json'), path.join(cwd, 'dist/staticwebapp.config.json'))
  })

  afterEach(async () => {
    await rm(cwd, { recursive: true, force: true })
  })

  it('runs with Node and writes app-config.json and the CSP origins', async () => {
    await writeEnvironmentConfig()

    expect(JSON.parse(await readFile(path.join(cwd, 'dist/app-config.json'), 'utf8'))).toEqual({
      apiBaseUrl: 'https://api.2s.42for.net/api',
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

    const configured = await readFile(path.join(cwd, 'dist/staticwebapp.config.json'), 'utf8')
    const csp = (JSON.parse(configured) as { globalHeaders: Record<string, string> }).globalHeaders[
      'Content-Security-Policy'
    ]
    expect(configured).not.toContain('__')
    expect(csp).toContain(
      "connect-src 'self' https://api.2s.42for.net https://director.example.com https://cad.example.com " +
        'https://crm.example.com https://hr.example.com https://social.example.com https://api.workos.com ' +
        'https://api.workos.com;',
    )
  })

  it('fails for a backend that is not an https URL, without writing anything', async () => {
    const failure = writeEnvironmentConfig({ DIRECTOR_URL: 'http://director.example.com' })

    // A non-zero exit rejects; the code itself differs per platform.
    await expect(failure).rejects.toMatchObject({
      stderr: expect.stringContaining('VITE_DIRECTOR_URL must be an absolute https URL.'),
    })
    await expect(access(path.join(cwd, 'dist/app-config.json'))).rejects.toThrow()
  })

  it('fails without a backend, naming its variable', async () => {
    await expect(writeEnvironmentConfig({ APP_HR_URL: '' })).rejects.toMatchObject({
      stderr: expect.stringContaining('VITE_APP_HR_URL is required.'),
    })
  })
})
