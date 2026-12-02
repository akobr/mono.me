<script setup lang="ts">
// `as` is the heading of the state: h1 where the state is the whole page, h2 inside a page that has its own.
withDefaults(defineProps<{ icon?: string; title: string; description?: string; as?: 'h1' | 'h2' | 'h3' }>(), {
  icon: 'i-lucide-inbox',
  description: undefined,
  as: 'h2',
})
</script>

<template>
  <div class="mx-auto flex max-w-md flex-col items-center gap-3 px-4 py-12 text-center">
    <div class="flex size-12 items-center justify-center rounded-full bg-elevated">
      <UIcon :name="icon" class="size-6 text-muted" />
    </div>
    <component :is="as" class="text-base font-semibold text-highlighted">{{ title }}</component>
    <p v-if="description" class="text-sm text-muted">{{ description }}</p>
    <div v-if="$slots.default" class="mt-2 flex flex-wrap justify-center gap-2">
      <slot />
    </div>
  </div>
</template>
