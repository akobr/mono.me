<script setup lang="ts">
import type { RouteLocationRaw } from 'vue-router'
import type { TenantView } from '@/api/app-schemas'
import type { AppName } from '@/utils/apps'
import { shellTexts } from '@/utils/shell-texts'
import { applicationName, companyName, departmentName, statusInfo } from '@/utils/tenants'

/**
 * The tenants of an application as links: each is an AppUsage, one Application in one Department. The choice lives
 * in `?tenant=` of the address, so a tenant can be linked to and the back button works. The Company shows as a
 * badge in its brand color; which tenant is open is said by `aria-current` and a check, not by color alone.
 */
defineProps<{
  app: AppName
  tenants: readonly TenantView[]
  /** The key of the tenant that is shown. */
  current: string | undefined
  /** The address of the page with a tenant. */
  location: (key: string) => RouteLocationRaw
}>()

const texts = shellTexts.switcher

/** Two letters of the Company for its badge: "AC" of Acme Corp, "GL" of Globex. */
const initials = (tenant: TenantView) =>
  companyName(tenant)
    .replaceAll(/[^A-Za-z]/g, '')
    .slice(0, 2)
    .toUpperCase()
</script>

<template>
  <nav :aria-label="texts.label" data-test="tenant-switcher">
    <ul class="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-4">
      <li v-for="tenant in tenants" :key="tenant.key" class="min-w-0">
        <RouterLink v-slot="{ href, navigate }" :to="location(tenant.key)" custom>
          <a
            :href="href"
            :aria-current="tenant.key === current ? 'true' : undefined"
            :data-tenant="tenant.key"
            class="flex h-full items-center gap-2.5 rounded-lg border p-2.5 text-left outline-offset-2 transition-colors focus-visible:outline-2 focus-visible:outline-primary"
            :class="
              tenant.key === current
                ? 'border-inverted bg-elevated ring-1 ring-inverted'
                : 'border-default hover:border-accented hover:bg-elevated/50'
            "
            @click="navigate"
          >
            <BrandFill
              as="span"
              :color="tenant.settings?.branding.primaryColor"
              class="flex size-8 shrink-0 items-center justify-center rounded-md text-xs font-bold"
              aria-hidden="true"
            >
              {{ initials(tenant) }}
            </BrandFill>
            <span class="min-w-0 flex-1">
              <span class="block truncate text-sm font-medium text-highlighted">{{ departmentName(tenant) }}</span>
              <span class="block truncate text-xs text-muted">
                {{ companyName(tenant) }} · {{ applicationName(tenant, app) }}
              </span>
            </span>
            <template v-if="tenant.status !== 'Active'">
              <UIcon :name="statusInfo[tenant.status].icon" class="size-4 shrink-0 text-warning" aria-hidden="true" />
              <span class="sr-only">({{ statusInfo[tenant.status].label }})</span>
            </template>
            <UIcon
              v-if="tenant.key === current"
              name="i-lucide-check"
              class="size-4 shrink-0 text-highlighted"
              aria-hidden="true"
            />
          </a>
        </RouterLink>
      </li>
    </ul>
  </nav>
</template>
