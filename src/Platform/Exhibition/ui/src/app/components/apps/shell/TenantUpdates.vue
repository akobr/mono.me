<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { TenantView } from '@/api/app-schemas'
import { useTick } from '@/composables/useTick'
import { useActivityStore } from '@/stores/activity'
import type { AppFeed } from '@/stores/app-feeds'
import { pauseTexts, shellTexts } from '@/utils/shell-texts'
import { formatAgo } from '@/utils/values'

/**
 * The line under the band: when the application last read the tenant's configuration, how often it reads, the
 * tenant's labels, and Pause updates. The time comes from the application's `readAt` and `now`, never from the
 * visitor's clock alone. It ticks, so it stays outside every live region, and it stands while the updates are
 * paused: Pause updates stops everything on the page that moves by itself, this line too.
 */
const props = defineProps<{ feed: AppFeed; tenant: TenantView }>()

const activity = useActivityStore()
const tick = useTick()
const texts = shellTexts.updates

// The application's time as the line counts from it. Read with every tick, as the clock of the feed is no ref, and
// with every new read; kept while the updates are paused, so the age stands as it was at the pause.
const shown = ref(props.feed.serverNow())
watch(
  [tick, () => activity.paused, () => props.tenant.read.readAt],
  () => {
    if (!activity.paused) {
      shown.value = props.feed.serverNow()
    }
  },
  { immediate: true },
)

const readAgo = computed(() => {
  const readAt = props.tenant.read.readAt
  return readAt === null || shown.value === undefined ? undefined : formatAgo(shown.value - Date.parse(readAt))
})

const pace = computed(() => {
  const refresh = props.feed.info.value?.refresh
  if (props.feed.live.value) {
    return texts.live(refresh?.liveConfigurationSeconds)
  }
  return refresh === undefined ? undefined : texts.pace(refresh.idleConfigurationSeconds)
})
</script>

<template>
  <div class="flex flex-wrap items-center justify-between gap-x-4 gap-y-2" data-test="tenant-updates">
    <div class="flex min-w-0 flex-wrap items-center gap-x-3 gap-y-1.5 text-sm text-muted">
      <span class="inline-flex items-center gap-1.5 font-medium text-toned" data-test="read-ago">
        <UIcon
          :name="activity.paused ? 'i-lucide-circle-pause' : feed.live.value ? 'i-lucide-radio' : 'i-lucide-refresh-cw'"
          class="size-4 shrink-0"
          aria-hidden="true"
        />
        {{ readAgo === undefined ? texts.notRead : texts.read(readAgo) }}
        <template v-if="activity.paused"> · {{ texts.paused }}</template>
      </span>
      <span v-if="pace && !activity.paused">{{ pace }}</span>
      <span v-if="tenant.labels.length > 0" class="flex flex-wrap gap-1">
        <UBadge v-for="label in tenant.labels" :key="label" :label="label" color="neutral" variant="subtle" size="sm" />
      </span>
    </div>

    <UButton
      :label="activity.paused ? pauseTexts.resumeButton : pauseTexts.pauseButton"
      :icon="activity.paused ? 'i-lucide-play' : 'i-lucide-pause'"
      color="neutral"
      variant="outline"
      size="sm"
      data-test="pause-updates"
      @click="activity.paused ? activity.resume() : activity.pause()"
    />
  </div>
</template>
