<script setup lang="ts" generic="TSettings, TState, TChoices">
import { computed } from 'vue'
import type { TenantStatus, TenantView, TypedTenant } from '@/api/app-schemas'
import type { AppPage } from '@/composables/useAppPage'
import { useTick } from '@/composables/useTick'
import { shellTexts } from '@/utils/shell-texts'
import { applicationName, statusInfo } from '@/utils/tenants'
import { formatAgo } from '@/utils/values'

/**
 * The frame of an application's page (spec 5.5), the one component each of the four wraps itself in:
 *
 *   const page = useAppPage('crm', { settings: crmSettingsSchema, state: crmStateSchema })
 *   <AppShell :page="page">
 *     <template #default="{ settings, state, active }"> ...the application itself... </template>
 *   </AppShell>
 *
 * It draws everything the applications share: the tenant switcher (`?tenant=`), the band in the Company's brand
 * color, the tenant's status, the time since the last read with Pause updates, the states of an application that
 * wakes up, cannot be reached or answers nothing new, and beside the application "What the platform says", "The
 * configuration as read" and the links to the admin UI. The default slot is the application itself; it is drawn
 * only for a tenant with settings that fit the page's schemas.
 */
const props = defineProps<{ page: AppPage<TSettings, TState, TChoices> }>()

defineSlots<{
  /**
   * The application itself. `active` is false for a tenant that is disabled, scheduled or expired: show what there
   * is to see, and leave the actions out; the shell says why above.
   */
  default(props: {
    tenant: TypedTenant<TSettings, TState>
    settings: TSettings
    state: TState
    active: boolean
  }): unknown
  /** In place of the shell's sentence about a tenant that is not Active. */
  inactive?(props: { tenant: TenantView; status: TenantStatus }): unknown
  /** More panels of the page, under the shell's own beside the application. */
  aside?(props: { tenant: TenantView }): unknown
}>()

const tick = useTick()
const texts = shellTexts

const feed = computed(() => props.page.feed)
const view = computed(() => props.page.view.value)
const typed = computed(() => props.page.tenant.value)
const application = computed(() => (view.value ? applicationName(view.value, props.page.app) : props.page.card.title))

/** How old the answer on the page is, for a poll that failed. */
const answerAgo = computed(() => {
  void tick.value
  const now = feed.value.serverNow()
  const answered = feed.value.answer.value?.now
  return now === undefined || answered === undefined ? undefined : formatAgo(now - Date.parse(answered))
})

const restarted = computed(() => view.value !== undefined && feed.value.restarted.value.includes(view.value.key))
</script>

<template>
  <div class="space-y-4" data-test="app-shell" :data-app="page.app">
    <AppShellState v-if="!view || feed.phase.value === 'unreachable'" :feed="feed" :name="page.card.title" />

    <template v-else>
      <TenantSwitcher
        :app="page.app"
        :tenants="feed.tenants.value"
        :current="page.tenantKey.value"
        :location="page.tenantLocation"
      />

      <UAlert
        v-if="page.unknownTenant.value !== undefined"
        color="warning"
        variant="subtle"
        icon="i-lucide-map-pin-off"
        :title="texts.switcher.unknown(page.unknownTenant.value)"
        :actions="[
          { label: texts.switcher.dismiss, color: 'neutral', variant: 'outline', onClick: () => page.select() },
        ]"
        data-test="unknown-tenant"
      />

      <TenantBand :app="page.app" :tenant="view" />
      <TenantUpdates :feed="feed" :tenant="view" />

      <!-- The application is asked again after a pause; what is shown meanwhile is its last answer. -->
      <UAlert
        v-if="feed.slow.value"
        role="status"
        color="neutral"
        variant="subtle"
        icon="i-lucide-alarm-clock"
        :title="texts.waking.again(page.card.title)"
        data-test="waking-again"
      />
      <UAlert
        v-else-if="feed.failure.value && feed.waitSeconds.value === undefined"
        color="warning"
        variant="subtle"
        icon="i-lucide-cloud-off"
        :title="texts.outdated.title"
        :description="`${feed.failure.value.detail} ${answerAgo ? texts.outdated.text(answerAgo) : ''}`"
        data-test="outdated"
      />
      <UAlert
        v-if="view.read.stale && view.settings"
        color="warning"
        variant="subtle"
        icon="i-lucide-history"
        :title="texts.stale.title"
        :description="`${view.read.error?.message ?? ''} ${texts.stale.text}`"
        data-test="stale"
      />
      <UAlert
        v-if="restarted"
        color="info"
        variant="subtle"
        icon="i-lucide-rotate-ccw"
        :title="texts.restarted.title"
        :description="texts.restarted.text(application)"
        :actions="[
          {
            label: texts.switcher.dismiss,
            color: 'neutral',
            variant: 'outline',
            onClick: () => feed.dismissRestarted(view!.key),
          },
        ]"
        data-test="session-restarted"
      />

      <div class="grid items-start gap-4 lg:grid-cols-3 lg:gap-6">
        <div class="min-w-0 space-y-4 lg:col-span-2" data-test="app-main">
          <!-- A tenant that is not Active shows its status in place of the actions. -->
          <UAlert
            v-if="view.status !== 'Active'"
            color="warning"
            variant="subtle"
            :icon="statusInfo[view.status].icon"
            :title="texts.inactive.title(view.status)"
            data-test="tenant-inactive"
          >
            <template #description>
              <slot name="inactive" :tenant="view" :status="view.status">
                {{ statusInfo[view.status].sentence(application) }}
              </slot>
            </template>
          </UAlert>

          <UAlert
            v-if="page.mismatch.value !== undefined"
            color="error"
            variant="subtle"
            icon="i-lucide-triangle-alert"
            :title="texts.mismatch.title"
            :description="`${texts.mismatch.text} (${page.mismatch.value})`"
            data-test="mismatch"
          />
          <UAlert
            v-else-if="!typed || typed.settings === undefined"
            color="warning"
            variant="subtle"
            icon="i-lucide-cloud-off"
            :title="texts.unread.title(application)"
            :description="`${view.read.error?.message ?? ''} ${texts.unread.text}`"
            data-test="unread"
          />
          <slot
            v-else
            :tenant="typed"
            :settings="typed.settings"
            :state="typed.state"
            :active="view.status === 'Active'"
          />
        </div>

        <aside class="min-w-0 space-y-4" :aria-label="texts.aside">
          <TenantSettings :app="page.app" :tenant="view" :marks="page.marks.value" />
          <TenantConfiguration v-if="view.settings" :feed="feed" :tenant="view" />
          <TenantAdminLinks v-if="feed.info.value" :tenant="view" :stage="feed.info.value.stage" />
          <slot name="aside" :tenant="view" />
          <SolutionAbout v-if="feed.info.value" :info="feed.info.value" />
        </aside>
      </div>
    </template>
  </div>
</template>
