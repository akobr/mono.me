import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApp } from 'vue'
import { createPinia, setActivePinia, type Pinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import { chunkReloadKey, chunkReloadPause, installChunkErrorRecovery, isChunkLoadError } from '@/router/chunk-errors'
import { useAppUpdateStore } from '@/stores/app-update'

// The browser's own prompt about unsaved changes is turned off before the reload, unless there are unsaved changes.
const leaveWithoutPrompt = vi.hoisted(() => vi.fn())
const unsaved = vi.hoisted(() => ({ value: false }))
vi.mock('@/composables/useUnsavedChanges', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@/composables/useUnsavedChanges')>()),
  leaveWithoutPrompt,
  hasUnsavedChanges: () => unsaved.value,
}))

// After a deployment the lazy pages of the old build are gone (424-367): a confirmed newer build loads the page the
// user asked for, once a minute at most; any other failure is told and nothing reloads.

const chunkError = () =>
  new TypeError('Failed to fetch dynamically imported module: https://app.test/assets/settings-B3uN_4dJ.js')

/** A router whose page /settings is a lazy chunk that fails to load. */
function routerWith(fail: () => unknown = chunkError) {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', component: { render: () => null } },
      { path: '/other', component: { render: () => null } },
      { path: '/settings', component: () => Promise.reject(fail()) },
    ],
  })
}

/** A storage of strings, like sessionStorage. */
function memoryStorage(): Storage {
  const values = new Map<string, string>()
  return {
    get length() {
      return values.size
    },
    clear: () => values.clear(),
    getItem: (key) => values.get(key) ?? null,
    key: (index) => [...values.keys()][index] ?? null,
    removeItem: (key) => void values.delete(key),
    setItem: (key, value) => void values.set(key, value),
  }
}

async function setUp(
  options: { newer?: boolean; fail?: () => unknown; storage?: () => Storage; check?: () => Promise<boolean> } = {},
) {
  const consoleError = vi.spyOn(console, 'error').mockImplementation(() => {})
  const router = routerWith(options.fail)
  await router.push('/')
  let time = 1_000_000
  const storage = memoryStorage()
  const recovery = {
    check: vi.fn(options.check ?? (async () => options.newer ?? true)),
    failed: vi.fn(),
    navigate: vi.fn<(href: string) => void>(),
    storage: options.storage ?? (() => storage),
    now: () => time,
  }
  installChunkErrorRecovery(router, recovery)

  /** Navigates to the failing page; the router rejects the navigation. */
  const open = async (query = '') => {
    await expect(router.push(`/settings${query}`)).rejects.toThrow()
    await vi.waitFor(() =>
      expect(recovery.check.mock.calls.length + recovery.failed.mock.calls.length).toBeGreaterThan(0),
    )
    await Promise.resolve()
  }
  const later = (ms: number) => (time += ms)
  return { router, recovery, storage, open, later, consoleError }
}

afterEach(() => {
  leaveWithoutPrompt.mockClear()
  unsaved.value = false
})

describe('isChunkLoadError', () => {
  it.each([
    'Failed to fetch dynamically imported module: https://app.test/assets/a.js',
    'error loading dynamically imported module: https://app.test/assets/a.js',
    'Importing a module script failed.',
    'Unable to preload CSS for /assets/a.css',
  ])('takes %j', (message) => {
    expect(isChunkLoadError(new TypeError(message))).toBe(true)
    expect(isChunkLoadError(message)).toBe(true)
  })

  it.each([new Error('Request failed with status 500'), new TypeError('x is undefined'), undefined, null, 42])(
    'leaves %j',
    (error) => {
      expect(isChunkLoadError(error)).toBe(false)
    },
  )
})

describe('the recovery from a chunk error', () => {
  it('loads the page the user asked for from the newer build, without the prompt of the browser', async () => {
    const { recovery, storage, open } = await setUp()

    await open('?tab=audit')

    expect(recovery.check).toHaveBeenCalledTimes(1)
    expect(recovery.navigate).toHaveBeenCalledWith('/settings?tab=audit')
    expect(recovery.failed).not.toHaveBeenCalled()
    expect(leaveWithoutPrompt).toHaveBeenCalledTimes(1)
    expect(storage.getItem(chunkReloadKey)).toBe('1000000')
  })

  it('lets the browser ask when the page has unsaved changes after the check, edited while it ran', async () => {
    const { recovery, open } = await setUp({
      check: async () => {
        unsaved.value = true
        return true
      },
    })

    await open()

    expect(recovery.navigate).toHaveBeenCalledWith('/settings')
    expect(leaveWithoutPrompt).not.toHaveBeenCalled()
  })

  it('does not reload when the user went on to another page during the check', async () => {
    let answer!: (newer: boolean) => void
    const { router, recovery } = await setUp({ check: () => new Promise<boolean>((resolve) => (answer = resolve)) })

    await expect(router.push('/settings')).rejects.toThrow()
    await vi.waitFor(() => expect(recovery.check).toHaveBeenCalled())
    await router.push('/other')
    answer(true)
    await new Promise((resolve) => setTimeout(resolve, 0))

    expect(recovery.navigate).not.toHaveBeenCalled()
    expect(leaveWithoutPrompt).not.toHaveBeenCalled()
  })

  it('does not reload when the user went to another page and back during the check', async () => {
    let answer!: (newer: boolean) => void
    const { router, recovery } = await setUp({ check: () => new Promise<boolean>((resolve) => (answer = resolve)) })

    await expect(router.push('/settings')).rejects.toThrow()
    await vi.waitFor(() => expect(recovery.check).toHaveBeenCalled())
    await router.push('/other')
    await router.push('/')
    answer(true)
    await new Promise((resolve) => setTimeout(resolve, 0))

    expect(recovery.navigate).not.toHaveBeenCalled()
  })

  it('reloads nothing and tells the user when no newer build explains it', async () => {
    const { recovery, open, consoleError } = await setUp({ newer: false })

    await open()

    expect(recovery.failed).toHaveBeenCalledTimes(1)
    expect(consoleError).toHaveBeenCalledWith(expect.objectContaining({ name: 'TypeError' }))
    expect(recovery.navigate).not.toHaveBeenCalled()
    expect(leaveWithoutPrompt).not.toHaveBeenCalled()
  })

  it('reloads once a minute at most, so a page that keeps failing does not loop', async () => {
    const { recovery, open, later } = await setUp()

    await open()
    later(chunkReloadPause - 1)
    await open()
    expect(recovery.navigate).toHaveBeenCalledTimes(1)

    later(1)
    await open()
    expect(recovery.navigate).toHaveBeenCalledTimes(2)
  })

  it('does not reload when the storage fails, even when it is read', async () => {
    const { recovery, open } = await setUp({
      storage: () => {
        throw new DOMException('The operation is insecure.', 'SecurityError')
      },
    })

    await open()

    expect(recovery.check).toHaveBeenCalledTimes(1)
    expect(recovery.navigate).not.toHaveBeenCalled()
    expect(recovery.failed).not.toHaveBeenCalled()
  })

  it('leaves other errors alone, reported on the console as the router reports them without a listener', async () => {
    const { recovery, router, consoleError } = await setUp({ fail: () => new Error('Request failed with status 500') })

    await expect(router.push('/settings')).rejects.toThrow('Request failed')
    await Promise.resolve()

    expect(consoleError).toHaveBeenCalledWith(expect.objectContaining({ message: 'Request failed with status 500' }))
    expect(recovery.check).not.toHaveBeenCalled()
    expect(recovery.failed).not.toHaveBeenCalled()
    expect(recovery.navigate).not.toHaveBeenCalled()
  })
})

describe('the recovery of the app', () => {
  it('is installed before Pinia: it resolves the update store at the error', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const pinia = createPinia()
    setActivePinia(undefined as unknown as Pinia)
    const router = routerWith()
    await router.push('/')
    expect(() => installChunkErrorRecovery(router)).not.toThrow()

    setActivePinia(pinia)
    await expect(router.push('/settings')).rejects.toThrow()
    // The store has not started (no built index.html), so no newer build explains the failure.
    const toastContext = createApp({})
    await vi.waitFor(() =>
      expect(toastContext.runWithContext(() => useToast().toasts.value.map((toast) => toast.id))).toContain(
        'page-load-failed',
      ),
    )
    expect(useAppUpdateStore().available).toBeNull()
    toastContext.runWithContext(() => useToast().clear())
  })
})
