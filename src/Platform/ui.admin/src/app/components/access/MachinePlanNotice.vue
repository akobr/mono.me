<script setup lang="ts">
import { computed } from 'vue'
import type { MachineAccess, MachineCredentialKind } from '@42for.net/2splatform.sdk'
import { useGetMachineAuthentication } from '@42for.net/2splatform.sdk/vue-query'
import { useOrganizationFeatures } from '@/composables/useOrganizationFeatures'
import { useContextStore } from '@/stores/context'
import { machinesEndText } from '@/utils/organization-features'
import { kindsInWords } from '@/utils/secret-delivery'

/**
 * Says until when machines work whose credential kind the plan of the organization doesn't include any more (424-458):
 * one notice per last day for the machines of a list, or the one of a single machine. A kind that the project doesn't
 * enable stops its machines anyway, so only the enabled ones count. It shows nothing until the policy and the features
 * are read, and nothing when they can't be.
 */
const props = defineProps<{ machines: readonly MachineAccess[]; single?: boolean }>()

const context = useContextStore()
const canRead = useCan('machines')
const policy = useGetMachineAuthentication(() => context.projectKey ?? '', {
  query: { enabled: () => !!context.projectKey && canRead.value, meta: { silent: true } },
})
const { kindState } = useOrganizationFeatures(() => context.projectKey)

const notices = computed(() => {
  const byEnd = new Map<string, MachineCredentialKind[]>()
  for (const kind of policy.data.value?.EnabledCredentialKinds ?? []) {
    // a machine without a stored kind is an API key machine, as in the API
    const isUsed = props.machines.some((machine) => (machine.CredentialKind ?? 'ApiKey') === kind)
    const end = isUsed && machinesEndText(kindState(kind), props.single)
    if (end) {
      byEnd.set(end, [...(byEnd.get(end) ?? []), kind])
    }
  }
  return [...byEnd].map(([end, kinds]) => ({
    title: `The plan of the organization doesn't include ${kindsInWords(kinds)}`,
    description: `${end} To change the plan, ask the operator of the platform.`,
  }))
})
</script>

<template>
  <UAlert
    v-for="notice in notices"
    :key="notice.title"
    color="warning"
    variant="subtle"
    icon="i-lucide-triangle-alert"
    :title="notice.title"
    :description="notice.description"
    data-testid="machine-plan-notice"
  />
</template>
