<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, shallowRef, useId, useTemplateRef, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useNow } from '@vueuse/core'
import { useQuery, useQueryClient } from '@tanstack/vue-query'
import {
  approveWriteConsent,
  findWriteConsentRequest,
  getRole,
  hasErrorCode,
  hasRole,
  isForbidden,
  isStepUpRequired,
} from '@42for.net/2splatform.sdk'
import { offersWriteConsents } from '@/boot/state'
import { useStepUpStore } from '@/composables/useStepUp'
import { invalidateAiApps } from '@/queries/invalidation'
import { useSessionStore } from '@/stores/session'
import {
  approvalTexts as texts,
  codeError,
  consentDurations,
  consentEnd,
  defaultConsentHours,
  dropConsentChoice,
  hasEndedSince,
  keepConsentChoice,
  normalizeConsentCode,
  projectKeyOf,
  requiredRole,
  takeConsentChoice,
  waitingText,
} from '@/utils/ai-apps'
import { formatDateTime } from '@/utils/dates'
import { describeError, errorMessage, isUnanswered } from '@/utils/errors'
import { returnFocus } from '@/utils/focus'

definePage({ meta: { layout: 'bare' } })

/**
 * Where a person lets a client app write in one project (424-335): the app shows a link with a code, and the person
 * compares the code, chooses how long and allows it. A consent is given only here. The code goes to the API in a body,
 * and the page is left by a replace, so the address with the code does not stay in the history.
 */
const route = useRoute()
const router = useRouter()
const queryClient = useQueryClient()
const session = useSessionStore()
const stepUp = useStepUpStore()
const toast = useToast()

const offered = offersWriteConsents()
const host = window.location.host

const linked = computed(() => {
  const value = Array.isArray(route.query.code) ? route.query.code[0] : route.query.code
  return value ?? undefined
})
const code = computed(() => normalizeConsentCode(linked.value))

// Never cached: the answer holds the code, and a request ends within minutes.
const lookup = useQuery({
  queryKey: computed(() => ['write-consent-request', code.value]),
  queryFn: () => findWriteConsentRequest({ Code: code.value! }),
  enabled: computed(() => offered && code.value !== undefined),
  meta: { silent: true },
  staleTime: 0,
  gcTime: 0,
})
const isNoRequest = (error: unknown) => hasErrorCode(error, 'WriteConsentRequestNotFound')
const loading = computed(() => code.value !== undefined && lookup.isPending.value)
const request = computed(() => (lookup.isError.value ? undefined : lookup.data.value))
const notFound = computed(() => isNoRequest(lookup.error.value))

// What the person did last (Continue, Retry, Allow) goes with its answer, and the focus with it. So the answer takes the focus:
// the field while there is no request, else the heading. A link that only opens moves none.
const card = useTemplateRef<{ $el: HTMLElement }>('card')
async function focusAnswer() {
  await nextTick()
  const root = card.value?.$el
  ;(root?.querySelector<HTMLElement>('form input') ?? root?.querySelector<HTMLElement>('h1'))?.focus()
}
let asking = false
watch(lookup.isFetching, (fetching) => {
  if (asking && !fetching) {
    asking = false
    void focusAnswer()
  }
})
function lookAgain() {
  asking = true
  return lookup.refetch()
}

// The field for a code that no link brought, or that found nothing.
const typed = ref('')
const typedError = ref<string>()
watch(
  linked,
  (value) => {
    typed.value = value ?? ''
    typedError.value = value && !code.value ? codeError(value) : undefined
  },
  { immediate: true },
)

async function find() {
  const next = normalizeConsentCode(typed.value)
  typedError.value = next ? undefined : codeError(typed.value)
  if (!next) {
    await focusAnswer()
    return
  }
  if (next === code.value) {
    await lookAgain()
  } else {
    asking = true
    // In the address, as a link has it: the reload of a new sign-in comes back to the request.
    await router.replace({ query: { ...route.query, code: next } })
  }
}

const now = useNow({ interval: 10_000 })
const project = computed(() => (request.value ? projectKeyOf(request.value) : ''))
const role = computed(() => getRole(session.accessMap, project.value))
const refused = ref(false)
// Unknown while the account could not be loaded: then the API decides, and refuses a role that is too low.
const roleKnown = computed(() => session.accountStatus === 'ready' && !refused.value)
const roleTooLow = computed(() => refused.value || (roleKnown.value && !hasRole(role.value, requiredRole)))
const ended = computed(
  () => !!request.value && hasEndedSince(request.value.ExpiresAt, lookup.dataUpdatedAt.value, now.value),
)
/** Why nothing can be allowed any more: said instead of the choice. */
const blocked = computed(() =>
  roleTooLow.value
    ? { icon: 'i-lucide-shield-x', title: texts.roleTooLow(project.value), description: texts.roleTooLowDescription }
    : ended.value
      ? { icon: 'i-lucide-hourglass', title: texts.ended, description: texts.endedDescription }
      : undefined,
)

// Without an answer the app may be allowed already, so the page doesn't say that it isn't.
const failureTextOf = (error: unknown) =>
  isUnanswered(error)
    ? { title: texts.unanswered, description: `${describeError(error).message} ${texts.unansweredHint}` }
    : { title: texts.failed, description: errorMessage(error) }
const failureText = computed(() => failureTextOf(failure.value))

// A day, unless the person chose before a new sign-in reloaded the page.
const hours = ref(defaultConsentHours)
const durationId = useId()
const end = computed(() => formatDateTime(consentEnd(hours.value, now.value)))

// The choice waits only for a new sign-in, which reloads the page: another choice, or leaving the page, drops it.
watch(hours, dropConsentChoice)
onBeforeUnmount(dropConsentChoice)

const allowing = ref(false)
const failure = shallowRef<unknown>()
const allowButton = useTemplateRef<{ $el: HTMLElement }>('allowButton')

// The code of the data, which a failed refetch keeps: the same request after a Retry keeps the choice too.
watch(
  () => lookup.data.value?.Code,
  (found) => {
    if (found) {
      hours.value = takeConsentChoice(found) ?? defaultConsentHours
      failure.value = undefined
      refused.value = false
    }
  },
  { immediate: true },
)

async function allow() {
  const asked = request.value
  if (!asked || allowing.value) {
    return
  }

  // The request on the screen, whatever the address says once the API has answered.
  const key = projectKeyOf(asked)
  const address = route.fullPath
  allowing.value = true
  failure.value = undefined
  try {
    if (!(await stepUp.ensureRecentSignIn())) {
      keepConsentChoice(asked.Code, hours.value)
      return
    }
    const consent = await approveWriteConsent({ Code: asked.Code, ExpiresInHours: hours.value })
    toast.add({
      title: texts.allowed(key),
      description: texts.allowedUntil(formatDateTime(new Date(consent.ExpiresAt))),
      color: 'success',
      icon: 'i-lucide-check',
    })
    void invalidateAiApps(queryClient, key)
    // Back may have left the page meanwhile.
    if (route.fullPath === address) {
      await router.replace('/account')
    }
  } catch (error) {
    if (request.value?.Code !== asked.Code) {
      // Another request is on the screen by now: the answer says nothing about it.
      if (!isStepUpRequired(error)) {
        const { title, description } = failureTextOf(error)
        toast.add({ title, description: `${key}: ${description}`, color: 'error' })
        void invalidateAiApps(queryClient, key)
      }
    } else if (isNoRequest(error)) {
      await lookAgain()
      // It waits after all: without a word the click would look lost.
      failure.value = request.value && error
    } else if (isStepUpRequired(error)) {
      // The confirmation is open already; after it the page comes back with this choice.
      keepConsentChoice(asked.Code, hours.value)
    } else if (isForbidden(error)) {
      refused.value = true
      void focusAnswer()
    } else {
      failure.value = error
      if (isUnanswered(error)) {
        void invalidateAiApps(queryClient, key)
      }
    }
  } finally {
    allowing.value = false
  }
  // The button was disabled while it worked, which dropped the focus.
  await returnFocus(allowButton.value?.$el ?? null)
}
</script>

<template>
  <!-- ph-no-capture: the app, the project, the code and the account are nobody's but the person's. -->
  <UCard ref="card" class="ph-no-capture">
    <div v-if="!offered" class="space-y-4">
      <h1 class="text-xl font-semibold text-highlighted">{{ texts.heading }}</h1>
      <UAlert
        color="neutral"
        variant="subtle"
        icon="i-lucide-info"
        :title="texts.notOffered"
        :description="texts.notOfferedDescription"
      />
      <div class="flex justify-end">
        <UButton to="/account" replace :label="texts.toAccount" color="neutral" variant="outline" />
      </div>
    </div>

    <LoadingState v-else-if="loading" />

    <div v-else-if="request" class="space-y-5">
      <div class="space-y-1">
        <h1 tabindex="-1" class="text-xl font-semibold wrap-anywhere text-highlighted outline-none">
          {{ texts.title(project) }}
        </h1>
        <p class="text-sm text-muted">{{ texts.description }}</p>
      </div>

      <dl class="divide-y divide-default rounded-md border border-default text-sm">
        <div class="space-y-1 px-4 py-3">
          <dt class="text-muted">{{ texts.app }}</dt>
          <dd class="min-w-0 space-y-1">
            <!-- The app names itself: plain text, never a link, and without ligatures, which would hide characters. -->
            <p class="font-mono wrap-anywhere text-highlighted [font-variant-ligatures:none]">{{ request.ClientId }}</p>
            <p class="text-xs text-muted">{{ texts.appHint(request.ActorId) }}</p>
          </dd>
        </div>
        <div class="space-y-1 px-4 py-3">
          <dt class="text-muted">{{ texts.project }}</dt>
          <dd class="flex min-w-0 flex-wrap items-center gap-2">
            <span class="font-mono wrap-anywhere text-highlighted">{{ project }}</span>
            <!-- not the role this page knew, once the API found a lower one -->
            <span v-if="roleKnown" class="flex items-center gap-1 text-xs text-muted">
              {{ texts.yourRole }} <RoleBadge :role="role" />
            </span>
          </dd>
        </div>
        <div class="space-y-1 px-4 py-3">
          <dt class="text-muted">{{ texts.code }}</dt>
          <dd class="min-w-0 space-y-1">
            <p class="font-mono text-2xl font-semibold tracking-wider text-highlighted">{{ request.Code }}</p>
            <p class="text-xs text-muted">{{ texts.codeHint }} {{ waitingText(request.ExpiresAt, now) }}</p>
          </dd>
        </div>
      </dl>

      <UAlert
        v-if="blocked"
        role="alert"
        color="warning"
        variant="subtle"
        :icon="blocked.icon"
        :title="blocked.title"
        :description="blocked.description"
      />
      <template v-else>
        <div class="space-y-2">
          <URadioGroup
            v-model="hours"
            :items="consentDurations"
            variant="table"
            orientation="horizontal"
            indicator="hidden"
            :aria-labelledby="durationId"
            :ui="{ item: 'flex-1 justify-center px-2 py-2.5' }"
          >
            <template #legend>
              <span :id="durationId">{{ texts.duration }}</span>
            </template>
          </URadioGroup>
          <p class="text-sm text-muted">{{ texts.end(end) }}</p>
        </div>

        <UAlert
          color="warning"
          variant="subtle"
          icon="i-lucide-triangle-alert"
          :title="texts.risk"
          :description="texts.riskDescription"
        />

        <div class="space-y-4 text-sm">
          <section class="space-y-1.5">
            <h2 class="font-medium text-highlighted">{{ texts.mayTitle }}</h2>
            <ul class="space-y-1">
              <li v-for="line in texts.may" :key="line" class="flex items-start gap-2">
                <UIcon name="i-lucide-check" class="mt-0.5 size-4 shrink-0 text-success" />
                <span>{{ line }}</span>
              </li>
            </ul>
          </section>
          <section class="space-y-1.5">
            <h2 class="font-medium text-highlighted">{{ texts.mayNotTitle }}</h2>
            <ul class="space-y-1">
              <li v-for="line in texts.mayNot" :key="line" class="flex items-start gap-2">
                <UIcon name="i-lucide-x" class="mt-0.5 size-4 shrink-0 text-error" />
                <span>{{ line }}</span>
              </li>
            </ul>
          </section>
        </div>

        <div class="space-y-2 text-sm text-muted">
          <p>{{ texts.reach(project) }}</p>
          <p>{{ texts.onlyHere(host) }}</p>
        </div>

        <UAlert
          v-if="failure !== undefined"
          role="alert"
          color="error"
          variant="subtle"
          icon="i-lucide-circle-alert"
          :title="failureText.title"
          :description="failureText.description"
        />
      </template>

      <div class="flex flex-wrap justify-end gap-2">
        <!-- Sends nothing: the request ends by itself. -->
        <UButton to="/account" replace :label="texts.refuse" color="neutral" variant="outline" :disabled="allowing" />
        <UButton v-if="!blocked" ref="allowButton" :label="texts.allow" :loading="allowing" @click="allow" />
      </div>
    </div>

    <div v-else class="space-y-4">
      <div class="space-y-1">
        <h1 class="text-xl font-semibold text-highlighted">{{ texts.heading }}</h1>
        <p class="text-sm text-muted">{{ texts.enterDescription }}</p>
      </div>

      <UAlert
        v-if="notFound"
        role="alert"
        color="warning"
        variant="subtle"
        icon="i-lucide-circle-alert"
        :title="texts.notFound"
        :description="texts.notFoundDescription(session.user?.email ?? session.user?.name ?? '')"
        :actions="[{ label: 'Sign out', color: 'neutral', variant: 'outline', onClick: () => void session.signOut() }]"
      />
      <ErrorState
        v-else-if="lookup.isError.value"
        :error="lookup.error.value"
        :title="texts.lookupFailed"
        compact
        @retry="lookAgain"
      />

      <form class="space-y-4" novalidate @submit.prevent="find">
        <UFormField :label="texts.codeLabel" :error="typedError">
          <UInput
            v-model="typed"
            class="w-full font-mono"
            inputmode="numeric"
            autocomplete="off"
            :autofocus="!linked"
            :placeholder="texts.codeExample"
          />
        </UFormField>
        <div class="flex flex-wrap justify-end gap-2">
          <UButton to="/account" replace :label="texts.toAccount" color="neutral" variant="ghost" />
          <UButton type="submit" :label="texts.find" :loading="lookup.isFetching.value" />
        </div>
      </form>
    </div>
  </UCard>
</template>
