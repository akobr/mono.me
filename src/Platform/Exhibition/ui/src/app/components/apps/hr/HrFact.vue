<script setup lang="ts">
import { computed } from 'vue'
import type { ValueMarks } from '@/utils/changes'
import { formatValue } from '@/utils/values'
import { hrTexts } from './hr-texts'

/**
 * One thing the configuration says, as the HR page shows it everywhere: what it is in words, the value, and in small
 * print the path of the setting that decides it, so a visitor finds the same value in "What the platform says". A
 * value that changed since the last poll is marked as it is there: a tint, an icon and the old value in words.
 *
 * It is a group of a `<dl>`: put it inside one.
 */
const props = defineProps<{
  label: string
  /** The value as text. The default slot replaces it. */
  value?: string
  /** The path of the setting, or the paths when more than one decides the value. */
  paths: string | readonly string[]
  marks: ValueMarks
  /** A number that the panel is about: drawn larger. */
  big?: boolean
}>()

const list = computed(() => (typeof props.paths === 'string' ? [props.paths] : props.paths))
const marked = computed(() => list.value.map((path) => props.marks[path]).filter((mark) => mark !== undefined))
</script>

<template>
  <div
    class="min-w-0 rounded-md px-2 py-1.5"
    :class="marked.length > 0 ? 'hr-fact-marked bg-primary/10 ring-1 ring-primary/40' : undefined"
    :data-setting="list[0]"
    :data-marked="marked.length > 0 ? 'true' : undefined"
  >
    <dt class="text-xs text-muted">{{ label }}</dt>
    <dd
      class="break-words text-highlighted"
      :class="big ? 'text-lg font-semibold leading-6' : 'text-sm font-medium'"
      data-test="fact-value"
    >
      <slot>{{ value }}</slot>
    </dd>
    <dd
      v-for="mark in marked"
      :key="mark.path"
      class="flex items-center gap-1 text-xs font-medium text-toned"
      data-test="fact-mark"
    >
      <UIcon name="i-lucide-sparkles" class="size-3.5 shrink-0 text-primary" aria-hidden="true" />
      {{ hrTexts.changed }}, {{ hrTexts.was(formatValue(mark.old)) }}
    </dd>
    <dd class="flex flex-wrap gap-x-2">
      <ValuePath v-for="path in list" :key="path" :path="path" />
    </dd>
  </div>
</template>

<style scoped>
/* The flash of "What the platform says": once, then the tint stays for the rest of the ten seconds. Reduced motion
   ends it at once (main.css), which leaves the tint. It starts no darker than a quarter of the accent, so the text
   on it keeps its contrast while it fades. */
@keyframes hr-fact-flash {
  from {
    background-color: color-mix(in oklab, var(--ui-primary) 25%, transparent);
  }
}

.hr-fact-marked {
  animation: hr-fact-flash 1.2s ease-out 1;
}
</style>
