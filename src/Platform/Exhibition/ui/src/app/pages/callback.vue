<script setup lang="ts">
import { watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useSessionStore } from '@/stores/session'
import { wizardLocation } from '@/utils/wizard'

/**
 * The return from AuthKit. The app is mounted before the sign-in has booted, so the page waits for the session:
 * authkit-js exchanges the code while it boots. Then it goes back to where the visitor was; a sign-in that did not
 * complete goes to the account step with the reason.
 */
const route = useRoute()
const router = useRouter()
const session = useSessionStore()

// Read before the session boots: AuthKit takes its parameters out of the address.
const first = (value: unknown) => (Array.isArray(value) ? value[0] : value)
const failure = first(route.query.error_description) ?? first(route.query.error)

watch(
  () => session.status,
  (status) => {
    if (status === 'loading') {
      return
    }

    if (typeof failure === 'string' || status !== 'signedIn') {
      const error =
        typeof failure === 'string' ? failure : (session.unavailableReason ?? 'The sign-in did not complete.')
      void router.replace({ path: '/', query: { step: 'account', error } })
      return
    }

    void router.replace(session.consumeReturnTo() ?? wizardLocation('account'))
  },
  { immediate: true },
)
</script>

<template>
  <LoadingState label="Signing you in…" />
</template>
