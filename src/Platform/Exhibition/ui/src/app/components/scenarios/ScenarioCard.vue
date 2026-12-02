<script setup lang="ts">
import { computed } from 'vue'
import type { Scenario } from '@/api/director-schemas'
import { appCards } from '@/utils/apps'
import { appsOf } from './player'
import { catalogTexts } from './scenario-texts'

/**
 * A scenario of the catalog as a card: its level, title and teaser, what it changes in words, the applications it
 * touches, whether it can be played, and whether it is on stage right now. The whole card leads to the scenario's
 * page; its one link is the title, so a keyboard and a screen reader meet each scenario once.
 *
 * `compact` is the small card of the wizard's last step: the level and the title.
 */
const props = withDefaults(
  defineProps<{
    scenario: Scenario
    /** A run of this scenario is on stage. */
    onStage?: boolean
    compact?: boolean
    /** The scenario that the player beside the catalog plays (the wizard's). */
    current?: boolean
    /** The level of the card's heading. */
    as?: 'h2' | 'h3' | 'h4'
  }>(),
  { onStage: false, compact: false, current: false, as: 'h2' },
)

const texts = catalogTexts
const apps = computed(() => appsOf(props.scenario).map((app) => appCards[app]))
const to = computed(() => `/scenarios/${encodeURIComponent(props.scenario.id)}`)
</script>

<template>
  <article
    class="group relative flex h-full flex-col rounded-xl border bg-default transition-colors focus-within:ring-2 focus-within:ring-primary hover:border-accented"
    :class="[compact ? 'gap-1.5 p-3' : 'gap-3 p-4 sm:p-5', current || onStage ? 'border-primary' : 'border-default']"
    data-test="scenario-card"
    :data-scenario="scenario.id"
    :data-available="scenario.available"
    :data-on-stage="onStage"
    :aria-current="current ? 'true' : undefined"
  >
    <div class="flex flex-wrap items-center justify-between gap-2">
      <ScenarioLevel :level="scenario.level" size="sm" />
      <UBadge
        v-if="onStage"
        color="primary"
        variant="solid"
        icon="i-lucide-radio"
        :label="texts.card.onStage"
        size="sm"
        data-test="on-stage"
      />
      <UBadge
        v-else-if="!scenario.available"
        color="warning"
        variant="subtle"
        icon="i-lucide-moon"
        :label="texts.card.resting"
        size="sm"
        data-test="resting"
      />
    </div>

    <div class="space-y-1">
      <component :is="as" class="font-semibold text-highlighted" :class="compact ? 'text-sm leading-5' : 'text-base'">
        <!-- The link covers the card. The ring of the focus is the card's own. -->
        <RouterLink :to="to" class="outline-none after:absolute after:inset-0 after:rounded-xl">
          {{ scenario.title }}
        </RouterLink>
      </component>
      <p v-if="!compact" class="text-sm text-toned">{{ scenario.teaser }}</p>
      <p v-else-if="current" class="text-xs text-muted" data-test="plays-here">{{ texts.compact.here }}</p>
    </div>

    <template v-if="!compact">
      <p class="text-sm text-muted">{{ scenario.summary }}</p>

      <p v-if="!scenario.available && scenario.unavailable" class="text-sm text-default" data-test="unavailable">
        {{ scenario.unavailable }}
      </p>

      <div class="mt-auto flex items-end justify-between gap-3 pt-1">
        <p class="flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-muted" data-test="touches">
          <span class="font-medium text-toned">{{ texts.card.touches }}</span>
          <span v-for="app in apps" :key="app.name" class="inline-flex items-center gap-1" :data-app="app.name">
            <UIcon :name="app.icon" class="size-3.5 shrink-0" aria-hidden="true" />
            {{ app.title }}
          </span>
        </p>
        <!-- The card is the link; the arrow only says so. -->
        <UIcon
          name="i-lucide-arrow-right"
          class="size-4 shrink-0 text-muted transition-transform group-hover:translate-x-0.5"
          aria-hidden="true"
        />
      </div>
    </template>
  </article>
</template>
