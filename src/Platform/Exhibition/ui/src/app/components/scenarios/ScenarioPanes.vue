<script setup lang="ts">
import { computed, onScopeDispose, ref, useId } from 'vue'
import { playerTexts } from './scenario-texts'

/**
 * The two parts of the player (spec 5.6): the script and the effect. On a wide screen they are two columns, each
 * under its heading. On a phone they are two tabs, and the tab of the effect shows how many values changed, so a
 * visitor who reads the script knows that something happened next door.
 *
 * Only one of the two layouts is in the page: a tab list without tabs, or two panels without a list, would be wrong
 * for a screen reader. Which one decides the same media query as Tailwind's `lg`.
 */
defineProps<{
  /** How many watched values show their change now. */
  changed: number
  /** The level of the headings of the two parts. */
  as: 'h2' | 'h3'
}>()

/** The open tab of a phone. Start opens the effect. */
const tab = defineModel<'script' | 'effect'>({ default: 'script' })

const texts = playerTexts.panes
const scriptId = useId()
const effectId = useId()

// Read at once, not after the mount: the first frame is already the right layout.
const query = typeof window.matchMedia === 'function' ? window.matchMedia('(min-width: 64rem)') : undefined
const wide = ref(query?.matches ?? true)
const onChange = (event: MediaQueryListEvent) => {
  wide.value = event.matches
}
query?.addEventListener('change', onChange)
onScopeDispose(() => query?.removeEventListener('change', onChange))

// Literal names: the icon bundle is built by scanning the source.
const items = computed(() => [
  { label: texts.script, value: 'script', slot: 'script' as const, icon: 'i-lucide-scroll-text' },
  { label: texts.effect, value: 'effect', slot: 'effect' as const, icon: 'i-lucide-sparkles' },
])

const { changed: changedLabel, changedUnit } = playerTexts.effect
</script>

<template>
  <div
    v-if="wide"
    class="grid items-start gap-x-6 gap-y-8 lg:grid-cols-12"
    data-test="scenario-panes"
    data-layout="columns"
  >
    <section :aria-labelledby="scriptId" class="min-w-0 space-y-4 lg:col-span-5" data-pane="script">
      <component :is="as" :id="scriptId" class="flex items-center gap-2 text-lg font-semibold text-highlighted">
        <UIcon name="i-lucide-scroll-text" class="size-5 shrink-0 text-muted" aria-hidden="true" />
        {{ texts.script }}
      </component>
      <slot name="script" />
    </section>

    <section :aria-labelledby="effectId" class="min-w-0 space-y-4 lg:col-span-7" data-pane="effect">
      <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
        <component :is="as" :id="effectId" class="flex items-center gap-2 text-lg font-semibold text-highlighted">
          <UIcon name="i-lucide-sparkles" class="size-5 shrink-0 text-muted" aria-hidden="true" />
          {{ texts.effect }}
        </component>
        <UBadge
          v-if="changed > 0"
          color="primary"
          variant="subtle"
          :label="changedLabel(changed)"
          data-test="changed-count"
        />
      </div>
      <slot name="effect" />
    </section>
  </div>

  <UTabs
    v-else
    v-model="tab"
    :items="items"
    class="w-full"
    :ui="{ content: 'pt-2' }"
    data-test="scenario-panes"
    data-layout="tabs"
  >
    <template #trailing="{ item }">
      <template v-if="item.value === 'effect' && changed > 0">
        <!-- A chip in the colors of the page: it shows on the accent of the open tab and on the closed one. -->
        <span
          class="rounded-full bg-default px-1.5 text-xs leading-5 font-semibold text-highlighted tabular-nums"
          data-test="changed-count"
          >{{ changed }}</span
        >
        <span class="sr-only">{{ changedUnit(changed) }}</span>
      </template>
    </template>

    <!-- The heading of each part stays in the outline of the page, for a screen reader; the tab shows its name. -->
    <template #script>
      <div class="space-y-4" data-pane="script">
        <component :is="as" class="sr-only">{{ texts.script }}</component>
        <slot name="script" />
      </div>
    </template>
    <template #effect>
      <div class="space-y-4" data-pane="effect">
        <component :is="as" class="sr-only">{{ texts.effect }}</component>
        <slot name="effect" />
      </div>
    </template>
  </UTabs>
</template>
