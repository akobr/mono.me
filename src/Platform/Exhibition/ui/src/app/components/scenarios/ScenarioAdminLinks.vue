<script setup lang="ts">
import { computed } from 'vue'
import type { Scenario } from '@/api/director-schemas'
import { useScenariosStore } from '@/stores/scenarios'
import { playerTexts } from './scenario-texts'

/**
 * The scenario in the admin UI (spec 5.6): the pages that fit its write, such as the comparison of the stage with
 * the view `default`. The Director names the stage with its catalog, so the links work for a visitor who is signed
 * out here; the admin UI then asks for its own sign-in. They open in a new tab: the run goes on in this one.
 */
const props = defineProps<{ scenario: Pick<Scenario, 'admin'>; as: 'h3' | 'h4' }>()

const texts = playerTexts.admin
const scenarios = useScenariosStore()

const links = computed(() =>
  props.scenario.admin.flatMap((entry) => {
    const to = scenarios.adminLinkOf(entry)
    return to ? [{ label: entry.label, to }] : []
  }),
)
</script>

<template>
  <AppPanel
    v-if="links.length > 0"
    :title="texts.heading"
    :description="texts.lead"
    icon="i-lucide-settings-2"
    :as="as"
    data-test="scenario-admin"
  >
    <ul class="space-y-1.5">
      <li v-for="link in links" :key="link.to">
        <UButton
          :to="link.to"
          target="_blank"
          trailing-icon="i-lucide-arrow-up-right"
          color="neutral"
          variant="link"
          class="px-0 text-left"
        >
          {{ link.label }}<span class="sr-only"> ({{ texts.newTab }})</span>
        </UButton>
      </li>
    </ul>
    <p class="mt-2 text-xs text-muted">{{ texts.note }}</p>
  </AppPanel>
</template>
