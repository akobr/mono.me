<script setup lang="ts">
import { ref } from 'vue'
import type { AccessPointDeletion, ViewDeletion } from '@42for.net/2splatform.sdk'
import { useStepUpStore } from '@/composables/useStepUp'
import { useTargetDeletion } from '@/composables/useTargetDeletion'
import { useContextStore } from '@/stores/context'
import type { DeletionTarget } from '@/utils/deletion'

// The settings of an organization (424-390), for its Owners: Recently deleted (the organization's projects deleted in
// the restore window, with Restore and Delete now) and the Danger zone with Delete organization. `settings` is a
// reserved project name, so no project can be hidden by this path. Below Owner the page shows why and asks for nothing.
const context = useContextStore()
const canOwn = useCan('owner', 'org')
const stepUp = useStepUpStore()
const deletion = useTargetDeletion()
const deleting = ref(false)
const target = ref<DeletionTarget>()

async function remove() {
  // for the organization of the click: the page stays when the switcher moves on while the sign-in is checked
  const org = context.org
  if (org && (await stepUp.ensureRecentSignIn()) && org === context.org) {
    target.value = { kind: 'Organization', org }
    deleting.value = true
  }
}

async function done(result: AccessPointDeletion | ViewDeletion) {
  if (target.value) {
    await deletion.organizationDeleted(target.value, result as AccessPointDeletion)
  }
}
</script>

<template>
  <UDashboardPanel id="organization-settings">
    <template #header>
      <AppNavbar title="Organization settings" />
    </template>
    <template #body>
      <EmptyState
        v-if="!canOwn"
        icon="i-lucide-lock"
        title="Owners only"
        description="The settings of the organization are for its Owners."
      />
      <div v-else-if="context.org" class="mx-auto w-full max-w-3xl space-y-6">
        <section class="space-y-2">
          <h2 class="text-xs font-semibold text-muted uppercase">Recently deleted</h2>
          <p class="text-sm text-muted">
            Deleted projects stay restorable until their purge starts; then they are gone for good.
          </p>
          <RecentlyDeleted :org="context.org" />
        </section>

        <section id="danger-zone" tabindex="-1" class="scroll-mt-4 space-y-2 outline-none">
          <h2 class="text-xs font-semibold text-error uppercase">Danger zone</h2>
          <UCard :ui="{ root: 'ring-error/40' }">
            <div class="flex flex-wrap items-center justify-between gap-3">
              <div class="min-w-0 flex-1 space-y-1">
                <p class="font-medium text-highlighted">Delete organization</p>
                <p class="text-sm text-muted">
                  Deletes the organization with every project in it, members or not. It can be restored from
                  Organizations until the purge starts; then it is gone for good.
                </p>
              </div>
              <UButton
                label="Delete organization"
                icon="i-lucide-trash-2"
                color="error"
                variant="outline"
                @click="remove"
              />
            </div>
          </UCard>
        </section>

        <DeletionDialog v-if="target" v-model:open="deleting" :target="target" @done="done" />
      </div>
    </template>
  </UDashboardPanel>
</template>
