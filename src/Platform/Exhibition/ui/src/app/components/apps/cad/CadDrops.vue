<script setup lang="ts">
import { computed } from 'vue'
import type { SimulationResult } from './cad-schemas'
import { cadTexts, outcomeOf, partInfo, type LedgeLook } from './cad-texts'

/**
 * The last five drops of the visitor in the tenant, the newest first: the part, what the application said it is,
 * and how the drop ended. Each can be played again, which asks the application nothing: a kept result is what it
 * was, whatever the configuration says now. So a drop of before a scenario and one of after it play side by side.
 */
const props = defineProps<{
  /** `state.simulations`: the oldest first. */
  drops: readonly SimulationResult[]
  /** The newest drop is still in the air: its outcome is not told yet. */
  airborne: boolean
  look: LedgeLook
}>()

defineEmits<{ replay: [drop: SimulationResult] }>()

const texts = cadTexts.history

const rows = computed(() =>
  props.drops.toReversed().map((drop, index) => {
    const info = partInfo(drop.part)
    const outcome = outcomeOf(drop)
    return {
      // The same place in the list is the same row; a result has nothing of its own to tell it from its twin.
      id: props.drops.length - index,
      drop,
      info,
      outcome,
      airborne: props.airborne && index === 0,
    }
  }),
)
</script>

<template>
  <div data-test="cad-drops">
    <h4 class="text-sm font-semibold text-highlighted">{{ texts.heading }}</h4>
    <p v-if="rows.length === 0" class="mt-1 text-sm text-muted" data-test="drops-empty">{{ texts.empty }}</p>
    <ol v-else class="mt-1 divide-y divide-default">
      <li v-for="row in rows" :key="row.id" class="flex items-center gap-3 py-2" :data-part="row.drop.part">
        <svg viewBox="-62 -72 124 76" class="h-8 w-12 shrink-0" aria-hidden="true" focusable="false">
          <g :transform="`scale(${row.info.scale})`">
            <CadPartShape :drawing="row.info.drawing" :mark="row.info.mark" :cel="look.cel" :outlines="look.outlines" />
          </g>
        </svg>
        <div class="min-w-0 flex-1">
          <p class="text-sm font-medium text-highlighted wrap-anywhere">
            {{ row.info.label }}
            <span class="font-normal text-muted">· {{ cadTexts.ledge.known(row.drop) }}</span>
          </p>
          <p class="text-xs text-toned" data-test="drop-outcome">
            <template v-if="row.airborne">{{ texts.airborne }}</template>
            <template v-else>{{ row.outcome.held }} · {{ row.outcome.end }}</template>
          </p>
        </div>
        <UButton
          v-if="!row.airborne"
          :label="texts.again"
          :aria-label="texts.againOf(row.info.label, row.outcome.held, row.outcome.end)"
          icon="i-lucide-rotate-ccw"
          color="neutral"
          variant="outline"
          size="sm"
          class="shrink-0"
          @click="$emit('replay', row.drop)"
        />
      </li>
    </ol>
  </div>
</template>
