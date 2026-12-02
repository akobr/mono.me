<script setup lang="ts">
import { useId } from 'vue'
import type { ValueMarks } from '@/utils/changes'
import { formatValue } from '@/utils/values'
import type { SimulationResult } from './cad-schemas'
import { cadTexts, partInfo, type LedgeLook } from './cad-texts'

/**
 * The parts of the tenant's catalog as a group of radio buttons, each a small card with its drawing and a friendly
 * name. What kind of object a part is and what it weighs is the application's own knowledge, so a card shows both
 * only once the part was dropped. The cards are small on purpose: the scene, the catalog and the button fit one
 * screen of a phone.
 */
defineProps<{
  /** `catalogParts` of the tenant. */
  parts: readonly string[]
  /** What the application said of the parts that were dropped in this session. */
  known: ReadonlyMap<string, Pick<SimulationResult, 'kind' | 'weightKg'>>
  look: LedgeLook
  marks: ValueMarks
}>()

const picked = defineModel<string>()
const name = useId()
const texts = cadTexts.ledge
</script>

<template>
  <fieldset class="min-w-0" data-test="cad-picker">
    <legend class="text-sm font-semibold text-highlighted">{{ texts.pick }}</legend>
    <p
      class="mt-0.5 flex flex-wrap items-baseline gap-x-1.5 rounded-sm text-xs text-muted"
      :class="marks.catalogParts ? 'cad-catalog-marked bg-primary/10 px-1 ring-1 ring-primary/40' : undefined"
      data-setting="catalogParts"
      :data-marked="marks.catalogParts ? 'true' : undefined"
    >
      {{ texts.catalog }}
      <ValuePath path="catalogParts" />
      <span v-if="marks.catalogParts" class="inline-flex items-center gap-1 font-medium text-toned" data-test="mark">
        <UIcon name="i-lucide-sparkles" class="size-3.5 shrink-0 self-center text-primary" aria-hidden="true" />
        {{ cadTexts.changed }}, {{ cadTexts.was(formatValue(marks.catalogParts.old)) }}
      </span>
    </p>
    <p class="text-xs text-muted">{{ texts.weighs }}</p>

    <div class="mt-2 grid grid-cols-3 gap-2 xl:grid-cols-6">
      <label
        v-for="part in parts"
        :key="part"
        class="relative flex min-w-0 cursor-pointer flex-col items-center rounded-lg border px-1.5 pt-1.5 pb-2 text-center outline-offset-2 transition-colors has-focus-visible:outline-2 has-focus-visible:outline-primary"
        :class="
          part === picked
            ? 'border-inverted bg-elevated ring-1 ring-inverted'
            : 'border-default hover:border-accented hover:bg-elevated/50'
        "
        :data-part="part"
        :data-picked="part === picked ? 'true' : undefined"
      >
        <input v-model="picked" type="radio" class="sr-only" :name="name" :value="part" />
        <svg viewBox="-62 -72 124 76" class="h-10 w-16 shrink-0" aria-hidden="true" focusable="false">
          <g :transform="`scale(${partInfo(part).scale})`">
            <CadPartShape
              :drawing="partInfo(part).drawing"
              :mark="partInfo(part).mark"
              :cel="look.cel"
              :outlines="look.outlines"
            />
          </g>
        </svg>
        <span class="mt-0.5 text-sm leading-tight font-medium text-highlighted wrap-anywhere" data-test="part-label">
          {{ partInfo(part).label }}
        </span>
        <span v-if="known.has(part)" class="mt-0.5 text-xs leading-tight text-muted" data-test="part-known">
          {{ texts.known(known.get(part)!) }}
        </span>
        <!-- Which part is picked is said by the radio button; the check says it to the eye, with the frame. -->
        <UIcon
          v-if="part === picked"
          name="i-lucide-circle-check"
          class="absolute top-1.5 right-1.5 size-4 text-highlighted"
          aria-hidden="true"
        />
      </label>
    </div>
  </fieldset>
</template>

<style scoped>
/* The flash of "What the platform says" for a catalog that changed: once, then the tint stays (see CadFact). */
@keyframes cad-catalog-flash {
  from {
    background-color: color-mix(in oklab, var(--ui-primary) 25%, transparent);
  }
}

.cad-catalog-marked {
  animation: cad-catalog-flash 1.2s ease-out 1;
}
</style>
