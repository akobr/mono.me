<script setup lang="ts">
import { computed } from 'vue'
import type { View } from '@42for.net/2splatform.sdk'
import { useGetViewDeletion } from '@42for.net/2splatform.sdk/vue-query'
import { formatDate } from '@/utils/dates'
import { deletedFromView } from '@/utils/deletion'

/**
 * A deleted view under Show deleted on Views (424-390). Its tombstone stays in the list until the purge ends, also while
 * the purge is asked for, runs or is tried again, so the row reads the view's deletion (GET …/views/{view}/deletion)
 * for the state of its purge and for what the caller may do: Restore while the API's CanRestore, Delete now while the
 * purge has not started or failed. Until that read answers, the row shows the notice of the list and no buttons.
 */
const props = defineProps<{ org: string; project: string; view: View; restoring?: string }>()
const emit = defineEmits<{ restore: [view: View]; purge: [view: View] }>()

const notice = computed(() => props.view.Deletion)
const read = useGetViewDeletion(
  () => props.org,
  () => props.project,
  () => props.view.Name ?? '',
  () => ({ id: notice.value?.DeletionId }),
  { query: { enabled: () => !!notice.value, meta: { silent: true } } },
)
const deleted = computed(() => (read.data.value ? deletedFromView(read.data.value) : undefined))

const day = (time: string | null | undefined) => (time ? formatDate(new Date(time)) : '–')

/** What follows "Deleted … by …": until when the view is restorable, or how far its purge is. */
const state = computed(() => {
  const current = deleted.value
  if (!current) {
    return `Restorable until ${day(notice.value?.PurgeAfter)}.`
  }
  switch (current.status) {
    case 'Purging':
      return 'Its purge has started; it can no longer be restored.'
    case 'Failed':
      return 'Its purge has started and will be tried again; it can no longer be restored.'
    case 'Purged':
      return `Purged on ${day(current.completedAt)}.`
    case 'Restored':
      return 'It was restored.'
    default:
      if (current.purgeRequestedAt) {
        return 'Its purge starts within a minute.'
      }
      return current.canRestore
        ? `Restorable until ${day(current.purgeAfter)}.`
        : 'Its purge starts within a few minutes; it can no longer be restored.'
  }
})
</script>

<template>
  <li class="flex flex-wrap items-center gap-3 px-4 py-3">
    <UIcon name="i-lucide-eye-off" class="size-4 text-muted" />
    <span class="font-medium text-muted">{{ view.Name }}</span>
    <UBadge label="deleted" color="error" variant="subtle" size="sm" />
    <UBadge v-if="deleted?.status === 'Failed'" label="purge failed" color="warning" variant="subtle" size="sm" />
    <span class="min-w-0 flex-1 text-sm text-muted">
      Deleted <RelativeTime :value="notice?.DeletedAt" /> by <AuditActorLink :actor="notice?.DeletedBy" subtle />.
      {{ state }}
    </span>
    <span class="flex gap-1">
      <UButton
        v-if="deleted?.canRestore"
        label="Restore"
        icon="i-lucide-undo-2"
        size="xs"
        color="neutral"
        variant="outline"
        :aria-label="`Restore view ${view.Name}`"
        :loading="restoring === view.Name"
        :disabled="!!restoring && restoring !== view.Name"
        @click="emit('restore', view)"
      />
      <UButton
        v-if="deleted?.canPurge"
        label="Delete now"
        size="xs"
        color="error"
        variant="ghost"
        @click="emit('purge', view)"
      />
    </span>
  </li>
</template>
