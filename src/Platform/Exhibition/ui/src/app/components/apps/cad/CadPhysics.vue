<script setup lang="ts">
import { computed } from 'vue'
import type { ValueMarks } from '@/utils/changes'
import type { CadSettings } from './cad-schemas'
import { formatDuration } from './cad-simulation'
import { cadTexts, gravityNote, gravityText } from './cad-texts'

/**
 * The physics card: what pulls on a part, and from when. The gravity of the simulation is the Application's and
 * decides whether a part falls; the delay is the Department's, and the worker binds its hang time to it. Nothing
 * here can be pressed.
 */
const props = defineProps<{ settings: CadSettings; marks: ValueMarks }>()

const texts = cadTexts.physics

const empty = computed(
  () => !props.settings.simulation && !props.settings.physics && props.settings.units === undefined,
)
const gravity = (value: unknown) => (typeof value === 'number' ? gravityText(value) : String(value))
const duration = (value: unknown) => (typeof value === 'number' ? formatDuration(value) : String(value))
const onOff = (value: unknown) => (value === true ? texts.on : value === false ? texts.off : cadTexts.notSet)
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-atom" :description="texts.lead" data-test="cad-physics">
    <p v-if="empty" class="text-sm text-toned" data-test="physics-missing">{{ texts.missing }}</p>
    <dl v-else class="-mx-2 grid grid-cols-2 gap-x-2 gap-y-0.5">
      <CadFact
        :label="texts.gravity"
        :value="settings.simulation?.gravity === undefined ? cadTexts.notSet : gravityText(settings.simulation.gravity)"
        :note="gravityNote(settings.simulation?.gravity)"
        paths="simulation.gravity"
        :marks="marks"
        :format="gravity"
        big
      />
      <CadFact
        :label="texts.delay"
        :value="
          settings.physics?.gravityDelayMs === undefined
            ? cadTexts.notSet
            : formatDuration(settings.physics.gravityDelayMs)
        "
        :note="texts.delayNote"
        paths="physics.gravityDelayMs"
        :marks="marks"
        :format="duration"
        big
      />
      <CadFact
        :label="texts.policy"
        :value="settings.physics?.gravity ?? cadTexts.notSet"
        paths="physics.gravity"
        :marks="marks"
      />
      <CadFact
        :label="texts.units"
        :value="settings.units ?? cadTexts.notSet"
        :note="texts.unitsNote"
        paths="units"
        :marks="marks"
      />
      <CadFact
        :label="texts.friction"
        :value="onOff(settings.simulation?.friction)"
        paths="simulation.friction"
        :marks="marks"
        :format="onOff"
      />
      <CadFact
        :label="texts.integrity"
        :value="settings.simulation?.structuralIntegrity ?? cadTexts.notSet"
        paths="simulation.structuralIntegrity"
        :marks="marks"
      />
    </dl>
  </AppPanel>
</template>
