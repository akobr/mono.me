<script setup lang="ts">
import { computed } from 'vue'
import type { AppAnswer } from '@/api/app-schemas'
import { shellTexts } from '@/utils/shell-texts'
import { boldParts, formatValue } from '@/utils/values'

/**
 * The Solution of the application as its annotation on the platform describes it (GET /api/app): the title, the
 * description and the annotation's values. The description marks its bold parts with `**`; they are drawn as
 * elements, so nothing of the text is ever markup.
 */
const props = defineProps<{ info: AppAnswer }>()

const description = computed(() => boldParts(props.info.solution.description ?? ''))

/** The values of the annotation that are plain: a name, a number, a flag. */
const values = computed(() => {
  const raw = props.info.solution.values
  if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) {
    return []
  }
  return Object.entries(raw).filter(([, value]) => ['string', 'number', 'boolean'].includes(typeof value))
})
</script>

<template>
  <AppPanel
    :title="shellTexts.solution.heading"
    :description="info.solution.title ? `${info.solution.title} (${info.solution.key})` : info.solution.key"
    icon="i-lucide-package"
    data-test="solution-about"
  >
    <p v-if="description.length > 0" class="text-sm">
      <template v-for="(part, index) in description" :key="index">
        <strong v-if="part.bold" class="font-semibold text-highlighted">{{ part.text }}</strong>
        <template v-else>{{ part.text }}</template>
      </template>
    </p>
    <dl v-if="values.length > 0" class="mt-3 space-y-1 text-sm">
      <div v-for="[name, value] in values" :key="name" class="grid grid-cols-[minmax(0,5fr)_minmax(0,6fr)] gap-x-3">
        <dt class="break-all font-mono text-xs leading-5 text-muted">{{ name }}</dt>
        <dd class="min-w-0 break-words text-highlighted">{{ formatValue(value) }}</dd>
      </div>
    </dl>
  </AppPanel>
</template>
