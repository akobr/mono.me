<script setup lang="ts">
import { wizardTexts } from '@/utils/wizard'

// The last step: the wizard itself plays a scenario. The player (ScenarioStage) shows the first scenario of the
// catalog in place; the others open on their own pages.
const texts = wizardTexts.scenarios
</script>

<template>
  <div class="space-y-5">
    <div class="space-y-2">
      <h2 tabindex="-1" class="flex items-center gap-2 text-lg font-semibold text-highlighted outline-none">
        <UIcon name="i-lucide-clapperboard" class="size-5 shrink-0 text-primary" />
        {{ texts.heading }}
      </h2>
      <p class="text-sm text-muted">{{ texts.lead }}</p>
    </div>

    <ScenarioStage />

    <UButton
      to="/scenarios"
      :label="texts.all"
      trailing-icon="i-lucide-arrow-right"
      color="neutral"
      variant="outline"
      size="sm"
    />
  </div>
</template>
