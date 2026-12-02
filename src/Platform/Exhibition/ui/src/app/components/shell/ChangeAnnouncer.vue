<script setup lang="ts">
import { useAnnouncerStore } from '@/stores/announcer'

/**
 * The polite live region of the changes (spec 5.7): one sentence per poll and application, such as "3 values changed
 * in BoomDesk." It stays in the page while it is empty, so a screen reader hears a sentence when it appears. A log
 * reads only what is added, so a second sentence does not repeat the first. Nothing that ticks is ever put here.
 */
const announcer = useAnnouncerStore()
</script>

<template>
  <div class="sr-only" role="log" aria-live="polite" aria-relevant="additions" data-test="change-announcer">
    <p v-for="message in announcer.messages" :key="message.id">{{ message.text }}</p>
  </div>
</template>
