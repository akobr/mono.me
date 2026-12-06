<script setup lang="ts">
import { computed, ref } from 'vue'
import { getRole, hasRole, type AccessPointDeletion, type ViewDeletion } from '@42for.net/2splatform.sdk'
import { useStepUpStore } from '@/composables/useStepUp'
import { useTargetDeletion } from '@/composables/useTargetDeletion'
import { hasUnsavedChanges } from '@/composables/useUnsavedChanges'
import { useSessionStore } from '@/stores/session'
import type { DeletionTarget } from '@/utils/deletion'

/**
 * The Danger zone at the end of a project's Settings (424-390), for an Owner of the project or of its organization:
 * Delete project. The dialog is for the project of the click, and opens only after a recent sign-in is known (a stale
 * one asks "Confirm it's you" first, so its redirect loses nothing typed).
 */
const props = defineProps<{ org: string; project: string }>()

const stepUp = useStepUpStore()
const deletion = useTargetDeletion()
const session = useSessionStore()
// Where it is restored: an Owner of the organization in the organization's settings, an Owner of the project only on
// Organizations (Recently deleted projects).
const restorableFrom = computed(() =>
  hasRole(getRole(session.accessMap, props.org), 'Owner') ? "the organization's settings" : 'Organizations',
)
const deleting = ref(false)
const target = ref<DeletionTarget>({ kind: 'Project', org: props.org, project: props.project })
const unsaved = ref(false)
const note = computed(() => (unsaved.value ? 'Your unsaved changes on this page are lost.' : undefined))

async function open() {
  const clicked: DeletionTarget = { kind: 'Project', org: props.org, project: props.project }
  // for the project of the click: the page stays when the switcher moves on while the sign-in is checked
  if ((await stepUp.ensureRecentSignIn()) && clicked.org === props.org && clicked.project === props.project) {
    target.value = clicked
    unsaved.value = hasUnsavedChanges()
    deleting.value = true
  }
}

async function done(result: AccessPointDeletion | ViewDeletion) {
  await deletion.projectDeleted(target.value, result as AccessPointDeletion)
}
</script>

<template>
  <section id="danger-zone" tabindex="-1" class="scroll-mt-4 space-y-2 outline-none">
    <h2 class="text-xs font-semibold text-error uppercase">Danger zone</h2>
    <UCard :ui="{ root: 'ring-error/40' }">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <div class="min-w-0 flex-1 space-y-1">
          <p class="font-medium text-highlighted">Delete project</p>
          <p class="text-sm text-muted">
            Deletes the project with its views, annotations, configurations, values, machines and members. It can be
            restored from {{ restorableFrom }} until the purge starts; then it is gone for good.
          </p>
        </div>
        <UButton label="Delete project" icon="i-lucide-trash-2" color="error" variant="outline" @click="open" />
      </div>
    </UCard>

    <DeletionDialog v-model:open="deleting" :target="target" :note="note" @done="done" />
  </section>
</template>
