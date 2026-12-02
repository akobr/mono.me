<script setup lang="ts">
import { ref, watch, type Ref } from 'vue'
import type { z } from 'zod'
import { useAppPage, type ActResult } from '@/composables/useAppPage'
import { companyName } from '@/utils/tenants'
import {
  gifResultSchema,
  messageResultSchema,
  pollVoteResultSchema,
  socialActions,
  socialChoicesSchema,
  socialSettingsSchema,
  socialStateSchema,
  type GifResult,
  type MessageResult,
  type PollOption,
  type PollVoteResult,
  type SocialState,
} from './social-schemas'
import { gifSaid, messageSaid } from './social-texts'

/**
 * ScorpioSlack, the Social of Fourth Wall Software as Globex runs it: one tenant is one channel. The page shows the
 * channel as its configuration makes it (the countdown, the pinned messages, the favorite GIFs, the poll where the
 * channel has one) and has three actions with fixed inputs: a canned message, a GIF and a vote.
 *
 * The page changes nothing in the configuration and decides nothing itself. Each part names the setting behind it
 * in small print, and what an action comes to is the application's own answer.
 */
const page = useAppPage('social', {
  settings: socialSettingsSchema,
  state: socialStateSchema,
  choices: socialChoicesSchema,
})

type Outcome<TResult> = Ref<ActResult<TResult, SocialState> | undefined>

/** What the visitor's last message, GIF and vote came to in the tenant that is shown. */
const message: Outcome<MessageResult> = ref()
const gif: Outcome<GifResult> = ref()
const vote: Outcome<PollVoteResult> = ref()

/** The application's time, for the countdown and the age of a message; never the visitor's own clock. */
const now = () => page.feed.serverNow()

function forget(): void {
  message.value = undefined
  gif.value = undefined
  vote.value = undefined
}

// An answer belongs to the tenant it came from.
watch(page.tenantKey, forget)
// The application forgot the visitor (twenty quiet minutes, a restart): the channel is empty again, and an answer
// of before would stand beside a count that it no longer explains.
watch(
  () => page.state.value?.startedAt,
  (started, before) => {
    if (before && !started) {
      forget()
    }
  },
)

/**
 * A refusal speaks of the settings of its moment: once one of them changes, it no longer holds. With `every`, a
 * done answer goes too, where it quotes such a setting.
 */
function forgetRefusalWhen(settings: () => unknown[], outcome: Outcome<unknown>, every = false): void {
  watch(settings, (next, before) => {
    const changed = next.some((value, index) => value !== before[index])
    if (changed && outcome.value !== undefined && (every || outcome.value.kind !== 'done')) {
      outcome.value = undefined
    }
  })
}

forgetRefusalWhen(() => [page.settings.value?.messages?.maxLength], message)
// The answer of a posted GIF quotes the quota ("2 of 10 today"): beside a quota that a scenario froze, it would
// put two quotas on one panel.
forgetRefusalWhen(() => [page.settings.value?.gifs?.quotaPerDay, page.settings.value?.gifs?.enabled], gif, true)
forgetRefusalWhen(() => [page.settings.value?.poll?.enabled], vote)

async function act<TResult>(
  action: string,
  body: Record<string, string>,
  result: z.ZodType<TResult>,
  into: Outcome<TResult>,
  /** A done answer as a screen reader is told of it. */
  said: (result: TResult) => string,
): Promise<void> {
  // One action at a time: the answer of each carries the whole state.
  if (page.acting.value !== undefined) {
    return
  }

  const tenant = page.tenantKey.value
  const outcome = await page.act(action, body, result)
  // The visitor may have moved on to the other channel while the application answered.
  if (page.tenantKey.value === tenant) {
    into.value = outcome
    // The answer shows beside its control, in a block that comes with its text and so is no live region: the page
    // says it in the region of the layout.
    page.announce(outcome, said)
  }
}

const postMessage = (id: string) =>
  act(socialActions.messages, { message: id }, messageResultSchema, message, messageSaid)
const postGif = (name: string) => act(socialActions.gifs, { gif: name }, gifResultSchema, gif, gifSaid)
const castVote = (option: PollOption) =>
  act(socialActions.pollVotes, { option }, pollVoteResultSchema, vote, (cast) => cast.message)
</script>

<template>
  <AppShell :page="page">
    <template #default="{ tenant, settings, state, active }">
      <SocialCountdown :company="companyName(tenant)" :settings="settings" :marks="page.marks.value" :now="now" />
      <SocialChannel
        :settings="settings"
        :state="state"
        :active="active"
        :marks="page.marks.value"
        :choices="page.choices.value"
        :acting="page.acting.value"
        :result="message"
        :now="now"
        @post="postMessage"
      />
      <SocialGifs
        :settings="settings"
        :state="state"
        :active="active"
        :marks="page.marks.value"
        :acting="page.acting.value"
        :result="gif"
        @post="postGif"
      />
      <SocialPoll
        :settings="settings"
        :state="state"
        :active="active"
        :marks="page.marks.value"
        :acting="page.acting.value"
        :result="vote"
        @vote="castVote"
      />
    </template>
  </AppShell>
</template>
