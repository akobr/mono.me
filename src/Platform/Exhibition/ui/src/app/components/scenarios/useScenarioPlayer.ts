import { computed, ref, shallowRef, toValue, watch, type MaybeRefOrGetter } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { directorErrorCodes } from '@/api/director-schemas'
import { asBackendError } from '@/api/errors'
import { useScenarioEffects } from '@/composables/useScenarioEffects'
import { useStage } from '@/composables/useStage'
import { useTick } from '@/composables/useTick'
import { useAnnouncerStore } from '@/stores/announcer'
import { useScenariosStore } from '@/stores/scenarios'
import { useSessionStore } from '@/stores/session'
import { appCards } from '@/utils/apps'
import { accountStepFor, exhibitionStepFor } from '@/utils/wizard'
import {
  describeProblem,
  formatCountdown,
  holdFraction,
  holdLeftMs,
  playerView,
  runToFollow,
  type PlayerPhase,
  type PlayerProblem,
} from './player'
import { playerTexts } from './scenario-texts'

/**
 * The scenario player behind its components (spec 5.6): the scenario, the stage, the run that is followed, the
 * effect on the applications, and Start and Put it back. `scenarioId` is the scenario to play; without one it is
 * the first of the catalog, which is what the wizard's last step plays.
 *
 * A run is followed by its id: on stage first, then among the recent ones. The player takes up a run of its scenario
 * whoever started it, so a visitor who reloads, arrives during the hold or watches another visitor's run sees the
 * same as the one who pressed Start.
 */
export function useScenarioPlayer(scenarioId: MaybeRefOrGetter<string | undefined>) {
  const scenarios = useScenariosStore()
  const stage = useStage()
  const session = useSessionStore()
  const announcer = useAnnouncerStore()
  const router = useRouter()
  const route = useRoute()
  const tick = useTick()

  void scenarios.load()

  const wantedId = computed(() => toValue(scenarioId))
  const scenario = computed(() => (wantedId.value === undefined ? scenarios.first : scenarios.byId(wantedId.value)))

  // The run to follow, by its id. It is this tab's memory only: the stage decides what the run is.
  const followedId = ref<string>()
  let opened = false
  /** The player found a run of its scenario when it opened: on stage, or ended a moment ago. */
  const arrivedAtRun = ref(false)
  // The stage as another page left it. Nothing is taken up from it: its run may have ended long ago.
  const leftOver = stage.stage

  watch(
    [() => stage.stage, () => scenario.value?.id] as const,
    ([current, id]) => {
      if (!current || id === undefined || current === leftOver) {
        return
      }

      if (current.run?.scenario === id) {
        followedId.value = current.run.id
      } else if (!opened) {
        // Once, when the player opens: a run of this scenario that ended a moment ago is still its story.
        followedId.value = runToFollow(id, current, stage.serverNow())?.id
      }

      if (!opened) {
        opened = true
        arrivedAtRun.value = followedId.value !== undefined
      }
    },
    { immediate: true },
  )

  /** The run of this scenario that is on stage, whoever started it; otherwise the one that was followed. */
  const run = computed(() => {
    const onStage = stage.run
    return onStage && onStage.scenario === scenario.value?.id ? onStage : stage.runById(followedId.value)
  })

  const effects = useScenarioEffects(scenario, run)

  const starting = ref(false)
  const restoring = ref(false)
  /** What the last start or restore came to when it failed. */
  const problem = shallowRef<PlayerProblem>()
  // Where the player stood when the problem was shown: the notice goes when the stage moves on from there.
  let problemPhase: PlayerPhase | undefined

  const waitSeconds = computed(() => {
    // Read with every tick: the wait of the stage is no ref. A limit of one scenario closes that scenario only.
    void tick.value
    return stage.startWaitSeconds(scenario.value?.id)
  })

  /** The sign-in still boots, or the account and the exhibition of a signed-in person are still being read. */
  const checking = computed(() => {
    const reading = (state: string) => state === 'loading' || state === 'unknown'
    return (
      session.status === 'loading' ||
      (session.isSignedIn && (reading(session.accountState) || reading(session.exhibitionState)))
    )
  })

  const view = computed(() =>
    playerView({
      scenario: scenario.value,
      stage: stage.stage,
      run: run.value,
      ownRunId: stage.ownRunId,
      canStart: session.canStart,
      checking: checking.value,
      appsReady: effects.ready.value,
      waitSeconds: waitSeconds.value,
      starting: starting.value,
    }),
  )

  /**
   * What the visitor lacks while Start only leads to the wizard: the account of somebody who is signed out, or the
   * membership of somebody who is signed in. The step of the wizard and the hint beside Start follow it.
   */
  const needs = computed<'account' | 'membership' | undefined>(() =>
    view.value.needsAccount ? (session.isSignedIn ? 'membership' : 'account') : undefined,
  )

  /** The scenario that another run plays, as the catalog names it; its id when the catalog does not know it. */
  const otherScenario = computed(() => {
    const other = view.value.other
    return other ? (scenarios.byId(other.scenario) ?? { id: other.scenario, title: other.scenario }) : undefined
  })

  const now = () => {
    void tick.value
    return stage.serverNow()
  }

  /** The countdown of the hold of the followed run, in words; undefined while it does not hold. */
  const holdLeft = computed(() => {
    const left = view.value.phase === 'applied' ? holdLeftMs(run.value, now()) : undefined
    return left === undefined ? undefined : formatCountdown(left)
  })
  const holdDone = computed(() => (view.value.phase === 'applied' ? holdFraction(run.value, now()) : undefined))

  /** The same for the run of another scenario that is on stage. */
  const otherLeft = computed(() => {
    const other = view.value.other
    const left = other?.state === 'Applied' ? holdLeftMs(other, now()) : undefined
    return left === undefined ? undefined : formatCountdown(left)
  })

  /**
   * The applications that have not answered yet since the player watches them, by name; and those that will not
   * without another try. An application that answered an earlier page may sleep again, so that does not count.
   */
  const waking = computed(() =>
    effects.feeds.feeds.value.filter((feed) => !feed.fresh.value).map((feed) => appCards[feed.app].title),
  )
  const unreachable = computed(() =>
    effects.feeds.feeds.value.filter((feed) => ['unreachable', 'failed'].includes(feed.phase.value)),
  )

  /** The stage is not asked right now: the visitor paused the updates, or the three minutes did. */
  const paused = computed(() => !stage.polling)

  const next = computed(() => {
    const following = scenario.value ? scenarios.next(scenario.value.id) : undefined
    return following && following.id !== scenario.value?.id ? following : undefined
  })

  /**
   * Start: sends the visitor who may not start to the wizard, with this page as the way back: signed out to the
   * account step, signed in to the exhibition step, where the join is. Otherwise it starts the run. True when a run
   * started.
   */
  async function start(): Promise<boolean> {
    const current = scenario.value
    if (!current || view.value.blocked !== undefined) {
      return false
    }

    if (needs.value !== undefined) {
      const step = needs.value === 'membership' ? exhibitionStepFor : accountStepFor
      await router.push(step(route.fullPath))
      return false
    }

    starting.value = true
    problem.value = undefined
    try {
      followedId.value = (await stage.start(current.id)).id
      return true
    } catch (error) {
      const failed = asBackendError(error)
      show(describeProblem(failed))
      // The Director rests the scenario: the catalog says so from now on.
      if (failed.code === directorErrorCodes.scenarioUnavailable) {
        void scenarios.reload()
      }
      return false
    } finally {
      starting.value = false
    }
  }

  function show(failure: PlayerProblem): void {
    problem.value = failure
    // A refused start may have brought the stage with it; the phase is read after that.
    problemPhase = view.value.phase
  }

  /** Put it back: the visitor's own run, before its hold ends. */
  async function putBack(): Promise<void> {
    const current = run.value
    if (!current || !view.value.canPutBack || restoring.value) {
      return
    }

    restoring.value = true
    problem.value = undefined
    try {
      await stage.restore(current.id)
    } catch (error) {
      show(describeProblem(asBackendError(error)))
    } finally {
      restoring.value = false
    }
  }

  // A problem belongs to the moment that caused it: it goes when the stage moves on, and a wait when it is over.
  watch(
    () => view.value.phase,
    (phase) => {
      if (problem.value && phase !== problemPhase) {
        problem.value = undefined
      }
    },
  )
  watch(waitSeconds, (seconds, before) => {
    if (problem.value?.wait !== undefined && before > 0 && seconds === 0) {
      problem.value = undefined
    }
  })

  // A run that failed may have put its scenario to rest: the catalog knows.
  watch(
    () => run.value?.state,
    (state, before) => {
      if (state === 'Failed' && before !== undefined && before !== 'Failed') {
        void scenarios.reload()
      }
    },
  )

  // What a screen reader is told: every change of the run, once, in the polite live region. The page that opens
  // says nothing; it is read as it is.
  const spoken: Partial<Record<PlayerPhase, () => string | undefined>> = {
    applying: () => playerTexts.announce.applying(scenario.value!.title),
    applied: () => {
      const left = holdLeftMs(run.value, stage.serverNow())
      return playerTexts.announce.applied(
        scenario.value!.title,
        left === undefined ? undefined : Math.ceil(left / 1000),
      )
    },
    restoring: () =>
      run.value?.state === 'Failed'
        ? playerTexts.announce.failed(scenario.value!.title, run.value.error?.message ?? '')
        : playerTexts.announce.restoring(scenario.value!.title),
    restored: () => playerTexts.announce.restored(scenario.value!.title),
    failed: () => playerTexts.announce.failed(scenario.value!.title, run.value?.error?.message ?? ''),
    busy: () => (otherScenario.value ? playerTexts.announce.busy(otherScenario.value.title) : undefined),
  }

  // A failed run is on stage while its restore is tried and ends after: it is said once, not at both moments.
  let failureSpokenOf: string | undefined

  watch(
    () => view.value.phase,
    (phase, previous) => {
      if (!scenario.value || previous === 'asking') {
        return
      }

      if (run.value?.state === 'Failed' && (phase === 'restoring' || phase === 'failed')) {
        if (failureSpokenOf === run.value.id) {
          return
        }
        failureSpokenOf = run.value.id
      }

      const sentence =
        phase === 'free' && (previous === 'busy' || previous === 'preparing')
          ? playerTexts.announce.free
          : spoken[phase]?.()
      if (sentence) {
        announcer.announce(sentence.trim())
      }
    },
  )

  return {
    scenarios,
    stage,
    scenario,
    run,
    effects,
    view,
    needs,
    arrivedAtRun,
    otherScenario,
    holdLeft,
    holdDone,
    otherLeft,
    waitSeconds,
    waking,
    unreachable,
    paused,
    next,
    starting,
    restoring,
    problem,
    start,
    putBack,
  }
}

export type ScenarioPlayer = ReturnType<typeof useScenarioPlayer>
