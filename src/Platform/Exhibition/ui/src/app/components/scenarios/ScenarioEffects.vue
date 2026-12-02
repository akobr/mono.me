<script setup lang="ts">
import { computed } from 'vue'
import type { Scenario } from '@/api/director-schemas'
import type { EffectGroup } from '@/composables/useScenarioEffects'
import { useActivityStore } from '@/stores/activity'
import { appCards } from '@/utils/apps'
import { pauseTexts } from '@/utils/shell-texts'
import { applicationName } from '@/utils/tenants'
import { tryLinks, type TryLink } from './player'
import { playerTexts } from './scenario-texts'

/**
 * The effect of a scenario (spec 5.6): for every effect of every step, its note and the tenants of its application
 * in their compact cards, the changed ones first, then the ones that stay untouched. The cards are drawn from what
 * the applications show now, so they are the same for the visitor who started the run and for everyone who watches.
 *
 * Each application of the scenario gets one way in, beside its first effect: its page at the first tenant of that
 * effect, to file a ticket or drop an anvil while the change is applied.
 *
 * Pause updates stands here as on an application's page: the player asks the stage and the applications every few
 * seconds for as long as it is open, and a visitor may want them to sleep.
 */
const props = defineProps<{
  scenario: Pick<Scenario, 'steps'>
  /** `useScenarioEffects(...).groups`: the effects in the order of the script, each with its cards. */
  groups: readonly EffectGroup[]
  /** The level of the headings of the cards. */
  as: 'h3' | 'h4'
}>()

const texts = playerTexts.effect
const activity = useActivityStore()

/** The step of a group as a line above it, where the script has more than one step: "After step 2: ...". */
function stepOf(stepId: string): string | undefined {
  const index = props.scenario.steps.findIndex((step) => step.id === stepId)
  return props.scenario.steps.length > 1 && index >= 0
    ? texts.afterStep(index + 1, props.scenario.steps[index]!.title)
    : undefined
}

/** The way into each application, at the group that first names it; the name is the tenant's own Application. */
const links = computed(() => {
  const byGroup = new Map<string, TryLink & { label: string }>()

  // One link per application: the first effect that names it is also the first group of it.
  for (const link of tryLinks(props.scenario)) {
    const group = props.groups.find((entry) => entry.effect.app === link.app)
    if (!group) {
      continue
    }

    const tenant = group.cards.find((card) => card.tenantKey === link.tenantKey)?.tenant
    const application = tenant ? applicationName(tenant, link.app) : appCards[link.app].title
    byGroup.set(group.id, { ...link, label: texts.tryIt(application) })
  }

  return byGroup
})
</script>

<template>
  <div class="@container space-y-5" data-test="scenario-effect">
    <div class="flex flex-wrap items-start justify-between gap-x-4 gap-y-2">
      <p class="min-w-0 flex-1 basis-64 text-sm text-muted">{{ texts.lead }}</p>
      <UButton
        v-if="groups.length > 0"
        :label="activity.paused ? pauseTexts.resumeButton : pauseTexts.pauseButton"
        :icon="activity.paused ? 'i-lucide-play' : 'i-lucide-pause'"
        color="neutral"
        variant="ghost"
        size="sm"
        class="shrink-0"
        data-test="pause-updates"
        @click="activity.paused ? activity.resume() : activity.pause()"
      />
    </div>

    <p v-if="groups.length === 0" class="text-sm text-muted">{{ texts.none }}</p>

    <section
      v-for="group in groups"
      :key="group.id"
      class="space-y-3"
      data-test="effect-group"
      :data-app="group.effect.app"
      :data-step="group.stepId"
    >
      <p
        v-if="stepOf(group.stepId)"
        class="text-xs font-semibold tracking-wide text-muted uppercase"
        data-test="effect-step"
      >
        {{ stepOf(group.stepId) }}
      </p>
      <div class="flex flex-wrap items-start justify-between gap-x-4 gap-y-2">
        <p class="flex min-w-0 flex-1 basis-64 items-start gap-2 text-sm text-default" data-test="effect-note">
          <UIcon :name="appCards[group.effect.app].icon" class="mt-0.5 size-4 shrink-0 text-muted" aria-hidden="true" />
          <span class="min-w-0 wrap-anywhere">{{ group.effect.note }}</span>
        </p>
        <UButton
          v-if="links.get(group.id)"
          :to="links.get(group.id)!.to"
          :label="links.get(group.id)!.label"
          trailing-icon="i-lucide-arrow-right"
          color="neutral"
          variant="outline"
          size="sm"
          class="shrink-0"
          data-test="try-it"
          :data-app="group.effect.app"
        />
      </div>

      <ul class="grid gap-3 @xl:grid-cols-2" :aria-label="texts.tenants">
        <li v-for="card in group.cards" :key="card.id">
          <TenantEffectCard
            :app="card.app"
            :tenant-key="card.tenantKey"
            :effect="card.effect"
            :tenant="card.tenant"
            :mark="card.mark"
            :answered="card.answered"
            :now="card.now"
            :as="as"
          />
        </li>
      </ul>
    </section>
  </div>
</template>
