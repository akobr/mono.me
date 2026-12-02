<script setup lang="ts">
import { computed } from 'vue'
import type { TenantView } from '@/api/app-schemas'
import type { AppName } from '@/utils/apps'
import { shellTexts } from '@/utils/shell-texts'
import { applicationName, companyName, departmentName, statusInfo, tenantTitle } from '@/utils/tenants'

/**
 * The band of a tenant in the brand color of its Company: who it is (the tenant's title, the Company, the
 * Department, the Application with its version) and its status. The color is a fill; every text on it is black or
 * white at full strength, and the status chip turns the two around, so the band reads on any brand. A change of the
 * color (the scenario `rebrand-acme`) is there at once: a fade would pass through colors that carry neither text.
 *
 * `compact` is the band of a card: smaller, without the tagline. `as` is the level of its heading.
 */
const props = withDefaults(
  defineProps<{ app: AppName; tenant: TenantView; compact?: boolean; as?: 'h2' | 'h3' | 'h4' }>(),
  { compact: false, as: 'h2' },
)

const application = computed(() => applicationName(props.tenant, props.app))
const version = computed(() => props.tenant.settings?.application.version)
const tagline = computed(() => props.tenant.settings?.branding.tagline)
const status = computed(() => statusInfo[props.tenant.status])
</script>

<template>
  <BrandFill
    v-slot="{ chipStyle, neutral }"
    :color="tenant.settings?.branding.primaryColor"
    :class="compact ? 'space-y-1 px-4 py-3' : 'space-y-1.5 rounded-xl px-4 py-4 sm:px-6 sm:py-5'"
    data-test="tenant-band"
  >
    <!-- The Company and the Department, with the status at the end of the line. -->
    <div class="flex items-start justify-between gap-3">
      <p class="min-w-0 pt-1 font-semibold uppercase tracking-wide" :class="compact ? 'text-[0.6875rem]' : 'text-xs'">
        {{ companyName(tenant) }} · {{ departmentName(tenant) }}
      </p>
      <span
        class="inline-flex shrink-0 items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-semibold"
        :class="neutral ? 'bg-inverted text-inverted' : undefined"
        :style="chipStyle"
        data-test="tenant-status"
      >
        <UIcon :name="status.icon" class="size-3.5" aria-hidden="true" />
        {{ status.label }}
      </span>
    </div>
    <component
      :is="as"
      class="font-bold leading-tight"
      :class="compact ? 'text-base' : 'text-xl sm:text-2xl'"
      data-test="tenant-title"
    >
      {{ tenantTitle(tenant) }}
    </component>
    <p :class="compact ? 'text-xs' : 'text-sm'">
      <span class="font-semibold">{{ application }}</span>
      <template v-if="version">, {{ shellTexts.band.version(version) }}</template>
      <template v-if="tagline && !compact"> · {{ tagline }}</template>
    </p>
  </BrandFill>
</template>
