<script setup lang="ts">
import { computed, ref, useId, useTemplateRef, watch, type ComponentPublicInstance } from 'vue'
import { useRoute } from 'vue-router'
import { useQueryClient } from '@tanstack/vue-query'
import {
  getMachineAccesses,
  getMachineAuthentication,
  hasErrorCode,
  setKeyValuePolicy,
  type KeyValuePolicy,
  type KeyValuePolicyUpdate,
  type KeyValueProtection,
  type MachineAccess,
} from '@42for.net/2splatform.sdk'
import { useGetMachineAuthentication } from '@42for.net/2splatform.sdk/vue-query'
import { showSection } from '@/composables/useHashScroll'
import { useOrganizationFeatures } from '@/composables/useOrganizationFeatures'
import { invalidateKeyValuePolicy, invalidateMachineAuthentication } from '@/queries/invalidation'
import { useContextStore } from '@/stores/context'
import { errorMessage, isUnanswered, writeFailureTitle } from '@/utils/errors'
import { returnFocus } from '@/utils/focus'
import { isSecretLevel, levelMeta, levels, parseProtectionInUse, type ProtectionInUse } from '@/utils/key-values'
import { allowedLevelText, featureReason, isFeatureRefusal, isRestricted } from '@/utils/organization-features'
import {
  deliveryAvailability,
  deliveryInWords,
  deliveryKindsOf,
  deliverySentence,
  deliveryUpdate,
  gainingKinds,
  hasUnknownLimit,
  kindsInWords,
  losingKinds,
  machinesLosingSecrets,
  sameDelivery,
  secretDeliveryKinds,
  secretDeliveryLabels,
  secretDeliveryTitle,
  secretsRights,
  shortList,
  startSentence,
  unknownLimitSentence,
  workingBoxes,
  type SecretDeliveryKind,
} from '@/utils/secret-delivery'

/**
 * Allowed levels, the default secret level and the machines that get secrets (spec 29.6). Disabling a level that keys
 * still carry shows the counts of the 409 ProtectionInUse with links to the filtered lists; the counts include the
 * deleted keys, so the links open the All state of the Values store (424-159).
 * A level that the deployment doesn't offer, or that the plan of the organization doesn't include, can't be allowed and
 * says why (424-458). One that is allowed already stays until someone switches it off, and says what still works.
 * "Only these machines get secrets" (424-480): with nothing ticked, every machine with a Secrets scope gets them. A box
 * that no enabled credential kind belongs to can't be ticked and says why; a ticked one that lost its kinds stays
 * ticked, keeps the secrets closed, and warns. Save asks first when more machines get secrets, and when machines that
 * have a Secrets scope stop getting them. A limit that only a newer version knows is shown as one, and can't be changed.
 * A deployment can leave out the levels and the boxes that it doesn't offer and the project doesn't use (424-607).
 */
const props = defineProps<{ policy: KeyValuePolicy; editable: boolean }>()

const context = useContextStore()
const queryClient = useQueryClient()
const route = useRoute()
const toast = useToast()
const confirm = useConfirm()
const id = useId()

const allowed = ref<Set<KeyValueProtection>>(new Set())
const defaultLevel = ref<KeyValueProtection>('Standard')
const machines = ref<SecretDeliveryKind[]>([])
/** While Save waits for the API, before its question and after it: nothing can be picked. */
const busy = ref(false)
/** The whole Save, with its question. */
let running = false
const saveButton = useTemplateRef<ComponentPublicInstance>('saveButton')
const inUse = ref<ProtectionInUse>()
const failure = ref<string>()
/** What the API stored instead of the picked machines (an older API does not know them all). */
const notApplied = ref<{ picked: SecretDeliveryKind[]; stored: SecretDeliveryKind[] }>()

const storedMachines = computed(() => deliveryKindsOf(props.policy))
const unknownLimit = computed(() => hasUnknownLimit(props.policy))

// The drafts start again when the stored settings change, not with every answer: the options of the machines follow the
// credential kinds, which another card saves, and must not drop what is picked here.
watch(
  () =>
    [
      context.projectKey,
      props.policy.Version,
      (props.policy.AllowedProtections ?? []).join(),
      props.policy.DefaultSecretProtection,
      storedMachines.value.join(),
    ].join('|'),
  () => {
    allowed.value = new Set((props.policy.AllowedProtections ?? ['Public', 'Standard']) as KeyValueProtection[])
    defaultLevel.value = (props.policy.DefaultSecretProtection ?? 'Standard') as KeyValueProtection
    machines.value = [...storedMachines.value]
  },
  { immediate: true },
)
watch(
  () => context.projectKey,
  () => {
    inUse.value = undefined
    failure.value = undefined
    notApplied.value = undefined
  },
)

const machinesChanged = computed(() => !sameDelivery(machines.value, storedMachines.value))
const dirty = computed(
  () =>
    [...allowed.value].toSorted().join() !== [...((props.policy.AllowedProtections ?? []) as string[])].toSorted().join() ||
    defaultLevel.value !== (props.policy.DefaultSecretProtection ?? 'Standard') ||
    machinesChanged.value,
)

const { levelState, isHidden, hidesNotOffered } = useOrganizationFeatures(() => context.projectKey)
const levelRows = computed(() =>
  levels.flatMap((level) => {
    const state = levelState(level)
    const on = allowed.value.has(level)
    // A level that is stored can be switched on again until its removal is saved; the API checks only a new one.
    const stored = !!props.policy.AllowedProtections?.includes(level)
    if (isHidden(state) && !on && !stored) {
      return []
    }
    return {
      level,
      on,
      disabled:
        !props.editable || busy.value || level === 'Public' || (isRestricted(state) && !on && !stored),
      // Nobody but an Administrator can allow a level, so only they read why one is off; every reader sees a warning.
      note: stored ? allowedLevelText(state, props.editable) : props.editable ? featureReason(state) : undefined,
      isWarning: on || stored,
      noteId: `${id}-level-${level}`,
    }
  }),
)

const defaultItems = computed(() =>
  levels
    .filter((level) => isSecretLevel(level) && allowed.value.has(level))
    .map((level) => ({
      label: levelMeta[level].label,
      value: level,
      // The picked default and the saved one stay pickable: the API takes any allowed level.
      disabled:
        isRestricted(levelState(level)) &&
        level !== defaultLevel.value &&
        level !== props.policy.DefaultSecretProtection,
    })),
)

function toggle(level: KeyValueProtection, on: boolean) {
  const next = new Set(allowed.value)
  if (on) {
    next.add(level)
  } else {
    next.delete(level)
  }
  allowed.value = next
}

// The enabled credential kinds name the machines that get no secrets. Contributors read them; without them the texts
// name only the boxes.
const canReadKinds = useCan('machines')
const machineAuthentication = useGetMachineAuthentication(() => context.projectKey ?? '', {
  query: { enabled: () => !!context.projectKey && canReadKinds.value, meta: { silent: true } },
})
const enabledKinds = computed(() => machineAuthentication.data.value?.EnabledCredentialKinds ?? undefined)

const boxes = computed(() =>
  secretDeliveryKinds.flatMap((kind) => {
    const ticked = machines.value.includes(kind)
    const availability = deliveryAvailability(kind, props.policy, enabledKinds.value)
    const unavailable = !!availability && availability !== 'Available'
    // A box that is stored can be ticked again until its removal is saved; the API checks only a new one.
    const blocked = unavailable && !ticked && !storedMachines.value.includes(kind)
    if (blocked && availability === 'NotOffered' && hidesNotOffered.value) {
      return []
    }
    return {
      kind,
      label: secretDeliveryLabels[kind],
      ticked,
      disabled: !props.editable || busy.value || blocked || unknownLimit.value,
      // Nobody but an Administrator can tick a box, so only they read why it is off; every reader sees a warning.
      reason: blocked && props.editable ? availability : undefined,
      warning: unavailable && ticked ? availability : undefined,
      noteId: `${id}-${kind}`,
    }
  }),
)

function tick(kind: SecretDeliveryKind, on: boolean) {
  machines.value = secretDeliveryKinds.filter((entry) => (entry === kind ? on : machines.value.includes(entry)))
}

const sentence = (kinds: SecretDeliveryKind[]) =>
  deliverySentence(kinds, enabledKinds.value, workingBoxes(kinds, props.policy, enabledKinds.value))
const now = computed(() => `Now ${unknownLimit.value ? unknownLimitSentence : sentence(storedMachines.value)}`)
const afterSave = computed(() => (machinesChanged.value ? `After you save, ${sentence(machines.value)}` : undefined))

// The link to the credential kinds changes the hash, which scrolls (useHashScroll); a second click does not change it.
const kindsSection = 'machine-authentication'
function followKindsLink() {
  if (route.hash === `#${kindsSection}`) {
    showSection(kindsSection)
  }
}

/** Asks before the machines change; true when there is nothing to ask. */
async function confirmMachines(
  org: string,
  project: string,
  before: SecretDeliveryKind[],
  after: SecretDeliveryKind[],
): Promise<boolean> {
  // Read now: someone else may have enabled a kind since the page read them, and its machines belong in the question.
  // When the kinds can't be read, every kind may be enabled, so that no machine that loses its secrets is left out.
  const enabled = await getMachineAuthentication(`${org}.${project}`).then(
    (policy) => policy.EnabledCredentialKinds ?? undefined,
    () => undefined,
  )
  const gaining = gainingKinds(before, after, enabled ?? enabledKinds.value)
  const wider = gainingKinds(before, after).length > 0

  let losing: MachineAccess[] | undefined = []
  if (losingKinds(before, after, enabled).length > 0) {
    try {
      losing = machinesLosingSecrets(await getMachineAccesses(org, project), before, after, enabled)
    } catch {
      losing = undefined
    }
  }
  const narrower = !losing || losing.length > 0
  if (!wider && !narrower) {
    return true
  }

  const gains = gaining.length
    ? `${startSentence(kindsInWords(gaining))} will ${secretsRights}.`
    : 'No enabled credential kind gets secrets by this change, but machines of a kind that you enable later will.'
  const losses = losing
    ? `These machines have a Secrets scope and will get no secrets any more: ${shortList(losing.map((machine) => machine.Id ?? 'unknown'))}. Applications that use them stop reading and writing secrets.`
    : 'Machines may stop getting secrets. The list of machines could not be read, so this page can\'t name them.'

  // the dialog gives the focus back to the button
  busy.value = false
  await returnFocus(saveButton.value?.$el as Element | null)
  return confirm({
    title:
      wider && narrower
        ? 'Change which machines get secrets?'
        : wider
          ? 'Give secrets to more machines?'
          : 'Stop giving secrets to some machines?',
    description: [
      // Back in the browser may have shown another project while the machines were read.
      context.projectKey === `${org}.${project}` ? '' : `This is about ${org}/${project}.`,
      wider ? gains : '',
      narrower ? losses : '',
    ]
      .filter(Boolean)
      .join(' '),
    confirmLabel: wider && narrower ? 'Change the machines' : wider ? 'Give them secrets' : 'Limit the secrets',
    color: 'warning',
  })
}

async function save() {
  const { org, project, projectKey } = context
  if (!org || !project || running) {
    return
  }

  // Everything is taken at the click, so what is saved is what the question names. The card may show another project
  // before the answer comes (Back in the browser), and then this save leaves the card alone.
  const isShown = () => context.projectKey === projectKey
  const picked = [...machines.value]
  const changed = machinesChanged.value
  const update: KeyValuePolicyUpdate = {
    AllowedProtections: levels.filter((level) => allowed.value.has(level)),
    DefaultSecretProtection: allowed.value.has(defaultLevel.value) ? defaultLevel.value : undefined,
    ...(changed ? deliveryUpdate(picked) : {}),
    ExpectedVersion: props.policy.Version,
  }

  running = true
  busy.value = true
  try {
    if (changed && !(await confirmMachines(org, project, storedMachines.value, picked))) {
      if (isShown()) {
        machines.value = [...storedMachines.value]
      }
      return
    }

    busy.value = true
    if (isShown()) {
      inUse.value = undefined
      failure.value = undefined
      notApplied.value = undefined
    }
    const stored = deliveryKindsOf(await setKeyValuePolicy(org, project, update))
    await invalidateKeyValuePolicy(queryClient, org, project)
    if (!changed || sameDelivery(picked, stored)) {
      toast.add({
        title: isShown() ? 'Secrets policy saved' : `Secrets policy of ${org}/${project} saved`,
        color: 'success',
        icon: 'i-lucide-check',
      })
    } else if (isShown()) {
      notApplied.value = { picked, stored }
      machines.value = stored
    } else {
      toast.add({ title: `The API did not store the machines you picked for ${org}/${project}`, color: 'warning' })
    }
  } catch (error) {
    if (isShown()) {
      inUse.value = parseProtectionInUse(error)
      if (!inUse.value) {
        failure.value = hasErrorCode(error, 'PolicyVersionMismatch')
          ? 'The policy changed meanwhile; reload the page and try again.'
          : errorMessage(error)
      }
    } else {
      toast.add({
        title: writeFailureTitle(error, `The secrets policy of ${org}/${project} was not saved`),
        description: errorMessage(error),
        color: 'error',
      })
    }
    if (hasErrorCode(error, 'SecretDeliveryKindNotAvailable') || isFeatureRefusal(error)) {
      // The credential kinds, the deployment or the plan changed since the page read them: the card shows what can be
      // picked now.
      await invalidateMachineAuthentication(queryClient, org, project)
    } else if (isUnanswered(error)) {
      // The change may be stored: the card says who gets secrets by what is stored now.
      await invalidateKeyValuePolicy(queryClient, org, project)
    }
  } finally {
    running = false
    busy.value = false
  }
}
</script>

<template>
  <UCard>
    <template #header>
      <div class="flex items-center justify-between">
        <h3 class="font-semibold">Allowed levels</h3>
        <UBadge v-if="!editable" label="Administrator" icon="i-lucide-lock" color="neutral" variant="subtle" size="sm" />
      </div>
    </template>
    <div class="space-y-4">
      <ul class="divide-y divide-default">
        <li v-for="row in levelRows" :key="row.level" class="flex items-start gap-3 py-3">
          <USwitch
            :model-value="row.on"
            :disabled="row.disabled"
            :aria-label="`Allow ${levelMeta[row.level].label}`"
            :aria-describedby="row.note ? row.noteId : undefined"
            @update:model-value="(value) => toggle(row.level, value)"
          />
          <div class="min-w-0 flex-1">
            <div class="flex flex-wrap items-center gap-2">
              <KeyValueLevelBadge :level="row.level" />
              <span class="text-xs text-muted">{{ levelMeta[row.level].cost }}</span>
            </div>
            <p class="mt-1 text-sm text-muted">{{ levelMeta[row.level].description }}</p>
            <p v-if="levelMeta[row.level].requirement" class="mt-0.5 text-xs text-muted">Needs: {{ levelMeta[row.level].requirement }}</p>
            <p v-if="row.note" :id="row.noteId" class="mt-1 text-sm" :class="row.isWarning ? 'text-warning' : 'text-muted'">
              {{ row.note }}
            </p>
          </div>
        </li>
      </ul>

      <UFormField label="Default secret level" help="What the forms offer when a secret is created." class="sm:max-w-sm">
        <USelect v-model="defaultLevel" :items="defaultItems" :disabled="!editable || busy" class="w-full" />
      </UFormField>

      <!-- Without any box there is nothing to choose, unless a newer version has limited the secrets. -->
      <fieldset
        v-if="boxes.length > 0 || unknownLimit"
        class="space-y-3"
        :aria-describedby="`${id}-help`"
        data-testid="secret-delivery"
      >
        <legend class="text-sm font-medium text-default">{{ secretDeliveryTitle }}</legend>
        <p :id="`${id}-help`" class="text-sm text-muted">
          With no box ticked, every machine with a Secrets scope gets secrets. It counts for reading and for writing
          secrets, and never affects people.
        </p>
        <div v-for="box in boxes" :key="box.kind" class="space-y-1">
          <UCheckbox
            :model-value="box.ticked"
            :disabled="box.disabled"
            :label="box.label"
            :aria-describedby="box.reason || box.warning ? box.noteId : undefined"
            @update:model-value="(value) => tick(box.kind, value === true)"
          />
          <!-- outside the checkbox: a disabled one fades everything inside it -->
          <p v-if="box.reason" :id="box.noteId" class="ms-6 text-sm text-muted">
            <template v-if="box.reason === 'NotOffered'">This deployment offers no credential kind for them.</template>
            <template v-else-if="box.reason === 'NotEnabledInProject'">
              No credential kind for them is enabled. Enable one first in
              <RouterLink :to="{ hash: `#${kindsSection}` }" class="underline" @click="followKindsLink"
                >Machine authentication</RouterLink
              >.
            </template>
            <!-- a reason of a newer API -->
            <template v-else>These machines can't be chosen in this project now.</template>
          </p>
          <p v-if="box.warning" :id="box.noteId" class="ms-6 text-sm text-warning">
            <template v-if="box.warning === 'NotOffered'">
              This deployment offers no credential kind for them, so none of them gets secrets.
            </template>
            <template v-else-if="box.warning === 'NotEnabledInProject'">
              No credential kind for them is enabled, so none of them gets secrets.
            </template>
            <template v-else>These machines can't be chosen in this project now.</template>
            <template v-if="editable">
              You can untick the box<template v-if="box.warning === 'NotEnabledInProject'"
                >, or enable a kind in
                <RouterLink :to="{ hash: `#${kindsSection}` }" class="underline" @click="followKindsLink"
                  >Machine authentication</RouterLink
                ></template
              >.
            </template>
          </p>
        </div>
        <div class="text-sm" data-testid="secret-delivery-summary" aria-live="polite">
          <p>{{ now }}</p>
          <p v-if="afterSave">{{ afterSave }}</p>
        </div>
      </fieldset>

      <UAlert
        v-if="inUse"
        color="warning"
        variant="subtle"
        icon="i-lucide-triangle-alert"
        :title="`${inUse.level ?? 'The level'} is still in use`"
      >
        <template #description>
          <span>Move these keys to another level first: </span>
          <template v-for="(entry, index) in inUse.counts" :key="entry.view">
            <RouterLink
              :to="{ path: `/${context.org}/${context.project}/${entry.view}/key-values`, query: { level: inUse.level, state: 'All' } }"
              class="underline"
            >
              {{ entry.count }} in {{ entry.view }}
            </RouterLink>
            <span v-if="index < inUse.counts.length - 1">, </span>
          </template>
        </template>
      </UAlert>
      <UAlert
        v-if="failure"
        role="alert"
        color="error"
        variant="subtle"
        icon="i-lucide-circle-alert"
        :description="failure"
      />
      <UAlert
        v-if="notApplied"
        role="alert"
        color="warning"
        variant="subtle"
        icon="i-lucide-triangle-alert"
        title="The API did not store the machines you picked"
        :description="`You picked ${deliveryInWords(notApplied.picked)}. Stored is ${deliveryInWords(notApplied.stored)}. The API may be older than this page. The rest of the policy is saved.`"
      />

      <div v-if="editable" class="flex justify-end">
        <UButton ref="saveButton" label="Save secrets policy" :disabled="!dirty" :loading="busy" @click="save" />
      </div>
    </div>
  </UCard>
</template>
