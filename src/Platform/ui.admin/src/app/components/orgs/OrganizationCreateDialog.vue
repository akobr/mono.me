<script setup lang="ts">
import { computed, ref, useId, watch } from 'vue'
import { useRouter } from 'vue-router'
import { createAccessPoint } from '@42for.net/2splatform.sdk'
import type { OrganizationForm } from '@/forms/names.schema'
import { useSessionStore } from '@/stores/session'
import { capacityOf } from '@/utils/agreements'
import {
  organizationTypes,
  organizationTypeTexts as typeTexts,
  type OrganizationType,
} from '@/utils/organization-features'

const open = defineModel<boolean>('open', { default: false })
const router = useRouter()
const session = useSessionStore()
const toast = useToast()

// A private person has only a personal organization (424-458): the reason is below the choices, as text next to a
// disabled one, with the way to a business account.
const needsBusiness = computed(() => capacityOf(session.account) === 'Consumer')
const type = ref<OrganizationType>('Commercial')
const items = computed(() =>
  (['Personal', 'Commercial'] as const).map((value) => ({
    value,
    ...organizationTypes[value],
    disabled: value === 'Commercial' && needsBusiness.value,
  })),
)
watch(open, (value) => value && (type.value = needsBusiness.value ? 'Personal' : 'Commercial'), { immediate: true })

// The legend names the fieldset; the radio group around it takes the same name.
const legendId = useId()
const reasonId = useId()

async function submit(values: OrganizationForm) {
  await createAccessPoint({
    Organization: values.organization,
    OrganizationType: type.value,
    Project: values.project,
    ProjectDescription: values.description?.trim() || undefined,
  })
  await session.loadAccount(true)
  open.value = false
  toast.add({ title: `Organization ${values.organization} created`, icon: 'i-lucide-building-2', color: 'success' })
  await router.push(`/${values.organization}/${values.project}/default/annotations`)
}
</script>

<template>
  <UModal
    v-model:open="open"
    title="New organization"
    description="You become the owner of the organization and its first project."
  >
    <template #body>
      <OrganizationForm :submit="submit" submit-label="Create organization">
        <template #fields>
          <div class="space-y-2">
            <URadioGroup
              v-model="type"
              :items="items"
              :aria-labelledby="legendId"
              :aria-describedby="needsBusiness ? reasonId : undefined"
            >
              <template #legend>
                <span :id="legendId">{{ typeTexts.legend }}</span>
              </template>
            </URadioGroup>
            <p v-if="needsBusiness" :id="reasonId" class="text-sm text-muted">
              {{ typeTexts.needsBusiness }}
              <RouterLink to="/account" class="text-primary underline" @click="open = false">{{
                typeTexts.switchLink
              }}</RouterLink
              >.
            </p>
          </div>
        </template>
        <template #actions>
          <UButton label="Cancel" color="neutral" variant="ghost" @click="open = false" />
        </template>
      </OrganizationForm>
    </template>
  </UModal>
</template>
