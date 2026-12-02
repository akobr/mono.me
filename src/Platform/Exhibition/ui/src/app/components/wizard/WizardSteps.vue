<script setup lang="ts">
import { stepLabel, stepNames, wizardTexts as texts, type WizardStep } from '@/utils/wizard'

/**
 * The step list of the wizard, in the house pattern of the admin UI's onboarding. UStepper is not used: it announces
 * the steps from zero and its triggers react to mousedown only. Every step is reachable at any time; on a narrow
 * card only the current one shows its name.
 */
defineProps<{ steps: readonly WizardStep[]; current: WizardStep }>()
defineEmits<{ select: [step: WizardStep] }>()
</script>

<template>
  <nav :aria-label="texts.stepList" class="@container">
    <ol class="flex flex-nowrap items-center gap-x-1 @min-[40rem]:gap-x-1.5">
      <li v-for="(step, index) in steps" :key="step">
        <button
          type="button"
          class="flex min-h-9 items-center gap-1.5 rounded-full p-1 text-sm whitespace-nowrap focus-visible:outline-2 focus-visible:outline-primary"
          :class="
            step === current
              ? 'pe-2.5 font-medium text-highlighted'
              : 'text-muted hover:text-highlighted @min-[40rem]:pe-2.5'
          "
          :aria-label="stepLabel(index + 1, step)"
          :aria-current="step === current ? 'step' : undefined"
          @click="$emit('select', step)"
        >
          <span
            class="flex size-7 shrink-0 items-center justify-center rounded-full text-xs font-semibold"
            :class="step === current ? 'bg-primary text-inverted' : 'bg-elevated text-default'"
          >
            {{ index + 1 }}
          </span>
          <span :class="step === current ? '' : 'sr-only @min-[40rem]:not-sr-only'">{{ stepNames[step] }}</span>
        </button>
      </li>
    </ol>
  </nav>
</template>
