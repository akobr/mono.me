<script setup lang="ts">
import { computed, ref } from 'vue'
import { getRole, hasRole, type AccessPointDeletion } from '@42for.net/2splatform.sdk'
import { useGetDeletions } from '@42for.net/2splatform.sdk/vue-query'
import { useExhibition, useJoinExhibition } from '@/composables/useExhibition'
import { useStepUpStore } from '@/composables/useStepUp'
import { useTargetDeletion } from '@/composables/useTargetDeletion'
import { useSessionStore } from '@/stores/session'
import { formatDate } from '@/utils/dates'
import { accessPointTarget } from '@/utils/deletion'
import { groupMemberships } from '@/utils/memberships'

const session = useSessionStore()
const organizations = computed(() => groupMemberships(session.accessMap))
const creating = ref(false)

// The organizations the caller deleted and may still restore (424-390): their own pages are gone, so they are restored
// here (or on their deleted page). So are the projects an Owner of the project only may restore: the organization's
// settings, which list the others, are for its Owners. A failure to read them only hides the lists.
const deletions = useGetDeletions({ query: { meta: { silent: true } } })
const restorable = computed(() => (deletions.data.value?.Items ?? []).filter((item) => item.CanRestore))
const deletedOrganizations = computed(() => restorable.value.filter((item) => item.Kind === 'Organization'))
const ownsOrganization = (key: string) => hasRole(getRole(session.accessMap, key.split('.')[0] ?? ''), 'Owner')
const deletedProjects = computed(() =>
  restorable.value.filter((item) => item.Kind === 'Project' && !ownsOrganization(item.Key ?? '')),
)
const stepUp = useStepUpStore()
const deletion = useTargetDeletion()
const restoring = ref<string>()

async function restore(item: AccessPointDeletion) {
  if (restoring.value || !(await stepUp.ensureRecentSignIn())) {
    return
  }
  restoring.value = item.Key
  try {
    if (await deletion.restore(accessPointTarget(item.Key ?? ''))) {
      await deletions.refetch()
    }
  } finally {
    restoring.value = undefined
  }
}

const purgeDay = (item: AccessPointDeletion) => (item.PurgeAfter ? formatDate(new Date(item.PurgeAfter)) : '–')

// The exhibition for a user who is no member of it (424-271): the last card of the grid, below the empty state when the
// user has no organization.
const exhibition = useExhibition()
const { offered } = exhibition
const { joining, join } = useJoinExhibition(exhibition)
</script>

<template>
  <UDashboardPanel id="orgs">
    <template #header>
      <AppNavbar title="Organizations">
        <template #right>
          <UButton
            label="New organization"
            icon="i-lucide-plus"
            class="hidden sm:inline-flex"
            @click="creating = true"
          />
          <UButton icon="i-lucide-plus" aria-label="New organization" class="sm:hidden" @click="creating = true" />
        </template>
      </AppNavbar>
    </template>

    <template #body>
      <EmptyState
        v-if="organizations.length === 0"
        icon="i-lucide-building-2"
        title="No organizations yet"
        description="Create an organization with its first project, or ask a colleague to invite you."
      >
        <UButton label="New organization" icon="i-lucide-plus" @click="creating = true" />
      </EmptyState>

      <div
        v-if="organizations.length > 0 || offered"
        class="grid gap-4 md:grid-cols-2 xl:grid-cols-3"
        :class="{ 'mt-6': organizations.length === 0 }"
      >
        <UCard v-for="organization in organizations" :key="organization.name" :ui="{ body: 'p-0 sm:p-0' }">
          <template #header>
            <div class="flex items-center justify-between gap-2">
              <RouterLink
                :to="`/${organization.name}`"
                class="flex min-w-0 items-center gap-2 font-semibold hover:underline"
              >
                <UIcon name="i-lucide-building-2" class="size-4 shrink-0 text-muted" />
                <span class="truncate">{{ organization.name }}</span>
              </RouterLink>
              <RoleBadge v-if="organization.role" :role="organization.role" />
              <UBadge v-else label="Project member" color="neutral" variant="outline" size="sm" />
            </div>
          </template>
          <ul class="divide-y divide-default">
            <li v-for="project in organization.projects" :key="project.key">
              <RouterLink
                :to="`/${project.org}/${project.name}/default/annotations`"
                class="flex items-center justify-between gap-2 px-4 py-2.5 text-sm hover:bg-elevated/50"
              >
                <span class="flex min-w-0 items-center gap-2">
                  <UIcon name="i-lucide-folder" class="size-4 shrink-0 text-muted" />
                  <span class="truncate">{{ project.name }}</span>
                </span>
                <RoleBadge :role="project.role" />
              </RouterLink>
            </li>
            <li v-if="organization.projects.length === 0" class="px-4 py-3 text-sm text-muted">
              No projects you are a member of.
            </li>
          </ul>
        </UCard>
        <ExhibitionOfferCard v-if="offered" :joining="joining" @join="join" />
      </div>

      <section v-if="deletedOrganizations.length" class="mt-8 space-y-2">
        <h2 class="text-xs font-semibold text-muted uppercase">Recently deleted organizations</h2>
        <ul class="divide-y divide-default rounded-md border border-default">
          <li
            v-for="item in deletedOrganizations"
            :key="item.DeletionId"
            class="flex flex-wrap items-center gap-3 px-4 py-3"
          >
            <UIcon name="i-lucide-building-2" class="size-4 text-muted" />
            <div class="min-w-0 flex-1">
              <p class="font-mono text-sm font-medium text-highlighted">{{ item.Key }}</p>
              <p class="text-sm text-muted">
                Deleted <RelativeTime :value="item.DeletedAt" /> with {{ item.Projects?.length ?? 0 }} project{{
                  item.Projects?.length === 1 ? '' : 's'
                }}. Restorable until {{ purgeDay(item) }}.
              </p>
            </div>
            <UButton
              label="Restore"
              icon="i-lucide-undo-2"
              size="sm"
              color="neutral"
              variant="outline"
              :aria-label="`Restore ${item.Key}`"
              :loading="restoring === item.Key"
              :disabled="!!restoring && restoring !== item.Key"
              @click="restore(item)"
            />
          </li>
        </ul>
      </section>

      <section v-if="deletedProjects.length" class="mt-8 space-y-2">
        <h2 class="text-xs font-semibold text-muted uppercase">Recently deleted projects</h2>
        <ul class="divide-y divide-default rounded-md border border-default">
          <li
            v-for="item in deletedProjects"
            :key="item.DeletionId"
            class="flex flex-wrap items-center gap-3 px-4 py-3"
          >
            <UIcon name="i-lucide-folder" class="size-4 text-muted" />
            <div class="min-w-0 flex-1">
              <p class="font-mono text-sm font-medium text-highlighted">{{ item.Key }}</p>
              <p class="text-sm text-muted">
                Deleted <RelativeTime :value="item.DeletedAt" /> by <AuditActorLink :actor="item.DeletedBy" subtle />.
                Restorable until {{ purgeDay(item) }}.
              </p>
            </div>
            <UButton
              label="Restore"
              icon="i-lucide-undo-2"
              size="sm"
              color="neutral"
              variant="outline"
              :aria-label="`Restore ${item.Key}`"
              :loading="restoring === item.Key"
              :disabled="!!restoring && restoring !== item.Key"
              @click="restore(item)"
            />
          </li>
        </ul>
      </section>

      <OrganizationCreateDialog v-model:open="creating" />
    </template>
  </UDashboardPanel>
</template>
