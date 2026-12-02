<script setup lang="ts">
import { wizardTexts } from '@/utils/wizard'

// The first step: who Fourth Wall Software, Acme Corp and Globex are, and what the next minutes hold.
const texts = wizardTexts.welcome
</script>

<template>
  <div class="mx-auto max-w-2xl space-y-5">
    <div class="space-y-2">
      <h2 tabindex="-1" class="flex items-center gap-2 text-2xl font-semibold text-highlighted outline-none">
        <UIcon name="i-lucide-drama" class="size-7 shrink-0 text-primary" />
        {{ texts.heading }}
      </h2>
      <p class="text-base text-muted">{{ texts.lead }}</p>
    </div>

    <ul class="space-y-2">
      <li v-for="sentence in texts.story" :key="sentence" class="text-sm">{{ sentence }}</li>
    </ul>

    <div class="space-y-2 rounded-lg bg-elevated/50 p-4">
      <h3 class="text-sm font-semibold text-highlighted">{{ texts.ahead.title }}</h3>
      <ol class="list-decimal space-y-1 ps-5 text-sm">
        <li v-for="item in texts.ahead.items" :key="item">{{ item }}</li>
      </ol>
    </div>

    <p class="text-sm text-muted">{{ texts.skip }}</p>
  </div>
</template>
