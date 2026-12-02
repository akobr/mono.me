<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { usePreferredReducedMotion } from '@vueuse/core'
import { useTick } from '@/composables/useTick'
import { useActivityStore } from '@/stores/activity'
import type { ValueMarks } from '@/utils/changes'
import { countdownParts, parseTime } from './social-logic'
import type { SocialSettings } from './social-schemas'
import { socialTexts } from './social-texts'

/**
 * The countdown widget of a channel: `countdown.title`, the time left to `countdown.endsAt`, and
 * `countdown.message`. The time is counted against the application's clock (`now`), never the visitor's own. The
 * platform sets the end seven days ahead at every read, so the clock starts over with each one: it is always seven
 * days to go, which is the joke of the data set.
 *
 * The clock is a `timer`: it ticks every second and no screen reader announces it. It is the one thing on the page
 * that moves by itself for longer than a moment, so it has two still forms: it stands while the visitor paused the
 * updates, and under prefers-reduced-motion it shows no seconds, so it changes once a minute.
 */
const props = defineProps<{
  /** The Company whose workspace this is, as the band names it. */
  company: string
  settings: SocialSettings
  marks: ValueMarks
  /** The application's time in milliseconds (`page.feed.serverNow`); undefined before its first answer. */
  now: () => number | undefined
}>()

const texts = socialTexts.countdown
const tick = useTick()
const activity = useActivityStore()
const motion = usePreferredReducedMotion()

const countdown = computed(() => props.settings.countdown)
const endsAt = computed(() => parseTime(countdown.value?.endsAt))

/** The visitor paused the updates, or the exhibition did after three quiet minutes: the clock stands too. */
const standing = computed(() => activity.paused)
const still = computed(() => motion.value === 'reduce')

// The time on the clock. Read with every tick, as the application's clock is no ref, and kept while it stands.
const shown = ref(props.now())
watch(
  [tick, standing],
  () => {
    if (!standing.value) {
      shown.value = props.now()
    }
  },
  { immediate: true },
)

const left = computed(() =>
  endsAt.value === undefined || shown.value === undefined ? undefined : countdownParts(endsAt.value, shown.value),
)

const two = (value: number) => String(value).padStart(2, '0')

const boxes = computed(() =>
  left.value === undefined
    ? []
    : [
        { name: 'days', value: String(left.value.days), unit: texts.days(left.value.days) },
        { name: 'hours', value: two(left.value.hours), unit: texts.hours(left.value.hours) },
        { name: 'minutes', value: two(left.value.minutes), unit: texts.minutes },
        // No seconds for a visitor who asked for less motion: the clock then moves once a minute.
        ...(still.value ? [] : [{ name: 'seconds', value: two(left.value.seconds), unit: texts.seconds }]),
      ],
)
</script>

<template>
  <AppPanel
    :title="texts.heading"
    icon="i-lucide-timer"
    :description="texts.lead(company)"
    data-test="social-countdown"
  >
    <template v-if="countdown">
      <!-- The widget itself, in the color of the Company that pins it. The fill only: the text on it is black or
           white, and the mark of a changed title stands under it, on the panel. -->
      <BrandFill
        v-slot="{ chipStyle, neutral }"
        :color="settings.branding.primaryColor"
        class="flex flex-col gap-3 rounded-lg p-4 sm:flex-row sm:items-center sm:justify-between sm:gap-4"
        data-test="countdown-widget"
      >
        <div class="min-w-0">
          <p class="text-xs font-semibold uppercase tracking-wide">{{ texts.to }}</p>
          <h4
            :key="countdown.title"
            class="countdown-title text-xl font-semibold leading-snug wrap-anywhere"
            data-test="countdown-title"
          >
            {{ countdown.title ?? texts.untitled }}
          </h4>
        </div>

        <div
          v-if="boxes.length > 0"
          role="timer"
          :aria-label="texts.clock"
          class="grid shrink-0 gap-1.5 sm:gap-2"
          :class="still ? 'grid-cols-3' : 'grid-cols-4'"
          :data-standing="standing ? 'true' : undefined"
          data-test="countdown-clock"
        >
          <div
            v-for="box in boxes"
            :key="box.name"
            class="min-w-14 rounded-md px-1.5 py-1.5 text-center"
            :class="neutral ? 'bg-inverted text-inverted' : undefined"
            :style="chipStyle"
            :data-part="box.name"
          >
            <span class="block font-mono text-2xl font-semibold leading-7 tabular-nums">{{ box.value }}</span>
            <span class="block text-xs">{{ box.unit }}</span>
          </div>
        </div>
        <p v-else class="text-sm" data-test="countdown-no-end">{{ texts.noEnd }}</p>
      </BrandFill>
      <p class="mt-1.5 flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <SocialSetting path="countdown.title" :marks="marks" />
        <span
          v-if="standing && boxes.length > 0"
          class="inline-flex items-center gap-1 text-xs text-muted"
          data-test="countdown-standing"
        >
          <UIcon name="i-lucide-pause" class="size-3.5 shrink-0 self-center" aria-hidden="true" />
          {{ texts.standing }}
        </span>
      </p>

      <p v-if="left?.over" class="mt-3 text-sm font-medium text-highlighted" data-test="countdown-over">
        {{ texts.over }}
      </p>
      <p v-if="countdown.message" class="mt-3 text-sm text-default wrap-anywhere" data-test="countdown-message">
        {{ countdown.message }}
      </p>
      <p class="mt-1 flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <SocialSetting path="countdown.message" :marks="marks" />
        <SocialSetting path="countdown.endsAt" :marks="marks" />
      </p>
      <p class="mt-1 text-xs text-muted">{{ texts.endsAt }}</p>
    </template>

    <p v-else class="text-sm text-muted" data-test="countdown-none">{{ texts.none }}</p>
  </AppPanel>
</template>

<style scoped>
/* A title that changed steps into place: a scenario moved the takeover. Only its position moves, never its color,
   so the text keeps its contrast on the fill all the way. Reduced motion ends it at once (main.css). */
@keyframes countdown-title-in {
  from {
    transform: translateY(0.375rem);
  }
}

.countdown-title {
  animation: countdown-title-in 0.3s ease-out 1;
}
</style>
