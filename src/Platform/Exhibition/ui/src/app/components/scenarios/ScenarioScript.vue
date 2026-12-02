<script setup lang="ts">
import type { RunView, Scenario } from '@/api/director-schemas'
import { playerTexts } from './scenario-texts'

/**
 * The script of a scenario (spec 5.6): the story, then every step with its explanation and the exact call, and the
 * pages of the admin UI that show the same change. During a run each step says where it stands and what came back.
 */
const props = defineProps<{
  scenario: Scenario
  /** The run that the player follows; undefined while it follows none. */
  run?: RunView
  /** The level of the headings of the steps. */
  as: 'h3' | 'h4'
}>()

const texts = playerTexts.script
const played = (stepId: string) => props.run?.steps.find((step) => step.id === stepId)
</script>

<template>
  <div class="space-y-4" data-test="scenario-script">
    <p class="text-sm leading-6 text-default wrap-anywhere" data-test="scenario-story">{{ scenario.story }}</p>

    <ol class="space-y-3" :aria-label="texts.steps">
      <li v-for="(step, index) in scenario.steps" :key="step.id">
        <ScenarioStepCard :step="step" :number="index + 1" :played="played(step.id)" :as="as" />
      </li>
    </ol>

    <ScenarioAdminLinks :scenario="scenario" :as="as" />
  </div>
</template>
