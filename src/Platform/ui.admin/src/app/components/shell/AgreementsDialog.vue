<script setup lang="ts">
import { computed, ref, shallowRef, watch } from 'vue'
import { acceptAgreements, isAgreementVersionsOutdated } from '@42for.net/2splatform.sdk'
import { useSessionStore } from '@/stores/session'
import { agreementDocuments, agreementsDialogTexts as texts, versionsOf } from '@/utils/agreements'
import { errorMessage } from '@/utils/errors'

/**
 * The one-time question of an account that hasn't accepted the current agreements (424-279): one created before them,
 * through an invitation, or before a new version. It can't be dismissed: the account accepts, or signs out. The guard
 * loads the account and the agreements before the first page renders, so the question shows with the shell, and a
 * failed load of the agreements asks nothing until a later navigation loads them.
 */
const session = useSessionStore()

const accepting = ref(false)
const failure = shallowRef<unknown>()
/** The API refused the versions shown: a newer version came out while the question was open. */
const changedAgain = ref(false)

// An account that accepted earlier versions is told that they changed. Taken when the question opens: the account that
// an acceptance returns has an entry, and the title must not change while the question closes.
const first = ref(true)
watch(
  () => session.agreementsDue,
  (due) => {
    if (due) {
      first.value = (session.account?.Agreements ?? []).length === 0
    }
  },
  { immediate: true },
)
const title = computed(() => (first.value ? texts.firstTitle : texts.changedTitle))
const description = computed(() => (first.value ? texts.firstDescription : texts.changedDescription))
const documents = computed(() => agreementDocuments(session.agreements))

async function accept() {
  const versions = versionsOf(session.agreements)
  if (accepting.value || !versions) {
    return
  }

  accepting.value = true
  failure.value = undefined
  changedAgain.value = false
  try {
    // The account with its new acceptance closes the question.
    session.setAccount(await acceptAgreements(versions))
  } catch (error) {
    if (isAgreementVersionsOutdated(error)) {
      // The question shows the new versions; the person reads them and accepts again. A reload that fails keeps the
      // versions shown, and says why.
      await session.loadAgreements(true)
      if (session.agreementsError === undefined) {
        changedAgain.value = true
      } else {
        failure.value = session.agreementsError
      }
    } else {
      failure.value = error
    }
  } finally {
    accepting.value = false
  }
}
</script>

<template>
  <UModal
    :open="session.agreementsDue"
    :title="title"
    :description="description"
    :dismissible="false"
    :close="false"
    :ui="{ footer: 'justify-end' }"
  >
    <template #body>
      <div class="space-y-4">
        <ul class="space-y-2">
          <li
            v-for="document in documents"
            :key="document.label"
            class="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1 text-sm"
          >
            <a :href="document.url" target="_blank" rel="noopener" class="text-primary underline">{{
              document.label
            }}</a>
            <span class="text-muted">{{ document.line }}</span>
          </li>
        </ul>
        <UAlert
          v-if="changedAgain"
          role="alert"
          color="warning"
          variant="subtle"
          icon="i-lucide-circle-alert"
          :description="texts.changedAgain"
        />
        <UAlert
          v-if="failure !== undefined"
          role="alert"
          color="error"
          variant="subtle"
          icon="i-lucide-circle-alert"
          :title="texts.failed"
          :description="errorMessage(failure)"
        />
      </div>
    </template>
    <template #footer>
      <UButton
        :label="texts.signOut"
        icon="i-lucide-log-out"
        color="neutral"
        variant="ghost"
        :disabled="accepting"
        @click="session.signOut()"
      />
      <UButton :label="texts.accept" icon="i-lucide-check" :loading="accepting" @click="accept" />
    </template>
  </UModal>
</template>
