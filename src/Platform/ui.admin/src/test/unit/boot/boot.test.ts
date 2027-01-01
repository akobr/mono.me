import { describe, expect, it, vi } from 'vitest'
import { configureStoryteller, getStorytellerConfig, StorytellerError } from '@42for.net/2splatform.sdk'
import { apiReadTimeoutMs, apiTimeoutMs, apiWriteTimeoutMs, configureApi } from '@/boot/api'
import { AppConfigError, isLocalhost, loadAppConfig } from '@/boot/app-config'
import { onApiError, reportApiError, shouldReport } from '@/boot/api-errors'
import { shouldRetry } from '@/boot/query'
import { captureApiError } from '@/boot/telemetry'

vi.mock('@/boot/telemetry', () => ({ captureApiError: vi.fn() }))

const json = (body: unknown) =>
  vi.fn(
    async () => new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } }),
  ) as unknown as typeof fetch

describe('loadAppConfig', () => {
  it('prefers /app-config.json and falls back to VITE_* variables', async () => {
    const config = await loadAppConfig(json({ apiBaseUrl: 'https://api.test/api/', environmentName: 'staging' }), {
      VITE_AUTH_API_HOSTNAME: 'auth.test',
    } as ImportMetaEnv)

    expect(config).toEqual({
      apiBaseUrl: 'https://api.test/api',
      authApiHostname: 'auth.test',
      environmentName: 'staging',
    })
  })

  it('reads the telemetry keys and the release', async () => {
    const config = await loadAppConfig(
      json({
        apiBaseUrl: 'https://api.test/api',
        sentryDsn: 'https://key@o1.ingest.de.sentry.io/2',
        posthogProjectToken: ' phc_file ',
        release: '65c570ed',
      }),
      {
        VITE_SENTRY_DSN: 'https://other@o1.ingest.de.sentry.io/3',
        VITE_POSTHOG_PROJECT_TOKEN: 'phc_env',
      } as ImportMetaEnv,
    )

    expect(config).toMatchObject({
      sentryDsn: 'https://key@o1.ingest.de.sentry.io/2',
      posthogProjectToken: 'phc_file',
      release: '65c570ed',
    })
    // startTelemetry takes the EU host when the platform sets none either.
    expect(config.posthogHost).toBeUndefined()
  })

  it('falls back to the telemetry variables, and keeps an empty key apart from a missing one', async () => {
    const fromVariables = await loadAppConfig(json({ apiBaseUrl: 'https://api.test/api', posthogHost: ' ' }), {
      VITE_POSTHOG_PROJECT_TOKEN: 'phc_env',
      VITE_POSTHOG_HOST: 'https://posthog.example.com',
    } as ImportMetaEnv)
    const none = await loadAppConfig(json({ apiBaseUrl: 'https://api.test/api', sentryDsn: '' }), {} as ImportMetaEnv)

    expect(fromVariables).toMatchObject({
      posthogProjectToken: 'phc_env',
      posthogHost: 'https://posthog.example.com',
    })
    expect(fromVariables.sentryDsn).toBeUndefined()
    // Empty turns it off; missing leaves it to the platform (withClientConfiguration).
    expect(none.sentryDsn).toBe('')
    expect(none.posthogProjectToken).toBeUndefined()
    expect(none.release).toBeUndefined()
  })

  it.each([
    [{ showNotOffered: false }, {}, false],
    [{ showNotOffered: true }, { VITE_SHOW_NOT_OFFERED: 'false' }, true],
    [{}, { VITE_SHOW_NOT_OFFERED: ' False ' }, false],
    [{}, { VITE_SHOW_NOT_OFFERED: 'true' }, true],
    // not set: the platform says it
    [{}, { VITE_SHOW_NOT_OFFERED: '' }, undefined],
    [{ showNotOffered: 'no' }, {}, undefined],
    [{ showNotOffered: null }, {}, undefined],
    // neither a boolean nor a text: the next source counts
    [{ showNotOffered: [false] }, {}, undefined],
    [{ showNotOffered: [false] }, { VITE_SHOW_NOT_OFFERED: 'true' }, true],
    [{ showNotOffered: { toString: null } }, { VITE_SHOW_NOT_OFFERED: 'false' }, false],
  ])('reads whether to show what is not offered from %j and %j', async (file, variables, expected) => {
    const config = await loadAppConfig(
      json({ apiBaseUrl: 'https://api.test/api', ...file }),
      variables as unknown as ImportMetaEnv,
    )

    expect(config.showNotOffered).toBe(expected)
  })

  it('resolves a relative API address against the origin', async () => {
    const config = await loadAppConfig(json({}), { VITE_API_BASE_URL: '/api' } as ImportMetaEnv)

    expect(config.apiBaseUrl).toBe(`${location.origin}/api`)
  })

  it('fails without an API address', async () => {
    const failing = vi.fn(async () => {
      throw new TypeError('offline')
    }) as unknown as typeof fetch

    await expect(loadAppConfig(failing, {} as ImportMetaEnv)).rejects.toBeInstanceOf(AppConfigError)
  })

  it('knows the hosts where AuthKit devMode is allowed', () => {
    expect(isLocalhost('localhost')).toBe(true)
    expect(isLocalhost('127.0.0.1')).toBe(true)
    expect(isLocalhost('admin.42for.net')).toBe(false)
  })
})

describe('global API errors', () => {
  it('reports server errors and unreachable APIs, not 4xx or aborts', () => {
    expect(shouldReport(new StorytellerError({ status: 503, message: 'down' }))).toBe(true)
    expect(shouldReport(new StorytellerError({ status: 0, message: 'offline' }))).toBe(true)
    expect(shouldReport(new StorytellerError({ status: 0, message: 'aborted', aborted: true }))).toBe(false)
    expect(shouldReport(new StorytellerError({ status: 409, message: 'conflict' }))).toBe(false)
  })

  it('notifies listeners until they unsubscribe', () => {
    const listener = vi.fn()
    const off = onApiError(listener)

    reportApiError(new StorytellerError({ status: 500, message: 'Boom', hint: 'Try later.' }))
    off()
    reportApiError(new StorytellerError({ status: 500, message: 'Again' }))

    expect(listener).toHaveBeenCalledExactlyOnceWith({ title: 'The API failed', description: 'Try later.' })
  })

  it('sends Sentry exactly what it reports', () => {
    vi.mocked(captureApiError).mockClear()
    const reported = [
      new StorytellerError({ status: 503, message: 'down' }),
      new StorytellerError({ status: 0, message: 'offline' }),
      new TypeError('boom'),
    ]
    const ignored = [
      new StorytellerError({ status: 404, message: 'missing' }),
      new StorytellerError({ status: 0, message: 'aborted', aborted: true }),
      new DOMException('aborted', 'AbortError'),
    ]

    for (const error of [...reported, ...ignored]) {
      reportApiError(error)
    }

    expect(vi.mocked(captureApiError).mock.calls).toEqual(reported.map((error) => [error]))
  })

  it('retries a failed read once, but never a 4xx', () => {
    expect(shouldRetry(0, new StorytellerError({ status: 502, message: 'bad gateway' }))).toBe(true)
    expect(shouldRetry(1, new StorytellerError({ status: 502, message: 'bad gateway' }))).toBe(false)
    expect(shouldRetry(0, new StorytellerError({ status: 404, message: 'missing' }))).toBe(false)
  })
})

describe('request timeouts', () => {
  const timedOut = () =>
    new StorytellerError({
      status: 0,
      message: 'The Storyteller API did not answer within 30 s (/api/v1/acme/billing/default/annotations).',
      timedOut: true,
    })

  it('gives a read 30 s and any other request 120 s', () => {
    expect(apiReadTimeoutMs).toBe(30_000)
    expect(apiWriteTimeoutMs).toBe(120_000)
    expect(apiTimeoutMs({ method: 'GET' })).toBe(30_000)
    expect(apiTimeoutMs({ method: 'HEAD' })).toBe(30_000)
    for (const method of ['POST', 'PUT', 'PATCH', 'DELETE']) {
      expect(apiTimeoutMs({ method })).toBe(120_000)
    }
  })

  it('configures the SDK with them', () => {
    const shared = getStorytellerConfig()
    try {
      configureApi({ apiBaseUrl: 'https://api.test/api', environmentName: 'test' }, () => {})

      expect(getStorytellerConfig().timeoutMs).toBe(apiTimeoutMs)
    } finally {
      configureStoryteller(shared)
    }
  })

  it('does not retry a timeout: a second wait before the error is worse than its Retry', () => {
    expect(shouldRetry(0, timedOut())).toBe(false)
    expect(shouldRetry(0, new StorytellerError({ status: 0, message: 'offline' }))).toBe(true)
  })

  it('reports a timeout like any status-0 failure, with its own title', () => {
    vi.mocked(captureApiError).mockClear()
    const listener = vi.fn()
    const off = onApiError(listener)
    const error = timedOut()

    reportApiError(error)
    off()

    expect(listener).toHaveBeenCalledExactlyOnceWith({
      title: 'The API did not answer in time',
      description: error.message,
    })
    expect(vi.mocked(captureApiError)).toHaveBeenCalledExactlyOnceWith(error)
  })
})
