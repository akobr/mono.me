<script setup lang="ts">
import { computed, ref, shallowRef, useTemplateRef, watch } from 'vue'
import type { TenantStatus } from '@/api/app-schemas'
import type { ActResult } from '@/composables/useAppPage'
import type { ValueMarks } from '@/utils/changes'
import { useLedgePlayback, useReducedMotion } from './cad-playback'
import type { CadSettings, CadState, SimulationResult } from './cad-schemas'
import { edgeFrame, formatCountdown, formatDuration, idleFrame } from './cad-simulation'
import { cadTexts, drawnLine, forecastOf, gravityNote, gravityText, lookOf, outcomeOf, partInfo } from './cad-texts'

/**
 * The ledge: the application itself. A visitor picks a part of the tenant's catalog and drops it; the application
 * answers at once with what the configuration made of it (held or not, for how long, falling or drifting), and the
 * scene plays the answer: the part hangs for the hang time, then falls or drifts off. The verdict of the
 * application stands under the scene, then the catalog and the button, so that the four fit one screen of a phone;
 * the last five drops come after them.
 *
 * Beside each control stands the setting that decides it, as a path of "What the platform says". The page changes
 * nothing in the configuration: it shows what the settings do.
 */
const props = defineProps<{
  settings: CadSettings
  state: CadState
  /** False for a tenant that is disabled, scheduled or expired: the application takes no drop for it. */
  active: boolean
  status: TenantStatus
  marks: ValueMarks
  /** A drop is on its way to the application. */
  pending: boolean
  /** What the last drop came to: a result to play, or what the application said in place of one. */
  last?: ActResult<SimulationResult, CadState>
}>()

const emit = defineEmits<{ drop: [part: string] }>()

const texts = cadTexts

// ---- The part that is picked ----

const picked = ref<string>()

// The catalog is the tenant's: a part that left it cannot stay picked, and the first one is picked by default.
watch(
  () => props.settings.catalogParts,
  (parts) => {
    if (picked.value === undefined || !parts.includes(picked.value)) {
      picked.value = parts[0]
    }
  },
  { immediate: true },
)

/** What the application said of the parts that were dropped: the kind and the weight are its own knowledge. */
const known = computed(() => {
  const parts = new Map<string, Pick<SimulationResult, 'kind' | 'weightKg'>>()
  for (const kept of props.state.simulations) {
    parts.set(kept.part, kept)
  }
  return parts
})

// ---- The drop on screen ----

const reduced = useReducedMotion()
const playback = useLedgePlayback(reduced)

/** The result whose verdict the page shows: the last drop, or one of the list that is played again. */
const shown = shallowRef<SimulationResult>()
/** The drop on screen is the newest of the list, which then does not tell its outcome before the scene did. */
const fresh = ref(false)

function show(result: SimulationResult, isFresh: boolean): void {
  shown.value = result
  fresh.value = isFresh
  playback.play(result)
}

function forget(): void {
  shown.value = undefined
  fresh.value = false
  playback.clear()
}

// A new answer: a result is played, anything else takes the old drop off the screen and speaks for itself.
watch(
  () => props.last,
  (last) => {
    if (last?.kind === 'done') {
      show(last.result, true)
    } else {
      forget()
    }
  },
)

function pick(part: string | undefined): void {
  picked.value = part
}

const stage = useTemplateRef<HTMLElement>('stage')

/**
 * Brings the scene back on the screen before a part goes off the ledge: on a phone the button, or the row of an
 * earlier drop, may be all that shows. The nearest edge, so a scene that is in view does not move; and at once for
 * a visitor who asked for less motion, because a smooth scroll is motion too.
 */
function showStage(): void {
  stage.value?.scrollIntoView?.({ block: 'nearest', behavior: reduced.value ? 'auto' : 'smooth' })
}

function drop(): void {
  if (picked.value === undefined || props.pending) {
    return
  }

  showStage()
  emit('drop', picked.value)
}

function replay(result: SimulationResult): void {
  if (props.settings.catalogParts.includes(result.part)) {
    picked.value = result.part
  }
  showStage()
  show(result, false)
}

const plan = computed(() => playback.plan.value)
const playing = computed(() => playback.playing.value)

/** The part in the picture: the one in the air while a drop is on screen, the picked one otherwise. */
const scenePart = computed(() => {
  const name = props.pending ? picked.value : (plan.value?.result.part ?? picked.value)
  return name === undefined ? undefined : partInfo(name)
})

const frame = computed(() => (props.pending ? edgeFrame : (playback.frame.value ?? idleFrame)))

/** Once a drop ended, the picked part waits on the ledge for the next one; the last one stays where it ended. */
const waitingPart = computed(() =>
  plan.value && !playing.value && !props.pending && picked.value !== undefined ? partInfo(picked.value) : undefined,
)

/** How the tenant asks for its pictures; a drop in the air is drawn as its own answer said. */
const tenantLook = computed(() => lookOf(props.settings.rendering))
const look = computed(() => (playing.value && plan.value ? lookOf(plan.value.result.drawing) : tenantLook.value))

const sceneLabel = computed(() => {
  const part = scenePart.value?.label
  if (part === undefined) {
    return texts.scene.empty
  }
  if (props.pending) {
    return texts.scene.asking(part)
  }
  if (!plan.value) {
    return texts.scene.idle(part)
  }
  return playing.value ? texts.scene.playing(part) : texts.scene.ended(part, outcomeOf(plan.value.result).end)
})

/** The small sign in the picture: what happens right now, with the time that is left of a hang or a fall. */
const sign = computed(() => {
  if (props.pending) {
    return { text: texts.sign.edge }
  }
  if (!plan.value) {
    return undefined
  }

  const phase = frame.value.phase
  const text = phase === 'idle' ? undefined : texts.sign[phase]
  if (text === undefined) {
    return undefined
  }
  const left = playing.value ? frame.value.remainingMs : undefined
  return { text, countdown: left === undefined ? undefined : formatCountdown(left) }
})

/** The ring beside a hanging part. */
const countdown = computed(() => {
  const current = frame.value
  return playing.value && current.phase === 'hang' && current.remainingMs !== undefined
    ? { fraction: 1 - current.progress, text: formatCountdown(current.remainingMs) }
    : undefined
})

/** The times that the scene plays shorter than they are, with the real numbers. */
const shortened = computed(() => {
  const current = plan.value
  if (!current || reduced.value) {
    return []
  }
  return (['hang', 'fall'] as const)
    .filter((what) => current[what]?.capped)
    .map((what) =>
      texts.verdict.shortened(what, formatDuration(current[what]!.realMs), formatDuration(current[what]!.shownMs)),
    )
})

/** The line under the verdict: the part, what it is, and how the drop went. */
const summary = computed(() => {
  const result = shown.value
  if (!result) {
    return undefined
  }
  const outcome = outcomeOf(result)
  return `${partInfo(result.part).label}: ${texts.ledge.known(result)}. ${outcome.held}. ${outcome.end}.`
})

// ---- The two settings that the scenarios of this application change ----

const gravity = computed(() => props.settings.simulation?.gravity)
const hangTime = computed(() => props.settings.job?.suspend?.hangTimeMs)
const asGravity = (value: unknown) => (typeof value === 'number' ? gravityText(value) : String(value))
const asDuration = (value: unknown) => (typeof value === 'number' ? formatDuration(value) : String(value))
</script>

<template>
  <AppPanel :title="texts.ledge.title" icon="i-lucide-mountain" :description="texts.ledge.lead" data-test="cad-ledge">
    <dl class="-mx-2 grid grid-cols-2 gap-x-2" data-test="cad-dials">
      <CadFact
        :label="texts.dials.gravity.label"
        :value="gravity === undefined ? texts.notSet : gravityText(gravity)"
        :note="gravityNote(gravity)"
        paths="simulation.gravity"
        :marks="marks"
        :format="asGravity"
        big
      />
      <CadFact
        :label="texts.dials.hang.label"
        :value="hangTime === undefined ? texts.notSet : formatDuration(hangTime)"
        :note="hangTime === undefined ? texts.dials.hang.missing : texts.dials.hang.note"
        paths="job.suspend.hangTimeMs"
        :marks="marks"
        :format="asDuration"
        big
      />
    </dl>

    <!-- The header of the page sticks to the top: the scene stops under it when it is scrolled into view. -->
    <div ref="stage" class="mt-3 scroll-mt-20">
      <!-- With less motion a drop is three still pictures; before the first one, and while asking, the one scene. -->
      <CadStills
        v-if="reduced && plan && scenePart && !pending"
        :plan="plan"
        :part="scenePart"
        :look="lookOf(plan.result.drawing)"
      />
      <div v-else class="relative overflow-hidden rounded-lg border border-default" data-test="cad-stage">
        <CadScene
          :frame="frame"
          :part="scenePart"
          :waiting="waitingPart"
          :look="look"
          :label="sceneLabel"
          :countdown="countdown"
        />
        <p
          v-if="sign"
          class="cad-sign absolute top-[49%] left-[2.5%] max-w-[34%] px-2 py-1 text-xs leading-tight font-semibold sm:px-2.5 sm:py-1.5 sm:text-sm"
          data-test="cad-sign"
          :data-phase="frame.phase"
        >
          {{ sign.text }}
          <span v-if="sign.countdown" class="block tabular-nums" data-test="sign-countdown">{{ sign.countdown }}</span>
        </p>
      </div>
    </div>
    <ul v-if="shortened.length > 0" class="mt-1.5 space-y-0.5 text-xs text-toned" data-test="cad-shortened">
      <li v-for="line in shortened" :key="line" class="flex items-start gap-1.5">
        <UIcon name="i-lucide-fast-forward" class="mt-0.5 size-3.5 shrink-0 text-muted" aria-hidden="true" />
        {{ line }}
      </li>
    </ul>

    <!-- Room for the verdict and its line from the start, so the catalog and the button under it stay where they
         are when the scene is through. -->
    <div class="mt-3 min-h-28 sm:min-h-[4.75rem]" data-test="cad-verdict">
      <h4 class="text-sm font-semibold text-highlighted">{{ texts.verdict.heading }}</h4>
      <div role="status" class="mt-1">
        <p v-if="pending" class="text-sm text-muted">{{ texts.verdict.asking }}</p>
        <!-- The verdict waits for the scene: a drop that plays is not told before it ends. -->
        <template v-else-if="shown && !playing">
          <p class="text-base font-medium text-highlighted" data-test="verdict-text">{{ shown.verdict }}</p>
          <p class="mt-0.5 text-sm text-toned" data-test="verdict-summary">{{ summary }}</p>
        </template>
        <p v-else-if="shown" class="text-sm text-muted" data-test="verdict-playing">{{ texts.verdict.playing }}</p>
        <p v-else class="text-sm text-muted" data-test="verdict-empty">{{ texts.verdict.empty }}</p>
      </div>
    </div>

    <!-- The drop: a part of the catalog and one button. An inactive tenant shows what the drop would come to. -->
    <div v-if="active" class="mt-3">
      <p v-if="settings.catalogParts.length === 0" class="text-sm text-toned" data-test="cad-no-parts">
        {{ texts.ledge.noParts }}
        <ValuePath path="catalogParts" />
      </p>
      <template v-else>
        <CadPartPicker
          :model-value="picked"
          :parts="settings.catalogParts"
          :known="known"
          :look="tenantLook"
          :marks="marks"
          @update:model-value="pick"
        />
        <div class="mt-3 flex flex-wrap items-center gap-2">
          <!-- While the application is asked the button is busy, not disabled: a disabled button would drop the
               focus of a keyboard. -->
          <UButton
            :label="texts.ledge.drop"
            :icon="pending ? 'i-lucide-loader-circle' : 'i-lucide-arrow-down-to-line'"
            :ui="{ leadingIcon: pending ? 'animate-spin' : '' }"
            size="lg"
            :aria-disabled="pending ? 'true' : undefined"
            :aria-busy="pending ? 'true' : undefined"
            :disabled="picked === undefined"
            data-test="cad-drop"
            @click="drop"
          />
          <UButton
            v-if="playing"
            :label="texts.ledge.skip"
            icon="i-lucide-skip-forward"
            color="neutral"
            variant="outline"
            size="sm"
            data-test="cad-skip"
            @click="playback.skip()"
          />
        </div>
      </template>
    </div>
    <div v-else class="mt-3 rounded-lg border border-dashed border-accented p-3" data-test="cad-inactive">
      <h4 class="flex items-center gap-1.5 text-sm font-semibold text-highlighted">
        <UIcon name="i-lucide-ban" class="size-4 shrink-0 text-muted" aria-hidden="true" />
        {{ texts.inactive.title }}
      </h4>
      <p class="mt-1 text-sm text-toned">{{ texts.inactive.refuses(status) }}</p>
      <p class="mt-1 text-sm font-medium text-highlighted" data-test="cad-forecast">{{ forecastOf(settings) }}</p>
      <template v-if="settings.catalogParts.length > 0">
        <p class="mt-2 text-xs text-muted">
          {{ texts.inactive.parts }}
          <ValuePath path="catalogParts" />
        </p>
        <ul class="mt-1 flex flex-wrap gap-1.5">
          <li v-for="part in settings.catalogParts" :key="part">
            <UBadge :label="partInfo(part).label" color="neutral" variant="subtle" />
          </li>
        </ul>
      </template>
    </div>

    <!-- What the application said in place of a result: a refusal, an input it does not take, a failure. -->
    <ActNotice class="mt-3" :result="last" />

    <!-- The small print: which settings decide a drop, and which the look of the scene. -->
    <div class="mt-4 text-xs text-muted">
      <p class="font-medium text-toned">{{ texts.ledge.decides.heading }}</p>
      <dl class="mt-0.5 space-y-0.5" data-test="cad-decides">
        <div class="flex flex-wrap items-baseline gap-x-1.5">
          <dt>{{ texts.ledge.decides.holds }}:</dt>
          <dd class="flex flex-wrap gap-x-2">
            <ValuePath path="job.scan.objects" />
            <ValuePath path="job.scan.minWeightKg" />
          </dd>
        </div>
        <div class="flex flex-wrap items-baseline gap-x-1.5">
          <dt>{{ texts.ledge.decides.long }}:</dt>
          <dd><ValuePath path="job.suspend.hangTimeMs" /></dd>
        </div>
        <div class="flex flex-wrap items-baseline gap-x-1.5">
          <dt>{{ texts.ledge.decides.falls }}:</dt>
          <dd><ValuePath path="simulation.gravity" /></dd>
        </div>
        <div class="flex flex-wrap items-baseline gap-x-1.5" data-test="cad-drawn">
          <dt>{{ texts.ledge.decides.drawn }}:</dt>
          <dd class="flex flex-wrap items-baseline gap-x-2">
            <span class="text-toned" data-test="drawn-line">{{ drawnLine(tenantLook) }}</span>
            <ValuePath path="rendering.style" />
            <ValuePath path="rendering.outlines" />
            <ValuePath path="rendering.speedLines" />
          </dd>
        </div>
      </dl>
    </div>

    <CadDrops
      class="mt-4"
      :drops="state.simulations"
      :airborne="playing && fresh"
      :look="tenantLook"
      @replay="replay"
    />
  </AppPanel>
</template>

<style scoped>
/* The sign is a board nailed to the rock: cream with dark letters in both themes, like the picture it sits in. */
.cad-sign {
  transform: rotate(-2deg);
  border: 2px solid #2b1d14;
  border-radius: 0.375rem;
  background-color: #fff4d6;
  color: #2b1d14;
  box-shadow: 2px 2px 0 #2b1d14;
}
</style>
