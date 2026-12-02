<script setup lang="ts">
import { computed } from 'vue'
import { formatAmount, seismograph, seismographPoints } from './crm-desk'
import { crmTexts } from './crm-texts'

/**
 * The line of a seismograph for the tremor that a tectonic disruption answered. The line is drawn from the
 * magnitude of the result and wipes in from the left once. The wipe is a CSS animation, so reduced motion ends it
 * at once (main.css) and shows the whole line: its still form. The drawing says what it is to a screen reader; the
 * numbers stand beside it as text.
 */
const props = defineProps<{ magnitude: number }>()

const { width, height } = seismograph
const line = computed(() => `M${seismographPoints(props.magnitude).split(' ').join(' L')}`)
/** The rules of the paper: one every tenth of its width. */
const rules = Array.from({ length: 9 }, (_, index) => ((index + 1) * width) / 10)
</script>

<template>
  <div
    class="relative h-20 overflow-hidden rounded-lg border border-default bg-elevated/60"
    data-test="seismograph"
    :data-magnitude="magnitude"
  >
    <svg
      class="absolute inset-0 size-full text-dimmed"
      :viewBox="`0 0 ${width} ${height}`"
      preserveAspectRatio="none"
      aria-hidden="true"
    >
      <line
        v-for="x in rules"
        :key="x"
        :x1="x"
        y1="0"
        :x2="x"
        :y2="height"
        stroke="currentColor"
        stroke-opacity="0.25"
        vector-effect="non-scaling-stroke"
      />
      <line
        x1="0"
        :y1="height / 2"
        :x2="width"
        :y2="height / 2"
        stroke="currentColor"
        stroke-opacity="0.45"
        stroke-dasharray="3 3"
        vector-effect="non-scaling-stroke"
      />
    </svg>
    <svg
      class="crm-seismograph-line absolute inset-0 size-full text-highlighted"
      :viewBox="`0 0 ${width} ${height}`"
      preserveAspectRatio="none"
      role="img"
      :aria-label="crmTexts.tectonics.seismograph(formatAmount(magnitude))"
    >
      <path
        :d="line"
        fill="none"
        stroke="currentColor"
        stroke-width="1.75"
        stroke-linejoin="round"
        stroke-linecap="round"
        vector-effect="non-scaling-stroke"
      />
    </svg>
  </div>
</template>

<style scoped>
/* The needle writes the line from the left. The keyframe has only a start, so the end is the plain element: the
   whole line, which is also what reduced motion shows at once. */
@keyframes crm-seismograph-write {
  from {
    clip-path: inset(0 100% 0 0);
  }
}

.crm-seismograph-line {
  clip-path: inset(0 0 0 0);
  animation: crm-seismograph-write 1.4s ease-out 1;
}
</style>
