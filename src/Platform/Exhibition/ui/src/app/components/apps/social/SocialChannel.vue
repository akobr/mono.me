<script setup lang="ts">
import { computed, ref, useId } from 'vue'
import type { ActResult } from '@/composables/useAppPage'
import { useTick } from '@/composables/useTick'
import type { ValueMarks } from '@/utils/changes'
import { formatAgo } from '@/utils/values'
import { editMinutesLeft, messageFate, parseTime } from './social-logic'
import {
  socialActions,
  type MessageResult,
  type SocialChoices,
  type SocialSettings,
  type SocialState,
} from './social-schemas'
import { socialTexts } from './social-texts'

/**
 * The channel of a tenant, as a small chat: the workspace's default channels as a sidebar (scenery, not
 * navigation), the pinned messages, the welcome message and the icebreaker from the application, the visitor's own
 * messages with the channel's default reaction, and a composer that offers the application's canned messages as
 * buttons. There is no text field: nothing a visitor types reaches a channel.
 *
 * Every part names the setting that decides it. The composer says beforehand what the channel will do with each
 * message (mask the rude one, refuse a long one); the application then decides, and its answer is shown below.
 */
const props = defineProps<{
  settings: SocialSettings
  state: SocialState
  /** False for a tenant that is not Active: everything shows, nothing can be posted. */
  active: boolean
  marks: ValueMarks
  /** The canned messages of GET /api/app; undefined until they came. */
  choices: SocialChoices | undefined
  /** The action of the page that is on its way. */
  acting: string | undefined
  /** What the last message came to. */
  result: ActResult<MessageResult, SocialState> | undefined
  /** The application's time in milliseconds; undefined before its first answer. */
  now: () => number | undefined
}>()

const emit = defineEmits<{ post: [message: string] }>()

/** How many of the visitor's messages the channel shows. */
const shownMessages = 5

const texts = socialTexts.channel
const composer = socialTexts.composer
const tick = useTick()
const feedId = useId()
const pinnedId = useId()
const composerId = useId()

const application = computed(() => props.settings.application.name ?? 'ScorpioSlack')
const channel = computed(() => props.settings.channel)
const defaults = computed(() => props.settings.channels?.defaults ?? [])
/** The tenant's own channel is not always one of the workspace's defaults; then it stands above them. */
const ownIsDefault = computed(() => channel.value !== undefined && defaults.value.includes(channel.value))
const pinned = computed(() => props.settings.pinned ?? [])
const reaction = computed(() => props.settings.reactions?.default)

/** The visitor's messages with what the clock says about each, oldest first as the application keeps them. */
const messages = computed(() => {
  // Read with every tick: the application's clock is no ref.
  void tick.value
  const now = props.now()

  return props.state.messages.map((message, position) => {
    const at = parseTime(message.at) ?? Date.parse(message.at)
    return {
      ...message,
      position,
      ago: now === undefined || Number.isNaN(at) ? undefined : formatAgo(now - at),
      editLeft: editMinutesLeft(Number.isNaN(at) ? undefined : at, props.settings.messages?.editWindowMinutes, now),
    }
  })
})

/** The channel shows the latest few; the application keeps twenty, and a page of them would bury the composer. */
const shown = computed(() => messages.value.slice(-shownMessages))
const earlier = computed(() => messages.value.length - shown.value.length)

const offered = computed(() =>
  (props.choices?.messages ?? []).map((choice) => ({ ...choice, fate: messageFate(choice, props.settings) })),
)

// Which button was pressed, for its spinner: `acting` only says that a message is on its way.
const pressed = ref<string>()

function post(id: string): void {
  // A held button keeps the keyboard's focus, which a disabled one would lose; so it is this that ignores the press.
  if (props.acting !== undefined) {
    return
  }
  pressed.value = id
  emit('post', id)
}

const done = computed(() => (props.result?.kind === 'done' ? props.result.result : undefined))

/** What the application did with the last message, in the page's words. */
const posted = computed(() => {
  const result = done.value
  return result === undefined
    ? undefined
    : [
        composer.posted(result.channel),
        result.masked ? composer.postedMasked : undefined,
        result.reaction ? composer.postedReaction(result.reaction) : undefined,
      ]
        .filter((sentence) => sentence !== undefined)
        .join(' ')
})
</script>

<template>
  <AppPanel
    :title="channel ?? texts.unnamed"
    icon="i-lucide-messages-square"
    :description="texts.lead(application)"
    data-test="social-channel"
  >
    <template #actions>
      <UBadge
        v-if="settings.members !== undefined"
        :label="texts.members(settings.members)"
        icon="i-lucide-users"
        color="neutral"
        variant="subtle"
        data-test="channel-members"
      />
    </template>

    <p class="flex flex-wrap items-baseline gap-x-3 gap-y-1">
      <SocialSetting path="channel" :marks="marks" />
      <SocialSetting path="members" :marks="marks" />
    </p>

    <div class="mt-3 grid gap-4 sm:grid-cols-[13rem_minmax(0,1fr)]">
      <!-- The workspace's sidebar. Scenery: a tenant is one channel, so nothing here leads anywhere. -->
      <div class="min-w-0" data-test="channel-sidebar">
        <BrandFill v-slot="{ chipStyle, neutral }" :color="settings.branding.primaryColor" class="rounded-lg p-3">
          <h4 class="text-xs font-semibold uppercase tracking-wide">{{ texts.sidebar.heading }}</h4>
          <ul class="mt-2 flex flex-wrap gap-1 sm:flex-col sm:flex-nowrap sm:gap-0.5">
            <li
              v-if="channel !== undefined && !ownIsDefault"
              class="rounded-md px-2 py-1 text-sm font-semibold wrap-anywhere"
              :class="neutral ? 'bg-inverted text-inverted' : undefined"
              :style="chipStyle"
              aria-current="true"
              data-test="sidebar-current"
            >
              {{ channel }} <span class="sr-only">({{ texts.sidebar.here }})</span>
            </li>
            <li
              v-for="name in defaults"
              :key="name"
              class="rounded-md px-2 py-1 text-sm wrap-anywhere"
              :class="
                name === channel ? ['font-semibold', neutral ? 'bg-inverted text-inverted' : undefined] : 'font-medium'
              "
              :style="name === channel ? chipStyle : undefined"
              :aria-current="name === channel ? 'true' : undefined"
              :data-test="name === channel ? 'sidebar-current' : undefined"
            >
              {{ name }} <span v-if="name === channel" class="sr-only">({{ texts.sidebar.here }})</span>
            </li>
          </ul>
        </BrandFill>
        <p class="mt-1.5"><SocialSetting path="channels.defaults" :marks="marks" /></p>
        <p class="text-xs text-muted">{{ texts.sidebar.note }}</p>
      </div>

      <div class="min-w-0 space-y-4">
        <section :aria-labelledby="pinnedId" data-test="channel-pinned">
          <h4 :id="pinnedId" class="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-muted">
            <UIcon name="i-lucide-pin" class="size-3.5 shrink-0" aria-hidden="true" />
            {{ texts.pinned.heading }}
          </h4>
          <ul v-if="pinned.length > 0" class="mt-1.5 space-y-1">
            <li
              v-for="(text, index) in pinned"
              :key="index"
              class="rounded-md border-s-2 border-accented bg-elevated/60 px-3 py-1.5 text-sm text-default wrap-anywhere"
            >
              {{ text }}
            </li>
          </ul>
          <p v-else class="mt-1.5 text-sm text-muted">{{ texts.pinned.none }}</p>
          <p class="mt-1"><SocialSetting path="pinned" :marks="marks" /></p>
        </section>

        <section :aria-labelledby="feedId" data-test="channel-feed">
          <h4 :id="feedId" class="sr-only">{{ texts.feed }}</h4>
          <ol class="space-y-3">
            <!-- What the application says by itself: the welcome of the Company, the icebreaker of the Department. -->
            <li v-if="settings.welcomeMessage" class="flex gap-3" data-test="message-welcome">
              <span
                class="flex size-8 shrink-0 items-center justify-center rounded-lg bg-elevated text-toned ring-1 ring-default"
                aria-hidden="true"
              >
                <UIcon name="i-lucide-bot" class="size-4.5" />
              </span>
              <div class="min-w-0 flex-1">
                <p class="flex flex-wrap items-baseline gap-x-1.5 text-sm">
                  <span class="font-semibold text-highlighted">{{ application }}</span>
                  <span class="text-muted">{{ texts.welcome }}</span>
                </p>
                <p class="text-sm text-default wrap-anywhere">{{ settings.welcomeMessage }}</p>
                <p><SocialSetting path="welcomeMessage" :marks="marks" /></p>
              </div>
            </li>
            <li v-if="settings.icebreaker" class="flex gap-3" data-test="message-icebreaker">
              <span
                class="flex size-8 shrink-0 items-center justify-center rounded-lg bg-elevated text-toned ring-1 ring-default"
                aria-hidden="true"
              >
                <UIcon name="i-lucide-ice-cream-cone" class="size-4.5" />
              </span>
              <div class="min-w-0 flex-1">
                <p class="flex flex-wrap items-baseline gap-x-1.5 text-sm">
                  <span class="font-semibold text-highlighted">{{ application }}</span>
                  <span class="text-muted">{{ texts.icebreaker }}</span>
                </p>
                <p class="text-sm text-default wrap-anywhere">{{ settings.icebreaker }}</p>
                <p><SocialSetting path="icebreaker" :marks="marks" /></p>
              </div>
            </li>

            <li v-if="earlier > 0" class="text-xs text-muted" data-test="messages-earlier">
              {{ texts.earlier(earlier) }}
            </li>
            <!-- The visitor's own messages. The id of a canned message repeats, so the position is the key. -->
            <li
              v-for="message in shown"
              :key="message.position"
              class="social-message flex gap-3"
              data-test="message"
              :data-message-id="message.id"
              :data-masked="message.masked ? 'true' : undefined"
            >
              <span
                class="flex size-8 shrink-0 items-center justify-center rounded-lg bg-inverted text-inverted"
                aria-hidden="true"
              >
                <UIcon name="i-lucide-user-round" class="size-4.5" />
              </span>
              <div class="min-w-0 flex-1">
                <p class="flex flex-wrap items-baseline gap-x-2 text-sm">
                  <span class="font-semibold text-highlighted">{{ texts.you }}</span>
                  <span v-if="message.ago" class="text-xs text-muted">{{ message.ago }}</span>
                  <span v-if="message.editLeft !== undefined" class="text-xs text-muted" data-test="message-edit">
                    {{ message.editLeft > 0 ? texts.editable(message.editLeft) : texts.editClosed }}
                  </span>
                </p>
                <p class="text-sm text-default wrap-anywhere" data-test="message-text">{{ message.text }}</p>
                <p class="mt-1 flex flex-wrap items-center gap-2">
                  <span
                    v-if="reaction"
                    class="inline-flex max-w-40 items-center gap-1 rounded-full bg-elevated px-2 py-0.5 text-xs text-default ring-1 ring-default"
                    data-test="message-reaction"
                  >
                    <span class="sr-only">{{ texts.reacted }}</span>
                    <span class="truncate">{{ reaction }}</span>
                    <span class="font-medium tabular-nums" aria-hidden="true">1</span>
                  </span>
                  <span
                    v-if="message.masked"
                    class="inline-flex items-center gap-1 text-xs font-medium text-toned"
                    data-test="message-masked"
                  >
                    <UIcon name="i-lucide-eye-off" class="size-3.5 shrink-0" aria-hidden="true" />
                    {{ texts.masked }}
                  </span>
                </p>
              </div>
            </li>
          </ol>

          <p
            v-if="messages.length === 0"
            class="mt-3 rounded-md border border-dashed border-accented px-3 py-2 text-sm text-muted"
            data-test="channel-empty"
          >
            {{ texts.empty }}
          </p>
          <p class="mt-2 flex flex-wrap items-baseline gap-x-1.5 gap-y-1 text-xs text-muted">
            {{ texts.reaction }}
            <SocialSetting path="reactions.default" :marks="marks">{{ reaction ?? socialTexts.notSet }}</SocialSetting>
          </p>
          <p class="mt-1 flex flex-wrap items-baseline gap-x-1.5 gap-y-1 text-xs text-muted">
            {{ texts.editWindow }}
            <SocialSetting path="messages.editWindowMinutes" :marks="marks">
              {{ settings.messages?.editWindowMinutes ?? socialTexts.notSet }}
            </SocialSetting>
          </p>
          <p class="mt-1 text-xs text-muted">{{ texts.kept(application) }}</p>
        </section>

        <section
          :aria-labelledby="composerId"
          class="rounded-lg bg-elevated/60 p-3 ring-1 ring-default"
          data-test="channel-composer"
        >
          <h4 :id="composerId" class="text-sm font-semibold text-highlighted">{{ composer.heading }}</h4>
          <p class="text-sm text-muted">{{ active ? composer.lead(application) : socialTexts.closed(application) }}</p>

          <p v-if="!choices" class="mt-2 text-sm text-muted" data-test="composer-loading">
            {{ composer.loading(application) }}
          </p>
          <ul v-else class="mt-2 space-y-1.5">
            <li v-for="choice in offered" :key="choice.id">
              <component
                :is="active ? 'button' : 'div'"
                :type="active ? 'button' : undefined"
                class="group flex w-full items-start gap-3 rounded-md px-3 py-2 text-start"
                :class="
                  active
                    ? 'bg-default ring-1 ring-accented transition-colors hover:bg-elevated focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary aria-disabled:cursor-progress'
                    : 'border border-dashed border-accented'
                "
                :aria-disabled="active && acting !== undefined ? 'true' : undefined"
                :aria-busy="active && acting === socialActions.messages && pressed === choice.id ? 'true' : undefined"
                :data-message="choice.id"
                :data-fate="choice.fate"
                @click="active ? post(choice.id) : undefined"
              >
                <span class="min-w-0 flex-1">
                  <span class="line-clamp-2 text-sm text-default wrap-anywhere">{{ choice.text }}</span>
                  <span class="mt-1 flex flex-wrap items-center gap-x-2 gap-y-0.5 text-xs text-muted">
                    <span>{{ composer.characters(choice.text.length) }}</span>
                    <span
                      v-if="choice.rude"
                      class="inline-flex items-center gap-1 font-semibold text-toned"
                      data-test="rude"
                    >
                      <UIcon name="i-lucide-flame" class="size-3.5 shrink-0" aria-hidden="true" />
                      {{ composer.rude }}
                    </span>
                    <span v-if="choice.rude || choice.fate === 'tooLong'" data-test="fate">{{
                      composer.fate[choice.fate]
                    }}</span>
                  </span>
                </span>
                <UIcon
                  v-if="active"
                  :name="
                    acting === socialActions.messages && pressed === choice.id
                      ? 'i-lucide-loader-circle'
                      : 'i-lucide-send'
                  "
                  class="mt-0.5 size-4 shrink-0 text-muted group-hover:text-default"
                  :class="acting === socialActions.messages && pressed === choice.id ? 'animate-spin' : undefined"
                  aria-hidden="true"
                />
              </component>
            </li>
          </ul>

          <p class="mt-2 flex flex-wrap items-baseline gap-x-3 gap-y-1">
            <SocialSetting path="moderation.profanityFilter" :marks="marks">
              {{ settings.moderation?.profanityFilter ?? socialTexts.notSet }}
            </SocialSetting>
            <SocialSetting path="messages.maxLength" :marks="marks">
              {{ settings.messages?.maxLength ?? socialTexts.notSet }}
            </SocialSetting>
          </p>

          <!-- The application's answer: what it posted, or why it did not. -->
          <p v-if="done" role="status" class="mt-2 flex items-start gap-2 text-sm text-default" data-test="post-result">
            <UIcon name="i-lucide-circle-check" class="mt-0.5 size-4 shrink-0 text-success" aria-hidden="true" />
            <span>{{ posted }}</span>
          </p>
          <ActNotice class="mt-2" :result="result" />
        </section>
      </div>
    </div>
  </AppPanel>
</template>

<style scoped>
/* A message steps in when it is posted. Only its position moves, so its text is readable all the way. Reduced
   motion ends it at once (main.css): the message is simply there. */
@keyframes message-in {
  from {
    transform: translateY(0.375rem);
  }
}

.social-message {
  animation: message-in 0.25s ease-out 1;
}
</style>
