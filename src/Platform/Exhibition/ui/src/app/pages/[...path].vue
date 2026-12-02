<script setup lang="ts">
import { useRoute } from 'vue-router'

const route = useRoute()
</script>

<template>
  <!-- The path is from the address: rendered as text. -->
  <EmptyState
    as="h1"
    icon="i-lucide-map-pin-off"
    title="Page not found"
    :description="`Nothing lives at ${route.path}.`"
  >
    <UButton to="/" label="To the wizard" icon="i-lucide-wand-sparkles" />
  </EmptyState>
</template>
