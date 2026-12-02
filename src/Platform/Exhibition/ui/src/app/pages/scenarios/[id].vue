<script setup lang="ts">
import { useRoute } from 'vue-router'

// The player of one scenario. The id of the address goes to the player as it is: the catalog decides whether such a
// scenario exists. The heading of the page names the scenario by its id; its title is the player's own heading.
const route = useRoute('/scenarios/[id]')
</script>

<template>
  <div class="space-y-4">
    <div class="flex flex-wrap items-center gap-x-4 gap-y-1">
      <UButton
        to="/scenarios"
        label="All scenarios"
        icon="i-lucide-arrow-left"
        color="neutral"
        variant="link"
        size="sm"
        class="px-0"
      />
      <!-- The id is from the address: rendered as text. -->
      <h1 class="text-sm font-medium text-muted">
        Scenario <span class="font-mono text-highlighted">{{ route.params.id }}</span>
      </h1>
    </div>

    <ScenarioStage :key="route.params.id" :scenario-id="route.params.id" />
  </div>
</template>
