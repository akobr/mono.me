<script setup lang="ts">
import { appPath, appTexts, type AppInfo } from '@/utils/apps'

// One application as the wizard and the applications page introduce it: what it is, who uses it, one thing to try,
// and the way in. `as` is the level of its heading in the page that shows it.
withDefaults(defineProps<{ card: AppInfo; as?: 'h2' | 'h3' }>(), { as: 'h3' })
</script>

<template>
  <UCard :ui="{ root: 'flex h-full flex-col', body: 'flex flex-1 flex-col gap-4 p-5' }" :data-app="card.name">
    <div class="flex items-start gap-3">
      <div class="flex size-10 shrink-0 items-center justify-center rounded-lg bg-primary/10">
        <UIcon :name="card.icon" class="size-5 text-primary" />
      </div>
      <div class="min-w-0 space-y-1">
        <component :is="as" class="text-base font-semibold text-highlighted">{{ card.title }}</component>
        <UBadge :label="card.solution" color="neutral" variant="subtle" size="sm" />
      </div>
    </div>

    <dl class="flex-1 space-y-2 text-sm">
      <div>
        <dt class="font-medium text-highlighted">{{ appTexts.labels.what }}</dt>
        <dd class="text-muted">{{ card.what }}</dd>
      </div>
      <div>
        <dt class="font-medium text-highlighted">{{ appTexts.labels.who }}</dt>
        <dd class="text-muted">{{ card.who }}</dd>
      </div>
      <div>
        <dt class="font-medium text-highlighted">{{ appTexts.labels.tryIt }}</dt>
        <dd class="text-muted">{{ card.tryIt }}</dd>
      </div>
    </dl>

    <div>
      <UButton
        :to="appPath(card.name)"
        :label="appTexts.open(card)"
        trailing-icon="i-lucide-arrow-right"
        color="neutral"
        variant="outline"
        size="sm"
      />
    </div>
  </UCard>
</template>
