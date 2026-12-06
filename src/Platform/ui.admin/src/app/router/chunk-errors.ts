import type { Router } from 'vue-router'
import { hasUnsavedChanges, leaveWithoutPrompt } from '@/composables/useUnsavedChanges'
import { useAppUpdateStore } from '@/stores/app-update'

/** The key of the time of the last automatic reload after a chunk error, in sessionStorage. */
export const chunkReloadKey = '2s-admin.chunk-reload'
/** Within this time of an automatic reload, a chunk error does not reload again. */
export const chunkReloadPause = 60_000

const chunkErrorMessages = [
  'Failed to fetch dynamically imported module', // Chromium
  'error loading dynamically imported module', // Firefox
  'Importing a module script failed', // Safari
  'Unable to preload CSS', // Vite's preload helper
]

/** A failed dynamic import or CSS preload, as browsers and Vite word it. */
export function isChunkLoadError(error: unknown): boolean {
  const message = error instanceof Error ? error.message : typeof error === 'string' ? error : ''
  return chunkErrorMessages.some((text) => message.includes(text))
}

export interface ChunkErrorRecoveryOptions {
  /** Whether a newer build is deployed; the update store asks the deployed index.html. */
  check?: () => Promise<boolean>
  /** Tells the user that the page could not be loaded. */
  failed?: () => void
  /** A full page load of an address. */
  navigate?: (href: string) => void
  /** The storage of the time of the last reload; it may throw, even when it is read. */
  storage?: () => Storage
  now?: () => number
}

/**
 * After a deployment the lazy pages of the old build are gone, and a navigation to one fails (424-367). When the
 * deployed index.html confirms a newer build, the browser loads the page the user asked for from it, once a minute at
 * most. Otherwise the failure has another cause, a lost connection or a blocked request: nothing reloads and the user is
 * told. The store is resolved at the error: main.ts creates the router before it installs Pinia.
 */
export function installChunkErrorRecovery(router: Router, options: ChunkErrorRecoveryOptions = {}): void {
  const check = options.check ?? (() => useAppUpdateStore().check())
  const failed = options.failed ?? (() => useAppUpdateStore().pageFailed())
  const navigate = options.navigate ?? ((href: string) => window.location.assign(href))
  const storage = options.storage ?? (() => window.sessionStorage)
  const now = options.now ?? Date.now

  // Every navigation that completes; a return to the same page during the check counts too.
  let navigations = 0
  router.afterEach((_to, _from, failure) => {
    if (!failure) {
      navigations++
    }
  })

  router.onError(async (error, to) => {
    if (!isChunkLoadError(error)) {
      // A listener stops the router's own report of the errors of a navigation, so it is kept for the others.
      console.error(error)
      return
    }
    // The navigations so far, when the page asked for failed; the check below takes a request.
    const before = navigations
    if (!(await check())) {
      console.error(error)
      failed()
      return
    }
    // The update notice of the check stays; without a reload the user decides. So it does when the user went on to
    // another page meanwhile: the reload would replace the page they chose.
    if (navigations !== before || !claimReload(storage, now())) {
      return
    }
    // The leave guards asked about unsaved changes before the router loaded the page. The page stays editable during
    // the check, so with unsaved changes now the browser asks again rather than losing edits made meanwhile.
    if (!hasUnsavedChanges()) {
      leaveWithoutPrompt()
    }
    navigate(router.resolve(to).href)
  })
}

/** Records an automatic reload; false within the pause after the last one, or when the storage fails (no loop). */
function claimReload(storage: () => Storage, time: number): boolean {
  try {
    const store = storage()
    const last = Number(store.getItem(chunkReloadKey) ?? Number.NaN)
    if (Number.isFinite(last) && time - last >= 0 && time - last < chunkReloadPause) {
      return false
    }
    store.setItem(chunkReloadKey, String(time))
    return true
  } catch {
    return false
  }
}
