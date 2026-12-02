<script setup lang="ts">
import { actTexts } from '@/utils/shell-texts'
import { crmTexts } from './crm-texts'

/**
 * Something the application says itself, in a speech bubble: the automatic reply of a ticket, the report of the
 * seismograph, or its reason for turning an action down. A refusal is no error (the configuration said no), so it
 * is the application's own answer with the words "The configuration says no" and a hand beside it, not an alert.
 * The text is the backend's and is drawn as text.
 */
defineProps<{
  /** Who speaks: "BoomDesk replies". */
  who: string
  text: string
  /** The application turned an action down. */
  refused?: boolean
  /** The path of the setting behind the text. */
  path?: string
}>()
</script>

<template>
  <figure class="min-w-0" data-test="crm-speech" :data-refused="refused ? 'true' : undefined">
    <figcaption class="mb-1 flex flex-wrap items-center gap-x-3 gap-y-0.5 text-xs font-medium text-muted">
      <span class="inline-flex items-center gap-1">
        <UIcon name="i-lucide-message-circle" class="size-3.5 shrink-0" aria-hidden="true" />
        {{ who }}
      </span>
      <span v-if="refused" class="inline-flex items-center gap-1 text-toned" data-test="speech-refused">
        <UIcon name="i-lucide-hand" class="size-3.5 shrink-0 text-warning" aria-hidden="true" />
        {{ actTexts.refused }}
      </span>
    </figcaption>
    <blockquote
      class="inline-block max-w-full rounded-2xl rounded-tl-sm px-3.5 py-2.5 text-sm text-highlighted wrap-anywhere"
      :class="refused ? 'bg-warning/10 ring-1 ring-warning/40' : 'bg-elevated'"
      data-test="speech-text"
    >
      {{ text }}
    </blockquote>
    <p v-if="path" class="mt-0.5">
      <span class="sr-only">{{ crmTexts.decidedBy }}&nbsp;</span><ValuePath :path="path" />
    </p>
  </figure>
</template>
