<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useQueryClient } from '@tanstack/vue-query'
import { getAccessPointDeletion, getViewDeletion } from '@42for.net/2splatform.sdk'
import { invalidateByPath } from '@42for.net/2splatform.sdk/vue-query'
import { useStepUpStore } from '@/composables/useStepUp'
import { useTargetDeletion } from '@/composables/useTargetDeletion'
import { useContextStore } from '@/stores/context'
import { useSessionStore } from '@/stores/session'
import {
  accessPointKeyOf,
  deletedFromAccessPoint,
  deletedFromView,
  deletedSummary,
  deletedTitle,
  type DeletedTarget,
} from '@/utils/deletion'
import { hasOrganization } from '@/utils/memberships'

/**
 * The page of a deleted organization, project or view (424-390, spec section 19), instead of "No access" or an error:
 * when and by whom it was deleted and until when it is restorable, with Restore and Delete now for those who may (the
 * API's CanRestore, and the details of a deletion it gives only to its managers). This is also where the Owner of a
 * deleted organization restores it or deletes it at once, because its own pages are gone. A deletion known only from
 * the notice of a refusal is read in full first.
 */
const props = defineProps<{ deleted: DeletedTarget }>()

const route = useRoute()
const router = useRouter()
const queryClient = useQueryClient()
const context = useContextStore()
const session = useSessionStore()
const stepUp = useStepUpStore()
const deletion = useTargetDeletion()

const target = computed(() => props.deleted.target)
const title = computed(() => deletedTitle(target.value))
/** Who may restore it, for a member who may not. */
const askOthers = computed(() => {
  if (props.deleted.canRestore || !props.deleted.detailed || (props.deleted.status ?? 'Pending') !== 'Pending') {
    return undefined
  }
  return target.value.kind === 'View'
    ? 'An Administrator of the project can restore it.'
    : target.value.kind === 'Project'
      ? 'An Owner of the project or of its organization can restore it.'
      : 'An Owner of the organization can restore it.'
})
const summary = computed(() => [deletedSummary(props.deleted), askOthers.value].filter(Boolean).join(' '))

// The notice of a 404 …Deleted says nothing of what the caller may do: the deletion itself does.
watch(
  () => props.deleted,
  async (deleted) => {
    if (deleted.detailed) {
      return
    }
    const { kind, org, project, view } = deleted.target
    try {
      const full =
        kind === 'View'
          ? deletedFromView(await getViewDeletion(org, project!, view!, { id: deleted.deletionId }))
          : deletedFromAccessPoint(
              await getAccessPointDeletion(accessPointKeyOf(deleted.target), { id: deleted.deletionId }),
            )
      // Still the same deletion on the page: the route may have moved on meanwhile.
      if (context.access === 'deleted' && context.deletion?.deletionId === deleted.deletionId) {
        context.markDeleted(full)
      }
    } catch {
      // the notice stays: no Restore or Delete now is offered
    }
  },
  { immediate: true },
)

const restoring = ref(false)
const purging = ref(false)

/** The data of the target that failed with the deletion is read again once it is back. */
async function refetchTarget(): Promise<void> {
  const { kind, org, project, view } = target.value
  await Promise.all(
    kind === 'View'
      ? [invalidateByPath(queryClient, `/v1/${org}/${project}/${view}`)]
      : kind === 'Project'
        ? [
            invalidateByPath(queryClient, `/v1/${org}/${project}`),
            invalidateByPath(queryClient, `/v1/access/points/${org}.${project}`),
          ]
        : [
            queryClient.invalidateQueries({
              predicate: ({ queryKey }) =>
                queryKey[0] === 'v1' &&
                (queryKey[1] === org ||
                  (queryKey[1] === 'access' &&
                    typeof queryKey[3] === 'string' &&
                    (queryKey[3] === org || queryKey[3].startsWith(`${org}.`)))),
            }),
          ],
  )
}

async function restore() {
  if (restoring.value || !(await stepUp.ensureRecentSignIn())) {
    return
  }
  restoring.value = true
  try {
    if (await deletion.restore(target.value)) {
      await refetchTarget()
      // The guard decides again with the account the restore read: the page of the target comes back, with its query
      // and hash (a path location keeps only the path of its string).
      await router.replace({ path: route.path, query: route.query, hash: route.hash, force: true })
    }
  } finally {
    restoring.value = false
  }
}

async function purgeNow() {
  if (await stepUp.ensureRecentSignIn()) {
    purging.value = true
  }
}

/** After Delete now the target's page is gone for good: its view list, its organization, or Organizations. */
async function purgeDone() {
  const { kind, org, project } = target.value
  await deletion.purgeRequested(target.value)
  await deletion.leaveTo(
    kind === 'View'
      ? `/${org}/${project}/views`
      : kind === 'Project' && hasOrganization(session.accessMap, org)
        ? `/${org}`
        : '/orgs',
  )
}
</script>

<template>
  <EmptyState icon="i-lucide-trash-2" :title="title" :description="summary">
    <UButton v-if="deleted.canRestore" label="Restore" icon="i-lucide-undo-2" :loading="restoring" @click="restore" />
    <UButton
      v-if="deleted.canPurge"
      label="Delete now"
      icon="i-lucide-trash-2"
      color="error"
      variant="outline"
      @click="purgeNow"
    />
    <UButton
      v-if="target.kind === 'View'"
      :to="`/${target.org}/${target.project}/views`"
      label="Views of the project"
      icon="i-lucide-eye"
      color="neutral"
      variant="outline"
    />
    <UButton to="/orgs" label="Your organizations" icon="i-lucide-building-2" color="neutral" variant="outline" />
  </EmptyState>

  <DeletionDialog v-model:open="purging" :target="target" mode="purge" :projects="deleted.projects" @done="purgeDone" />
</template>
