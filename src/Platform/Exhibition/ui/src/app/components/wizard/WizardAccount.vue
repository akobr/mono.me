<script setup lang="ts">
import { ref } from 'vue'
import { useEventListener } from '@vueuse/core'
import { useSessionStore } from '@/stores/session'
import { wizardTexts } from '@/utils/wizard'

/**
 * The account step: the only place that starts a sign-in. Create an account is the sign-up of AuthKit, I have one
 * its sign-in; both come back to `returnTo`, this step, where the person's name stands. The step can be skipped.
 */
const props = defineProps<{
  /** Where the sign-in returns to: this step, with the target of the wizard when it has one. */
  returnTo: string
  /** Why the last sign-in did not complete, from the callback. */
  error?: string
  /** A target waits for the account: the step says that the visitor goes back to it. */
  hasTarget?: boolean
}>()

const session = useSessionStore()
const texts = wizardTexts.account

/** Which button started the redirect: it spins until the page leaves. */
const redirecting = ref<'signUp' | 'signIn'>()

// Back from the sign-in page, a browser shows this page again from its back/forward cache, as it was when it left:
// with a redirect that is long over. The buttons work again.
useEventListener(window, 'pageshow', (event: PageTransitionEvent) => {
  if (event.persisted) {
    redirecting.value = undefined
  }
})

async function start(kind: 'signUp' | 'signIn') {
  redirecting.value = kind
  try {
    await (kind === 'signUp' ? session.signUp(props.returnTo) : session.signIn(props.returnTo))
  } catch {
    // The redirect did not start; the buttons work again.
    redirecting.value = undefined
  }
}
</script>

<template>
  <div class="mx-auto max-w-2xl space-y-5">
    <div class="space-y-2">
      <h2 tabindex="-1" class="flex items-center gap-2 text-lg font-semibold text-highlighted outline-none">
        <UIcon name="i-lucide-user-round-plus" class="size-5 shrink-0 text-primary" />
        {{ texts.heading }}
      </h2>
      <p class="text-sm text-muted">{{ texts.text }}</p>
    </div>

    <UAlert
      v-if="error"
      role="alert"
      color="error"
      variant="subtle"
      icon="i-lucide-circle-alert"
      :title="texts.failed"
      :description="error"
    />

    <LoadingState v-if="session.status === 'loading'" :label="texts.loading" />

    <UAlert
      v-else-if="session.status === 'unavailable'"
      role="alert"
      color="warning"
      variant="subtle"
      icon="i-lucide-wifi-off"
      :title="texts.unavailable.title"
      :description="`${texts.unavailable.text} ${session.unavailableReason ?? ''}`.trim()"
      :actions="[
        {
          label: texts.unavailable.retry,
          icon: 'i-lucide-rotate-cw',
          color: 'neutral',
          variant: 'outline',
          onClick: () => void session.retry(),
        },
      ]"
    />

    <!-- The name is personal data: it is rendered as text. -->
    <div v-else-if="session.user" class="space-y-3 rounded-lg bg-elevated/50 p-4" data-test="signed-in">
      <div class="flex items-center gap-3">
        <UAvatar :src="session.user.pictureUrl" :alt="session.user.name" size="md" />
        <div class="min-w-0">
          <p class="font-medium text-highlighted">{{ texts.signedIn(session.user.name) }}</p>
          <!-- With a target the way back leads through the join: the step says so, or nothing would point there. -->
          <p class="text-sm text-muted" data-test="signed-in-next">
            {{ hasTarget ? texts.signedInNextTarget : texts.signedInNext }}
          </p>
        </div>
      </div>
      <UButton
        :label="texts.signOut"
        icon="i-lucide-log-out"
        color="neutral"
        variant="outline"
        size="sm"
        @click="session.signOut()"
      />
    </div>

    <template v-else>
      <div class="flex flex-wrap gap-2">
        <UButton
          :label="texts.create"
          icon="i-lucide-user-round-plus"
          size="lg"
          :loading="redirecting === 'signUp'"
          :disabled="redirecting !== undefined"
          @click="start('signUp')"
        />
        <UButton
          :label="texts.have"
          icon="i-lucide-log-in"
          size="lg"
          color="neutral"
          variant="outline"
          :loading="redirecting === 'signIn'"
          :disabled="redirecting !== undefined"
          @click="start('signIn')"
        />
      </div>
      <p class="text-sm">{{ texts.authenticator }}</p>
      <p v-if="hasTarget" class="text-sm">{{ wizardTexts.target }}</p>
    </template>

    <p v-if="!session.user" class="text-sm text-muted">{{ texts.skip }}</p>
  </div>
</template>
