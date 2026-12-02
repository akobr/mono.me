<script setup lang="ts">
import { computed } from 'vue'
import type { ActResult } from '@/composables/useAppPage'
import { actTexts } from '@/utils/shell-texts'

/**
 * What an action came to when it was not done, in one look for the four applications. A refusal is no error: the
 * configuration said no, which is the point of many a scenario, so it is drawn as a plain fact. A failure is an
 * error. A done action shows nothing here: the page shows its result itself.
 *
 *   <ActNotice :result="lastResult" />
 *
 * The notice is no live region: it comes into the page together with its text, and such a region is skipped by
 * some screen readers. The page says the answer itself, in the region of the layout (`page.announce(outcome)`).
 */
const props = defineProps<{ result: ActResult<unknown, unknown> | undefined }>()

// Literal names: the icon bundle is built by scanning the source.
const looks = {
  refused: { color: 'warning', icon: 'i-lucide-hand' },
  inactive: { color: 'warning', icon: 'i-lucide-ban' },
  invalid: { color: 'error', icon: 'i-lucide-circle-x' },
  rateLimited: { color: 'warning', icon: 'i-lucide-hourglass' },
  failed: { color: 'error', icon: 'i-lucide-triangle-alert' },
} as const

const notice = computed(() => {
  const result = props.result
  return result === undefined || result.kind === 'done'
    ? undefined
    : { kind: result.kind, title: actTexts[result.kind], message: result.message, ...looks[result.kind] }
})
</script>

<template>
  <UAlert
    v-if="notice"
    :color="notice.color"
    variant="subtle"
    :icon="notice.icon"
    :title="notice.title"
    :description="notice.message"
    data-test="act-notice"
    :data-kind="notice.kind"
  />
</template>
