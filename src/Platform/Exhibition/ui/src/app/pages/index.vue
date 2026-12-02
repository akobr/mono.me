<script setup lang="ts">
import { computed, nextTick, useTemplateRef, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useSessionStore } from '@/stores/session'
import { stepOf, targetOf, wizardLocation, wizardSteps, wizardTexts as texts, type WizardStep } from '@/utils/wizard'

/**
 * The wizard: from nothing to a member of the exhibition, then the applications and the scenarios. The step is in the
 * query, so the browser's back and forward move between the steps and a reload keeps the step. Account and
 * exhibition can be skipped: every step is reachable at any time.
 *
 * `?then=` is where the visitor wanted to go when a page asked for an account or the membership (Start of a
 * scenario). It travels through the sign-in with the step, and once the visitor may start, the wizard goes there.
 */
const route = useRoute()
const router = useRouter()
const session = useSessionStore()

const current = computed(() => stepOf(route.query.step))
const target = computed(() => targetOf(route.query.then))
const previous = computed(() => wizardSteps[wizardSteps.indexOf(current.value) - 1])
const next = computed(() => wizardSteps[wizardSteps.indexOf(current.value) + 1])

// Query values arrive as strings or arrays.
const signInError = computed(() => {
  const value = Array.isArray(route.query.error) ? route.query.error[0] : route.query.error
  return typeof value === 'string' && value.length > 0 ? value : undefined
})

/** The account step as the sign-in returns to it: with the target, without the error of an earlier try. */
const accountReturn = computed(() => router.resolve(wizardLocation('account', target.value)).fullPath)

/** A history entry per step. The target stays; the error of a sign-in belongs to the step that showed it. */
function go(step: WizardStep | undefined) {
  if (step) {
    void router.push(wizardLocation(step, target.value))
  }
}

// After a change of step the focus goes to its heading, so a screen reader announces the step. The first load moves
// no focus: there the step has no previous one.
const content = useTemplateRef<HTMLElement>('content')
watch(
  current,
  async (step) => {
    await nextTick()
    content.value?.querySelector<HTMLElement>(`[data-step="${step}"] h2`)?.focus()
  },
  { flush: 'post' },
)

// The visitor came for something else. Once the account and the membership are there (or the exhibition is closed
// and asks for none), the wizard is done with them. The address is replaced, so Back does not return to a wizard
// that would send them away again.
watch(
  () => (session.canStart ? target.value : undefined),
  (destination) => {
    if (destination) {
      void router.replace(destination)
    }
  },
  { immediate: true },
)
</script>

<template>
  <!-- The last step holds the scenario player, whose script and effect stand side by side: it gets the full width. -->
  <div class="mx-auto space-y-4" :class="current === 'scenarios' ? 'max-w-7xl' : 'max-w-5xl'">
    <h1 class="text-center text-xl font-semibold text-highlighted">{{ texts.title }}</h1>

    <UCard :ui="{ body: 'p-5 sm:p-6' }">
      <div class="space-y-6">
        <WizardSteps :steps="wizardSteps" :current="current" @select="go" />

        <div ref="content">
          <section v-if="current === 'welcome'" data-step="welcome">
            <WizardWelcome />
          </section>
          <section v-else-if="current === 'account'" data-step="account">
            <WizardAccount :return-to="accountReturn" :error="signInError" :has-target="target !== undefined" />
          </section>
          <section v-else-if="current === 'exhibition'" data-step="exhibition">
            <WizardExhibition @account="go('account')" />
          </section>
          <section v-else-if="current === 'apps'" data-step="apps">
            <WizardApps />
          </section>
          <section v-else data-step="scenarios">
            <WizardScenarios />
          </section>
        </div>

        <div class="flex justify-end gap-2">
          <UButton v-if="previous" :label="texts.back" color="neutral" variant="ghost" @click="go(previous)" />
          <UButton v-if="next" :label="texts.next" icon="i-lucide-arrow-right" trailing @click="go(next)" />
        </div>
      </div>
    </UCard>
  </div>
</template>
