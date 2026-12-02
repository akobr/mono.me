<script setup lang="ts">
import { computed, defineAsyncComponent } from 'vue'
import { useRoute } from 'vue-router'
import { useAppConfigState } from '@/boot/app-config'
import DefaultLayout from '@/layouts/DefaultLayout.vue'

const route = useRoute()
const configuration = useAppConfigState()

// Nothing renders before the first navigation resolves, so no page flashes behind another.
const ready = computed(() => route.matched.length > 0)

// Not in the e2e mode, so Playwright runs see the app only.
const QueryDevtools =
  import.meta.env.DEV && import.meta.env.MODE !== 'e2e'
    ? defineAsyncComponent(() => import('@tanstack/vue-query-devtools').then((module) => module.VueQueryDevtools))
    : undefined
</script>

<template>
  <UApp :toaster="{ position: 'bottom-right' }" :tooltip="{ delayDuration: 300 }">
    <!-- Without its addresses the exhibition has nothing to show: every page needs a backend. -->
    <ConfigError v-if="configuration.error !== undefined" :message="configuration.error" />
    <DefaultLayout v-else-if="ready">
      <RouterView />
    </DefaultLayout>
    <component :is="QueryDevtools" v-if="QueryDevtools" button-position="bottom-left" />
  </UApp>
</template>
