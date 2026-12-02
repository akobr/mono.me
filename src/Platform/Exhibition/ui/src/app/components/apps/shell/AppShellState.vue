<script setup lang="ts">
import { useActivityStore } from '@/stores/activity'
import type { AppFeed } from '@/stores/app-feeds'
import { pauseTexts, shellTexts } from '@/utils/shell-texts'

/**
 * What an application's page shows while it has no tenant to show (spec 5.5, "Waking up"): asking, waking up from
 * two seconds on, not reachable after a minute with Retry, awake but without tenants, or paused before the first
 * answer came.
 */
defineProps<{ feed: AppFeed; name: string }>()

const activity = useActivityStore()
</script>

<template>
  <div class="rounded-xl border border-default bg-default" data-test="app-state" :data-phase="feed.phase.value">
    <EmptyState
      v-if="feed.phase.value === 'unreachable'"
      as="h2"
      icon="i-lucide-unplug"
      :title="shellTexts.unreachable.title(name)"
      :description="shellTexts.unreachable.text"
    >
      <UButton :label="shellTexts.unreachable.retry" icon="i-lucide-rotate-cw" @click="feed.retry()" />
    </EmptyState>

    <EmptyState
      v-else-if="feed.phase.value === 'failed'"
      as="h2"
      icon="i-lucide-cloud-off"
      :title="shellTexts.failed.title(name)"
      :description="feed.failure.value?.detail"
    >
      <UButton
        :label="shellTexts.failed.retry"
        icon="i-lucide-rotate-cw"
        color="neutral"
        variant="outline"
        @click="feed.retry()"
      />
    </EmptyState>

    <EmptyState
      v-else-if="feed.phase.value === 'ready'"
      as="h2"
      icon="i-lucide-inbox"
      :title="shellTexts.noTenants.title(name)"
      :description="shellTexts.noTenants.text"
    />

    <EmptyState
      v-else-if="activity.paused"
      as="h2"
      icon="i-lucide-circle-pause"
      :title="pauseTexts.user.title"
      :description="pauseTexts.user.description"
    >
      <UButton :label="pauseTexts.resume" icon="i-lucide-play" @click="activity.resume()" />
    </EmptyState>

    <div v-else-if="feed.phase.value === 'waking'" role="status" aria-live="polite">
      <EmptyState
        as="h2"
        icon="i-lucide-alarm-clock"
        :title="shellTexts.waking.title(name)"
        :description="shellTexts.waking.text"
      >
        <UIcon name="i-lucide-loader-circle" class="size-5 animate-spin text-muted" aria-hidden="true" />
      </EmptyState>
    </div>

    <LoadingState v-else :label="shellTexts.waking.quiet(name)" />
  </div>
</template>
