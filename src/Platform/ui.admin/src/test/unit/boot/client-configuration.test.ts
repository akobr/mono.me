import { readFile } from 'node:fs/promises'
import path from 'node:path'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppConfig } from '@/boot/app-config'
import {
  clientConfigurationCacheMs,
  clientConfigurationRoute,
  clientConfigurationTimeoutMs,
  clientKey,
  clientKeyHeader,
  withClientConfiguration,
} from '@/boot/client-configuration'

// The settings of the app from the platform (GET internal/v1/clients/configuration): below the deployment's own values,
// above the defaults of a local run, and never in the way of the boot.
const config: AppConfig = { apiBaseUrl: 'https://api.test/api', environmentName: 'staging' }
const noDefaults = {} as ImportMetaEnv
const defaults = {
  VITE_DEFAULT_SENTRY_DSN: 'https://default@o1.ingest.de.sentry.io/1',
  VITE_DEFAULT_POSTHOG_PROJECT_TOKEN: 'phc_default',
  VITE_DEFAULT_POSTHOG_HOST: 'https://default.example.com',
} as ImportMetaEnv
const platform = {
  SentryDsn: 'https://platform@o1.ingest.de.sentry.io/2',
  PostHogProjectToken: 'phc_platform',
  PostHogHost: 'https://platform.example.com',
}

const fetchMock = vi.fn<typeof fetch>()

const answer = (body: unknown, status = 200) =>
  fetchMock.mockImplementation(
    async () => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } }),
  )

beforeEach(() => {
  sessionStorage.clear()
  fetchMock.mockReset()
  vi.stubGlobal('fetch', fetchMock)
})

afterEach(() => {
  vi.unstubAllGlobals()
  vi.useRealTimers()
})

describe('the platform as a source of the telemetry settings', () => {
  it('fills what the deployment leaves unset, and leaves the rest as it is', async () => {
    answer({ AdminUi: platform, Sform: { SentryDsn: 'https://sform@o1.ingest.de.sentry.io/3' } })

    expect(await withClientConfiguration(config, defaults)).toEqual({
      ...config,
      sentryDsn: platform.SentryDsn,
      posthogProjectToken: platform.PostHogProjectToken,
      posthogHost: platform.PostHogHost,
    })
  })

  it('asks the API of the deployment with the client key and no credentials', async () => {
    answer({})

    await withClientConfiguration(config, noDefaults)

    expect(fetchMock).toHaveBeenCalledOnce()
    const [url, init] = fetchMock.mock.lastCall!
    expect(url).toBe('https://api.test/api/internal/v1/clients/configuration')
    expect(init?.headers).toEqual({ [clientKeyHeader]: clientKey })
    expect(init).toMatchObject({ credentials: 'omit', cache: 'no-cache' })
  })

  it('leaves each value of the deployment, an empty one too', async () => {
    answer({ AdminUi: platform })

    const result = await withClientConfiguration(
      { ...config, sentryDsn: '', posthogProjectToken: 'phc_local' },
      defaults,
    )

    expect(result).toMatchObject({
      sentryDsn: '',
      posthogProjectToken: 'phc_local',
      posthogHost: platform.PostHogHost,
    })
  })

  it('asks for nothing when the deployment sets every value', async () => {
    const own = {
      ...config,
      sentryDsn: '',
      posthogProjectToken: 'phc_local',
      posthogHost: 'https://eu.i.posthog.com',
      showNotOffered: true,
    }

    expect(await withClientConfiguration(own, defaults)).toBe(own)
    expect(fetchMock).not.toHaveBeenCalled()

    // one setting is enough to ask
    answer({ AdminUi: { ShowNotOffered: false } })
    expect(await withClientConfiguration({ ...own, showNotOffered: undefined }, defaults)).toEqual({
      ...own,
      showNotOffered: false,
    })
  })

  it('takes an empty value of the platform: it turns the feature off', async () => {
    answer({ AdminUi: { SentryDsn: '' } })

    expect(await withClientConfiguration(config, defaults)).toMatchObject({
      sentryDsn: '',
      posthogProjectToken: 'phc_default',
    })
  })

  it('takes the defaults of a local run only when nobody sets a value; a build has none', async () => {
    answer({})

    expect(await withClientConfiguration(config, defaults)).toMatchObject({
      sentryDsn: defaults.VITE_DEFAULT_SENTRY_DSN,
      posthogProjectToken: 'phc_default',
      posthogHost: 'https://default.example.com',
    })
    expect((await withClientConfiguration(config, noDefaults)).sentryDsn).toBeUndefined()
  })
})

describe('whether the app shows what the deployment does not offer (424-607)', () => {
  it.each([true, false])('is what the platform says: %s', async (show) => {
    answer({ AdminUi: { ShowNotOffered: show } })

    expect((await withClientConfiguration(config, noDefaults)).showNotOffered).toBe(show)
    // and again from the answer that the tab keeps
    expect((await withClientConfiguration(config, noDefaults)).showNotOffered).toBe(show)
    expect(fetchMock).toHaveBeenCalledOnce()
  })

  it.each([true, false])('is what the deployment of the app says, %s, whatever the platform says', async (show) => {
    answer({ AdminUi: { ShowNotOffered: !show } })

    expect((await withClientConfiguration({ ...config, showNotOffered: show }, noDefaults)).showNotOffered).toBe(show)
  })

  it.each([undefined, null, '', 'false', 0])('is open when the platform says %j, which is no boolean', async (value) => {
    answer({ AdminUi: { ShowNotOffered: value } })

    expect((await withClientConfiguration(config, noDefaults)).showNotOffered).toBeUndefined()
  })
})

describe('the answer of the platform', () => {
  it('is kept in the tab for five minutes', async () => {
    vi.useFakeTimers({ now: 1_000_000, toFake: ['Date'] })
    answer({ AdminUi: platform })
    await withClientConfiguration(config, noDefaults)

    vi.setSystemTime(1_000_000 + clientConfigurationCacheMs - 1)
    expect((await withClientConfiguration(config, noDefaults)).sentryDsn).toBe(platform.SentryDsn)
    expect(fetchMock).toHaveBeenCalledOnce()

    vi.setSystemTime(1_000_000 + clientConfigurationCacheMs)
    answer({})
    expect((await withClientConfiguration(config, noDefaults)).sentryDsn).toBeUndefined()
    expect(fetchMock).toHaveBeenCalledTimes(2)
  })

  it('is kept per API', async () => {
    answer({ AdminUi: platform })
    await withClientConfiguration(config, noDefaults)
    await withClientConfiguration({ ...config, apiBaseUrl: 'https://other.test/api' }, noDefaults)

    expect(fetchMock).toHaveBeenCalledTimes(2)
  })

  it.each([401, 404])('%i of an API without the endpoint or the key says nothing, and is kept', async (status) => {
    answer({ Message: 'no' }, status)

    expect((await withClientConfiguration(config, defaults)).posthogProjectToken).toBe('phc_default')
    await withClientConfiguration(config, defaults)

    expect(fetchMock).toHaveBeenCalledOnce()
  })

  it.each([429, 500, 503])('%i says nothing, and is asked again', async (status) => {
    answer({ Message: 'later' }, status)

    expect((await withClientConfiguration(config, defaults)).posthogProjectToken).toBe('phc_default')
    await withClientConfiguration(config, defaults)

    expect(fetchMock).toHaveBeenCalledTimes(2)
  })

  it('never fails the boot: offline, a timeout, no JSON, another shape', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'))
    fetchMock.mockRejectedValueOnce(new DOMException('The operation timed out.', 'TimeoutError'))
    fetchMock.mockResolvedValueOnce(new Response('<html>'))
    for (let run = 0; run < 3; run++) {
      expect((await withClientConfiguration(config, defaults)).posthogProjectToken).toBe('phc_default')
    }

    for (const body of [null, [], 'text', { AdminUi: null }, { AdminUi: { SentryDsn: 5, PostHogProjectToken: {} } }]) {
      sessionStorage.clear()
      answer(body)
      expect(await withClientConfiguration(config, noDefaults)).toEqual(config)
    }
  })

  it('counts without sessionStorage too, and is asked for at every load', async () => {
    vi.stubGlobal('sessionStorage', {
      getItem: () => {
        throw new DOMException('denied', 'SecurityError')
      },
      setItem: () => {
        throw new DOMException('denied', 'SecurityError')
      },
    })
    answer({ AdminUi: platform })

    expect((await withClientConfiguration(config, defaults)).posthogProjectToken).toBe('phc_platform')
    expect((await withClientConfiguration(config, defaults)).posthogProjectToken).toBe('phc_platform')
    expect(fetchMock).toHaveBeenCalledTimes(2)
  })

  it('is not waited for longer than three seconds', async () => {
    const timeout = vi.spyOn(AbortSignal, 'timeout')
    answer({})

    await withClientConfiguration(config, noDefaults)

    expect(clientConfigurationTimeoutMs).toBe(3_000)
    expect(timeout).toHaveBeenCalledExactlyOnceWith(clientConfigurationTimeoutMs)
    expect(fetchMock.mock.lastCall![1]?.signal).toBe(timeout.mock.results[0]!.value)
  })
})

it('has the contract of the API', async () => {
  // The working folder of Vitest is the package.
  const file = path.resolve('../../Storyteller/Abstractions.Access/src/Clients/ClientsContract.cs')
  const source = await readFile(file, 'utf8')
  const constant = (name: string) => new RegExp(`const string ${name} = "([^"]+)";`).exec(source)?.[1]

  expect(constant('ConfigurationRoute')).toBe(clientConfigurationRoute)
  expect(constant('KeyHeader')).toBe(clientKeyHeader)
  expect(constant('Key')).toBe(clientKey)
})
