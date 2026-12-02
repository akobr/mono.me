<script setup lang="ts">
import { computed, ref, useId } from 'vue'
import type { ActResult } from '@/composables/useAppPage'
import type { ValueMarks } from '@/utils/changes'
import { pollLabels } from './social-logic'
import {
  pollOptions,
  socialActions,
  type PollOption,
  type PollVoteResult,
  type SocialSettings,
  type SocialState,
} from './social-schemas'
import { socialTexts } from './social-texts'

/**
 * The poll of a channel: the question of `poll.question`, its two options and the visitor's vote. A channel whose
 * configuration has no poll (Talent Acquisition) says so in one sentence and offers nothing to press.
 *
 * The options are only `a` and `b`; the question names what they stand for, so the page reads their names out of
 * it and shows the letters alone when it cannot. A second vote moves the first: the application keeps one per
 * visitor and adds nothing up.
 */
const props = defineProps<{
  settings: SocialSettings
  state: SocialState
  /** False for a tenant that is not Active: the options show, and none is a button. */
  active: boolean
  marks: ValueMarks
  /** The action of the page that is on its way. */
  acting: string | undefined
  /** What the last vote came to. */
  result: ActResult<PollVoteResult, SocialState> | undefined
}>()

const emit = defineEmits<{ vote: [option: PollOption] }>()

const texts = socialTexts.poll
const questionId = useId()

const application = computed(() => props.settings.application.name ?? 'ScorpioSlack')
const poll = computed(() => props.settings.poll)
/** The application takes votes only where `poll.enabled` is true. */
const open = computed(() => poll.value?.enabled === true)
const mine = computed(() => props.state.votes.mine)

const options = computed(() => {
  const labels = pollLabels(poll.value?.question)
  return pollOptions.map((option) => ({
    option,
    letter: option.toUpperCase(),
    label: labels[option],
    mine: mine.value === option,
  }))
})

// Which option was pressed, for its spinner: `acting` only says that a vote is on its way.
const pressed = ref<PollOption>()

function vote(option: PollOption): void {
  // A held button keeps the keyboard's focus, which a disabled one would lose; so it is this that ignores the press.
  if (props.acting !== undefined) {
    return
  }
  pressed.value = option
  emit('vote', option)
}

const done = computed(() => (props.result?.kind === 'done' ? props.result.result : undefined))
</script>

<template>
  <AppPanel
    :title="texts.heading"
    icon="i-lucide-vote"
    :description="poll ? texts.lead : undefined"
    data-test="social-poll"
    :data-poll="poll ? (open ? 'open' : 'closed') : 'none'"
  >
    <template v-if="poll" #actions>
      <UBadge
        v-if="!active"
        :label="socialTexts.onHold"
        icon="i-lucide-ban"
        color="neutral"
        variant="subtle"
        data-test="poll-state"
      />
      <UBadge
        v-else
        :label="open ? texts.states.open : texts.states.closed"
        :icon="open ? 'i-lucide-circle-check' : 'i-lucide-lock'"
        :color="open ? 'success' : 'neutral'"
        variant="subtle"
        data-test="poll-state"
      />
    </template>

    <template v-if="poll">
      <h4
        :id="questionId"
        class="text-lg font-semibold leading-snug text-highlighted wrap-anywhere"
        data-test="poll-question"
      >
        {{ poll.question ?? texts.noQuestion }}
      </h4>
      <p><SocialSetting path="poll.question" :marks="marks" /></p>

      <p v-if="!active" class="mt-2 text-sm text-muted" data-test="poll-inactive">
        {{ socialTexts.closed(application) }}
      </p>
      <p v-else-if="!open" class="mt-2 flex items-start gap-2 text-sm text-toned" data-test="poll-closed">
        <UIcon name="i-lucide-lock" class="mt-0.5 size-4 shrink-0" aria-hidden="true" />
        {{ texts.closed(application) }}
      </p>

      <div role="group" :aria-labelledby="questionId" class="mt-3 grid gap-2 sm:grid-cols-2">
        <component
          :is="active ? 'button' : 'div'"
          v-for="entry in options"
          :key="entry.option"
          :type="active ? 'button' : undefined"
          class="flex min-w-0 items-center gap-3 rounded-lg px-3 py-2.5 text-start"
          :class="
            active
              ? [
                  entry.mine ? 'bg-elevated ring-2 ring-inverted' : 'bg-default ring-1 ring-accented',
                  'transition-colors hover:bg-elevated focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary aria-disabled:cursor-progress',
                ]
              : 'border border-dashed border-accented'
          "
          :aria-disabled="active && acting !== undefined ? 'true' : undefined"
          :aria-pressed="active ? (entry.mine ? 'true' : 'false') : undefined"
          :aria-busy="active && acting === socialActions.pollVotes && pressed === entry.option ? 'true' : undefined"
          :data-option="entry.option"
          :data-mine="entry.mine ? 'true' : undefined"
          @click="active ? vote(entry.option) : undefined"
        >
          <span
            class="flex size-8 shrink-0 items-center justify-center rounded-md bg-inverted font-mono text-sm font-semibold text-inverted"
            aria-hidden="true"
          >
            {{ entry.letter }}
          </span>
          <span class="min-w-0 flex-1">
            <!-- The letter on the chip is decoration; with a name, the option reads "Option A: Big red button". -->
            <span v-if="entry.label" class="sr-only">{{ `${texts.option(entry.letter)}: ` }}</span>
            <span class="block text-sm font-medium text-highlighted wrap-anywhere">{{
              entry.label ?? texts.option(entry.letter)
            }}</span>
            <span
              v-if="entry.mine"
              class="flex items-center gap-1 text-xs font-medium text-toned"
              data-test="poll-mine"
            >
              <UIcon name="i-lucide-check" class="size-3.5 shrink-0" aria-hidden="true" />
              {{ texts.yours }}
            </span>
          </span>
          <UIcon
            v-if="active && acting === socialActions.pollVotes && pressed === entry.option"
            name="i-lucide-loader-circle"
            class="size-4 shrink-0 animate-spin text-muted"
            aria-hidden="true"
          />
        </component>
      </div>

      <!-- The application's answer: its remark on the vote, or why it took none. The page says it to a screen
           reader (SocialApp): a line that comes with its text is no live region. -->
      <p v-if="done" class="mt-3 flex items-start gap-2 text-sm text-default" data-test="poll-result">
        <UIcon name="i-lucide-circle-check" class="mt-0.5 size-4 shrink-0 text-success" aria-hidden="true" />
        <span>{{ done.message }}</span>
      </p>
      <ActNotice v-else class="mt-3" :result="result" />
      <p v-if="active && open && !result && mine === null" class="mt-3 text-sm text-muted" data-test="poll-empty">
        {{ texts.notVoted }}
      </p>

      <p class="mt-3 flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <SocialSetting path="poll.enabled" :marks="marks">{{ poll.enabled ?? socialTexts.notSet }}</SocialSetting>
      </p>
      <p class="mt-1 text-xs text-muted">{{ texts.tally(application) }}</p>
    </template>

    <template v-else>
      <p class="text-sm text-muted" data-test="poll-none">{{ texts.none }}</p>
      <p class="mt-1.5">
        <SocialSetting path="poll" :marks="marks">{{ socialTexts.notSet }}</SocialSetting>
      </p>
    </template>
  </AppPanel>
</template>
