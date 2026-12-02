<script setup lang="ts">
import type { ValueMark } from '@/utils/changes'
import { formatValue } from '@/utils/values'
import { crmTexts } from './crm-texts'

/**
 * One value of the desk, with the setting that decides it in small print under it: the path that "What the platform
 * says" lists and the scenarios name. A value whose setting changed with the last poll is marked for ten seconds as
 * the shell marks it: a tint, an icon and the words "changed, was …". It is a group of a definition list.
 */
defineProps<{
  label: string
  /** The path of the setting behind the value. */
  path?: string
  /** The mark of that path, while it lives (`page.marks`). */
  mark?: ValueMark
  /** The old value as this fact writes its values ("60 minutes"); without it, the old value as it came. */
  was?: string
}>()
</script>

<template>
  <div
    class="min-w-0 rounded-lg px-3 py-2"
    :class="mark ? 'crm-fact-marked bg-primary/10 ring-1 ring-primary/40' : 'bg-elevated/60'"
    :data-fact="path"
    :data-marked="mark ? 'true' : undefined"
  >
    <dt class="text-xs font-medium text-muted">{{ label }}</dt>
    <dd class="mt-0.5 min-w-0 text-sm font-medium text-highlighted wrap-anywhere" data-test="fact-value"><slot /></dd>
    <dd v-if="path" class="min-w-0">
      <span class="sr-only">{{ crmTexts.decidedBy }}&nbsp;</span><ValuePath :path="path" />
    </dd>
    <dd v-if="mark" class="mt-0.5 flex items-center gap-1 text-xs font-medium text-toned" data-test="fact-mark">
      <UIcon name="i-lucide-sparkles" class="size-3.5 shrink-0 text-primary" aria-hidden="true" />
      <span>{{ crmTexts.changed }}, {{ crmTexts.was(was ?? formatValue(mark.old)) }}</span>
    </dd>
  </div>
</template>

<style scoped>
/* A changed value flashes once and keeps its tint for the rest of its ten seconds, as in "What the platform says".
   Reduced motion ends the animation at once (main.css), which leaves the tint: the still form of the mark. The
   flash starts no darker than a quarter of the accent, so the text on it keeps its contrast while it fades. */
@keyframes crm-fact-flash {
  from {
    background-color: color-mix(in oklab, var(--ui-primary) 25%, transparent);
  }
}

.crm-fact-marked {
  animation: crm-fact-flash 1.2s ease-out 1;
}
</style>
