<script setup lang="ts">
import { computed } from 'vue'

/**
 * A path of a tenant's settings (`tickets.autoCloseAfterMinutes`), as the scenarios name it. A long one breaks after
 * a dot first, and inside a word only when it must; the text itself stays whole, so it can be copied.
 */
const props = defineProps<{ path: string }>()

const segments = computed(() => props.path.split('.'))
</script>

<template>
  <span class="font-mono text-xs leading-5 text-muted wrap-anywhere" data-test="path">
    <template v-for="(segment, index) in segments" :key="index"
      ><template v-if="index > 0">.<wbr /></template>{{ segment }}</template
    >
  </span>
</template>
