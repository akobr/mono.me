<script setup lang="ts">
import { useBannerStore } from '@/stores/banners'

/**
 * The banners of the banner store, under the header of every page. The region is a polite live region that stays in
 * the page while it is empty, so a screen reader announces a banner when it appears.
 */
const store = useBannerStore()
</script>

<template>
  <div role="status" aria-live="polite" data-test="global-banner">
    <div
      v-for="banner in store.banners"
      :key="banner.id"
      class="border-b border-default"
      :class="
        banner.color === 'warning' ? 'bg-warning/10' : banner.color === 'error' ? 'bg-error/10' : 'bg-elevated/50'
      "
    >
      <UContainer class="flex flex-wrap items-center gap-x-4 gap-y-2 py-2.5">
        <div class="flex min-w-0 flex-1 basis-64 items-start gap-2.5">
          <UIcon v-if="banner.icon" :name="banner.icon" class="mt-0.5 size-5 shrink-0 text-toned" />
          <div class="min-w-0 text-sm">
            <p class="font-semibold text-highlighted">{{ banner.title }}</p>
            <p v-if="banner.description">{{ banner.description }}</p>
          </div>
        </div>
        <div v-if="banner.actions?.length" class="flex flex-wrap gap-2">
          <UButton
            v-for="(action, index) in banner.actions"
            :key="action.label"
            :label="action.label"
            :to="action.to"
            color="neutral"
            :variant="index === 0 ? 'solid' : 'ghost'"
            size="sm"
            @click="action.onClick?.()"
          />
        </div>
      </UContainer>
    </div>
  </div>
</template>
