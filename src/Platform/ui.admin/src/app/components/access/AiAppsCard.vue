<script setup lang="ts">
import { computed, ref } from 'vue'
import { useNow } from '@vueuse/core'
import { useQueryClient } from '@tanstack/vue-query'
import { getRole, isNotFound, revokeWriteConsent, type WriteConsent } from '@42for.net/2splatform.sdk'
import { useGetWriteConsents } from '@42for.net/2splatform.sdk/vue-query'
import { offersWriteConsents } from '@/boot/state'
import { invalidateAiApps } from '@/queries/invalidation'
import { useSessionStore } from '@/stores/session'
import { aiAppsCardTexts as texts, hasEndedSince, projectKeyOf } from '@/utils/ai-apps'
import { errorMessage, writeFailureTitle } from '@/utils/errors'

/**
 * The client apps the person let write, each in one project until a time (424-335), with Revoke, which counts from the
 * next request of the app. Nothing where the deployment offers no write consents.
 */
const offered = offersWriteConsents()
const session = useSessionStore()
const queryClient = useQueryClient()
const toast = useToast()

const consents = useGetWriteConsents({ query: { meta: { silent: true }, enabled: offered } })
const now = useNow({ interval: 60_000 })
// The API lists none that ended; one may end while the page is open.
const items = computed(() =>
  (consents.data.value ?? []).filter(
    (consent) => !hasEndedSince(consent.ExpiresAt, consents.dataUpdatedAt.value, now.value),
  ),
)

/** The project's first page; none for a project the person has left, where the consent lasts to its end. */
const linkOf = (consent: WriteConsent) =>
  getRole(session.accessMap, projectKeyOf(consent)) === 'None'
    ? undefined
    : `/${consent.Organization}/${consent.Project}/default/annotations`

const open = ref(false)
const chosen = ref<WriteConsent>()
const revoking = ref(false)

function ask(consent: WriteConsent) {
  chosen.value = consent
  open.value = true
}

async function revoke() {
  const consent = chosen.value
  if (!consent || revoking.value) {
    return
  }

  revoking.value = true
  try {
    await revokeWriteConsent(consent.Id)
    toast.add({ title: texts.revoked, color: 'success', icon: 'i-lucide-check' })
    open.value = false
  } catch (error) {
    if (isNotFound(error)) {
      // It ended, or another tab revoked it: the app may not write any more, which is what the person wants.
      toast.add({ title: texts.ended, color: 'neutral', icon: 'i-lucide-info' })
      open.value = false
    } else {
      toast.add({
        title: writeFailureTitle(error, texts.revokeFailed),
        description: errorMessage(error),
        color: 'error',
      })
    }
  } finally {
    revoking.value = false
  }
  await invalidateAiApps(queryClient, projectKeyOf(consent))
}
</script>

<template>
  <UCard v-if="offered" :ui="{ body: 'p-0 sm:p-0' }" data-ai-apps>
    <template #header>
      <h2 class="font-semibold">{{ texts.heading }}</h2>
      <p class="mt-1 text-sm text-muted">{{ texts.description }}</p>
    </template>

    <LoadingState v-if="consents.isPending.value" />
    <div v-else-if="consents.isError.value" class="p-4">
      <ErrorState :error="consents.error.value" :title="texts.loadFailed" compact @retry="consents.refetch()" />
    </div>
    <ul v-else class="divide-y divide-default">
      <li v-for="consent in items" :key="consent.Id" class="flex items-start gap-3 px-4 py-2.5 text-sm">
        <UIcon name="i-lucide-bot" class="mt-0.5 size-4 shrink-0 text-muted" />
        <div class="min-w-0 flex-1 space-y-0.5">
          <p class="font-mono wrap-anywhere">
            <RouterLink v-if="linkOf(consent)" :to="linkOf(consent)!" class="hover:underline">{{
              projectKeyOf(consent)
            }}</RouterLink>
            <template v-else>{{ projectKeyOf(consent) }}</template>
          </p>
          <!-- The app names itself: plain text, never a link. -->
          <p :id="`app-${consent.Id}`" class="font-mono text-xs wrap-anywhere text-muted [font-variant-ligatures:none]">
            {{ consent.ClientId }}
          </p>
          <p class="text-xs text-muted">
            Allowed <RelativeTime :value="consent.GivenAt" /> · ends <RelativeTime :value="consent.ExpiresAt" />
          </p>
        </div>
        <UButton
          :label="texts.revoke"
          :aria-label="`${texts.revoke} ${projectKeyOf(consent)}`"
          :aria-describedby="`app-${consent.Id}`"
          color="error"
          variant="ghost"
          size="xs"
          @click="ask(consent)"
        />
      </li>
      <li v-if="items.length === 0" class="px-4 py-3 text-sm text-muted">{{ texts.none }}</li>
    </ul>

    <template #footer>
      <p class="text-sm text-muted">{{ texts.trusted }}</p>
    </template>
  </UCard>

  <ConfirmDialog
    v-if="chosen"
    v-model:open="open"
    :title="texts.revokeTitle(projectKeyOf(chosen))"
    :description="texts.revokeDescription"
    :confirm-label="texts.revoke"
    :loading="revoking"
    @confirm="revoke"
  >
    <p class="ph-no-capture font-mono text-sm wrap-anywhere [font-variant-ligatures:none]">{{ chosen.ClientId }}</p>
  </ConfirmDialog>
</template>
