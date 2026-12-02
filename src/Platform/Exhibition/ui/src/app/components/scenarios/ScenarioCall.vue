<script setup lang="ts">
import { computed, onScopeDispose, ref } from 'vue'
import type { WriteRequest } from '@/api/director-schemas'
import { useAnnouncerStore } from '@/stores/announcer'
import { bodyText, callText } from './player'
import { playerTexts } from './scenario-texts'

/**
 * One call of the platform, exactly as the Director sends it: the method, the path below the API's base, the content
 * type and the body, pretty printed. Copy puts the whole call on the clipboard as text. Everything is drawn as text:
 * the call comes from a backend.
 */
const props = defineProps<{
  request: WriteRequest
  /** What the call is, for the name of its Copy button: the title of the step, or of its restore. */
  title: string
}>()

const texts = playerTexts.script
const announcer = useAnnouncerStore()
const body = computed(() => bodyText(props.request.body))
/** The path in pieces that each start with their slash; together they are the path, character for character. */
const segments = computed(() => props.request.path.match(/\/?[^/]+|\//g) ?? [props.request.path])
/** What the last press on Copy came to; it shows on the button for two seconds. */
const outcome = ref<'copied' | 'failed'>()
let timer: ReturnType<typeof setTimeout> | undefined

async function copyCall(): Promise<void> {
  try {
    await navigator.clipboard.writeText(callText(props.request))
    outcome.value = 'copied'
    announcer.announce(playerTexts.announce.copied)
  } catch {
    // No clipboard here, or the browser said no: the button says so, and the call can still be selected.
    outcome.value = 'failed'
  }

  clearTimeout(timer)
  timer = setTimeout(() => {
    outcome.value = undefined
  }, 2000)
}

onScopeDispose(() => clearTimeout(timer))
</script>

<template>
  <div class="rounded-lg border border-default bg-elevated/50" data-test="scenario-call">
    <div class="flex items-start justify-between gap-2 px-3 pt-2.5">
      <p class="min-w-0 font-mono text-xs leading-5 text-highlighted wrap-anywhere">
        <span
          class="me-1.5 inline-block rounded bg-inverted px-1.5 text-[0.6875rem] font-bold text-inverted"
          data-test="call-method"
          >{{ request.method }}</span
        >
        <!-- A long path breaks between its segments first, and inside one only when it must. -->
        <span data-test="call-path"
          ><span v-for="(segment, index) in segments" :key="index" class="inline-block max-w-full">{{
            segment
          }}</span></span
        >
      </p>
      <UButton
        :icon="outcome === 'copied' ? 'i-lucide-check' : outcome === 'failed' ? 'i-lucide-x' : 'i-lucide-copy'"
        color="neutral"
        variant="outline"
        size="xs"
        class="shrink-0"
        data-test="call-copy"
        @click="copyCall"
      >
        {{ outcome === 'copied' ? texts.copied : outcome === 'failed' ? texts.copyFailed : texts.copy
        }}<span class="sr-only">: {{ title }}</span>
      </UButton>
    </div>
    <p v-if="request.contentType" class="px-3 pt-1 font-mono text-xs text-muted wrap-anywhere">
      {{ texts.contentType }}: <span data-test="call-content-type">{{ request.contentType }}</span>
    </p>
    <!-- The lines wrap, so the body never scrolls sideways and needs no focus of its own. -->
    <pre
      v-if="body"
      class="px-3 pb-3 pt-2 font-mono text-xs leading-5 whitespace-pre-wrap text-default wrap-anywhere"
      data-test="call-body"
    ><code>{{ body }}</code></pre>
    <p v-else class="px-3 pb-3 pt-2 text-xs text-muted">{{ texts.noBody }}</p>
  </div>
</template>
