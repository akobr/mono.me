<script setup lang="ts">
import { computed } from 'vue'
import { brandChipStyle, brandFill, brandNeutralClass } from '@/utils/brand'

/**
 * A fill in the brand color of a Company, with black or white text on it, whichever contrasts more (spec 5.5). The
 * color is checked again here: anything that is not #RRGGBB gives the neutral fill of the theme. This is the only
 * way a brand color is drawn: a band or a badge, never a text or a border.
 *
 * The slot gets `chipStyle` for a chip that sits on the fill (the fill's text color as its background).
 */
const props = withDefaults(defineProps<{ color?: unknown; as?: string }>(), { color: undefined, as: 'div' })

const fill = computed(() => brandFill(props.color))
const chipStyle = computed(() => brandChipStyle(fill.value))
</script>

<template>
  <component
    :is="as"
    :style="fill.style"
    :class="fill.neutral ? brandNeutralClass : undefined"
    :data-brand="fill.background ?? 'neutral'"
  >
    <slot :chip-style="chipStyle" :neutral="fill.neutral" />
  </component>
</template>
