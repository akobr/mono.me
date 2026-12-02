import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, nextTick } from 'vue'
import type { BuildInfo } from '@/boot/build'
import { updateCheckInterval, useAppUpdateStore, visibleCheckAfter } from '@/stores/app-update'

// The notice of a newer build of the admin UI (424-367): the tab compares the fingerprint of the deployed index.html
// with its own, every 5 minutes while visible, when it becomes visible again, and after a failed chunk.

// The fingerprint lists the paths sorted.
const running: BuildInfo = {
  version: __APP_VERSION__,
  fingerprint: ['/assets/index-Old.css', '/assets/index-Old.js'].join('\n'),
}

/** A built index.html with this entry and version. */
const indexHtml = (entry: string, version = '99.0.0') => `<!doctype html><html><head>
  <script type="module" crossorigin src="/assets/index-${entry}.js"></script>
  <link rel="stylesheet" crossorigin href="/assets/index-${entry}.css">
  <meta name="2s-admin-version" content="${version}">
</head><body><div id="app"></div></body></html>`

const html = (body: string, type = 'text/html; charset=utf-8', status = 200) =>
  new Response(body, { status, headers: { 'Content-Type': type } })

const fetchMock = vi.fn<typeof fetch>()
let visibility: DocumentVisibilityState = 'visible'
let store: ReturnType<typeof useAppUpdateStore> | undefined

// The toasts are global state of Nuxt UI, read in the context of an app.
const toastContext = createApp({})
const toasts = () => toastContext.runWithContext(() => useToast().toasts.value)
const clearToasts = () => toastContext.runWithContext(() => useToast().clear())

function setVisibility(state: DocumentVisibilityState) {
  visibility = state
  document.dispatchEvent(new Event('visibilitychange'))
}

function started(build: BuildInfo = running) {
  store = useAppUpdateStore()
  store.start(build)
  return store
}

async function advance(ms: number) {
  await vi.advanceTimersByTimeAsync(ms)
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval', 'setTimeout', 'clearTimeout', 'Date'] })
  vi.stubGlobal('fetch', fetchMock)
  fetchMock.mockReset()
  fetchMock.mockImplementation(async () => html(indexHtml('Old', running.version)))
  visibility = 'visible'
  vi.spyOn(document, 'visibilityState', 'get').mockImplementation(() => visibility)
})

afterEach(() => {
  store?.$dispose()
  store = undefined
  clearToasts()
  vi.unstubAllGlobals()
  vi.useRealTimers()
})

describe('when the tab checks', () => {
  it('never checks without a fingerprint: the dev server and the unit tests', async () => {
    const update = started({ version: running.version })
    await advance(3 * updateCheckInterval)

    expect(fetchMock).not.toHaveBeenCalled()
    await expect(update.check()).resolves.toBe(false)
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('does not check at the start, then every 5 minutes', async () => {
    started()
    await advance(updateCheckInterval - 1)
    expect(fetchMock).not.toHaveBeenCalled()

    await advance(1)
    expect(fetchMock).toHaveBeenCalledTimes(1)
    await advance(updateCheckInterval)
    expect(fetchMock).toHaveBeenCalledTimes(2)
  })

  it('asks for the deployed index.html past every cache', async () => {
    started()
    await advance(updateCheckInterval)

    expect(fetchMock).toHaveBeenCalledWith('/index.html', {
      cache: 'no-store',
      credentials: 'same-origin',
      headers: { Accept: 'text/html' },
      // A stalled request gives up, so it does not hold the next checks.
      signal: expect.any(AbortSignal),
    })
  })

  it('does not check while the tab is hidden', async () => {
    started()
    setVisibility('hidden')
    await advance(3 * updateCheckInterval)

    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('checks when the tab becomes visible again after a minute, not before', async () => {
    started()
    setVisibility('hidden')
    await advance(visibleCheckAfter - 1)
    setVisibility('visible')
    await advance(0)
    expect(fetchMock).not.toHaveBeenCalled()

    setVisibility('hidden')
    await advance(1)
    setVisibility('visible')
    await advance(0)
    expect(fetchMock).toHaveBeenCalledTimes(1)
  })

  it('starts once', async () => {
    const update = started()
    update.start({ version: '0.0.1', fingerprint: 'other' })
    await advance(updateCheckInterval)

    expect(fetchMock).toHaveBeenCalledTimes(1)
    expect(update.current).toEqual(running)
  })

  it('shares one request among concurrent checks', async () => {
    const update = started()
    const results = await Promise.all([update.check(), update.check(), update.check()])

    expect(results).toEqual([false, false, false])
    expect(fetchMock).toHaveBeenCalledTimes(1)
  })

  it('checks after a chunk failed to load, without cancelling the event', async () => {
    started()
    const event = new Event('vite:preloadError', { cancelable: true })
    window.dispatchEvent(event)
    await advance(0)

    expect(fetchMock).toHaveBeenCalledTimes(1)
    expect(event.defaultPrevented).toBe(false)
  })
})

describe('what a check finds', () => {
  it('nothing new for the same build', async () => {
    const update = started()

    await expect(update.check()).resolves.toBe(false)
    expect(update.available).toBeNull()
    expect(toasts()).toEqual([])
  })

  it.each([
    ['a network error', () => Promise.reject(new TypeError('Failed to fetch'))],
    ['a 404', async () => html('Not found', 'text/html', 404)],
    ['a 500 with another page', async () => html(indexHtml('New'), 'text/html', 500)],
    ['JSON', async () => html(JSON.stringify({ apiBaseUrl: '/api' }), 'application/json')],
    ['a page without a build, as a captive portal', async () => html('<p>Sign in to the Wi-Fi</p>')],
  ])('nothing, silently, for %s', async (_name, answer) => {
    fetchMock.mockImplementation(answer as () => Promise<Response>)
    const update = started()

    await expect(update.check()).resolves.toBe(false)
    expect(update.available).toBeNull()
    expect(toasts()).toEqual([])
  })

  it('a newer build: the notice with its version, once, and no more checks', async () => {
    fetchMock.mockImplementation(async () => html(indexHtml('New', '99.0.0')))
    const update = started()
    await advance(updateCheckInterval)

    expect(update.available).toEqual({ version: '99.0.0' })
    const [toast] = toasts()
    expect(toasts()).toHaveLength(1)
    expect(toast).toMatchObject({
      id: 'app-update',
      title: 'A new version of 2S Admin is available',
      description: 'Reload to update to 99.0.0.',
      color: 'primary',
      type: 'background',
      duration: 0,
    })
    expect(toast?.actions?.map((action) => action.label)).toEqual(['Reload'])

    await advance(3 * updateCheckInterval)
    await expect(update.check()).resolves.toBe(true)
    expect(fetchMock).toHaveBeenCalledTimes(1)
    expect(toasts()).toHaveLength(1)
  })

  // No version: a build from before the versions, after a rollback.
  it.each([
    ['the same version', indexHtml('New', running.version), running.version],
    ['no version', indexHtml('New').replace(/<meta name="2s-admin-version"[^>]*>/, ''), undefined],
  ])('a newer build of %s: "Reload to get it."', async (_name, deployed, version) => {
    fetchMock.mockImplementation(async () => html(deployed))
    const update = started()
    await update.check()
    await nextTick()

    expect(update.available).toEqual({ version })
    expect(toasts()[0]?.description).toBe('Reload to get it.')
  })

  it('reloads the page with the action of the notice', async () => {
    const reload = vi.spyOn(window.location, 'reload').mockImplementation(() => {})
    fetchMock.mockImplementation(async () => html(indexHtml('New')))
    const update = started()
    await update.check()
    await nextTick()

    const onClick = toasts()[0]?.actions?.[0]?.onClick
    ;(Array.isArray(onClick) ? onClick : [onClick]).forEach((handler) => handler?.(new MouseEvent('click')))
    expect(reload).toHaveBeenCalledTimes(1)
  })
})

describe('a page that could not be loaded', () => {
  it('is told with an error toast', async () => {
    const update = started()
    update.pageFailed()
    await nextTick()

    expect(toasts()).toMatchObject([
      {
        id: 'page-load-failed',
        title: 'The page could not be loaded',
        description: 'Check your connection and try again.',
        color: 'error',
      },
    ])
  })
})
