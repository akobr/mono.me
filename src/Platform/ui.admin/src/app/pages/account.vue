<script setup lang="ts">
import { computed, ref, shallowRef } from 'vue'
import { useColorMode } from '@vueuse/core'
import { acceptAgreements, isAgreementVersionsOutdated, isNotFound } from '@42for.net/2splatform.sdk'
import { usePreferencesStore } from '@/stores/preferences'
import { useSessionStore } from '@/stores/session'
import {
  acceptanceLines,
  acceptanceRequestOf,
  agreementDocuments,
  agreementsCardTexts,
  signedUpLine,
  switchToBusinessTexts as switchTexts,
} from '@/utils/agreements'
import { dateFormatItems, isDateFormat } from '@/utils/dates'
import { errorMessage } from '@/utils/errors'
import { groupMemberships } from '@/utils/memberships'
import { resolveTypeAppearances, type TypeAppearances } from '@/utils/type-appearance'

const session = useSessionStore()
const preferences = usePreferencesStore()
const { store: colorMode } = useColorMode({ emitAuto: true })

const memberships = computed(() =>
  groupMemberships(session.accessMap).flatMap((organization) => [
    ...(organization.role
      ? [{ key: organization.name, kind: 'Organization', role: organization.role, to: `/${organization.name}` }]
      : []),
    ...organization.projects.map((project) => ({
      key: project.key,
      kind: 'Project',
      role: project.role,
      to: `/${project.org}/${project.name}/default/annotations`,
    })),
  ]),
)

// Every acceptance of the agreements, newest first (424-279). The card shows when there is one, or when the deployment
// asks for agreements and the account has none yet.
const acceptances = computed(() => (session.account?.Agreements ?? []).toReversed().map(acceptanceLines))
const showAgreements = computed(() => acceptances.value.length > 0 || session.agreementsStatus === 'ready')

// How the account signed up (424-357). A private person may switch to business while the deployment asks for
// agreements, by accepting the DPA too; a business account changes back only through the operator of the platform.
const signedUp = computed(() => signedUpLine(session.account))
const signedUpAs = computed(() => session.account?.SignedUpAs)
const canSwitch = computed(() => signedUpAs.value === 'Consumer' && !!session.agreements)
const switchOpen = ref(false)
const switching = ref(false)
const switchFailure = shallowRef<unknown>()
/** The API refused the versions shown: newer ones came out while the confirmation was open. */
const switchChanged = ref(false)
const businessDocuments = computed(() => agreementDocuments(session.agreements, 'Business'))
const toast = useToast()

function openSwitch() {
  switchFailure.value = undefined
  switchChanged.value = false
  switchOpen.value = true
}

async function switchToBusiness() {
  const acceptance = acceptanceRequestOf(session.agreements, 'Business')
  if (switching.value || !acceptance) {
    return
  }

  switching.value = true
  switchFailure.value = undefined
  switchChanged.value = false
  try {
    // The account that comes back is a business customer's, with the acceptance of the switch.
    session.setAccount(await acceptAgreements(acceptance))
    switchOpen.value = false
    toast.add({ title: switchTexts.done, color: 'success', icon: 'i-lucide-check' })
  } catch (error) {
    if (isAgreementVersionsOutdated(error)) {
      // As the question of the agreements: the confirmation shows the new versions, and the person signs up again. A
      // reload that fails keeps the versions shown, and says why.
      await session.loadAgreements(true)
      if (session.agreementsStatus === 'none') {
        // The deployment asks for no agreements any more: there is nothing to switch to, and the button goes too.
        switchOpen.value = false
      } else if (session.agreementsError === undefined) {
        switchChanged.value = true
      } else {
        switchFailure.value = session.agreementsError
      }
    } else if (isNotFound(error)) {
      // The deployment may ask for no agreements any more: then there is nothing to switch to, and the confirmation
      // closes as after a reload that finds none. Otherwise the 404 stays in the confirmation.
      await session.loadAgreements(true)
      if (session.agreementsStatus === 'none') {
        switchOpen.value = false
      } else {
        switchFailure.value = error
      }
    } else {
      switchFailure.value = error
    }
  } finally {
    switching.value = false
  }
}

// Personal names, colors and icons of the annotation types (424-13), in every project. The account page has no
// project, so the editor shows the built-in values under the empty fields.
const types = computed({
  get: () => preferences.types,
  set: (value: TypeAppearances) => preferences.setTypes(value),
})
const builtInTypes = resolveTypeAppearances()

// Personal date format (424-23); "Project default" follows the Settings of each project. Select items cannot have an
// empty value.
const projectDefault = 'project'
const dateFormat = computed({
  get: () => preferences.dateFormat ?? projectDefault,
  set: (value: string) => preferences.setDateFormat(isDateFormat(value) ? value : undefined),
})
const dateFormatOptions = [{ label: 'Project default', value: projectDefault }, ...dateFormatItems()]

const colorModes = [
  { label: 'Light', value: 'light', icon: 'i-lucide-sun' },
  { label: 'Dark', value: 'dark', icon: 'i-lucide-moon' },
  { label: 'System', value: 'auto', icon: 'i-lucide-monitor' },
]
const editorFormats = [
  { label: 'JSON', value: 'json' },
  { label: 'YAML', value: 'yaml' },
]
const annotationModes = [
  { label: 'Form', value: 'form' },
  { label: 'JSON', value: 'json' },
  { label: 'YAML', value: 'yaml' },
]
const densities = [
  { label: 'Compact', value: 'compact' },
  { label: 'Comfortable', value: 'comfortable' },
]
</script>

<template>
  <UDashboardPanel id="account" class="ph-no-capture">
    <template #header>
      <AppNavbar title="Account" />
    </template>

    <template #body>
      <div class="mx-auto w-full max-w-3xl space-y-6">
        <UCard>
          <div class="flex items-center gap-4">
            <UAvatar :src="session.user?.pictureUrl" :alt="session.user?.name" size="xl" />
            <div class="min-w-0 space-y-0.5">
              <p class="truncate text-lg font-semibold text-highlighted">{{ session.user?.name }}</p>
              <p class="truncate text-sm text-muted">{{ session.user?.email }}</p>
              <p class="flex items-center gap-1 font-mono text-xs text-dimmed">
                {{ session.account?.Id ?? session.user?.id }}
                <CopyButton v-if="session.account?.Id" :value="session.account.Id" />
              </p>
            </div>
            <UButton
              class="ms-auto"
              label="Sign out"
              icon="i-lucide-log-out"
              color="neutral"
              variant="outline"
              @click="session.signOut()"
            />
          </div>
        </UCard>

        <UCard :ui="{ body: 'p-0 sm:p-0' }">
          <template #header>
            <h2 class="font-semibold">Memberships</h2>
          </template>
          <ul class="divide-y divide-default">
            <li v-for="membership in memberships" :key="membership.key">
              <RouterLink
                :to="membership.to"
                class="flex items-center justify-between gap-3 px-4 py-2.5 text-sm hover:bg-elevated/50"
              >
                <span class="flex min-w-0 items-center gap-2">
                  <UIcon
                    :name="membership.kind === 'Organization' ? 'i-lucide-building-2' : 'i-lucide-folder'"
                    class="size-4 shrink-0 text-muted"
                  />
                  <span class="truncate font-mono">{{ membership.key }}</span>
                  <span class="text-xs text-dimmed">{{ membership.kind }}</span>
                </span>
                <RoleBadge :role="membership.role" />
              </RouterLink>
            </li>
            <li v-if="memberships.length === 0" class="px-4 py-3 text-sm text-muted">No memberships.</li>
          </ul>
        </UCard>

        <AiAppsCard />

        <UCard v-if="showAgreements" :ui="{ body: 'p-0 sm:p-0' }">
          <template #header>
            <h2 class="font-semibold">{{ agreementsCardTexts.heading }}</h2>
            <p v-if="signedUp" class="mt-1 text-sm text-muted">{{ signedUp }}</p>
          </template>
          <ul class="divide-y divide-default">
            <li v-for="(acceptance, index) in acceptances" :key="index" class="space-y-0.5 px-4 py-2.5 text-sm">
              <p>{{ acceptance.documents }}</p>
              <p class="text-xs text-muted">{{ acceptance.when }}</p>
            </li>
            <li v-if="acceptances.length === 0" class="px-4 py-3 text-sm text-muted">
              {{ agreementsCardTexts.none }}
            </li>
          </ul>
          <template v-if="canSwitch || (signedUpAs === 'Business' && session.agreements)" #footer>
            <div v-if="canSwitch" class="flex justify-end">
              <UButton
                :label="agreementsCardTexts.switchToBusiness"
                icon="i-lucide-briefcase"
                color="neutral"
                variant="outline"
                size="sm"
                @click="openSwitch"
              />
            </div>
            <p v-else class="text-sm text-muted">{{ agreementsCardTexts.toPrivatePerson }}</p>
          </template>
        </UCard>

        <ConfirmDialog
          v-model:open="switchOpen"
          :title="switchTexts.title"
          :description="switchTexts.description"
          :confirm-label="switchTexts.confirm"
          color="primary"
          :loading="switching"
          @confirm="switchToBusiness"
        >
          <div class="space-y-4">
            <ul class="space-y-2">
              <li
                v-for="document in businessDocuments"
                :key="document.label"
                class="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1 text-sm"
              >
                <a :href="document.url" target="_blank" rel="noopener" class="text-primary underline">{{
                  document.label
                }}</a>
                <span v-if="document.line" class="text-muted">{{ document.line }}</span>
              </li>
            </ul>
            <p class="text-sm text-muted">{{ switchTexts.final }}</p>
            <UAlert
              v-if="switchChanged"
              role="alert"
              color="warning"
              variant="subtle"
              icon="i-lucide-circle-alert"
              :description="switchTexts.changedAgain"
            />
            <UAlert
              v-if="switchFailure !== undefined"
              role="alert"
              color="error"
              variant="subtle"
              icon="i-lucide-circle-alert"
              :title="switchTexts.failed"
              :description="errorMessage(switchFailure)"
            />
          </div>
        </ConfirmDialog>

        <UCard>
          <template #header>
            <h2 class="font-semibold">Preferences</h2>
          </template>
          <div class="grid gap-5 sm:grid-cols-2">
            <UFormField label="Theme">
              <UTabs v-model="colorMode" :items="colorModes" :content="false" size="sm" />
            </UFormField>
            <UFormField label="Row density">
              <UTabs v-model="preferences.state.density" :items="densities" :content="false" size="sm" />
            </UFormField>
            <UFormField label="Document format" help="Default for configuration, template and schema editors.">
              <UTabs v-model="preferences.state.editorFormat" :items="editorFormats" :content="false" size="sm" />
            </UFormField>
            <UFormField label="Annotation editing" help="Default mode of the annotation detail.">
              <UTabs v-model="preferences.state.annotationMode" :items="annotationModes" :content="false" size="sm" />
            </UFormField>
            <UFormField
              label="Date format"
              help="How dates are shown. Project default follows the Settings of each project."
            >
              <USelect v-model="dateFormat" :items="dateFormatOptions" class="w-full" />
            </UFormField>
          </div>
          <template #footer>
            <div class="flex justify-end">
              <UButton
                label="Reset preferences"
                color="neutral"
                variant="ghost"
                size="sm"
                @click="preferences.reset()"
              />
            </div>
          </template>
        </UCard>

        <UCard>
          <template #header>
            <h2 class="font-semibold">Annotation types</h2>
            <p class="mt-1 text-sm text-muted">
              Your own names, colors and icons, in every project. Empty fields use the project's settings, or the
              built-in ones.
            </p>
          </template>
          <TypeAppearanceEditor v-model="types" :inherited="builtInTypes" />
          <template #footer>
            <div class="flex justify-end">
              <UButton
                label="Reset types"
                color="neutral"
                variant="ghost"
                size="sm"
                :disabled="Object.keys(types).length === 0"
                @click="types = {}"
              />
            </div>
          </template>
        </UCard>
      </div>
    </template>
  </UDashboardPanel>
</template>
