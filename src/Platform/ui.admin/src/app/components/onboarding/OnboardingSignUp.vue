<script setup lang="ts">
import { computed, useId, useTemplateRef } from 'vue'
import type { SignedUpAs } from '@/utils/agreements'
import { onboardingTexts, type SignUpAnswer } from '@/utils/onboarding'

/**
 * How a person signs up, and their age (424-357, CLA 1, 2 and 16): the organization step asks both above its two ways to
 * end, when the deployment asks for agreements. A business accepts the CLA and the DPA, a private person the CLA only.
 * The page holds the answers, and gives the errors once a way to end was tried.
 */
defineProps<{ errors?: { signedUpAs?: string; age?: string } }>()
const answer = defineModel<SignUpAnswer>({ required: true })

const texts = onboardingTexts.organization.signUp
const items: { value: SignedUpAs; label: string; description: string }[] = [
  { value: 'Business', ...texts.business },
  { value: 'Consumer', ...texts.consumer },
]

const signedUpAs = computed({
  get: () => answer.value.signedUpAs,
  set: (value: SignedUpAs | undefined) => (answer.value = { ...answer.value, signedUpAs: value }),
})
const ageConfirmed = computed({
  get: () => answer.value.ageConfirmed,
  set: (value: boolean | 'indeterminate') => (answer.value = { ...answer.value, ageConfirmed: value === true }),
})

// The legend names the fieldset; the radio group around it takes the same name.
const legendId = useId()

const root = useTemplateRef<HTMLElement>('root')

/** Moves the focus to the first answer that is missing: the question, else the box of the age. */
function focusFirstMissing() {
  const target =
    answer.value.signedUpAs === undefined
      ? root.value?.querySelector<HTMLElement>('[role="radio"]')
      : answer.value.ageConfirmed
        ? undefined
        : root.value?.querySelector<HTMLElement>('[role="checkbox"]')
  target?.focus()
}

defineExpose({ focusFirstMissing })
</script>

<template>
  <div ref="root" class="space-y-4" data-sign-up>
    <UFormField :help="texts.help" :error="errors?.signedUpAs">
      <URadioGroup v-model="signedUpAs" :items="items" required :aria-labelledby="legendId">
        <template #legend>
          <span :id="legendId">{{ texts.legend }}</span>
        </template>
      </URadioGroup>
    </UFormField>
    <UFormField :error="errors?.age">
      <UCheckbox v-model="ageConfirmed" :label="texts.age" required />
    </UFormField>
  </div>
</template>
