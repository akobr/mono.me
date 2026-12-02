<script setup lang="ts">
import { computed, defineAsyncComponent } from 'vue'
import { useRoute } from 'vue-router'
import BareLayout from '@/layouts/BareLayout.vue'
import DefaultLayout from '@/layouts/DefaultLayout.vue'
import { useCurrentProjectSettings } from '@/queries/project-settings'
import { useAppUpdateStore } from '@/stores/app-update'
import { useDateFormatStore } from '@/stores/date-format'
import { useTypeAppearanceStore } from '@/stores/type-appearance'

const route = useRoute()
// Reads the settings of the current project from the API into the project settings store (424-266).
useCurrentProjectSettings()
// Applies the type names, colors and icons of the project settings and Preferences on every page (424-13).
useTypeAppearanceStore()
// Applies the date format of the project settings and Preferences on every page (424-23).
useDateFormatStore()
// Tells an open tab that a newer build is deployed, in a built app (424-367).
useAppUpdateStore().start()

// Nothing renders before the first navigation resolves, so the shell never flashes on the login page.
const ready = computed(() => route.matched.length > 0)
const bare = computed(() => route.meta.layout === 'bare')
const layout = computed(() => (bare.value ? BareLayout : DefaultLayout))
// Only the bare layout has a column to widen; the layout itself stays free of the router.
const layoutProps = computed(() => (bare.value ? { wide: route.meta.wide === true } : {}))

// Not in the e2e mode, so screenshots and Playwright runs see the app only.
const QueryDevtools =
  import.meta.env.DEV && import.meta.env.MODE !== 'e2e'
    ? defineAsyncComponent(() => import('@tanstack/vue-query-devtools').then((module) => module.VueQueryDevtools))
    : undefined
</script>

<template>
  <UApp :toaster="{ position: 'bottom-right' }" :tooltip="{ delayDuration: 300 }">
    <ApiErrorToaster />
    <StepUpDialog />
    <component :is="layout" v-if="ready" v-bind="layoutProps">
      <RouterView />
    </component>
    <component :is="QueryDevtools" v-if="QueryDevtools" button-position="bottom-left" />
  </UApp>
</template>
