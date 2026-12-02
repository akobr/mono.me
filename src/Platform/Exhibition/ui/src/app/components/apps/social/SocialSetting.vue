<script setup lang="ts">
import { computed } from 'vue'
import type { ValueMarks } from '@/utils/changes'
import { formatValue } from '@/utils/values'
import { socialTexts } from './social-texts'

/**
 * The small print beside a part of the channel: the path of the setting that decides it, as "What the platform
 * says" lists it, so a visitor connects the two. The slot is the value, for a setting that shows nowhere else (a
 * quota, a switch). While the path is marked as changed, the line says so with a tint, an icon and the old value.
 *
 *   <SocialSetting path="countdown.title" :marks="marks" />
 *   <SocialSetting path="gifs.quotaPerDay" :marks="marks">{{ quota }}</SocialSetting>
 */
const props = defineProps<{ path: string; marks: ValueMarks }>()

const mark = computed(() => props.marks[props.path])
</script>

<template>
  <span
    class="inline-flex max-w-full flex-wrap items-baseline gap-x-1.5 rounded-sm"
    :class="mark ? 'setting-marked bg-primary/10 px-1 ring-1 ring-primary/40' : undefined"
    :data-setting="path"
    :data-marked="mark ? 'true' : undefined"
  >
    <ValuePath :path="path" />
    <span v-if="$slots.default" class="text-xs font-medium text-toned" data-test="setting-value"><slot /></span>
    <span v-if="mark" class="inline-flex items-center gap-1 text-xs font-medium text-toned" data-test="mark">
      <UIcon name="i-lucide-sparkles" class="size-3.5 shrink-0 self-center text-primary" aria-hidden="true" />
      {{ socialTexts.changed }}, {{ socialTexts.was(formatValue(mark.old)) }}
    </span>
  </span>
</template>

<style scoped>
/* The flash of "What the platform says": once, then the tint stays for the rest of the mark's ten seconds. Reduced
   motion ends the animation at once (main.css), which leaves the tint. It starts no darker than a quarter of the
   accent, so the text on it keeps its contrast while it fades. */
@keyframes setting-flash {
  from {
    background-color: color-mix(in oklab, var(--ui-primary) 25%, transparent);
  }
}

.setting-marked {
  animation: setting-flash 1.2s ease-out 1;
}
</style>
