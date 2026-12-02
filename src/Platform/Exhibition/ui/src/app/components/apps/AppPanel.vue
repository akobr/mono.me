<script setup lang="ts">
import { useId } from 'vue'

/**
 * A card of an application's page: a heading, an optional line under it, and the content. Every part of the four
 * applications and every panel of the shell is one, so the pages look like one product. The heading is an h3 by
 * default: the page has the h1, the tenant's band the h2.
 */
withDefaults(defineProps<{ title: string; icon?: string; description?: string; as?: 'h3' | 'h4' }>(), {
  icon: undefined,
  description: undefined,
  as: 'h3',
})

const id = useId()
</script>

<template>
  <section :aria-labelledby="id" class="rounded-xl border border-default bg-default">
    <header class="flex flex-wrap items-start justify-between gap-x-3 gap-y-2 px-4 pt-4 sm:px-5">
      <div class="min-w-0 space-y-0.5">
        <component :is="as" :id="id" class="flex items-center gap-2 text-base font-semibold text-highlighted">
          <UIcon v-if="icon" :name="icon" class="size-4.5 shrink-0 text-muted" />
          {{ title }}
        </component>
        <p v-if="description" class="text-sm text-muted">{{ description }}</p>
      </div>
      <div v-if="$slots.actions" class="flex shrink-0 flex-wrap items-center gap-2">
        <slot name="actions" />
      </div>
    </header>
    <div class="px-4 pb-4 pt-3 sm:px-5">
      <slot />
    </div>
  </section>
</template>
