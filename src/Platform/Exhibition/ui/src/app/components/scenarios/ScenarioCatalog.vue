<script setup lang="ts">
import { computed, useTemplateRef } from 'vue'
import { useStage } from '@/composables/useStage'
import { useScenariosStore } from '@/stores/scenarios'
import { catalogTexts, levelOf, levels } from './scenario-texts'

/**
 * The catalog of scenarios (spec 5.2 and 5.4): every scenario of the Director as a card, in the Director's order,
 * with what is on stage right now above them and what the levels mean below. Each card opens /scenarios/[id]. It is
 * open to everyone; only Start, in the player, asks for an account.
 *
 * `compact` is the catalog of the wizard's last step, above the player: small cards, and `current` marks the
 * scenario that the player below plays.
 */
withDefaults(
  defineProps<{
    compact?: boolean
    /** The id of the scenario that the player beside the catalog plays. */
    current?: string
  }>(),
  { compact: false, current: undefined },
)

const texts = catalogTexts
const scenarios = useScenariosStore()
// The catalog says what is on stage, so it watches the stage for as long as it shows.
const stage = useStage()
void scenarios.load()

const onStage = computed(() => stage.run?.scenario)

/** The levels that the catalog uses, from the widest to the narrowest. */
const usedLevels = computed(() => {
  const used = new Set(scenarios.scenarios.map((scenario) => scenario.level))
  return Object.keys(levels)
    .filter((level) => used.has(level))
    .map((level) => ({ level, ...levelOf(level) }))
})

// The list of the levels stands below the cards, where it is not in the way; a link above them leads there. The
// focus goes along, so a keyboard and a screen reader arrive where the eyes do.
const levelsHeading = useTemplateRef<HTMLElement>('levelsHeading')

function toLevels(): void {
  const heading = levelsHeading.value
  if (!heading) {
    return
  }

  const still = typeof window.matchMedia === 'function' && window.matchMedia('(prefers-reduced-motion: reduce)').matches
  heading.scrollIntoView?.({ behavior: still ? 'auto' : 'smooth', block: 'start' })
  heading.focus({ preventScroll: true })
}
</script>

<template>
  <!-- `data-test="scenario-catalog"` is what the tests of the pages look for: the catalog keeps it on its root. -->
  <div
    :class="compact ? 'space-y-3' : 'space-y-6'"
    data-test="scenario-catalog"
    :data-compact="compact"
    :data-status="scenarios.status"
  >
    <ScenarioStageNow v-if="!compact" />
    <h3 v-else-if="scenarios.scenarios.length > 0" class="text-sm font-semibold text-highlighted">
      {{ texts.compact.heading }}
    </h3>

    <ErrorState
      v-if="scenarios.status === 'failed'"
      :error="scenarios.failure"
      :title="texts.failed"
      compact
      @retry="scenarios.reload()"
    />
    <LoadingState v-else-if="scenarios.status !== 'ready'" :label="scenarios.slow ? texts.asleep : texts.loading" />
    <EmptyState
      v-else-if="scenarios.scenarios.length === 0"
      :as="compact ? 'h3' : 'h2'"
      icon="i-lucide-clapperboard"
      :title="texts.empty.title"
      :description="texts.empty.text"
    />

    <div v-if="scenarios.status === 'ready' && scenarios.scenarios.length > 0" class="space-y-3">
      <p
        v-if="!compact && usedLevels.length > 0"
        class="flex flex-wrap items-center gap-x-2 gap-y-1 text-sm text-muted"
        data-test="levels-intro"
      >
        {{ texts.levels.intro }}
        <UButton
          :label="texts.levels.jump"
          trailing-icon="i-lucide-arrow-down"
          color="neutral"
          variant="link"
          size="sm"
          class="px-0"
          data-test="to-levels"
          @click="toLevels"
        />
      </p>

      <ul
        class="grid"
        :class="compact ? 'grid-cols-2 gap-2 sm:grid-cols-3 lg:grid-cols-5' : 'gap-4 sm:grid-cols-2 xl:grid-cols-3'"
        :aria-label="texts.list"
      >
        <li v-for="scenario in scenarios.scenarios" :key="scenario.id">
          <ScenarioCard
            :scenario="scenario"
            :on-stage="onStage === scenario.id"
            :compact="compact"
            :current="current === scenario.id"
            :as="compact ? 'h4' : 'h2'"
          />
        </li>
      </ul>
    </div>

    <section
      v-if="!compact && usedLevels.length > 0"
      class="space-y-3 rounded-xl bg-elevated/50 p-4 sm:p-5"
      data-test="scenario-levels"
    >
      <div class="space-y-1">
        <h2 ref="levelsHeading" tabindex="-1" class="scroll-mt-6 text-base font-semibold text-highlighted outline-none">
          {{ texts.levels.heading }}
        </h2>
        <p class="text-sm text-muted">{{ texts.levels.lead }}</p>
      </div>
      <dl class="grid gap-x-6 gap-y-3 sm:grid-cols-2 xl:grid-cols-3">
        <div v-for="entry in usedLevels" :key="entry.level" class="space-y-1" :data-level="entry.level">
          <dt><ScenarioLevel :level="entry.level" size="sm" /></dt>
          <dd class="text-sm text-default">{{ entry.explain }}</dd>
        </div>
      </dl>
    </section>
  </div>
</template>
