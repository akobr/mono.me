<script setup lang="ts">
import { computed, ref, shallowRef } from 'vue'
import { useQueryClient } from '@tanstack/vue-query'
import { setOrganizationType, type OrganizationPlanState } from '@42for.net/2splatform.sdk'
import { invalidateOrganizationType } from '@/queries/invalidation'
import { useSessionStore } from '@/stores/session'
import { capacityOf } from '@/utils/agreements'
import { errorMessage, isUnanswered } from '@/utils/errors'
import { switchToCommercialTexts as texts } from '@/utils/organization-features'

/**
 * The way of a personal organization to a commercial one (424-458), for its Owner. A private person switches the account
 * to business first: the API refuses a commercial organization until then. The way back is the operator's only.
 */
const props = defineProps<{ organization: string; plan?: OrganizationPlanState }>()
/** The type is read again after a switch: the page takes this component away, with the focus, unless it is personal. */
const emit = defineEmits<{ reread: [] }>()

const client = useQueryClient()
const session = useSessionStore()
const toast = useToast()

const needsBusiness = computed(() => capacityOf(session.account) === 'Consumer')
const open = ref(false)
const switching = ref(false)
const failure = shallowRef<unknown>()

function ask() {
  failure.value = undefined
  open.value = true
}

async function switchType() {
  if (switching.value) {
    return
  }

  const { organization } = props
  switching.value = true
  failure.value = undefined
  try {
    await setOrganizationType(organization, { Type: 'Commercial' })
    toast.add({ title: texts.done(organization), color: 'success', icon: 'i-lucide-check' })
  } catch (error) {
    if (!isUnanswered(error)) {
      failure.value = error
      return
    }
    // The organization may be commercial already. The toast says so: it stays when this component goes with the type.
    toast.add({
      title: texts.unanswered,
      description: errorMessage(error),
      color: 'warning',
      icon: 'i-lucide-circle-alert',
    })
  } finally {
    switching.value = false
  }
  open.value = false
  emit('reread')
  await invalidateOrganizationType(client)
}
</script>

<template>
  <div class="text-sm text-muted">
    <p v-if="needsBusiness">
      {{ texts.needsBusiness }}
      <RouterLink to="/account" class="text-primary underline">{{ texts.switchLink }}</RouterLink
      >.
    </p>
    <div v-else class="flex flex-wrap items-center gap-x-3 gap-y-2">
      <p>{{ texts.hint }}</p>
      <UButton
        :label="texts.title"
        icon="i-lucide-briefcase"
        color="neutral"
        variant="outline"
        size="sm"
        @click="ask"
      />
    </div>

    <ConfirmDialog
      v-model:open="open"
      :title="texts.title"
      :description="texts.description(organization)"
      :confirm-label="texts.title"
      color="primary"
      :loading="switching"
      @confirm="switchType"
    >
      <div class="space-y-4">
        <p v-if="plan && plan.State !== 'None'" class="text-sm text-muted">{{ texts.freePlan }}</p>
        <p class="text-sm text-muted">{{ texts.final }}</p>
        <UAlert
          v-if="failure !== undefined"
          role="alert"
          color="error"
          variant="subtle"
          icon="i-lucide-circle-alert"
          :title="texts.failed"
          :description="errorMessage(failure)"
        />
      </div>
    </ConfirmDialog>
  </div>
</template>
