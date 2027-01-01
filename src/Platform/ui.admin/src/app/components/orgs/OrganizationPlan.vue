<script setup lang="ts">
import { computed, useId } from 'vue'
import type { OrganizationFeatures } from '@42for.net/2splatform.sdk'
import { showsNotOffered } from '@/boot/state'
import { featureLines, planSummary } from '@/utils/organization-features'

/**
 * The plan of an organization and what it can use (424-458): a line per feature. It shows nothing without an answer of
 * the API. A deployment can leave out the features it doesn't offer (424-607).
 */
const props = defineProps<{ features?: OrganizationFeatures }>()

const summary = computed(() => planSummary(props.features))
const lines = computed(() => featureLines(props.features, { showNotOffered: showsNotOffered() }))
const headingId = useId()
</script>

<template>
  <section v-if="summary" class="space-y-3" :aria-labelledby="headingId">
    <h2 :id="headingId" class="text-sm font-semibold text-muted uppercase">{{ summary.heading }}</h2>
    <UCard :ui="{ body: 'space-y-4 p-4 sm:p-4' }">
      <div v-if="summary.title" class="flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <p class="font-medium text-highlighted">Plan: {{ summary.title }}</p>
        <p v-if="summary.end" class="text-sm text-muted">{{ summary.end }}</p>
      </div>
      <UAlert
        v-if="summary.isUnread"
        color="warning"
        variant="subtle"
        icon="i-lucide-circle-alert"
        :description="summary.note"
      />
      <p v-else-if="summary.note" class="text-sm text-muted">{{ summary.note }}</p>
      <ul v-if="lines.length" class="grid gap-x-8 gap-y-3 sm:grid-cols-2">
        <li v-for="line in lines" :key="line.name" class="space-y-0.5 text-sm">
          <div class="flex items-center justify-between gap-3">
            <span>{{ line.label }}</span>
            <UBadge :label="line.status" :color="line.color" variant="subtle" size="sm" class="shrink-0" />
          </div>
          <p v-if="line.details.length" class="text-xs text-muted">{{ line.details.join(' ') }}</p>
        </li>
      </ul>
      <p v-if="summary.help" class="text-sm text-muted">{{ summary.help }}</p>
    </UCard>
  </section>
</template>
