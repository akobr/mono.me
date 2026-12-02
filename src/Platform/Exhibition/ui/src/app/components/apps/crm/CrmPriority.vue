<script setup lang="ts">
import { computed } from 'vue'
import { priorityLook } from './crm-desk'

/**
 * The priority of a ticket as a badge: its word as the configuration has it, with an icon and a color. The word
 * and the icon carry the meaning; the color only helps.
 *
 * The badge stands on a ground of its own. Its colored text is made for the plain surface of a panel; on the tint
 * of a value that just changed (and more so while that tint flashes) it would fall under 4.5:1.
 */
const props = withDefaults(defineProps<{ priority: string; size?: 'sm' | 'md' }>(), { size: 'md' })

const look = computed(() => priorityLook(props.priority))
</script>

<template>
  <span class="inline-flex rounded-md bg-default align-middle">
    <UBadge
      :label="priority"
      :icon="look.icon"
      :color="look.color"
      variant="subtle"
      :size="size"
      class="font-semibold"
      data-test="priority"
      :data-priority="priority"
    />
  </span>
</template>
