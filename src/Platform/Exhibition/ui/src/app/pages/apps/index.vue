<script setup lang="ts">
import { appCardList, appTexts } from '@/utils/apps'
import { wizardTexts } from '@/utils/wizard'

// The four applications. Open to everyone: an application takes no token.
const how = wizardTexts.apps.how
</script>

<template>
  <div class="space-y-6">
    <div class="space-y-2">
      <h1 class="text-2xl font-semibold text-highlighted">{{ appTexts.heading }}</h1>
      <p class="max-w-3xl text-muted">{{ appTexts.lead }}</p>
    </div>

    <ul class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4" aria-label="Applications">
      <li v-for="card in appCardList" :key="card.name">
        <AppCard :card="card" as="h2" />
      </li>
    </ul>

    <div class="max-w-3xl space-y-2 rounded-lg bg-elevated/50 p-4">
      <h2 class="text-sm font-semibold text-highlighted">{{ how.title }}</h2>
      <ul class="list-disc space-y-1 ps-5 text-sm">
        <li v-for="item in how.items" :key="item">{{ item }}</li>
      </ul>
    </div>
  </div>
</template>
