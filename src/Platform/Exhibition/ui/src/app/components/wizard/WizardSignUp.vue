<script setup lang="ts">
import { computed, useId, useTemplateRef } from 'vue'
import type { SignedUpAs, SignUpAnswer } from '@/utils/agreements'
import { wizardTexts } from '@/utils/wizard'

/**
 * How a person signs up, and their age: the exhibition step asks both above the join that creates the account, when
 * the deployment asks for agreements. A business accepts the CLA and the DPA, a private person the CLA only. The step
 * holds the answers, and gives the errors once the join was tried. The admin UI's OnboardingSignUp.vue asks the same.
 */
defineProps<{ errors?: { signedUpAs?: string; age?: string } }>()
const answer = defineModel<SignUpAnswer>({ required: true })

const texts = wizardTexts.exhibition.signUp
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
  <div ref="root" class="space-y-4" data-test="sign-up">
    <UFormField :error="errors?.signedUpAs">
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
