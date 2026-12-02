<script setup lang="ts">
import { computed, ref } from 'vue'
import type { ActResult } from '@/composables/useAppPage'
import type { ValueMarks } from '@/utils/changes'
import { gifGate, gifLabel, type GifGate } from './social-logic'
import { socialActions, type GifResult, type SocialSettings, type SocialState } from './social-schemas'
import { gifStanding, socialTexts } from './social-texts'

/**
 * The GIFs of a channel: the workspace's favorites as drawn stickers, each a button, and the channel's quota of the
 * day with what the visitor has used of it. The quota is the channel's own (`gifs.quotaPerDay` comes from the
 * AppUsage), so one channel can be frozen while the other posts on: the scenario gif-freeze.
 *
 * The page refuses nothing itself. With the quota at zero or used up the stickers stay buttons, and the refusal a
 * visitor reads is the application's own answer.
 */
const props = defineProps<{
  settings: SocialSettings
  state: SocialState
  /** False for a tenant that is not Active: the stickers show, and none is a button. */
  active: boolean
  marks: ValueMarks
  /** The action of the page that is on its way. */
  acting: string | undefined
  /** What the last GIF came to. */
  result: ActResult<GifResult, SocialState> | undefined
}>()

const emit = defineEmits<{ post: [gif: string] }>()

const texts = socialTexts.gifs

// Literal names: the icon bundle is built by scanning the source.
const looks: Record<GifGate['kind'], { icon: string; color: 'success' | 'warning' | 'info' | 'neutral' }> = {
  open: { icon: 'i-lucide-circle-check', color: 'success' },
  unlimited: { icon: 'i-lucide-infinity', color: 'success' },
  reached: { icon: 'i-lucide-hand', color: 'warning' },
  frozen: { icon: 'i-lucide-snowflake', color: 'info' },
  off: { icon: 'i-lucide-power-off', color: 'neutral' },
}

/** A quota up to this many is drawn as one pip per GIF; a larger one as a bar. */
const mostPips = 20

const application = computed(() => props.settings.application.name ?? 'ScorpioSlack')
const gifs = computed(() => props.settings.gifs)
const favourites = computed(() => gifs.value?.favourites ?? [])
const gate = computed(() => gifGate(gifs.value, props.state.gifsToday))
const quota = computed(() => gifs.value?.quotaPerDay)

const standing = computed(() => {
  // A frozen channel has no quota to count against: it says so in words, not as "2 of 0 today".
  if (gate.value.kind === 'frozen') {
    return texts.frozenToday
  }
  return quota.value === undefined ? texts.noQuota(gate.value.posted) : texts.today(gate.value.posted, quota.value)
})

const pips = computed(() =>
  quota.value !== undefined && quota.value > 0 && quota.value <= mostPips
    ? Array.from({ length: quota.value }, (_, index) => index < gate.value.posted)
    : [],
)

/** The used share of a quota that is too large for pips, in percent. */
const used = computed(() =>
  quota.value !== undefined && quota.value > mostPips
    ? Math.min(100, Math.round((gate.value.posted / quota.value) * 100))
    : undefined,
)

/** The word of the panel: where the configuration leaves the GIFs, or that the tenant takes nothing at all. */
const badge = computed(() =>
  props.active
    ? { label: texts.states[gate.value.kind], ...looks[gate.value.kind] }
    : { label: socialTexts.onHold, icon: 'i-lucide-ban', color: 'neutral' as const },
)

/** What the application will say to the next GIF, where it will say no. */
const hint = computed(() => {
  switch (gate.value.kind) {
    case 'frozen':
      return texts.frozen(gate.value.quota, application.value)
    case 'reached':
      return texts.reached(application.value)
    case 'off':
      return texts.off(application.value)
    default:
      return undefined
  }
})

// Which sticker was pressed, for its spinner: `acting` only says that a GIF is on its way.
const pressed = ref<string>()

function post(gif: string): void {
  // A held button keeps the keyboard's focus, which a disabled one would lose; so it is this that ignores the press.
  if (props.acting !== undefined) {
    return
  }
  pressed.value = gif
  emit('post', gif)
}

const done = computed(() => (props.result?.kind === 'done' ? props.result.result : undefined))

/** Where the application says the visitor stands after the last GIF. */
const answer = computed(() => (done.value === undefined ? undefined : gifStanding(done.value)))
</script>

<template>
  <AppPanel
    :title="texts.heading"
    icon="i-lucide-sticker"
    :description="texts.lead"
    data-test="social-gifs"
    :data-gate="gate.kind"
  >
    <template #actions>
      <UBadge :label="badge.label" :icon="badge.icon" :color="badge.color" variant="subtle" data-test="gif-gate" />
    </template>

    <!-- The quota of the day: the channel's own number, and what this visitor used of it. -->
    <div class="rounded-lg bg-elevated/60 p-3 ring-1 ring-default" data-test="gif-quota">
      <p class="flex flex-wrap items-baseline gap-x-2 gap-y-0.5">
        <span class="text-lg font-semibold leading-6 tabular-nums text-highlighted" data-test="gif-standing">{{
          standing
        }}</span>
        <span v-if="gate.kind === 'open'" class="text-sm text-muted" data-test="gif-left">{{
          texts.left(gate.left)
        }}</span>
        <span
          v-else-if="gate.kind === 'frozen' && gate.posted > 0"
          class="text-sm text-muted"
          data-test="gif-before-freeze"
          >{{ texts.beforeFreeze(gate.posted) }}</span
        >
      </p>
      <div v-if="pips.length > 0" class="mt-2 flex flex-wrap gap-1" aria-hidden="true" data-test="gif-pips">
        <span
          v-for="(spent, index) in pips"
          :key="index"
          class="h-2.5 w-5 rounded-full ring-1 ring-inset"
          :class="spent ? 'bg-inverted ring-inverted' : 'bg-default ring-accented'"
          :data-spent="spent ? 'true' : undefined"
        />
      </div>
      <div
        v-else-if="used !== undefined"
        class="mt-2 h-2.5 overflow-hidden rounded-full bg-default ring-1 ring-inset ring-accented"
        aria-hidden="true"
        data-test="gif-bar"
      >
        <div class="h-full rounded-full bg-inverted" :style="{ width: `${used}%` }" />
      </div>
      <p class="mt-1.5">
        <SocialSetting path="gifs.quotaPerDay" :marks="marks">{{ quota ?? socialTexts.notSet }}</SocialSetting>
      </p>
    </div>

    <p v-if="hint" class="mt-3 flex items-start gap-2 text-sm text-toned" data-test="gif-hint">
      <UIcon :name="looks[gate.kind].icon" class="mt-0.5 size-4 shrink-0" aria-hidden="true" />
      {{ hint }}
    </p>

    <h4 class="mt-4 text-sm font-semibold text-highlighted">{{ texts.favorites }}</h4>
    <p v-if="!active" class="mt-1 text-sm text-muted" data-test="gifs-closed">{{ socialTexts.closed(application) }}</p>
    <p v-if="favourites.length === 0" class="mt-1.5 text-sm text-muted" data-test="gifs-none">{{ texts.none }}</p>
    <ul v-else class="mt-2 grid grid-cols-3 gap-2 sm:flex sm:flex-wrap">
      <li v-for="gif in favourites" :key="gif" class="min-w-0 sm:w-32">
        <component
          :is="active ? 'button' : 'div'"
          :type="active ? 'button' : undefined"
          class="group relative flex h-full w-full flex-col items-center gap-1.5 rounded-lg px-1.5 py-2.5 text-center"
          :class="
            active
              ? 'bg-default ring-1 ring-accented transition-colors hover:bg-elevated focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary aria-disabled:cursor-progress'
              : 'border border-dashed border-accented'
          "
          :aria-disabled="active && acting !== undefined ? 'true' : undefined"
          :aria-busy="active && acting === socialActions.gifs && pressed === gif ? 'true' : undefined"
          :data-gif="gif"
          @click="active ? post(gif) : undefined"
        >
          <SocialSticker
            :gif="gif"
            :frozen="gate.kind === 'frozen'"
            class="size-16 sm:size-20"
            :class="[gate.kind === 'off' ? 'opacity-70 grayscale' : undefined, active ? 'sticker-hover' : undefined]"
          />
          <span class="text-xs font-medium leading-4 text-default wrap-anywhere">
            <span v-if="active" class="sr-only">{{ `${texts.post} ` }}</span
            >{{ gifLabel(gif) }}
          </span>
          <span
            v-if="gate.kind === 'frozen'"
            class="inline-flex items-center gap-1 text-xs text-toned"
            data-test="gif-frozen"
          >
            <UIcon name="i-lucide-snowflake" class="size-3.5 shrink-0" aria-hidden="true" />
            {{ texts.frozenMark }}
          </span>
          <UIcon
            v-if="active && acting === socialActions.gifs && pressed === gif"
            name="i-lucide-loader-circle"
            class="absolute end-1.5 top-1.5 size-4 animate-spin text-muted"
            aria-hidden="true"
          />
        </component>
      </li>
    </ul>

    <p class="mt-2 flex flex-wrap items-baseline gap-x-3 gap-y-1">
      <SocialSetting path="gifs.favourites" :marks="marks" />
      <SocialSetting path="gifs.enabled" :marks="marks">{{ gifs?.enabled ?? socialTexts.notSet }}</SocialSetting>
      <SocialSetting path="gifs.rating" :marks="marks">{{ gifs?.rating ?? socialTexts.notSet }}</SocialSetting>
    </p>

    <!-- The application's answer: the GIF it posted and where the quota stands, or why it did not. The page says
         it to a screen reader (SocialApp): a block that comes with its text is no live region. -->
    <div
      v-if="done"
      class="mt-3 flex items-center gap-3 rounded-lg bg-elevated/60 p-3 ring-1 ring-default"
      data-test="gif-result"
      :data-gif="done.gif"
    >
      <SocialSticker :key="done.postedToday" :gif="done.gif" lively class="size-20 shrink-0" />
      <div class="min-w-0 text-sm">
        <p class="flex items-start gap-1.5 font-medium text-highlighted">
          <UIcon name="i-lucide-circle-check" class="mt-0.5 size-4 shrink-0 text-success" aria-hidden="true" />
          {{ texts.posted(gifLabel(done.gif)) }}
        </p>
        <p class="mt-0.5 text-default" data-test="gif-result-standing">{{ answer }}</p>
      </div>
    </div>
    <ActNotice v-else class="mt-3" :result="result" />
    <p
      v-if="active && !result && gate.posted === 0 && !hint && favourites.length > 0"
      class="mt-3 text-sm text-muted"
      data-test="gifs-empty"
    >
      {{ texts.empty }}
    </p>
  </AppPanel>
</template>

<style scoped>
/* A sticker leans to the pointer and to the keyboard's focus. Reduced motion ends the transition at once
   (main.css), so it simply stands tilted. */
.sticker-hover {
  transition: transform 0.15s ease-out;
}

.group:hover:not([aria-disabled='true']) .sticker-hover,
.group:focus-visible .sticker-hover {
  transform: rotate(-4deg) scale(1.06);
}
</style>
