import { computed, reactive, toValue, watch, type ComputedRef, type MaybeRefOrGetter } from 'vue'
import type { TenantView } from '@/api/app-schemas'
import type { RunView, Scenario, ScenarioEffect } from '@/api/director-schemas'
import { useActivityStore } from '@/stores/activity'
import { useStageStore } from '@/stores/stage'
import type { AppName } from '@/utils/apps'
import { effectMark, effectState, type EffectEvaluation, type EffectMark } from '@/utils/effects'
import { useAppFeeds, type AppFeeds } from './useAppTenants'
import { useTick } from './useTick'

/** One tenant of one effect, with everything `<TenantEffectCard>` takes. */
export interface EffectCard {
  /** The step, the application and the tenant: one of a kind within a scenario. */
  id: string
  stepId: string
  app: AppName
  tenantKey: string
  effect: ScenarioEffect
  /** A tenant of `effect.unchanged`: it keeps its values, and its card says so. */
  untouched: boolean
  /** The tenant as its application shows it now. */
  tenant: TenantView | undefined
  /** The application answered GET /api/tenants. */
  answered: boolean
  evaluation: EffectEvaluation
  mark: EffectMark
  /** The application's time now in milliseconds, for the card's "read 12 s ago". */
  now: number | undefined
}

/** One effect of a step with the cards of its tenants: the changed ones first, then the untouched ones. */
export interface EffectGroup {
  /** The step and the place of the effect in it. */
  id: string
  stepId: string
  effect: ScenarioEffect
  cards: EffectCard[]
}

export interface ScenarioEffects {
  /** The applications that the scenario's effects name, each once. They are woken and watched while this lives. */
  apps: ComputedRef<AppName[]>
  feeds: AppFeeds
  /** True once every one of them answered GET /api/tenants: the gate of Start. */
  ready: ComputedRef<boolean>
  /** The effects in the order of the script, each with its cards. */
  groups: ComputedRef<EffectGroup[]>
  /** Every card, in the same order. */
  cards: ComputedRef<EffectCard[]>
  /** How many watched values equal their expected value now: the count on the phone's tab. */
  changedCount: ComputedRef<number>
}

/**
 * The effect of a scenario on the applications, for the player (spec 5.6): wakes and watches the applications that
 * the effects name, and gives every affected and every untouched tenant as a card with its mark.
 *
 * The marks come from each tenant's current view and the run, never from having seen a change. The one thing that is
 * remembered is the moment a waiting card turned to noticed, for "Noticed after 4 s"; a visitor who arrives later
 * reads "Noticed", and so does one whose tab did not look meanwhile (hidden, or paused).
 *
 *   const effects = useScenarioEffects(() => scenario.value, () => stage.runById(followedId.value))
 *   <TenantEffectCard v-for="card in group.cards" :key="card.id" :app="card.app" :tenant-key="card.tenantKey"
 *     :effect="card.effect" :tenant="card.tenant" :mark="card.mark" :answered="card.answered" :now="card.now" />
 */
export function useScenarioEffects(
  scenario: MaybeRefOrGetter<Scenario | undefined>,
  /** The run that the player follows: one of this scenario, by its id, on stage or among the recent ones. */
  run: MaybeRefOrGetter<RunView | undefined>,
): ScenarioEffects {
  const stage = useStageStore()
  const activity = useActivityStore()
  const tick = useTick()

  const steps = computed(() => toValue(scenario)?.steps ?? [])
  const apps = computed(() => [...new Set(steps.value.flatMap((step) => step.effects.map((effect) => effect.app)))])
  const feeds = useAppFeeds(apps)

  /** When a step of the followed run was done, on the Director's clock; undefined before that. */
  function stepDoneAt(stepId: string): number | undefined {
    const step = toValue(run)?.steps.find((entry) => entry.id === stepId)
    return step?.state === 'Done' && step.apply ? Date.parse(step.apply.at) : undefined
  }

  /** The cards without their marks: what the applications show now. */
  const views = computed(() =>
    steps.value.flatMap((step) =>
      step.effects.map((effect, index) => {
        const feed = feeds.of(effect.app)
        const card = (tenantKey: string, untouched: boolean) => {
          const tenant = feed?.tenant(tenantKey)
          return {
            id: `${step.id}:${effect.app}:${tenantKey}`,
            stepId: step.id,
            app: effect.app,
            tenantKey,
            effect,
            untouched,
            tenant,
            answered: feed?.ready.value === true,
            evaluation: effectState(effect, tenant),
          }
        }

        return {
          id: `${step.id}:${index}`,
          stepId: step.id,
          effect,
          cards: [...effect.tenants.map((key) => card(key, false)), ...effect.unchanged.map((key) => card(key, true))],
        }
      }),
    ),
  )

  // By run and card: whether the card was seen without its effect, and when it was first seen with it.
  const seenWaiting = new Set<string>()
  const noticedAt = reactive(new Map<string, number>())

  const directorNow = (): number => stage.serverNow() ?? Date.now()

  // Nothing is asked while the tab is hidden or the updates are paused. What was waiting before may have changed
  // at any moment since, so the first answer after the return is no moment to count from: the card reads "Noticed",
  // without a time, as for a visitor who arrived late. A card that still waits then is seen waiting again.
  watch(
    () => activity.active,
    (active) => {
      if (!active) {
        seenWaiting.clear()
      }
    },
  )

  watch(
    [views, () => toValue(run)?.id],
    ([groups, runId]) => {
      if (runId === undefined) {
        return
      }

      for (const card of groups.flatMap((group) => group.cards)) {
        const key = `${runId}|${card.id}`
        if (card.untouched || !card.answered) {
          continue
        }

        if (card.evaluation.state !== 'applied') {
          seenWaiting.add(key)
        } else if (seenWaiting.has(key) && !noticedAt.has(key)) {
          // Only a change that was seen to happen has a time. A card that was found applied has none. The time is
          // taken when the application shows the change, also when the stage has not said yet that the step is done:
          // the mark waits for the stage, the moment does not.
          noticedAt.set(key, directorNow())
        }
      }
    },
    { immediate: true },
  )

  const groups = computed<EffectGroup[]>(() => {
    // The marks move with the clock (late after thirty seconds), so they are read again with every tick.
    void tick.value
    const followed = toValue(run)
    const now = directorNow()

    return views.value.map((group) => ({
      ...group,
      cards: group.cards.map((card): EffectCard => ({
        ...card,
        now: feeds.of(card.app)?.serverNow(),
        mark: card.untouched
          ? { state: 'untouched' }
          : effectMark({
              evaluation: card.evaluation,
              runState: followed?.state,
              stepDoneAt: stepDoneAt(card.stepId),
              now,
              noticedAt: followed ? noticedAt.get(`${followed.id}|${card.id}`) : undefined,
            }),
      })),
    }))
  })

  const cards = computed(() => groups.value.flatMap((group) => group.cards))

  const changedCount = computed(() =>
    views.value
      .flatMap((group) => group.cards)
      .filter((card) => !card.untouched)
      .reduce((count, card) => count + card.evaluation.paths.filter((path) => path.is === 'expect').length, 0),
  )

  return { apps, feeds, ready: feeds.allReady, groups, cards, changedCount }
}
