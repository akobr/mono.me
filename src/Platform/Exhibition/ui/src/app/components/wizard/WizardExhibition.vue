<script setup lang="ts">
import { computed, nextTick, ref, shallowRef, useTemplateRef } from 'vue'
import { useSessionStore } from '@/stores/session'
import { errorMessage } from '@/utils/errors'
import { agreementLinks, exhibitionFacts, wizardTexts } from '@/utils/wizard'

/**
 * The exhibition step. Signed out, it says what the exhibition is and points to the account step. Signed in, it
 * shows the exhibition as the API offers it and joins it, which also creates the account: so the two facts about
 * hosting and sign-in stand above the button and the agreements below it. Whatever the API answers, the wizard goes
 * on: a closed exhibition and a failed join leave the applications and the scenarios as they are.
 */
defineEmits<{
  /** The visitor wants the account step. */
  account: []
}>()

const session = useSessionStore()
const texts = wizardTexts.exhibition

const joining = ref(false)
const joinError = shallowRef<unknown>()

/** What the step shows; one at a time. */
const view = computed(() => {
  if (session.status === 'loading') {
    return 'loading'
  }
  if (!session.isSignedIn) {
    return 'signedOut'
  }
  if (session.exhibitionState === 'closed') {
    return 'closed'
  }
  if (session.exhibitionState === 'error') {
    return 'exhibitionError'
  }
  if (session.accountState === 'error') {
    return 'accountError'
  }
  if (session.exhibitionState !== 'offered' || session.membership === 'unknown') {
    return 'loading'
  }
  return session.isMember ? 'member' : 'offer'
})

const content = useTemplateRef<HTMLElement>('content')

async function join() {
  if (joining.value) {
    return
  }

  joining.value = true
  joinError.value = undefined
  try {
    await session.join()
  } catch (error) {
    joinError.value = error
  } finally {
    joining.value = false
  }

  // The button was disabled while it worked, or is gone: the focus goes to what took its place, so a screen reader
  // says how the join ended and the keyboard goes on from there.
  await nextTick()
  content.value?.querySelector<HTMLElement>('[data-join-result]')?.focus()
}
</script>

<template>
  <div ref="content" class="mx-auto max-w-2xl space-y-5">
    <div class="space-y-2">
      <h2 tabindex="-1" class="flex items-center gap-2 text-lg font-semibold text-highlighted outline-none">
        <UIcon name="i-lucide-sparkles" class="size-5 shrink-0 text-primary" />
        {{ texts.heading }}
      </h2>
      <p class="text-sm">{{ texts.what }}</p>
    </div>

    <LoadingState v-if="view === 'loading'" :label="texts.loading" />

    <div v-else-if="view === 'signedOut'" class="flex flex-wrap items-center gap-3 rounded-lg bg-elevated/50 p-4">
      <p class="text-sm">{{ texts.signedOut }}</p>
      <UButton
        :label="texts.toAccount"
        icon="i-lucide-arrow-left"
        color="neutral"
        variant="outline"
        size="sm"
        @click="$emit('account')"
      />
    </div>

    <UAlert
      v-else-if="view === 'closed'"
      data-join-result
      tabindex="-1"
      color="neutral"
      variant="subtle"
      icon="i-lucide-door-closed"
      :title="texts.closed.title"
      :description="texts.closed.text"
    />

    <ErrorState
      v-else-if="view === 'exhibitionError'"
      :error="session.exhibitionError"
      :title="texts.notLoaded"
      compact
      @retry="session.loadExhibition()"
    />

    <ErrorState
      v-else-if="view === 'accountError'"
      :error="session.accountError"
      title="Your account did not load"
      compact
      @retry="session.loadAccount()"
    />

    <div
      v-else-if="view === 'member'"
      class="space-y-3 rounded-lg bg-success/10 p-4 ring ring-success/25 ring-inset"
      data-test="member"
    >
      <h3
        data-join-result
        tabindex="-1"
        class="flex items-center gap-2 text-base font-semibold text-highlighted outline-none"
      >
        <UIcon name="i-lucide-party-popper" class="size-5 shrink-0 text-success" />
        {{ texts.member.title }}
      </h3>
      <p class="text-sm">{{ texts.member.text }}</p>
      <div v-if="session.adminLinks" class="flex flex-wrap gap-2">
        <UButton
          :to="session.adminLinks.exhibition"
          target="_blank"
          :label="texts.member.exhibition"
          trailing-icon="i-lucide-external-link"
          color="neutral"
          variant="outline"
          size="sm"
        />
        <UButton
          :to="session.adminLinks.stage"
          target="_blank"
          :label="texts.member.stage"
          trailing-icon="i-lucide-external-link"
          color="neutral"
          variant="outline"
          size="sm"
        />
      </div>
      <p class="text-sm text-muted">{{ texts.member.note }}</p>
    </div>

    <div v-else class="space-y-4" data-test="offer">
      <!-- The description is the project's, written by its owner: rendered as text. -->
      <p v-if="session.exhibition?.description" class="rounded-lg bg-elevated/50 p-4 text-sm">
        {{ session.exhibition.description }}
      </p>

      <ul class="space-y-2">
        <li v-for="fact in exhibitionFacts" :key="fact.text" class="space-y-0.5 text-sm">
          <p>{{ fact.text }}</p>
          <p class="flex flex-wrap gap-x-4">
            <a
              v-for="link in fact.links"
              :key="link.to"
              :href="link.to"
              target="_blank"
              rel="noopener"
              class="text-primary underline"
              >{{ link.label }}</a
            >
          </p>
        </li>
      </ul>

      <UAlert
        v-if="joinError !== undefined"
        role="alert"
        color="error"
        variant="subtle"
        icon="i-lucide-circle-alert"
        :title="texts.failed.title"
        :description="errorMessage(joinError)"
      />

      <UButton
        data-join-result
        :label="joinError !== undefined ? texts.failed.retry : texts.join"
        :icon="joinError !== undefined ? 'i-lucide-rotate-cw' : 'i-lucide-sparkles'"
        size="lg"
        :loading="joining"
        @click="join"
      />

      <p class="text-xs text-muted">
        {{ texts.agreementStart }}
        <a :href="agreementLinks.license.to" target="_blank" rel="noopener" class="text-primary underline">{{
          agreementLinks.license.label
        }}</a>
        {{ texts.agreementAnd }}
        <a :href="agreementLinks.dataProcessing.to" target="_blank" rel="noopener" class="text-primary underline">{{
          agreementLinks.dataProcessing.label
        }}</a
        >.
      </p>
    </div>
  </div>
</template>
