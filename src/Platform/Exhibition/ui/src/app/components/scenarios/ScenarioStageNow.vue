<script setup lang="ts">
import { computed } from 'vue'
import { useTick } from '@/composables/useTick'
import { useScenariosStore } from '@/stores/scenarios'
import { useStageStore } from '@/stores/stage'
import { formatCountdown, holdLeftMs } from './player'
import { catalogTexts } from './scenario-texts'

/**
 * The stage in words, above the catalog (spec 5.2): free, being set, or busy. A busy stage names the scenario that
 * plays, says whose run it is as far as this tab knows (the visitor's own, or another visitor's), when it goes
 * back, and leads to its page, where its effect can be watched.
 *
 * The component that shows it watches the stage (`useStage()`); this one only reads it. The countdown ticks, so
 * nothing here is a live region.
 */
const props = withDefaults(defineProps<{ as?: 'h2' | 'h3' }>(), { as: 'h2' })

const stage = useStageStore()
const scenarios = useScenariosStore()
const tick = useTick()
const texts = catalogTexts.stage

interface Now {
  state: 'asking' | 'silent' | 'Free' | 'Preparing' | 'Busy'
  title: string
  text: string
  /** A literal name: the icon bundle is built by scanning the source. */
  icon: string
  tone: string
  spin?: true
}

const run = computed(() => stage.run)
/** The scenario on stage as the catalog names it; its id when the catalog does not know it. */
const playing = computed(() =>
  run.value ? (scenarios.byId(run.value.scenario) ?? { id: run.value.scenario, title: run.value.scenario }) : undefined,
)

const ends = computed(() => {
  // Read with every tick: the clock of the stage is no ref.
  void tick.value
  const current = run.value
  if (!current) {
    return ''
  }
  if (current.state === 'Applying') {
    return texts.busy.applying
  }
  if (current.state === 'Applied') {
    const left = holdLeftMs(current, stage.serverNow())
    return left === undefined ? texts.busy.holdsUnknown : texts.busy.holds(formatCountdown(left))
  }
  return texts.busy.restoring
})

/** The catalog came, and no scenario of it can be started: the Director cannot write at all. */
const nonePlays = computed(
  () => scenarios.scenarios.length > 0 && scenarios.scenarios.every((scenario) => !scenario.available),
)

const now = computed<Now>(() => {
  const current = stage.stage
  if (!current) {
    return stage.failure
      ? { state: 'silent', ...texts.silent, icon: 'i-lucide-cloud-off', tone: 'bg-warning/10 text-warning' }
      : {
          state: 'asking',
          title: stage.slow ? texts.asleep : texts.asking,
          text: '',
          icon: 'i-lucide-loader-circle',
          tone: 'bg-elevated text-muted',
          spin: true,
        }
  }

  if (run.value) {
    return {
      state: 'Busy',
      title: texts.busy.title,
      text: [stage.isOwn(run.value) ? texts.busy.yours : texts.busy.another, ends.value, texts.busy.shared].join(' '),
      icon: 'i-lucide-radio',
      tone: 'bg-primary/10 text-primary',
    }
  }

  if (current.state === 'Preparing') {
    return { state: 'Preparing', ...texts.preparing, icon: 'i-lucide-hourglass', tone: 'bg-info/10 text-info' }
  }

  // A free stage invites to pick a scenario. With every one of them resting, that would send the visitor nowhere.
  return nonePlays.value
    ? { state: 'Free', ...texts.resting, icon: 'i-lucide-moon', tone: 'bg-warning/10 text-warning' }
    : { state: 'Free', ...texts.free, icon: 'i-lucide-theater', tone: 'bg-success/10 text-success' }
})
</script>

<template>
  <section
    class="flex flex-wrap items-start justify-between gap-x-6 gap-y-3 rounded-xl border border-default bg-default p-4 sm:p-5"
    data-test="stage-now"
    :data-state="now.state"
    :data-own="run ? stage.isOwn(run) : undefined"
  >
    <div class="flex min-w-0 flex-1 basis-72 items-start gap-3">
      <span
        class="mt-0.5 flex size-9 shrink-0 items-center justify-center rounded-full"
        :class="now.tone"
        aria-hidden="true"
      >
        <UIcon :name="now.icon" class="size-5" :class="now.spin ? 'animate-spin' : undefined" />
      </span>
      <div class="min-w-0 space-y-0.5">
        <component :is="props.as" class="font-semibold text-highlighted" data-test="stage-title">
          {{ now.title }}<template v-if="playing">: {{ playing.title }}</template>
        </component>
        <p v-if="now.text" class="text-sm text-muted tabular-nums" data-test="stage-text">{{ now.text }}</p>
        <p v-if="stage.stage && !stage.polling" class="text-sm text-muted">{{ texts.paused }}</p>
      </div>
    </div>

    <UButton
      v-if="playing"
      :to="`/scenarios/${encodeURIComponent(playing.id)}`"
      :label="texts.busy.watch"
      trailing-icon="i-lucide-arrow-right"
      color="neutral"
      variant="outline"
      data-test="watch-stage"
    />
    <UButton
      v-else-if="now.state === 'silent'"
      :label="texts.silent.retry"
      icon="i-lucide-rotate-cw"
      color="neutral"
      variant="outline"
      @click="stage.refresh()"
    />
  </section>
</template>
