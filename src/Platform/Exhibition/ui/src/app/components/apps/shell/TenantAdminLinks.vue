<script setup lang="ts">
import { computed } from 'vue'
import type { StageScope, TenantView } from '@/api/app-schemas'
import { getAppConfig } from '@/boot/app-config'
import { adminLink } from '@/utils/admin-links'
import { shellTexts } from '@/utils/shell-texts'

/**
 * The tenant in the admin UI (spec 5.5): its annotation, and its configuration with the composition, which shows
 * where every value comes from. The links lead to the stage, the view that the application itself says it reads,
 * so they work for a visitor who is signed out here; the admin UI then asks for its own sign-in.
 */
const props = defineProps<{ tenant: TenantView; stage: StageScope }>()

const texts = shellTexts.admin

const links = computed(() => {
  const { adminUrl } = getAppConfig()
  const key = encodeURIComponent(props.tenant.key)

  return [
    { label: texts.annotation, icon: 'i-lucide-tag', to: adminLink(adminUrl, props.stage, `annotations/${key}`) },
    {
      label: texts.configuration,
      icon: 'i-lucide-layers',
      to: adminLink(adminUrl, props.stage, `configurations/${key}/effective?show=composition`),
    },
  ]
})
</script>

<template>
  <AppPanel :title="texts.heading" :description="texts.lead" icon="i-lucide-settings-2" data-test="tenant-admin-links">
    <ul class="space-y-1.5">
      <li v-for="link in links" :key="link.label">
        <!-- The name is the slot, not the label: a label is one line, and on a narrow phone this one needs two. -->
        <UButton
          :to="link.to"
          target="_blank"
          :icon="link.icon"
          trailing-icon="i-lucide-arrow-up-right"
          color="neutral"
          variant="link"
          class="px-0 text-left"
        >
          {{ link.label }}<span class="sr-only"> ({{ texts.newTab }})</span>
        </UButton>
      </li>
    </ul>
    <p class="mt-2 text-xs text-muted">{{ texts.note }}</p>
  </AppPanel>
</template>
