import { computed, onScopeDispose, toValue, watch, type ComputedRef, type MaybeRefOrGetter } from 'vue'
import { useAppFeedStore, type AppFeed } from '@/stores/app-feeds'
import type { AppName } from '@/utils/apps'

/**
 * The tenants of one application, for as long as the calling component lives: the application is woken first
 * (GET /), then GET /api/tenants is polled every ten seconds, and every three while a run is on stage. The feed is
 * shared, so two components that show the same application make one poll between them.
 *
 *   const crm = useAppTenants('crm')
 *   crm.phase.value      // 'loading' | 'waking' | 'ready' | 'failed' | 'unreachable'
 *   crm.tenants.value    // every tenant with its settings and the visitor's state
 *   crm.marksOf(key)     // what changed in the last ten seconds, by path
 */
export function useAppTenants(app: AppName): AppFeed {
  const feed = useAppFeedStore().feed(app)
  onScopeDispose(feed.watch())
  return feed
}

/** The feeds of several applications at once, for a list that is known only later: the scenario player's. */
export interface AppFeeds {
  /** The feeds that are watched now, in the order of the list. */
  feeds: ComputedRef<AppFeed[]>
  /** The feed of an application of the list, or undefined for one that is not on it. */
  of(app: AppName): AppFeed | undefined
  /**
   * True once every application of the list answered GET /api/tenants since it was last watched or resumed: the gate
   * of Start. An answer of an earlier visit does not count, because the application may sleep again. False for no
   * list.
   */
  allReady: ComputedRef<boolean>
}

/**
 * Watches the applications of a list that may change, such as the applications a scenario's effects name. An
 * application that leaves the list is no longer watched; all of them are let go with the calling component.
 */
export function useAppFeeds(apps: MaybeRefOrGetter<readonly AppName[]>): AppFeeds {
  const store = useAppFeedStore()
  const releases = new Map<AppName, () => void>()
  const names = computed(() => [...new Set(toValue(apps))])

  watch(
    names,
    (wanted) => {
      for (const [app, release] of releases) {
        if (!wanted.includes(app)) {
          release()
          releases.delete(app)
        }
      }
      for (const app of wanted) {
        if (!releases.has(app)) {
          releases.set(app, store.feed(app).watch())
        }
      }
    },
    { immediate: true },
  )

  onScopeDispose(() => {
    for (const release of releases.values()) {
      release()
    }
    releases.clear()
  })

  const feeds = computed(() => names.value.map((app) => store.feed(app)))

  return {
    feeds,
    of: (app) => (names.value.includes(app) ? store.feed(app) : undefined),
    allReady: computed(() => feeds.value.length > 0 && feeds.value.every((feed) => feed.fresh.value)),
  }
}
