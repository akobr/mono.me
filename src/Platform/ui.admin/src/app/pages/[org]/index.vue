<script setup lang="ts">
import { computed, ref, useTemplateRef, watch } from 'vue'
import { useOrganizationFeatures } from '@/composables/useOrganizationFeatures'
import { useCan } from '@/composables/useRole'
import { useProjectSummaries } from '@/queries/projects'
import { useContextStore } from '@/stores/context'
import { useSessionStore } from '@/stores/session'
import { returnFocus } from '@/utils/focus'
import { groupMemberships } from '@/utils/memberships'
import { organizationTypes } from '@/utils/organization-features'

const context = useContextStore()
const session = useSessionStore()

const organization = computed(() => groupMemberships(session.accessMap).find((entry) => entry.name === context.org))
// The cards come from the AccessMap; the list adds the descriptions once it arrives (424-78).
const projects = useProjectSummaries()
const descriptionOf = (key: string) => projects.summaryOf(key)?.Description
const creating = ref(false)

// The type, the plan and the features (424-458) are read with a key the user has a role on: the organization's, else the
// one of a project.
const { features, type, plan } = useOrganizationFeatures(() =>
  organization.value?.role ? organization.value.name : organization.value?.projects[0]?.key,
)
const isOwner = useCan('owner', 'org')

// The switch to commercial goes once the type that is read again is not personal any more, and its button had the
// focus: the name of the organization takes it, so nobody starts again at the top of the page.
const heading = useTemplateRef<HTMLElement>('heading')
const switched = ref<string>()
watch(type, (value) => {
  if (switched.value && switched.value === context.org && value !== 'Personal') {
    switched.value = undefined
    void returnFocus(heading.value)
  }
})
</script>

<template>
  <UDashboardPanel id="organization">
    <template #header>
      <AppNavbar title="Overview">
        <template #right>
          <RoleGate capability="owner" scope="org" mode="disable">
            <template #default="{ allowed, reason }">
              <UTooltip :text="reason" :disabled="allowed">
                <UButton label="New project" icon="i-lucide-plus" :disabled="!allowed" @click="creating = true" />
              </UTooltip>
            </template>
          </RoleGate>
        </template>
      </AppNavbar>
    </template>

    <template #body>
      <div class="space-y-6">
        <div class="space-y-2">
          <div class="flex flex-wrap items-center gap-3">
            <UIcon name="i-lucide-building-2" class="size-6 text-muted" />
            <h1 ref="heading" tabindex="-1" class="text-xl font-semibold text-highlighted outline-none">
              {{ context.org }}
            </h1>
            <UBadge v-if="type" :label="organizationTypes[type].label" color="neutral" variant="subtle" size="sm" />
            <RoleBadge v-if="organization?.role" :role="organization.role" />
            <UBadge v-else label="Member of some projects" color="neutral" variant="outline" size="sm" />
          </div>
          <OrganizationTypeSwitch
            v-if="context.org && type === 'Personal' && isOwner"
            :key="context.org"
            :organization="context.org"
            :plan="plan"
            @reread="switched = context.org"
          />
        </div>

        <section class="space-y-3">
          <h2 class="text-sm font-semibold text-muted uppercase">Projects</h2>
          <EmptyState
            v-if="!organization?.projects.length"
            icon="i-lucide-folder"
            title="No projects you are a member of"
          />
          <div v-else class="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
            <UCard v-for="project in organization.projects" :key="project.key" :ui="{ body: 'p-4 sm:p-4' }">
              <div class="flex items-start justify-between gap-2">
                <RouterLink
                  :to="`/${project.org}/${project.name}/default/annotations`"
                  class="flex min-w-0 items-center gap-2 font-medium hover:underline"
                >
                  <UIcon name="i-lucide-folder" class="size-4 shrink-0 text-muted" />
                  <span class="truncate">{{ project.name }}</span>
                </RouterLink>
                <RoleBadge :role="project.role" />
              </div>
              <p class="mt-1 font-mono text-xs text-muted">{{ project.key }}</p>
              <p
                v-if="descriptionOf(project.key)"
                class="mt-2 line-clamp-2 text-sm break-words text-muted"
                :title="descriptionOf(project.key)"
              >
                {{ descriptionOf(project.key) }}
              </p>
            </UCard>
          </div>
        </section>

        <OrganizationPlan :features="features" />

        <UAlert
          v-if="!organization?.role"
          color="neutral"
          variant="subtle"
          icon="i-lucide-info"
          description="You have no role on the organization itself. An organization role does not grant access to its projects, and project roles do not grant the organization's."
        />
      </div>

      <ProjectCreateDialog v-if="context.org" v-model:open="creating" :org="context.org" />
    </template>
  </UDashboardPanel>
</template>
