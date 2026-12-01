import { ref, shallowRef, watch } from 'vue'
import { defineStore } from 'pinia'
import { useDocumentVisibility, useEventListener, useIntervalFn } from '@vueuse/core'
import { parseBuild, runningBuild, type BuildInfo } from '@/boot/build'

/** How often an open, visible tab asks whether a newer build is deployed. */
export const updateCheckInterval = 5 * 60_000
/** A tab that becomes visible again checks when its last check is at least this old. */
export const visibleCheckAfter = 60_000
/** A check that has no answer by then gives up, so a stalled request does not hold the later ones. */
export const checkTimeout = 10_000

export interface AvailableUpdate {
  /** The version of the deployed build, when its index.html names one. */
  version?: string
}

/**
 * Tells a tab that a newer build of the admin UI is deployed (424-367): the tab keeps running the build it loaded, and
 * after a deployment its lazy pages are gone. It compares the fingerprint of the deployed index.html with its own,
 * every 5 minutes while visible, when it becomes visible again, and after a chunk failed to load. A newer build shows a
 * toast once, and the footer, the release notes and the command palette offer Reload.
 *
 * The composables live in the setup body, in the store's effect scope ($dispose ends them); actions would run them in
 * the caller's scope.
 */
export const useAppUpdateStore = defineStore('app-update', () => {
  const toast = useToast()
  const visibility = useDocumentVisibility()

  const current = shallowRef<BuildInfo>(runningBuild)
  const available = ref<AvailableUpdate | null>(null)
  let started = false
  let lastCheck = 0
  let pending: Promise<boolean> | undefined

  const interval = useIntervalFn(() => void check(), updateCheckInterval, { immediate: false })

  // Hidden tabs do not ask; a tab brought back after a while asks at once.
  watch(visibility, (state) => {
    if (!started || available.value) {
      return
    }
    if (state === 'hidden') {
      interval.pause()
      return
    }
    interval.resume()
    if (Date.now() - lastCheck >= visibleCheckAfter) {
      void check()
    }
  })

  // A lazy chunk or its CSS failed: after a deployment the chunks of the old build are gone. The event is not
  // cancelled, so the error still reaches the router or the component.
  useEventListener(window, 'vite:preloadError', () => {
    if (started) {
      void check()
    }
  })

  /** Starts the checks, once, for a built app: the dev server and the unit tests have no fingerprint. */
  function start(build: BuildInfo = runningBuild): void {
    if (started || !build.fingerprint) {
      return
    }
    started = true
    current.value = build
    // Not at once: the tab has just loaded the newest build.
    lastCheck = Date.now()
    if (visibility.value !== 'hidden') {
      interval.resume()
    }
  }

  /** Whether a newer build is deployed; a failure to tell is not one. Concurrent calls share one request. */
  function check(): Promise<boolean> {
    if (available.value) {
      return Promise.resolve(true)
    }
    if (!started) {
      return Promise.resolve(false)
    }
    pending ??= compare().finally(() => (pending = undefined))
    return pending
  }

  async function compare(): Promise<boolean> {
    lastCheck = Date.now()
    const deployed = await fetchDeployedBuild()
    if (!deployed?.fingerprint || deployed.fingerprint === current.value.fingerprint) {
      return false
    }
    markAvailable(deployed.version)
    return true
  }

  function markAvailable(version: string | undefined): void {
    if (available.value) {
      return
    }
    available.value = { version }
    interval.pause()
    const newer = version && version !== current.value.version
    toast.add({
      id: 'app-update',
      title: 'A new version of 2S Admin is available',
      description: newer ? `Reload to update to ${version}.` : 'Reload to get it.',
      icon: 'i-lucide-circle-arrow-up',
      color: 'primary',
      // Polite: nobody asked for it. It stays until it is closed; the footer and the palette keep Reload.
      type: 'background',
      duration: 0,
      actions: [{ label: 'Reload', icon: 'i-lucide-refresh-cw', color: 'primary', onClick: reload }],
    })
  }

  /** A lazy page failed to load, and no newer build explains it: the connection, a blocked request. */
  function pageFailed(): void {
    toast.add({
      id: 'page-load-failed',
      title: 'The page could not be loaded',
      description: 'Check your connection and try again.',
      icon: 'i-lucide-circle-alert',
      color: 'error',
    })
  }

  /** Loads the newest build; an editor with unsaved changes asks first (useUnsavedChanges). */
  function reload(): void {
    window.location.reload()
  }

  return { current, available, start, check, pageFailed, reload }
})

/** The deployed index.html as a build; undefined when it cannot be read as one. */
async function fetchDeployedBuild(): Promise<Partial<BuildInfo> | undefined> {
  try {
    const response = await fetch(`${import.meta.env.BASE_URL}index.html`, {
      cache: 'no-store',
      credentials: 'same-origin',
      headers: { Accept: 'text/html' },
      signal: AbortSignal.timeout(checkTimeout),
    })
    // Servers add a charset ("text/html; charset=utf-8").
    const mediaType = (response.headers.get('content-type') ?? '').split(';')[0]!.trim().toLowerCase()
    if (!response.ok || mediaType !== 'text/html') {
      return undefined
    }
    return parseBuild(await response.text())
  } catch {
    return undefined
  }
}
