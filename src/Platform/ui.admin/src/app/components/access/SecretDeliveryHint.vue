<script setup lang="ts">
import { computed } from 'vue'
import type { MachineCredentialKind, MachineScope } from '@42for.net/2splatform.sdk'
import { useKeyValuePolicy } from '@/queries/scope'
import { useContextStore } from '@/stores/context'
import {
  boxesInWords,
  deliveryKindsOf,
  machineInWords,
  missesSecrets,
  secretDeliveryTitle,
} from '@/utils/secret-delivery'

/**
 * Says that a machine with a Secrets scope gets no secrets, because the project gives them only to machines of another
 * credential kind (424-480). It shows nothing until the policy is read, and nothing when it can't be.
 */
const props = defineProps<{
  scopes?: readonly MachineScope[] | null
  kind?: MachineCredentialKind | null
  /** Shows Administrators the way to the setting; not in a dialog, whose input the link would drop. */
  link?: boolean
}>()

const context = useContextStore()
const canAdmin = useCan('manageAccess')
const policy = useKeyValuePolicy()

const only = computed(() => {
  const kinds = policy.data.value && deliveryKindsOf(policy.data.value)
  return kinds && missesSecrets(kinds, props.scopes, props.kind) ? boxesInWords(kinds) : undefined
})
const settings = computed(() => ({ path: `/${context.org}/${context.project}/settings`, hash: '#secrets' }))
</script>

<template>
  <UAlert
    v-if="only"
    color="warning"
    variant="subtle"
    icon="i-lucide-triangle-alert"
    title="This machine gets no secrets"
    data-testid="secret-delivery-hint"
    :actions="
      link && canAdmin
        ? [{ label: 'Open the setting', to: settings, color: 'neutral', variant: 'outline' }]
        : undefined
    "
  >
    <template #description>
      It has a Secrets scope, but the project gives its secrets only to {{ only }}, and this is
      {{ machineInWords(kind) }}. An Administrator can change that in Settings, under "{{ secretDeliveryTitle }}".
    </template>
  </UAlert>
</template>
