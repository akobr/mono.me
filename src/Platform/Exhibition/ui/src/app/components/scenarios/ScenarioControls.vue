<script setup lang="ts">
import { computed, nextTick, useId, useTemplateRef, watch } from 'vue'
import { appCards } from '@/utils/apps'
import { currentStepNumber, formatWait, type PlayerPhase } from './player'
import { listOf, playerTexts } from './scenario-texts'
import type { ScenarioPlayer } from './useScenarioPlayer'

/**
 * The controls of the player (spec 5.6): where the stage stands, in words; Start, the countdown of the hold, and
 * Put it back for the visitor's own run; what plays instead while the stage is busy; and the Director's own words
 * when it says no.
 *
 * Start stays in its place in every state and is only marked as closed, with the reason beside it: a button that
 * goes away takes the focus of a keyboard with it. The countdown ticks outside every live region; what a screen
 * reader hears of a run is said once per change by the player itself.
 */
const props = defineProps<{ player: ScenarioPlayer }>()
const emit = defineEmits<{
  /** A run started: a phone opens the effect. */
  started: []
}>()

// The player is one object for the life of the component; its members are refs and stores.
const {
  scenarios,
  stage,
  scenario,
  run,
  view,
  needs,
  otherScenario,
  holdLeft,
  holdDone,
  otherLeft,
  waitSeconds,
  waking,
  unreachable,
  paused,
  next,
  starting,
  restoring,
  problem,
} = props.player

const texts = playerTexts.status
const buttons = playerTexts.buttons
const statusId = useId()
const hintId = useId()

type Tone = 'neutral' | 'primary' | 'info' | 'success' | 'warning' | 'error'

interface Status {
  title: string
  text?: string
  /** A literal name: the icon bundle is built by scanning the source. */
  icon: string
  tone: Tone
  spin?: true
}

const tones: Record<Tone, string> = {
  neutral: 'bg-elevated text-muted',
  primary: 'bg-primary/10 text-primary',
  info: 'bg-info/10 text-info',
  success: 'bg-success/10 text-success',
  warning: 'bg-warning/10 text-warning',
  error: 'bg-error/10 text-error',
}

/** How the run of another scenario ends, in words. */
const otherEnds = computed(() => {
  const other = view.value.other
  if (!other) {
    return undefined
  }
  if (other.state === 'Applying') {
    return texts.busy.applying
  }
  if (other.state === 'Applied') {
    return otherLeft.value === undefined ? texts.busy.holdsUnknown : texts.busy.holds(otherLeft.value)
  }
  return texts.busy.restoring
})

/** The applications of the scenario that have not answered yet: Start waits for them. */
const wakingStatus = computed<Status>(() => {
  // An application that gave up, or came up without its tenants, needs another try by hand.
  const gone = unreachable.value.map((feed) => appCards[feed.app].title)
  if (gone.length > 0) {
    return {
      title: texts.waking.title,
      text: texts.waking.unreachable(listOf(gone), gone.length),
      icon: 'i-lucide-unplug',
      tone: 'warning',
    }
  }
  return {
    title: texts.waking.title,
    text: texts.waking.text(listOf(waking.value), waking.value.length),
    icon: 'i-lucide-loader-circle',
    tone: 'neutral',
    spin: true,
  }
})

/**
 * How a failed run left the stage. The Director puts back what it wrote and says when (`restoredAt`). A run that
 * failed before its first write (the platform did not answer the check of the stage) has nothing to put back, so
 * nothing says when: that is no stage left changed.
 */
const failedEnd = computed(() => {
  const current = run.value
  if (current?.restoredAt) {
    return texts.failed.restored
  }
  return current?.steps.some((step) => step.apply) ? texts.failed.notRestored : texts.failed.nothingSent
})

/** The catalog still has a scenario that plays: a resting one is then the exception, and the player says so. */
const othersPlay = computed(() => scenarios.scenarios.some((entry) => entry.available))

const status = computed<Status>(() => {
  const current = run.value
  const phases: Record<PlayerPhase, () => Status> = {
    asking: () =>
      stage.failure
        ? { title: texts.silent, text: stage.failure.detail, icon: 'i-lucide-cloud-off', tone: 'warning' }
        : paused.value
          ? { title: texts.notAsked, icon: 'i-lucide-circle-pause', tone: 'neutral' }
          : {
              title: stage.slow ? texts.asleep : texts.asking,
              icon: 'i-lucide-loader-circle',
              tone: 'neutral',
              spin: true,
            },
    preparing: () => ({ ...texts.preparing, icon: 'i-lucide-hourglass', tone: 'info' }),
    busy: () => ({
      title: texts.busy.title(otherScenario.value?.title ?? ''),
      text: [stage.isOwn(view.value.other) ? texts.busy.yours : texts.busy.another, otherEnds.value]
        .filter(Boolean)
        .join(' '),
      icon: 'i-lucide-users-round',
      tone: 'info',
    }),
    applying: () => ({
      title: texts.applying.title,
      text: [
        view.value.own ? undefined : texts.applying.another,
        current ? texts.applying.text(currentStepNumber(current), current.steps.length) : undefined,
      ]
        .filter(Boolean)
        .join(' '),
      icon: 'i-lucide-loader-circle',
      tone: 'info',
      spin: true,
    }),
    applied: () => ({
      title: texts.applied.title,
      text: view.value.own ? texts.applied.yours : texts.applied.another,
      icon: 'i-lucide-sparkles',
      tone: 'primary',
    }),
    restoring: () =>
      view.value.failed
        ? {
            title: texts.failing.title,
            text: [current?.error?.message, texts.failing.text].filter(Boolean).join(' '),
            icon: 'i-lucide-triangle-alert',
            tone: 'error',
          }
        : { ...texts.restoring, icon: 'i-lucide-undo-2', tone: 'info' },
    restored: () => ({ ...texts.restored, icon: 'i-lucide-rotate-ccw', tone: 'success' }),
    failed: () => ({
      title: texts.failed.title,
      text: [current?.error?.message, failedEnd.value].filter(Boolean).join(' '),
      icon: 'i-lucide-triangle-alert',
      tone: 'error',
    }),
    free: () => {
      if (view.value.blocked === 'unavailable') {
        return {
          title: texts.unavailable.title,
          // When nothing plays at all, the Director's reason says so: the advice to pick another would be wrong.
          text: [scenario.value?.unavailable, othersPlay.value ? texts.unavailable.text : undefined]
            .filter(Boolean)
            .join(' '),
          icon: 'i-lucide-moon',
          tone: 'warning',
        }
      }
      if (view.value.blocked === 'waking') {
        return wakingStatus.value
      }
      return { title: texts.free.title, text: texts.free.text, icon: 'i-lucide-theater', tone: 'success' }
    },
  }

  return phases[view.value.phase]()
})

/** Why Start is closed, or what it does first, when the status does not say so already. */
const hint = computed(() => {
  const { blocked, phase } = view.value

  if (blocked === 'waiting') {
    return texts.wait(formatWait(waitSeconds.value))
  }
  if (blocked === 'busy') {
    return texts.busy.after
  }
  if (phase !== 'free' && blocked === 'unavailable') {
    return [texts.unavailable.title + '.', scenario.value?.unavailable].filter(Boolean).join(' ')
  }
  if (phase !== 'free' && blocked === 'waking') {
    return wakingStatus.value.text
  }
  if (blocked === 'checking') {
    return texts.free.checking
  }
  return needs.value === undefined ? undefined : texts.free[needs.value]
})

const ended = computed(() => view.value.phase === 'restored' || view.value.phase === 'failed')
const closed = computed(() => view.value.blocked !== undefined)

/** The visitor closed the notice of a refusal. */
function dismiss(): void {
  problem.value = undefined
}

async function start(): Promise<void> {
  if (await props.player.start()) {
    emit('started')
  }
}

// Put it back leaves the page when its run is on its way back. A keyboard that stood on it moves on to Start,
// which is the next thing to do there; without this the focus would fall back to the top of the page.
const startButton = useTemplateRef<{ $el: HTMLElement }>('startButton')
const putBackButton = useTemplateRef<{ $el: HTMLElement }>('putBackButton')
const showPutBack = computed(() => view.value.own && view.value.playing)

watch(
  showPutBack,
  async (shown) => {
    if (!shown && putBackButton.value?.$el.contains(document.activeElement)) {
      await nextTick()
      startButton.value?.$el.focus()
    }
  },
  { flush: 'pre' },
)
</script>

<template>
  <div class="space-y-3" data-test="scenario-controls">
    <div class="flex flex-wrap items-start justify-between gap-x-6 gap-y-3">
      <div class="flex min-w-0 flex-1 basis-72 items-start gap-3" data-test="stage-status" :data-phase="view.phase">
        <span
          class="mt-0.5 flex size-9 shrink-0 items-center justify-center rounded-full"
          :class="tones[status.tone]"
          aria-hidden="true"
        >
          <UIcon :name="status.icon" class="size-5" :class="status.spin ? 'animate-spin' : undefined" />
        </span>
        <div :id="statusId" class="min-w-0 space-y-0.5">
          <p class="font-semibold text-highlighted" data-test="stage-title">{{ status.title }}</p>
          <!-- No line of its own for the unit of a countdown: "44 s" stays together where the browser can. -->
          <p v-if="status.text" class="text-sm text-pretty text-muted" data-test="stage-text">{{ status.text }}</p>
          <!-- The countdown ticks: it stays outside every live region. -->
          <p
            v-if="view.phase === 'applied'"
            class="text-sm font-medium text-highlighted tabular-nums"
            data-test="hold-countdown"
          >
            {{ holdLeft === undefined ? texts.applied.holdsUnknown : texts.applied.holds(holdLeft) }}
          </p>
          <p v-if="paused && view.phase !== 'asking'" class="text-sm text-muted" data-test="stage-paused">
            {{ texts.paused }}
          </p>
          <p v-else-if="stage.failure && view.phase !== 'asking'" class="text-sm text-muted" data-test="stage-stale">
            {{ texts.stale }}
          </p>
        </div>
      </div>

      <div class="flex flex-wrap items-center gap-2">
        <UButton
          ref="startButton"
          :label="ended ? buttons.again : buttons.start"
          :icon="starting ? 'i-lucide-loader-circle' : 'i-lucide-play'"
          :ui="{ leadingIcon: starting ? 'animate-spin' : '' }"
          :aria-disabled="closed ? 'true' : undefined"
          :aria-describedby="hint ? hintId : statusId"
          data-test="start"
          @click="start"
        />
        <UButton
          v-if="showPutBack"
          ref="putBackButton"
          :label="buttons.putBack"
          :icon="restoring ? 'i-lucide-loader-circle' : 'i-lucide-undo-2'"
          :ui="{ leadingIcon: restoring ? 'animate-spin' : '' }"
          color="neutral"
          variant="outline"
          :aria-disabled="view.canPutBack && !restoring ? undefined : 'true'"
          data-test="put-back"
          @click="player.putBack()"
        />
        <UButton
          v-if="view.other && otherScenario"
          :to="`/scenarios/${encodeURIComponent(otherScenario.id)}`"
          :label="texts.busy.watch"
          trailing-icon="i-lucide-arrow-right"
          color="neutral"
          variant="outline"
          data-test="watch-other"
        />
        <UButton
          v-if="view.phase === 'asking' && stage.failure"
          :label="buttons.retry"
          icon="i-lucide-rotate-cw"
          color="neutral"
          variant="outline"
          data-test="stage-retry"
          @click="stage.refresh()"
        />
        <UButton
          v-if="view.blocked === 'waking' && unreachable.length > 0"
          :label="buttons.wake"
          icon="i-lucide-rotate-cw"
          color="neutral"
          variant="outline"
          data-test="apps-retry"
          @click="unreachable.forEach((feed) => feed.retry())"
        />
        <UButton
          v-if="ended && next"
          :to="`/scenarios/${encodeURIComponent(next.id)}`"
          :label="buttons.next"
          trailing-icon="i-lucide-arrow-right"
          color="neutral"
          variant="outline"
          data-test="next-after"
        />
      </div>
    </div>

    <!-- How much of the hold is over. The countdown above says the same in words. -->
    <div
      v-if="holdDone !== undefined"
      class="h-1.5 overflow-hidden rounded-full bg-accented"
      aria-hidden="true"
      data-test="hold-bar"
    >
      <div
        class="h-full rounded-full bg-primary transition-[width] duration-1000 ease-linear"
        :style="{ width: `${Math.round((1 - holdDone) * 1000) / 10}%` }"
      />
    </div>

    <p v-if="hint" :id="hintId" class="text-sm text-pretty text-muted" data-test="start-hint">{{ hint }}</p>

    <UAlert
      v-if="problem"
      role="alert"
      :color="problem.color"
      variant="subtle"
      :icon="problem.color === 'error' ? 'i-lucide-triangle-alert' : 'i-lucide-hand'"
      :title="problem.title"
      :description="problem.wait ? `${problem.text} ${texts.asked(problem.wait)}` : problem.text"
      close
      data-test="player-problem"
      :data-code="problem.code"
      @update:open="dismiss"
    />
  </div>
</template>
