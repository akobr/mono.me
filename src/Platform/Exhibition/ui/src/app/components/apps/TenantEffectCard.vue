<script setup lang="ts">
import { computed } from 'vue'
import type { TenantView } from '@/api/app-schemas'
import type { ScenarioEffect } from '@/api/director-schemas'
import { appCards, appPath, type AppName } from '@/utils/apps'
import { valueAt } from '@/utils/changes'
import { effectPaths, effectState, type EffectMark, type EffectMarkState, type EffectPath } from '@/utils/effects'
import { effectTexts } from '@/utils/shell-texts'
import { applicationName } from '@/utils/tenants'
import { formatAgo, formatValue } from '@/utils/values'

/**
 * A tenant in the compact form of its application's page, for an effect of a scenario's step (spec 5.6): the band in
 * the Company's brand color, the tenant's title, and every path the effect watches with its value now. A value that
 * equals the expected one is marked, with the baseline beside it as the old value. The mark says where the tenant
 * stands: waiting, noticed, late (with how the application last read the platform), going back, back at the
 * baseline, or untouched.
 *
 * It is drawn from what it is given and keeps nothing: the tenant's current view decides, not what was seen before.
 * So a visitor who reloads, arrives during the hold or watches another visitor's run sees the same card.
 *
 *   <TenantEffectCard app="crm" :tenant-key="key" :effect="effect" :tenant="tenant" :mark="mark" />
 *
 * `useScenarioEffects` makes the cards of a whole scenario, each with these props.
 */
const props = withDefaults(
  defineProps<{
    app: AppName
    tenantKey: string
    effect: Pick<ScenarioEffect, 'baseline' | 'expect' | 'unchanged'>
    /** The tenant as its application shows it now; undefined before the application answered, or without such a one. */
    tenant: TenantView | undefined
    /** `effectMark(...)` of the player. Without it: untouched for a tenant of `effect.unchanged`, idle otherwise. */
    mark?: EffectMark
    /** False while the application has not answered GET /api/tenants yet: the card then says so. */
    answered?: boolean
    /** The application's time now in milliseconds (`feed.serverNow()`), for "read 12 s ago" of a late effect. */
    now?: number
    /** The level of the card's heading. */
    as?: 'h3' | 'h4'
  }>(),
  { mark: undefined, answered: true, now: undefined, as: 'h3' },
)

const texts = effectTexts
const name = computed(() => appCards[props.app].title)
const application = computed(() => (props.tenant ? applicationName(props.tenant, props.app) : name.value))
const untouched = computed(() => props.effect.unchanged.includes(props.tenantKey))
const evaluation = computed(() => effectState(props.effect, props.tenant))

const state = computed<EffectMarkState>(() => (untouched.value ? 'untouched' : (props.mark?.state ?? 'idle')))

type Row = Pick<EffectPath, 'path' | 'current'> &
  Partial<Pick<EffectPath, 'baseline' | 'expect'>> & { is: EffectPath['is'] | 'untouched' }

const rows = computed<Row[]>(() =>
  // A tenant that is left alone has no baseline here: the effect's values are those of the tenants it changes.
  untouched.value
    ? effectPaths(props.effect).map((path) => ({ path, current: valueAt(props.tenant, path), is: 'untouched' }))
    : evaluation.value.paths,
)

// Literal names: the icon bundle is built by scanning the source.
const looks: Record<EffectMarkState, { icon: string; color: 'neutral' | 'success' | 'warning' | 'info'; spin?: true }> =
  {
    idle: { icon: 'i-lucide-circle-dashed', color: 'neutral' },
    waiting: { icon: 'i-lucide-loader-circle', color: 'info', spin: true },
    noticed: { icon: 'i-lucide-circle-check', color: 'success' },
    late: { icon: 'i-lucide-hourglass', color: 'warning' },
    restoring: { icon: 'i-lucide-undo-2', color: 'info' },
    restored: { icon: 'i-lucide-rotate-ccw', color: 'neutral' },
    untouched: { icon: 'i-lucide-shield', color: 'neutral' },
  }

const label = computed(() => {
  switch (state.value) {
    case 'idle':
      // Nothing plays: the card says where the tenant stands by itself.
      return texts.idle[evaluation.value.state]
    case 'waiting':
      return texts.mark.waiting(application.value)
    case 'noticed':
      return props.mark?.seconds === undefined ? texts.mark.noticed : texts.mark.noticedAfter(props.mark.seconds)
    case 'late':
      return texts.mark.late(application.value)
    case 'restoring':
      return texts.mark.restoring
    case 'restored':
      return texts.mark.restored
    case 'untouched':
      return texts.mark.untouched
  }
  return ''
})

/** How the application last read the platform, for an effect that is late: the reason is usually there. */
const readState = computed(() => {
  const read = props.tenant?.read
  if (!read || read.readAt === null) {
    return texts.read.never
  }
  if (read.stale) {
    return texts.read.stale
  }
  return props.now === undefined ? undefined : texts.read.at(formatAgo(props.now - Date.parse(read.readAt)))
})

/** Why there is nothing to show, when there is nothing. */
const absent = computed(() => {
  if (!props.answered) {
    return texts.noAnswer(name.value)
  }
  if (!props.tenant) {
    return texts.missing(name.value)
  }
  return props.tenant.settings ? undefined : texts.unread(application.value)
})
</script>

<template>
  <article
    class="flex h-full flex-col overflow-hidden rounded-xl border border-default bg-default"
    data-test="tenant-effect"
    :data-app="app"
    :data-tenant="tenantKey"
    :data-mark="state"
  >
    <TenantBand v-if="tenant" :app="app" :tenant="tenant" :as="as" compact />
    <BrandFill v-else class="px-4 py-3">
      <component :is="as" class="break-all font-mono text-sm font-bold" data-test="tenant-title">{{
        tenantKey
      }}</component>
    </BrandFill>

    <div class="flex flex-1 flex-col gap-3 p-4">
      <p v-if="!absent" data-test="effect-mark">
        <UBadge
          :color="looks[state].color"
          variant="subtle"
          :icon="looks[state].icon"
          :label="label"
          :ui="{ base: 'whitespace-normal text-left', leadingIcon: looks[state].spin ? 'animate-spin' : '' }"
        />
      </p>

      <p v-if="absent" class="text-sm text-muted" data-test="effect-absent">{{ absent }}</p>

      <dl v-else class="space-y-1" :aria-label="texts.values">
        <div
          v-for="row in rows"
          :key="row.path"
          class="-mx-2 rounded-md px-2 py-1"
          :class="row.is === 'expect' ? 'bg-primary/10 ring-1 ring-primary/40' : undefined"
          :data-path="row.path"
          :data-is="row.is"
        >
          <dt><ValuePath :path="row.path" /></dt>
          <dd class="min-w-0 text-sm leading-5 wrap-anywhere">
            <span class="font-medium text-highlighted" data-test="value">{{ formatValue(row.current) }}</span>
            <span
              v-if="row.is === 'expect'"
              class="ms-1.5 inline-flex items-center gap-1 align-baseline text-xs font-medium text-toned"
              data-test="was"
            >
              <UIcon name="i-lucide-sparkles" class="size-3.5 shrink-0 text-primary" aria-hidden="true" />
              {{ texts.changed }}, {{ texts.was(formatValue(row.baseline)) }}
            </span>
            <span
              v-else-if="row.is === 'baseline' && (state === 'waiting' || state === 'late')"
              class="ms-1.5 text-xs text-muted"
            >
              {{ texts.expecting(formatValue(row.expect)) }}
            </span>
            <span v-else-if="row.is === 'neither'" class="ms-1.5 text-xs text-muted">
              {{ texts.baseline(formatValue(row.baseline)) }}
            </span>
          </dd>
        </div>
      </dl>

      <p v-if="state === 'late' && !absent && readState" class="text-xs text-muted" data-test="effect-read">
        {{ readState }}
      </p>

      <div class="mt-auto">
        <UButton
          :to="{ path: appPath(app), query: { tenant: tenantKey } }"
          :label="texts.open(application)"
          trailing-icon="i-lucide-arrow-right"
          color="neutral"
          variant="link"
          size="sm"
          class="px-0"
        />
      </div>
    </div>
  </article>
</template>
