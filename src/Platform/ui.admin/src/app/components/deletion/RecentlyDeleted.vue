<script setup lang="ts">
import { computed, ref } from 'vue'
import type { AccessPointDeletion } from '@42for.net/2splatform.sdk'
import { useGetDeletions } from '@42for.net/2splatform.sdk/vue-query'
import { useStepUpStore } from '@/composables/useStepUp'
import { useTargetDeletion } from '@/composables/useTargetDeletion'
import { formatDate } from '@/utils/dates'
import { accessPointTarget, type DeletionTarget } from '@/utils/deletion'

/**
 * Recently deleted (424-390): the open deletions of the organization and of its projects that the caller may manage
 * (GET v1/access/deletions), newest first, with Restore while the purge has not started, Delete now (the typed name
 * again) and the day the purge starts. Restore and Delete now need a recent sign-in, asked for before anything is sent.
 */
const props = defineProps<{ org: string }>()

const stepUp = useStepUpStore()
const deletion = useTargetDeletion()
const deletions = useGetDeletions({ query: { meta: { silent: true } } })

const items = computed(() =>
  (deletions.data.value?.Items ?? []).filter(
    (item) => item.Key === props.org || (item.Key ?? '').startsWith(`${props.org}.`),
  ),
)

const restoring = ref<string>()
const purging = ref(false)
const purged = ref<{ target: DeletionTarget; projects?: string[] }>()

const targetOf = (item: AccessPointDeletion) => accessPointTarget(item.Key ?? '')
const day = (time: string | null | undefined) => (time ? formatDate(new Date(time)) : '–')

function state(item: AccessPointDeletion): string {
  switch (item.Status) {
    case 'Purging':
      return 'The purge has started.'
    case 'Failed':
      return 'The purge has started and will be tried again.'
    default:
      return item.PurgeRequestedAt
        ? 'The purge starts within a minute.'
        : `The purge starts on ${day(item.PurgeAfter)}.`
  }
}

async function restore(item: AccessPointDeletion) {
  const key = item.Key ?? ''
  if (restoring.value || !(await stepUp.ensureRecentSignIn())) {
    return
  }
  restoring.value = key
  try {
    if (await deletion.restore(targetOf(item))) {
      await deletions.refetch()
    }
  } finally {
    restoring.value = undefined
  }
}

async function purgeNow(item: AccessPointDeletion) {
  if (await stepUp.ensureRecentSignIn()) {
    purged.value = { target: targetOf(item), projects: item.Projects ?? undefined }
    purging.value = true
  }
}

async function done() {
  if (purged.value) {
    await deletion.purgeRequested(purged.value.target)
  }
}
</script>

<template>
  <div>
    <LoadingState v-if="deletions.isPending.value" />
    <ErrorState
      v-else-if="deletions.isError.value"
      :error="deletions.error.value"
      title="The deletions could not be loaded"
      compact
      @retry="deletions.refetch()"
    />
    <p v-else-if="items.length === 0" class="rounded-md border border-default px-4 py-3 text-sm text-muted">
      Nothing of this organization was deleted recently.
    </p>
    <ul v-else class="divide-y divide-default rounded-md border border-default">
      <li v-for="item in items" :key="item.DeletionId" class="flex flex-wrap items-center gap-3 px-4 py-3">
        <UIcon
          :name="item.Kind === 'Organization' ? 'i-lucide-building-2' : 'i-lucide-folder'"
          class="size-4 text-muted"
        />
        <div class="min-w-0 flex-1">
          <p class="flex flex-wrap items-center gap-2">
            <span class="font-mono text-sm font-medium text-highlighted">{{ item.Key }}</span>
            <UBadge
              :label="item.Kind === 'Organization' ? 'organization' : 'project'"
              color="neutral"
              variant="outline"
              size="sm"
            />
            <UBadge v-if="item.Status === 'Failed'" label="purge failed" color="warning" variant="subtle" size="sm" />
          </p>
          <p class="text-sm text-muted">
            Deleted <RelativeTime :value="item.DeletedAt" /> by <AuditActorLink :actor="item.DeletedBy" subtle />.
            {{ state(item) }}
          </p>
        </div>
        <span class="flex gap-1">
          <UButton
            v-if="item.CanRestore"
            label="Restore"
            icon="i-lucide-undo-2"
            size="xs"
            color="neutral"
            variant="outline"
            :loading="restoring === item.Key"
            :disabled="!!restoring && restoring !== item.Key"
            @click="restore(item)"
          />
          <UButton
            v-if="item.Status === 'Pending' || item.Status === 'Failed'"
            label="Delete now"
            size="xs"
            color="error"
            variant="ghost"
            @click="purgeNow(item)"
          />
        </span>
      </li>
    </ul>

    <DeletionDialog
      v-if="purged"
      v-model:open="purging"
      :target="purged.target"
      mode="purge"
      :projects="purged.projects"
      @done="done"
    />
  </div>
</template>
