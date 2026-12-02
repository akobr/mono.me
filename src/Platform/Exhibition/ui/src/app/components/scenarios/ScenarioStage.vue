<script setup lang="ts">
import { computed, ref, useId, watch } from 'vue'
import { levelOf, playerTexts } from './scenario-texts'
import { useScenarioPlayer } from './useScenarioPlayer'

/**
 * The scenario player (spec 5.6): one component for /scenarios/[id] and for the wizard's last step. It shows what
 * was sent (the script, with the exact calls), what came back (each step of the run), and what changed where (the
 * effect: the tenants of the applications in their compact cards), with Start, the countdown of the hold and Put it
 * back between them.
 *
 * With a scenario it is the player of that page. Without one it is the wizard's: it plays the first scenario of the
 * catalog in place, shows the catalog above it, and its headings sit one level lower, under the heading of the step.
 */
const props = defineProps<{
  /** The scenario to play; the first of the catalog when missing. */
  scenarioId?: string
}>()

const player = useScenarioPlayer(() => props.scenarioId)
const { scenarios, scenario, run, effects, view, arrivedAtRun, next } = player

/** The wizard's player: no scenario was asked for. */
const embedded = computed(() => props.scenarioId === undefined)
const heading = computed(() => (embedded.value ? 'h3' : 'h2'))
const inner = computed(() => (embedded.value ? 'h4' : 'h3'))

const texts = playerTexts
const titleId = useId()
const level = computed(() => (scenario.value ? levelOf(scenario.value.level) : undefined))

/** The open tab of a phone: the script, until Start opens the effect. */
const tab = ref<'script' | 'effect'>('script')

// A visitor who arrives while the scenario plays, or reloads during the hold, came for what happens: the effect.
watch(
  arrivedAtRun,
  (arrived) => {
    if (arrived) {
      tab.value = 'effect'
    }
  },
  { immediate: true },
)
</script>

<template>
  <!-- `data-test="scenario-stage"` is what the tests of the pages look for: the player keeps it on its root. -->
  <div
    class="space-y-6"
    data-test="scenario-stage"
    :data-scenario="scenario?.id ?? scenarioId"
    :data-phase="scenario ? view.phase : undefined"
  >
    <ScenarioCatalog v-if="embedded" compact :current="scenario?.id" />

    <template v-if="scenario">
      <section
        :aria-labelledby="titleId"
        class="overflow-hidden rounded-xl border border-default bg-default"
        data-test="scenario-header"
      >
        <div class="space-y-2 p-4 sm:p-5">
          <p class="flex flex-wrap items-center gap-x-3 gap-y-1.5">
            <ScenarioLevel :level="scenario.level" />
            <span v-if="level?.explain" class="text-sm text-muted" data-test="level-explain">{{ level.explain }}</span>
          </p>
          <component
            :is="heading"
            :id="titleId"
            class="font-semibold text-highlighted"
            :class="embedded ? 'text-xl' : 'text-2xl'"
            data-test="scenario-title"
          >
            {{ scenario.title }}
          </component>
          <p class="text-base text-toned">{{ scenario.teaser }}</p>
          <p class="text-sm text-muted">{{ scenario.summary }} {{ texts.holdsFor(scenario.holdSeconds) }}</p>
        </div>

        <div class="border-t border-default bg-elevated/40 p-4 sm:p-5">
          <ScenarioControls :player="player" @started="tab = 'effect'" />
        </div>
      </section>

      <ScenarioPanes v-model="tab" :changed="effects.changedCount.value" :as="heading">
        <template #script>
          <ScenarioScript :scenario="scenario" :run="run" :as="inner" />
        </template>
        <template #effect>
          <ScenarioEffects :scenario="scenario" :groups="effects.groups.value" :as="inner" />
        </template>
      </ScenarioPanes>

      <nav
        class="flex flex-wrap items-center justify-between gap-2 border-t border-default pt-4"
        :aria-label="texts.nav"
        data-test="scenario-nav"
      >
        <!-- The page of a scenario has the way to the catalog at its top; the wizard's player is in the wizard. -->
        <UButton
          v-if="!embedded"
          to="/?step=scenarios"
          :label="texts.buttons.wizard"
          icon="i-lucide-arrow-left"
          color="neutral"
          variant="ghost"
          size="sm"
          data-test="to-wizard"
        />
        <UButton
          v-if="next"
          :to="`/scenarios/${encodeURIComponent(next.id)}`"
          :label="texts.next(next.title)"
          trailing-icon="i-lucide-arrow-right"
          color="neutral"
          variant="outline"
          size="sm"
          class="ms-auto"
          data-test="next-scenario"
        />
      </nav>
    </template>

    <!-- The wizard's player has the catalog above it, which says the same while it has nothing to show. -->
    <template v-else-if="!embedded">
      <ErrorState
        v-if="scenarios.status === 'failed'"
        :error="scenarios.failure"
        :title="texts.failed"
        compact
        @retry="scenarios.reload()"
      />
      <EmptyState
        v-else-if="scenarios.status === 'ready'"
        :as="heading"
        icon="i-lucide-search-x"
        :title="texts.notFound.title"
        :description="texts.notFound.text(scenarioId ?? '')"
        data-test="scenario-missing"
      >
        <UButton
          to="/scenarios"
          :label="texts.notFound.back"
          icon="i-lucide-arrow-left"
          color="neutral"
          variant="outline"
        />
      </EmptyState>
      <LoadingState v-else :label="scenarios.slow ? texts.asleep : texts.loading" />
    </template>
  </div>
</template>
