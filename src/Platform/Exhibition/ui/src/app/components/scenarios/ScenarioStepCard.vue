<script setup lang="ts">
import { computed } from 'vue'
import type { RunStep, ScenarioStep } from '@/api/director-schemas'
import { recordFacts, stepMark, type StepMark } from './player'
import { playerTexts } from './scenario-texts'

/**
 * One step of the script: what it does, the exact call, and the call that puts it back, folded below. During a run
 * it shows where the step stands and what came back: the status, the time it took, the attempts, and the new
 * version of a configuration.
 *
 * A step that the platform refuses on purpose shows the platform's answer as its outcome: refused, as planned. It
 * is drawn as a success, because it is one.
 */
const props = defineProps<{
  step: ScenarioStep
  /** The place of the step in the script, from 1. */
  number: number
  /** The step of the run that is followed; undefined while none is. */
  played?: RunStep
  /** The level of the step's heading. */
  as: 'h3' | 'h4'
}>()

const texts = playerTexts.script
const mark = computed(() => stepMark(props.step, props.played))
const record = computed(() => props.played?.apply ?? undefined)
const restored = computed(() => props.played?.restore ?? undefined)

// Literal names: the icon bundle is built by scanning the source.
const looks: Record<
  Exclude<StepMark, 'none'>,
  { icon: string; color: 'neutral' | 'info' | 'success' | 'error'; spin?: true }
> = {
  pending: { icon: 'i-lucide-circle-dashed', color: 'neutral' },
  sending: { icon: 'i-lucide-loader-circle', color: 'info', spin: true },
  done: { icon: 'i-lucide-circle-check', color: 'success' },
  refused: { icon: 'i-lucide-shield-check', color: 'success' },
  failed: { icon: 'i-lucide-circle-x', color: 'error' },
}

const look = computed(() => (mark.value === 'none' ? undefined : looks[mark.value]))
</script>

<template>
  <article
    class="rounded-xl border border-default bg-default"
    data-test="scenario-step"
    :data-step="step.id"
    :data-mark="mark"
  >
    <header class="flex items-start gap-3 px-4 pt-4">
      <span
        class="flex size-7 shrink-0 items-center justify-center rounded-full bg-elevated text-sm font-semibold text-highlighted"
        aria-hidden="true"
        >{{ number }}</span
      >
      <div class="min-w-0 flex-1 space-y-1">
        <div class="flex flex-wrap items-start justify-between gap-x-3 gap-y-1">
          <component :is="as" class="min-w-0 pt-0.5 text-base leading-6 font-semibold text-highlighted wrap-anywhere">
            <span class="sr-only">{{ texts.step(number) }}: </span>{{ step.title }}
          </component>
          <UBadge
            v-if="look"
            :color="look.color"
            variant="subtle"
            :icon="look.icon"
            :label="texts.marks[mark as Exclude<StepMark, 'none'>]"
            :ui="{ leadingIcon: look.spin ? 'animate-spin' : '' }"
            data-test="step-mark"
          />
          <UBadge
            v-else-if="step.outcome === 'Refused'"
            color="neutral"
            variant="outline"
            icon="i-lucide-shield"
            :label="texts.planned"
            data-test="step-planned"
          />
        </div>
        <!-- A JSON pointer in the sentence is one long word: on a narrow phone it has to break. -->
        <p class="text-sm text-muted wrap-anywhere">{{ step.explain }}</p>
      </div>
    </header>

    <div class="space-y-3 p-4">
      <ScenarioCall :request="step.apply" :title="step.title" />

      <!-- The platform said no, as the script wants: its answer is the outcome of the step. -->
      <div
        v-if="mark === 'refused' && record"
        class="space-y-1 rounded-lg bg-success/10 px-3 py-2.5 ring-1 ring-success/30"
        data-test="step-refusal"
      >
        <p class="flex items-center gap-1.5 text-sm font-semibold text-highlighted">
          <UIcon name="i-lucide-shield-check" class="size-4 shrink-0 text-success" aria-hidden="true" />
          {{ texts.refused.title(record.response.status) }}
        </p>
        <p v-if="record.response.message" class="font-mono text-xs leading-5 text-toned wrap-anywhere">
          {{ record.response.message }}
        </p>
        <p class="text-sm text-muted">{{ texts.refused.text }}</p>
        <ul class="flex flex-wrap gap-x-3 text-xs text-muted" :aria-label="texts.answer" data-test="step-answer">
          <li v-for="fact in recordFacts(record)" :key="fact">{{ fact }}</li>
        </ul>
      </div>

      <!-- What came back: the status, the time it took, the attempts, and the new version of a configuration. -->
      <div
        v-else-if="mark !== 'none'"
        class="flex items-start gap-2 rounded-lg px-3 py-2 text-xs"
        :class="mark === 'failed' ? 'bg-error/10 ring-1 ring-error/30' : 'bg-elevated/50'"
        data-test="step-outcome"
      >
        <UIcon name="i-lucide-corner-down-right" class="mt-0.5 size-3.5 shrink-0 text-muted" aria-hidden="true" />
        <span class="shrink-0 font-semibold text-highlighted">{{ texts.answer }}</span>
        <ul
          v-if="record"
          class="flex min-w-0 flex-wrap gap-x-3 gap-y-0.5 font-medium text-toned"
          data-test="step-answer"
        >
          <li v-for="fact in recordFacts(record)" :key="fact">{{ fact }}</li>
        </ul>
        <span v-else class="text-muted" data-test="step-waiting">
          {{ mark === 'sending' ? texts.onItsWay : texts.notSent }}
        </span>
      </div>

      <details v-if="step.restore" class="group rounded-lg border border-default" data-test="step-restore">
        <summary
          class="flex cursor-pointer list-none items-center gap-2 rounded-lg px-3 py-2 text-sm font-medium text-toned hover:text-highlighted focus-visible:outline-2 focus-visible:outline-primary [&::-webkit-details-marker]:hidden"
        >
          <UIcon
            name="i-lucide-chevron-right"
            class="size-4 shrink-0 transition-transform group-open:rotate-90"
            aria-hidden="true"
          />
          <span class="flex-1">{{ texts.restore.summary }}</span>
          <UBadge
            v-if="restored"
            color="neutral"
            variant="subtle"
            icon="i-lucide-undo-2"
            :label="texts.restore.done"
            size="sm"
            data-test="step-restored"
          />
        </summary>
        <div class="space-y-2 px-3 pb-3">
          <ScenarioCall :request="step.restore" :title="`${texts.restore.summary}, ${step.title}`" />
          <ul
            v-if="restored"
            class="flex flex-wrap gap-x-3 gap-y-0.5 px-1 text-xs font-medium text-toned"
            :aria-label="texts.answer"
            data-test="step-restore-answer"
          >
            <li v-for="fact in recordFacts(restored)" :key="fact">{{ fact }}</li>
          </ul>
        </div>
      </details>
      <p v-else class="text-xs text-muted" data-test="step-no-restore">{{ texts.restore.none }}</p>
    </div>
  </article>
</template>
