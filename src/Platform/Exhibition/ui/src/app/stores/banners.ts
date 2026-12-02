import { shallowRef } from 'vue'
import { defineStore } from 'pinia'
import type { RouteLocationRaw } from 'vue-router'

/** A button of a banner: a link inside the app, or an action. */
export interface BannerAction {
  label: string
  to?: RouteLocationRaw
  onClick?: () => void
}

/**
 * A line across the top of every page, under the header: the session that ended, the exhibition that paused its
 * updates, a backend that asked to wait. Shown until its owner hides it.
 */
export interface Banner {
  /** One banner per id: showing it again replaces it in place. */
  id: string
  title: string
  description?: string
  /** A literal icon name: the client bundle holds only the icons its scan finds in the sources. */
  icon?: string
  color?: 'primary' | 'neutral' | 'info' | 'success' | 'warning' | 'error'
  actions?: readonly BannerAction[]
}

/**
 * The global banners, drawn by GlobalBanner in the layout. A composable or a store shows and hides its own:
 *
 *   const banners = useBannerStore()
 *   banners.show({ id: 'paused', title: 'The exhibition paused', actions: [{ label: 'Resume', onClick: resume }] })
 *   banners.hide('paused')
 */
export const useBannerStore = defineStore('banners', () => {
  const banners = shallowRef<readonly Banner[]>([])

  function show(banner: Banner): void {
    const index = banners.value.findIndex((shown) => shown.id === banner.id)
    banners.value = index < 0 ? [...banners.value, banner] : banners.value.with(index, banner)
  }

  function hide(id: string): void {
    if (banners.value.some((shown) => shown.id === id)) {
      banners.value = banners.value.filter((shown) => shown.id !== id)
    }
  }

  return { banners, show, hide }
})
