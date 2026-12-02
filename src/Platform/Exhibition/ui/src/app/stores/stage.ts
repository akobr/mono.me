import { computed, ref, shallowRef, watch } from 'vue'
import { defineStore } from 'pinia'
import { directorBackend, directorClient } from '@/api/director'
import { directorErrorCodes, type RunView, type StageView } from '@/api/director-schemas'
import { asBackendError, type BackendError } from '@/api/errors'
import { useActivityStore } from '@/stores/activity'
import { createServerClock, steadyNow } from '@/utils/server-clock'

/** The pace of GET /api/stage while a page watches the stage. */
export const stagePollMs = 3000

/** From this long without a first answer the stage says that the Director is waking up. */
export const stageSlowAfterMs = 2000

const ownRunKey = '2s-exhibition:own-run'

function storedOwnRun(): string | undefined {
  try {
    return sessionStorage.getItem(ownRunKey) ?? undefined
  } catch {
    return undefined
  }
}

/**
 * The stage of the exhibition (GET /api/stage): one for everyone, one run at a time. It is polled every three
 * seconds while a component watches it (`useStage()`: the scenario pages and the wizard's last step) and the
 * visitor is active, and not at all otherwise.
 *
 * Whose run it is, is not in the stage: the id of the run that this tab started is kept in sessionStorage, and
 * Put it back is offered for it. The Director still decides by the token.
 */
export const useStageStore = defineStore('stage', () => {
  const activity = useActivityStore()
  const client = directorClient()
  const clock = createServerClock()

  /** The last good answer. */
  const stage = shallowRef<StageView>()
  /** The last poll failed; `stage` is then the answer before it. */
  const failure = shallowRef<BackendError>()
  /** No first answer within two seconds: the Director is probably waking up. */
  const slow = ref(false)
  /** The Director asked to wait this long before the next poll (429). */
  const waitSeconds = ref<number>()
  /** The id of the run that this tab started. */
  const ownRunId = ref(storedOwnRun())
  /** How many components watch the stage. */
  const watchers = ref(0)
  /** Until when Start is closed after a 429, on the page's steady clock; `startWaitSeconds()` reads it. */
  const startBlockedUntil = ref<number>()
  /**
   * The same for one scenario, by its id: the Director counts the starts of each scenario per day (429
   * ScenarioLimit), and its sentence sends the visitor to the others, so that wait closes Start for its scenario only.
   */
  const scenarioBlockedUntil = shallowRef<ReadonlyMap<string, number>>(new Map())

  let timer: ReturnType<typeof setTimeout> | undefined
  let inFlight = false
  // Moves whenever the polling stops or starts; an answer of an older cycle is dropped.
  let cycle = 0
  let detachActivity: (() => void) | undefined

  const polling = computed(() => watchers.value > 0 && activity.active)
  /**
   * A run is on stage, the stage is being set, or either ended less than a minute ago: the applications read at
   * their fast pace. Known only while the stage is watched; an application's own answer says the same for a page
   * that does not watch it.
   */
  const live = computed(() => polling.value && stage.value?.live === true)
  const run = computed(() => stage.value?.run ?? undefined)
  const recent = computed<readonly RunView[]>(() => stage.value?.recent ?? [])

  /** A run by its id: on stage first, then among the recent ones. This is how a run is followed to its end. */
  function runById(id: string | undefined): RunView | undefined {
    if (id === undefined) {
      return undefined
    }
    return run.value?.id === id ? run.value : recent.value.find((entry) => entry.id === id)
  }

  /** The run that this tab started, while the stage still knows it. */
  const ownRun = computed(() => runById(ownRunId.value))
  const isOwn = (candidate: Pick<RunView, 'id'> | undefined): boolean =>
    candidate !== undefined && candidate.id === ownRunId.value

  function setOwnRun(id: string | undefined): void {
    ownRunId.value = id
    try {
      if (id === undefined) {
        sessionStorage.removeItem(ownRunKey)
      } else {
        sessionStorage.setItem(ownRunKey, id)
      }
    } catch {
      // no storage: the run is this tab's until a reload
    }
  }

  function take(next: StageView): void {
    stage.value = next
    failure.value = undefined
    waitSeconds.value = undefined
    clock.sync(next.now)
  }

  function clearTimer(): void {
    clearTimeout(timer)
    timer = undefined
  }

  function schedule(milliseconds: number): void {
    clearTimer()
    timer = setTimeout(() => void poll(), milliseconds)
  }

  async function poll(): Promise<void> {
    if (inFlight || !polling.value) {
      return
    }

    inFlight = true
    const asked = cycle
    const slowTimer =
      stage.value === undefined
        ? setTimeout(() => {
            slow.value = true
          }, stageSlowAfterMs)
        : undefined

    try {
      const next = await client.getStage()
      if (asked === cycle) {
        take(next)
        schedule(stagePollMs)
      }
    } catch (error) {
      if (asked === cycle) {
        const failed = asBackendError(error, directorBackend)
        failure.value = failed
        waitSeconds.value = failed.status === 429 ? (failed.retryAfterSeconds ?? 10) : undefined
        schedule(waitSeconds.value === undefined ? stagePollMs : waitSeconds.value * 1000)
      }
    } finally {
      clearTimeout(slowTimer)
      slow.value = false
      inFlight = false
      // The polling stopped and started again while this call ran: its answer was dropped, so ask anew.
      if (asked !== cycle && polling.value) {
        void poll()
      }
    }
  }

  /**
   * Asks the stage now, ahead of the next poll: after a start, a restore, or on demand. A poll that is on its way
   * was asked before, so its answer is dropped and the stage is asked again.
   */
  function refresh(): Promise<void> {
    cycle++
    clearTimer()
    return poll()
  }

  watch(polling, (on) => {
    cycle++
    clearTimer()
    if (on) {
      void poll()
    }
  })

  /** A component starts to watch the stage; the returned function ends that. `useStage()` does both. */
  function attach(): () => void {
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

  /**
   * POST /api/runs as the signed-in visitor. The run is this tab's own from here on. A failure is thrown as a
   * BackendError; the stage of a 409 StageBusy is taken, so the page shows what plays instead.
   */
  async function start(scenarioId: string): Promise<RunView> {
    // Start is the visitor being there: a pause of the updates ends with it, or the run would play unseen.
    if (activity.paused) {
      activity.resume()
    }

    try {
      const started = await client.startRun(scenarioId)
      setOwnRun(started.id)
      startBlockedUntil.value = undefined
      blockScenario(scenarioId, undefined)
      stage.value = {
        state: 'Busy',
        live: true,
        run: started,
        recent: stage.value?.recent ?? [],
        now: stage.value?.now ?? started.startedAt,
      }
      void refresh()
      return started
    } catch (error) {
      const failed = asBackendError(error, directorBackend)
      if (failed.stage) {
        take(failed.stage as StageView)
      }
      if (failed.status === 429 && failed.retryAfterSeconds !== undefined) {
        const until = steadyNow() + failed.retryAfterSeconds * 1000
        // Every other limit is about the stage or the visitor, so it closes every Start.
        if (failed.code === directorErrorCodes.scenarioLimit) {
          blockScenario(scenarioId, until)
        } else {
          startBlockedUntil.value = until
        }
      }
      throw failed
    }
  }

  /** Closes Start of one scenario until then, or opens it again. The map is replaced, so its readers run again. */
  function blockScenario(scenarioId: string, until: number | undefined): void {
    const next = new Map(scenarioBlockedUntil.value)
    if (until === undefined) {
      next.delete(scenarioId)
    } else {
      next.set(scenarioId, until)
    }
    scenarioBlockedUntil.value = next
  }

  /** POST /api/runs/{id}/restore: puts this tab's own run back before its hold ends. Throws a BackendError. */
  async function restore(runId: string | undefined = ownRunId.value): Promise<RunView> {
    if (runId === undefined) {
      throw asBackendError(new Error('This tab started no run.'), directorBackend)
    }
    if (activity.paused) {
      activity.resume()
    }

    try {
      const restoring = await client.restoreRun(runId)
      if (stage.value?.run?.id === restoring.id) {
        stage.value = { ...stage.value, run: restoring }
      }
      void refresh()
      return restoring
    } catch (error) {
      void refresh()
      throw asBackendError(error, directorBackend)
    }
  }

  /** The Director's time now in milliseconds, kept between its answers; undefined before the first one. */
  const serverNow = (): number | undefined => clock.now()

  /**
   * The seconds until Start opens again after a 429; 0 when it is open. With a scenario it is the longer of the wait
   * of the stage and the scenario's own; without one, the wait of the stage. Read it with a tick: it is no ref.
   */
  function startWaitSeconds(scenarioId?: string): number {
    const own = scenarioId === undefined ? undefined : scenarioBlockedUntil.value.get(scenarioId)
    const until = Math.max(startBlockedUntil.value ?? 0, own ?? 0)
    return until === 0 ? 0 : Math.max(0, Math.ceil((until - steadyNow()) / 1000))
  }

  return {
    stage,
    failure,
    slow,
    waitSeconds,
    ownRunId,
    watchers,
    startBlockedUntil,
    scenarioBlockedUntil,
    polling,
    live,
    run,
    recent,
    ownRun,
    runById,
    isOwn,
    setOwnRun,
    attach,
    refresh,
    start,
    restore,
    serverNow,
    startWaitSeconds,
  }
})
