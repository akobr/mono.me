<script setup lang="ts">
import { appCardList } from '@/utils/apps'
import { wizardTexts } from '@/utils/wizard'

// The applications step: one card per application, and how to read what they show.
const texts = wizardTexts.apps
</script>

<template>
  <div class="space-y-5">
    <div class="space-y-2">
      <h2 tabindex="-1" class="flex items-center gap-2 text-lg font-semibold text-highlighted outline-none">
        <UIcon name="i-lucide-layout-grid" class="size-5 shrink-0 text-primary" />
        {{ texts.heading }}
      </h2>
      <p class="text-sm text-muted">{{ texts.lead }}</p>
    </div>

    <ul class="grid gap-4 sm:grid-cols-2" aria-label="Applications">
      <li v-for="card in appCardList" :key="card.name">
        <AppCard :card="card" />
      </li>
    </ul>

    <div class="space-y-2 rounded-lg bg-elevated/50 p-4">
      <h3 class="text-sm font-semibold text-highlighted">{{ texts.how.title }}</h3>
      <ul class="list-disc space-y-1 ps-5 text-sm">
        <li v-for="item in texts.how.items" :key="item">{{ item }}</li>
      </ul>
    </div>
  </div>
</template>
