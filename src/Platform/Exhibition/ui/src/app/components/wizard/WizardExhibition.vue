<script setup lang="ts">
import { computed, nextTick, ref, shallowRef, useTemplateRef } from 'vue'
import { useSessionStore } from '@/stores/session'
import { isSignUpComplete, signUpErrors, signUpLineSegments, type SignUpAnswer } from '@/utils/agreements'
import { errorMessage } from '@/utils/errors'
import { exhibitionFacts, wizardTexts } from '@/utils/wizard'

/**
 * The exhibition step. Signed out, it says what the exhibition is and points to the account step. Signed in, it
 * shows the exhibition as the API offers it and joins it, which also creates the account: so the two facts about
 * hosting and sign-in stand above the button and the agreements below it. A join that creates the account accepts the
 * agreements of the deployment: the step then asks how the person signs up and their age above the button, sends
 * nothing until both are answered, and the line below the button follows the answer. A person with an account is
 * asked nothing. Whatever the API answers, the wizard goes on: a closed exhibition and a failed join leave the
 * applications and the scenarios as they are.
 */
defineEmits<{
  /** The visitor wants the account step. */
  account: []
}>()

const session = useSessionStore()
const texts = wizardTexts.exhibition

const agreementTexts = texts.agreements

const joining = ref(false)
const joinError = shallowRef<unknown>()

// How the person signs up and their age, asked while the join would create the account. A missing answer shows its
// error from the first try on.
const answer = ref<SignUpAnswer>({ ageConfirmed: false })
const answerTried = ref(false)
const answerErrors = computed(() => (answerTried.value ? signUpErrors(answer.value) : {}))
const signUpFields = useTemplateRef<{ focusFirstMissing: () => void }>('signUpFields')
/** The line of the agreements for the answer, part by part, the documents as the links of the deployment. */
const lineSegments = computed(() =>
  session.asksAgreements && session.agreements ? signUpLineSegments(answer.value.signedUpAs, session.agreements) : [],
)

/**
 * The agreements of a missing account are not known: their first load failed, or a reload of versions that changed
 * did, which keeps the old ones. The join waits for Retry: it would send no versions, or outdated ones.
 */
const agreementsMissing = computed(
  () =>
    session.membership === 'missing' && (session.agreementsState === 'error' || session.agreementsError !== undefined),
)
/** The API refused the versions that the step showed: they changed since it loaded them. */
const agreementsChanged = ref(false)
const retryingAgreements = ref(false)

async function retryAgreements() {
  retryingAgreements.value = true
  try {
    await session.loadAgreements(true)
  } finally {
    retryingAgreements.value = false
  }
}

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
  // The agreements of a missing account are on their way: the offer waits, so the question never pops in under it.
  if (
    session.membership === 'missing' &&
    (session.agreementsState === 'unknown' || session.agreementsState === 'loading')
  ) {
    return 'loading'
  }
  return session.isMember ? 'member' : 'offer'
})

const content = useTemplateRef<HTMLElement>('content')

async function join() {
  if (joining.value || agreementsMissing.value) {
    return
  }

  // A missing answer sends nothing: its error shows, and the focus goes to it.
  if (session.asksAgreements && !isSignUpComplete(answer.value)) {
    answerTried.value = true
    await nextTick()
    signUpFields.value?.focusFirstMissing()
    return
  }

  joining.value = true
  joinError.value = undefined
  agreementsChanged.value = false
  try {
    const result = await session.join(answer.value)
    // A reload that failed keeps the old versions: the step shows that failure with Retry instead.
    agreementsChanged.value = result === 'agreementsChanged' && session.agreementsError === undefined
  } catch (error) {
    joinError.value = error
  } finally {
    joining.value = false
  }

  // The button was disabled while it worked, or is gone: the focus goes to what took its place, so a screen reader
  // says how the join ended and the keyboard goes on from there.
  await nextTick()
  const result =
    content.value?.querySelector<HTMLElement>('[data-join-result]:not(:disabled)') ??
    // The button waits for the agreements: the way on is their Retry.
    content.value?.querySelector<HTMLElement>('[data-test="agreements-not-loaded"] button')
  result?.focus()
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

      <WizardSignUp v-if="session.asksAgreements" ref="signUpFields" v-model="answer" :errors="answerErrors" />

      <UAlert
        v-if="agreementsMissing"
        data-test="agreements-not-loaded"
        role="alert"
        color="warning"
        variant="subtle"
        icon="i-lucide-circle-alert"
        :title="agreementTexts.notLoaded"
        :description="errorMessage(session.agreementsError)"
        :actions="[
          {
            label: agreementTexts.retry,
            icon: 'i-lucide-rotate-cw',
            loading: retryingAgreements,
            onClick: () => retryAgreements(),
          },
        ]"
      />
      <UAlert
        v-if="agreementsChanged"
        data-test="agreements-changed"
        role="alert"
        color="warning"
        variant="subtle"
        icon="i-lucide-circle-alert"
        :description="agreementTexts.changed"
      />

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
        :disabled="agreementsMissing"
        @click="join"
      />

      <!-- The join that creates the account accepts the agreements, so they stand below its button: the current
           versions of the deployment as links, and the line follows the answer. A person with an account, and a
           deployment that asks for none, have no line. -->
      <p v-if="lineSegments.length > 0" class="text-xs text-muted" aria-live="polite" data-test="sign-up-line">
        <template v-for="(segment, index) in lineSegments" :key="index"
          ><a v-if="segment.url" :href="segment.url" target="_blank" rel="noopener" class="text-primary underline">{{
            segment.text
          }}</a
          ><template v-else>{{ segment.text }}</template></template
        >
      </p>
    </div>
  </div>
</template>
