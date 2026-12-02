import { computed, effectScope, ref, shallowRef, watch, type ComputedRef, type Ref, type ShallowRef } from 'vue'
import { defineStore } from 'pinia'
import { appClient } from '@/api/apps'
import type { AppAnswer, SessionState, TenantsAnswer, TenantView } from '@/api/app-schemas'
import { asBackendError, type BackendError } from '@/api/errors'
import { useActivityStore } from '@/stores/activity'
import { useAnnouncerStore } from '@/stores/announcer'
import { useBannerStore } from '@/stores/banners'
import { useStageStore } from '@/stores/stage'
import { sawSessionStarted, setSessionStarted } from '@/utils/app-session'
import { appCards, appNames, type AppName } from '@/utils/apps'
import {
  changesAnnouncement,
  compareTenants,
  nextMarks,
  statusPath,
  type ChangeCount,
  type ValueMarks,
} from '@/utils/changes'
import { createServerClock, steadyNow } from '@/utils/server-clock'
import { limitTexts } from '@/utils/shell-texts'
import { applicationName } from '@/utils/tenants'

/** The pace of GET /api/tenants of an open application. */
export const tenantsPollMs = 10_000
/** The pace while the stage is live: a run is on, or the stage is being set, and for a minute after. */
export const tenantsLivePollMs = 3000
/** From this long without an answer the page says that the application is waking up. */
export const wakeSlowAfterMs = 2000
/** After this long without an answer the application cannot be reached; Retry starts over. */
export const wakeGiveUpAfterMs = 60_000
/** The pause between two tries of the wake-up call. */
export const wakeRetryMs = 2000
/** How long a 429 without `retryAfterSeconds` waits. */
export const defaultLimitWaitSeconds = 10

/**
 * Where an application's feed stands:
 * - `idle`: nobody watched it yet;
 * - `loading`: asked, no answer yet and less than two seconds went by;
 * - `waking`: still no answer after two seconds (and no older one to show);
 * - `ready`: it has an answer of GET /api/tenants, which may be an older one (`failure`, `slow`);
 * - `failed`: the application is awake, but its tenants did not come and none were seen before;
 * - `unreachable`: no answer within a minute.
 */
export type AppFeedPhase = 'idle' | 'loading' | 'waking' | 'ready' | 'failed' | 'unreachable'

/**
 * The tenants of one application, shared by every component that shows them: the application's own page, and the
 * scenario player for the effect of a step. See `useAppTenants(app)` for the way in.
 */
export interface AppFeed {
  readonly app: AppName
  /** The last good answer of GET /api/tenants. */
  readonly answer: Readonly<ShallowRef<TenantsAnswer | undefined>>
  readonly tenants: ComputedRef<readonly TenantView[]>
  readonly phase: ComputedRef<AppFeedPhase>
  /** True once GET /api/tenants answered: the application is up and has read the platform. */
  readonly ready: ComputedRef<boolean>
  /**
   * GET /api/tenants answered since the feed last started to be watched or resumed: the application is awake now.
   * `ready` may stand on an answer of an earlier visit, after which the application went back to sleep; this is what
   * the gate of Start asks.
   */
  readonly fresh: Readonly<Ref<boolean>>
  /** A wake-up call is on its way. */
  readonly waking: Readonly<Ref<boolean>>
  /** It has been for two seconds or longer: say that the application is waking up. */
  readonly slow: Readonly<Ref<boolean>>
  /** The last poll failed; `answer` is then the last good one. Cleared by the next good poll. */
  readonly failure: Readonly<ShallowRef<BackendError | undefined>>
  /** The application asked to wait this long (429). */
  readonly waitSeconds: Readonly<Ref<number | undefined>>
  /** The stage is live: the application, or the stage, says so. The feed then polls every three seconds. */
  readonly live: ComputedRef<boolean>
  /** GET /api/app: the Solution, the stage, the read speeds and the application's fixed choices. */
  readonly info: Readonly<ShallowRef<AppAnswer | undefined>>
  /** The values that changed in the last ten seconds, by tenant key and path. */
  readonly marks: Readonly<ShallowRef<Readonly<Record<string, ValueMarks>>>>
  /** The tenants whose session the application lost: their state started anew. */
  readonly restarted: Readonly<Ref<readonly string[]>>
  /** Starts to watch the application for a component; the returned function ends that. */
  watch(): () => void
  /** Asks for the tenants now, ahead of the next poll. */
  refresh(): Promise<void>
  /** The visitor asks again (Retry): starts over with the wake-up call, and ends a pause of the updates. */
  retry(): void
  tenant(key: string | undefined): TenantView | undefined
  /** The marks of one tenant by path; an empty object without any. */
  marksOf(key: string | undefined): ValueMarks
  /** Takes the state that an action answered, so the page shows it before the next poll. */
  setState(key: string, state: SessionState): void
  /** The visitor read the notice of a lost session. */
  dismissRestarted(key: string): void
  /** The application's time now in milliseconds, kept between its answers; undefined before the first one. */
  serverNow(): number | undefined
}

const noMarks: ValueMarks = Object.freeze({})

const sleep = (milliseconds: number) => new Promise<void>((resolve) => setTimeout(resolve, milliseconds))

function createAppFeed(app: AppName): AppFeed {
  const activity = useActivityStore()
  const stage = useStageStore()
  const banners = useBannerStore()
  const announcer = useAnnouncerStore()
  const client = appClient(app)
  const clock = createServerClock()
  const limitBannerId = `limit-${app}`

  const answer = shallowRef<TenantsAnswer>()
  const info = shallowRef<AppAnswer>()
  const failure = shallowRef<BackendError>()
  const waking = ref(false)
  const slow = ref(false)
  const unreachable = ref(false)
  const waitSeconds = ref<number>()
  const marks = shallowRef<Readonly<Record<string, ValueMarks>>>({})
  const restarted = ref<readonly string[]>([])
  const watchers = ref(0)
  const fresh = ref(false)

  let timer: ReturnType<typeof setTimeout> | undefined
  let pruneTimer: ReturnType<typeof setTimeout> | undefined
  // The poll that is on its way; there is never more than one.
  let pending: Promise<void> | undefined
  let infoPending = false
  // Moves whenever the feed stops or starts over; what an older cycle still brings is dropped.
  let cycle = 0
  // False for the first poll of a cycle: the first poll, and the first after a pause, mark nothing.
  let compareNext = false
  let detachActivity: (() => void) | undefined
  // Counts the states that actions set, and remembers the count of each tenant's last one: a poll that was asked
  // before an action answered would bring the state of before it.
  let stateEdits = 0
  const stateEditOf = new Map<string, number>()

  const tenants = computed<readonly TenantView[]>(() => answer.value?.tenants ?? [])
  const ready = computed(() => answer.value !== undefined)
  const live = computed(() => answer.value?.live === true || stage.live)
  const running = computed(() => watchers.value > 0 && activity.active)

  const phase = computed<AppFeedPhase>(() => {
    if (unreachable.value) {
      return 'unreachable'
    }
    if (answer.value) {
      return 'ready'
    }
    if (failure.value) {
      return 'failed'
    }
    if (slow.value) {
      return 'waking'
    }
    return watchers.value > 0 || waking.value ? 'loading' : 'idle'
  })

  function clearTimer(): void {
    clearTimeout(timer)
    timer = undefined
  }

  function schedule(milliseconds: number): void {
    clearTimer()
    timer = setTimeout(() => void poll(), milliseconds)
  }

  /** Drops the marks whose ten seconds are over, and comes back for the next one that ends. */
  function prune(): void {
    clearTimeout(pruneTimer)
    pruneTimer = undefined

    const now = steadyNow()
    const kept: Record<string, ValueMarks> = {}
    let soonest = Number.POSITIVE_INFINITY

    for (const [key, tenantMarks] of Object.entries(marks.value)) {
      const alive = nextMarks(tenantMarks, [], now)
      if (Object.keys(alive).length > 0) {
        kept[key] = alive
        soonest = Math.min(soonest, ...Object.values(alive).map((mark) => mark.until))
      }
    }

    marks.value = kept
    if (Number.isFinite(soonest)) {
      pruneTimer = setTimeout(prune, Math.max(0, soonest - now) + 1)
    }
  }

  /**
   * A good answer: what changed since the last one is marked and announced, and the answer becomes the feed's.
   * `editsWhenAsked` is `stateEdits` at the moment the poll was sent.
   */
  function take(polled: TenantsAnswer, editsWhenAsked: number): void {
    const previous = answer.value
    const now = steadyNow()

    // An action answered while this poll was on its way: the state it set is newer than the poll's.
    const next: TenantsAnswer = {
      ...polled,
      tenants: polled.tenants.map((tenant) => {
        const kept =
          (stateEditOf.get(tenant.key) ?? 0) > editsWhenAsked
            ? previous?.tenants.find((entry) => entry.key === tenant.key)
            : undefined
        return kept ? { ...tenant, state: kept.state } : tenant
      }),
    }

    if (compareNext && previous) {
      const before = new Map(previous.tenants.map((tenant) => [tenant.key, tenant]))
      const nextMarksByTenant: Record<string, ValueMarks> = { ...marks.value }
      const counts = new Map<string, ChangeCount>()

      for (const tenant of next.tenants) {
        const earlier = before.get(tenant.key)
        if (!earlier) {
          continue
        }

        // A tenant that lost or got its settings changed in every path at once: only its status is a change then.
        const changes =
          earlier.settings && tenant.settings
            ? compareTenants(earlier, tenant)
            : compareTenants(earlier, tenant).filter((change) => change.path === statusPath)

        if (changes.length > 0) {
          nextMarksByTenant[tenant.key] = nextMarks(nextMarksByTenant[tenant.key] ?? noMarks, changes, now)
          const application = applicationName(tenant, app)
          const count = counts.get(application) ?? { application, count: 0 }
          count.count += changes.length
          counts.set(application, count)
        }
      }

      if (counts.size > 0) {
        marks.value = nextMarksByTenant
        prune()
        // One sentence per poll and application, in a polite live region.
        const sentence = changesAnnouncement([...counts.values()])
        if (sentence) {
          announcer.announce(sentence)
        }
      }
    }

    // The application keeps a visitor for twenty quiet minutes, and loses everyone when it restarts.
    for (const tenant of next.tenants) {
      if (tenant.state.startedAt !== null) {
        setSessionStarted(app, tenant.key, true)
      } else if (sawSessionStarted(app, tenant.key)) {
        setSessionStarted(app, tenant.key, false)
        if (!restarted.value.includes(tenant.key)) {
          restarted.value = [...restarted.value, tenant.key]
        }
      }
    }

    compareNext = true
    answer.value = next
    fresh.value = true
    failure.value = undefined
    clock.sync(next.now)
    endLimit()
  }

  function endLimit(): void {
    if (waitSeconds.value !== undefined) {
      waitSeconds.value = undefined
      banners.hide(limitBannerId)
    }
  }

  /** GET /api/app, once: it does not change while the application runs. A failure is tried again with a later poll. */
  async function loadInfo(): Promise<void> {
    if (info.value || infoPending) {
      return
    }

    infoPending = true
    try {
      info.value = await client.getApp()
    } catch {
      // The tenants are what the page needs; the Solution's description can come later.
    } finally {
      infoPending = false
    }
  }

  function poll(): Promise<void> {
    if (!running.value) {
      return Promise.resolve()
    }

    pending ??= ask().finally(() => {
      pending = undefined
    })
    return pending
  }

  async function ask(): Promise<void> {
    const asked = cycle
    const editsWhenAsked = stateEdits

    try {
      const next = await client.getTenants()
      if (asked === cycle) {
        take(next, editsWhenAsked)
        schedule(live.value ? tenantsLivePollMs : tenantsPollMs)
        void loadInfo()
      }
    } catch (error) {
      if (asked === cycle) {
        const failed = asBackendError(error, app)
        failure.value = failed

        if (failed.status === 429) {
          // The application said when to come back: wait that long, say so, and return to the pace afterwards.
          const seconds = Math.max(1, Math.ceil(failed.retryAfterSeconds ?? defaultLimitWaitSeconds))
          waitSeconds.value = seconds
          banners.show({
            id: limitBannerId,
            title: limitTexts.title(appCards[app].title),
            description: limitTexts.description(seconds),
            icon: 'i-lucide-hourglass',
            color: 'warning',
          })
          schedule(seconds * 1000)
        } else {
          schedule(live.value ? tenantsLivePollMs : tenantsPollMs)
        }
      }
    }
    // An answer of a cycle that ended is dropped: the feed stopped, or started over and asks anew itself.
  }

  /**
   * The wake-up call: GET / until it answers. A sleeping application takes ten to thirty seconds; from two seconds
   * the page says so, and after a minute it gives up. Any answer, also a refusal, means that the service is up.
   */
  async function wake(asked: number): Promise<boolean> {
    waking.value = true
    slow.value = false
    unreachable.value = false
    const started = steadyNow()
    // In whole milliseconds: a steady clock counts in fractions, and a call with a sliver of time left helps nobody.
    const timeLeft = () => wakeGiveUpAfterMs - Math.round(steadyNow() - started)
    const slowTimer = setTimeout(() => {
      if (asked === cycle) {
        slow.value = true
      }
    }, wakeSlowAfterMs)

    try {
      for (;;) {
        const left = timeLeft()
        if (left <= 0) {
          unreachable.value = true
          return false
        }

        try {
          await client.root({ timeoutMs: left })
          return asked === cycle
        } catch (error) {
          if (asked !== cycle) {
            return false
          }

          const failed = asBackendError(error, app)
          if (!failed.unanswered && failed.status < 500) {
            return true
          }
          const pause = Math.min(wakeRetryMs, timeLeft())
          if (pause > 0) {
            await sleep(pause)
          }
          if (asked !== cycle) {
            return false
          }
        }
      }
    } finally {
      clearTimeout(slowTimer)
      if (asked === cycle) {
        waking.value = false
        slow.value = false
      }
    }
  }

  /** Starts a cycle: the wake-up call, then the first poll, which marks nothing. */
  function begin(): void {
    const asked = ++cycle
    clearTimer()
    compareNext = false
    // Nobody asked for a while, so the application may be asleep: the answer that is shown says nothing of now.
    fresh.value = false
    failure.value = undefined

    void (async () => {
      if (await wake(asked)) {
        // A poll of the cycle before may still be on its way. Its answer is dropped, so let it end first.
        await pending
        if (asked === cycle) {
          void loadInfo()
          await poll()
        }
      }
    })()
  }

  function stop(): void {
    cycle++
    clearTimer()
    waking.value = false
    slow.value = false
    endLimit()
  }

  // Everything reactive of the feed lives in a scope of its own: it outlives the component that asked first.
  const scope = effectScope(true)
  scope.run(() => {
    watch(running, (on) => (on ? begin() : stop()))

    // The stage says that a run started: do not sit out the rest of a ten-second wait. The application's own
    // `live` needs no such push: it arrives with a poll, which sets the next wait itself.
    watch(
      () => stage.live,
      (on) => {
        if (on && timer !== undefined && pending === undefined && running.value) {
          clearTimer()
          void poll()
        }
      },
    )
  })

  function watchFeed(): () => void {
    watchers.value++
    if (watchers.value === 1) {
      detachActivity = activity.attach()
    }

    let attached = true
    return () => {
      if (!attached) {
        return
      }
      attached = false
      watchers.value--
      if (watchers.value === 0) {
        detachActivity?.()
        detachActivity = undefined
      }
    }
  }

  async function refresh(): Promise<void> {
    if (!running.value || waking.value) {
      return
    }
    clearTimer()
    await poll()
  }

  function retry(): void {
    unreachable.value = false
    if (activity.paused) {
      // The visitor asked for it: the pause ends, and with it every feed starts over, this one too.
      activity.resume()
    } else if (running.value) {
      begin()
    }
  }

  const tenant = (key: string | undefined) =>
    key === undefined ? undefined : tenants.value.find((entry) => entry.key === key)

  function setState(key: string, state: SessionState): void {
    const current = answer.value
    if (!current) {
      return
    }

    stateEditOf.set(key, ++stateEdits)
    answer.value = {
      ...current,
      tenants: current.tenants.map((entry) => (entry.key === key ? { ...entry, state } : entry)),
    }
    if (state.startedAt !== null) {
      setSessionStarted(app, key, true)
    }
  }

  function dismissRestarted(key: string): void {
    restarted.value = restarted.value.filter((entry) => entry !== key)
  }

  return {
    app,
    answer,
    tenants,
    phase,
    ready,
    fresh,
    waking,
    slow,
    failure,
    waitSeconds,
    live,
    info,
    marks,
    restarted,
    watch: watchFeed,
    refresh,
    retry,
    tenant,
    marksOf: (key) => (key === undefined ? noMarks : (marks.value[key] ?? noMarks)),
    setState,
    dismissRestarted,
    serverNow: () => clock.now(),
  }
}

/**
 * The feeds of the four applications, one each, made when first asked for. A feed wakes its application, then polls
 * GET /api/tenants every ten seconds, and every three while a run is on stage; it stops while nobody watches it and
 * while the exhibition is paused, backs off on a 429, and keeps the last good answer when a poll fails.
 */
export const useAppFeedStore = defineStore('app-feeds', () => {
  const feeds = new Map<AppName, AppFeed>()

  function feed(app: AppName): AppFeed {
    let existing = feeds.get(app)
    if (!existing) {
      existing = createAppFeed(app)
      feeds.set(app, existing)
    }
    return existing
  }

  /** The feeds that exist, in the order of the applications. */
  const all = (): AppFeed[] => appNames.flatMap((app) => feeds.get(app) ?? [])

  return { feed, all }
})
