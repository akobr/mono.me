<script setup lang="ts">
import { computed, type Component } from 'vue'
import { useRoute } from 'vue-router'
import CadApp from '@/components/apps/cad/CadApp.vue'
import CrmApp from '@/components/apps/crm/CrmApp.vue'
import HrApp from '@/components/apps/hr/HrApp.vue'
import SocialApp from '@/components/apps/social/SocialApp.vue'
import { appCards, appTexts, isAppName, type AppName } from '@/utils/apps'

/**
 * One application. The name of the address is checked against the four that exist: it picks a backend of
 * /app-config.json, so anything else is a page that is not there, and no request is made for it. Each application
 * is its own component and owns `?tenant=`.
 */
const route = useRoute('/apps/[app]')

const components: Record<AppName, Component> = { cad: CadApp, crm: CrmApp, hr: HrApp, social: SocialApp }

const name = computed(() => (isAppName(route.params.app) ? route.params.app : undefined))
const card = computed(() => (name.value ? appCards[name.value] : undefined))
</script>

<template>
  <div v-if="card && name" class="space-y-6" :data-app="name">
    <div class="space-y-2">
      <UButton
        to="/apps"
        :label="appTexts.notFound.back"
        icon="i-lucide-arrow-left"
        color="neutral"
        variant="link"
        size="sm"
        class="px-0"
      />
      <h1 class="flex items-center gap-2 text-2xl font-semibold text-highlighted">
        <UIcon :name="card.icon" class="size-6 shrink-0 text-primary" />
        {{ card.title }}
      </h1>
      <p class="max-w-3xl text-muted">{{ card.what }} {{ card.who }}</p>
    </div>

    <component :is="components[name]" />
  </div>

  <!-- The name is from the address: rendered as text. -->
  <EmptyState
    v-else
    as="h1"
    icon="i-lucide-map-pin-off"
    :title="appTexts.notFound.title"
    :description="appTexts.notFound.description(route.params.app)"
  >
    <UButton to="/apps" :label="appTexts.notFound.back" icon="i-lucide-layout-grid" />
  </EmptyState>
</template>
