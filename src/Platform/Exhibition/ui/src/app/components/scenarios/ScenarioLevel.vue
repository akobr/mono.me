<script setup lang="ts">
import { computed } from 'vue'
import { levelOf } from './scenario-texts'

/**
 * The level a scenario changes, as a badge: one of the type names of the exhibition's project (Solution, Company,
 * Application, Department, AppUsage) or a key/value pair, with the icon the project gives that type.
 */
const props = withDefaults(defineProps<{ level: string; size?: 'sm' | 'md' }>(), { size: 'md' })

const info = computed(() => levelOf(props.level))
</script>

<template>
  <UBadge
    :label="info.label"
    :icon="info.icon"
    color="primary"
    variant="subtle"
    :size="size"
    data-test="scenario-level"
    :data-level="level"
  />
</template>
