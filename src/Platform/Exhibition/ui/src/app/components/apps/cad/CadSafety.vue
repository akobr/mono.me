<script setup lang="ts">
import type { ValueMarks } from '@/utils/changes'
import type { CadSettings } from './cad-schemas'
import { cadTexts, gearIcon } from './cad-texts'

/**
 * The safety gear of the Department: what a person wears near the ledge, and how dangerous the ledge is said to
 * be. Each piece of gear has a small icon; the name beside it is the configuration's own.
 */
defineProps<{ settings: CadSettings; marks: ValueMarks }>()

const texts = cadTexts.safety
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-hard-hat" :description="texts.lead" data-test="cad-safety">
    <p v-if="!settings.safety" class="text-sm text-toned" data-test="safety-missing">{{ texts.missing }}</p>
    <dl v-else class="-mx-2 grid gap-y-0.5">
      <CadFact :label="texts.hazard" paths="safety.hazardLevel" :marks="marks">
        <span class="inline-flex items-center gap-1.5">
          <UIcon name="i-lucide-triangle-alert" class="size-4 shrink-0 text-warning" aria-hidden="true" />
          {{ settings.safety.hazardLevel ?? cadTexts.notSet }}
        </span>
      </CadFact>
      <CadFact :label="texts.gear" paths="safety.mandatoryGear" :marks="marks">
        <span v-if="(settings.safety.mandatoryGear ?? []).length === 0">{{ texts.none }}</span>
        <ul v-else class="mt-0.5 flex flex-wrap gap-1.5 font-normal" data-test="safety-gear">
          <li v-for="gear in settings.safety.mandatoryGear" :key="gear">
            <UBadge :label="gear" :icon="gearIcon(gear)" color="neutral" variant="subtle" />
          </li>
        </ul>
      </CadFact>
    </dl>
  </AppPanel>
</template>
