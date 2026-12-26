<script setup lang="ts">
import { computed, ref, useId, watch } from 'vue'
import { useRoute } from 'vue-router'
import { useQueryClient } from '@tanstack/vue-query'
import {
  getMachineAccesses,
  hasErrorCode,
  setKeyValuePolicy,
  type KeyValuePolicy,
  type KeyValueProtection,
  type MachineAccess,
} from '@42for.net/2splatform.sdk'
import { useGetMachineAuthentication } from '@42for.net/2splatform.sdk/vue-query'
import { showSection } from '@/composables/useHashScroll'
import { invalidateKeyValuePolicy } from '@/queries/invalidation'
import { useContextStore } from '@/stores/context'
import { errorMessage } from '@/utils/errors'
import { isSecretLevel, levelMeta, levels, parseProtectionInUse, type ProtectionInUse } from '@/utils/key-values'
import {
  deliveryAvailability,
  deliveryInWords,
  deliveryKindsOf,
  deliverySentence,
  deliveryUpdate,
  gainingKinds,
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
  type SecretDeliveryKind,
} from '@/utils/secret-delivery'

/**
 * Allowed levels, the default secret level and the machines that get secrets (spec 29.6). Disabling a level that keys
 * still carry shows the counts of the 409 ProtectionInUse with links to the filtered lists; the counts include the
 * deleted keys, so the links open the All state of the Values store (424-159).
 * "Only these machines get secrets" (424-480): with nothing ticked, every machine with a Secrets scope gets them. A box
 * that no enabled credential kind belongs to can't be ticked and says why; a ticked one that lost its kinds stays
 * ticked, keeps the secrets closed, and warns. Save asks first when more machines get secrets, and when machines that
 * have a Secrets scope stop getting them.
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
const saving = ref(false)
/** While Save reads the machines and asks; the button keeps the focus for the dialog to give back. */
let asking = false
const inUse = ref<ProtectionInUse>()
const failure = ref<string>()
/** What the API stored instead of the picked machines (an older API does not know them all). */
const notApplied = ref<{ picked: SecretDeliveryKind[]; stored: SecretDeliveryKind[] }>()

const storedMachines = computed(() => deliveryKindsOf(props.policy))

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

const defaultItems = computed(() =>
  levels.filter((level) => isSecretLevel(level) && allowed.value.has(level)).map((level) => ({ label: levelMeta[level].label, value: level })),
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
  secretDeliveryKinds.map((kind) => {
    const ticked = machines.value.includes(kind)
    const availability = deliveryAvailability(kind, props.policy, enabledKinds.value)
    const unavailable = !!availability && availability !== 'Available'
    // A box that is stored can be ticked again until its removal is saved; the API checks only a new one.
    const blocked = unavailable && !ticked && !storedMachines.value.includes(kind)
    return {
      kind,
      label: secretDeliveryLabels[kind],
      ticked,
      disabled: !props.editable || blocked,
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

const now = computed(() => `Now ${deliverySentence(storedMachines.value, enabledKinds.value)}`)
const afterSave = computed(() =>
  machinesChanged.value ? `After you save, ${deliverySentence(machines.value, enabledKinds.value)}` : undefined,
)

// The link to the credential kinds changes the hash, which scrolls (useHashScroll); a second click does not change it.
const kindsSection = 'machine-authentication'
function followKindsLink() {
  if (route.hash === `#${kindsSection}`) {
    showSection(kindsSection)
  }
}

/** Asks before the machines change; true when there is nothing to ask. */
async function confirmMachines(org: string, project: string): Promise<boolean> {
  const before = storedMachines.value
  const after = machines.value
  const gaining = gainingKinds(before, after, enabledKinds.value)
  const wider = gainingKinds(before, after).length > 0

  let losing: MachineAccess[] | undefined = []
  if (losingKinds(before, after, enabledKinds.value).length > 0) {
    try {
      losing = machinesLosingSecrets(await getMachineAccesses(org, project), before, after, enabledKinds.value)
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

  return confirm({
    title:
      wider && narrower
        ? 'Change which machines get secrets?'
        : wider
          ? 'Give secrets to more machines?'
          : 'Stop giving secrets to some machines?',
    description: [wider ? gains : '', narrower ? losses : ''].filter(Boolean).join(' '),
    confirmLabel: wider && narrower ? 'Change the machines' : wider ? 'Give them secrets' : 'Limit the secrets',
    color: 'warning',
  })
}

async function save() {
  const { org, project } = context
  if (!org || !project || asking) {
    return
  }
  if (machinesChanged.value) {
    asking = true
    const confirmed = await confirmMachines(org, project).finally(() => (asking = false))
    if (!confirmed) {
      machines.value = [...storedMachines.value]
      return
    }
  }

  saving.value = true
  inUse.value = undefined
  failure.value = undefined
  notApplied.value = undefined
  try {
    const picked = [...machines.value]
    const saved = await setKeyValuePolicy(org, project, {
      AllowedProtections: levels.filter((level) => allowed.value.has(level)),
      DefaultSecretProtection: allowed.value.has(defaultLevel.value) ? defaultLevel.value : undefined,
      ...deliveryUpdate(picked),
      ExpectedVersion: props.policy.Version,
    })
    const stored = deliveryKindsOf(saved)
    await invalidateKeyValuePolicy(queryClient, org, project)
    if (sameDelivery(picked, stored)) {
      toast.add({ title: 'Secrets policy saved', color: 'success', icon: 'i-lucide-check' })
    } else {
      notApplied.value = { picked, stored }
      machines.value = stored
    }
  } catch (error) {
    inUse.value = parseProtectionInUse(error)
    if (!inUse.value) {
      failure.value = hasErrorCode(error, 'PolicyVersionMismatch')
        ? 'The policy changed meanwhile; reload the page and try again.'
        : errorMessage(error)
    }
    // The credential kinds changed since the page read them: the boxes show what can be ticked now.
    if (hasErrorCode(error, 'SecretDeliveryKindNotAvailable')) {
      await invalidateKeyValuePolicy(queryClient, org, project)
    }
  } finally {
    saving.value = false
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
        <li v-for="level in levels" :key="level" class="flex items-start gap-3 py-3">
          <USwitch
            :model-value="allowed.has(level)"
            :disabled="!editable || level === 'Public'"
            :aria-label="`Allow ${levelMeta[level].label}`"
            @update:model-value="(value) => toggle(level, value)"
          />
          <div class="min-w-0 flex-1">
            <div class="flex flex-wrap items-center gap-2">
              <KeyValueLevelBadge :level="level" />
              <span class="text-xs text-muted">{{ levelMeta[level].cost }}</span>
            </div>
            <p class="mt-1 text-sm text-muted">{{ levelMeta[level].description }}</p>
            <p v-if="levelMeta[level].requirement" class="mt-0.5 text-xs text-muted">Needs: {{ levelMeta[level].requirement }}</p>
          </div>
        </li>
      </ul>

      <UFormField label="Default secret level" help="What the forms offer when a secret is created." class="sm:max-w-sm">
        <USelect v-model="defaultLevel" :items="defaultItems" :disabled="!editable" class="w-full" />
      </UFormField>

      <fieldset class="space-y-3" :aria-describedby="`${id}-help`" data-testid="secret-delivery">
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
            <template v-else>
              No credential kind for them is enabled. Enable one first in
              <RouterLink :to="{ hash: `#${kindsSection}` }" class="underline" @click="followKindsLink"
                >Machine authentication</RouterLink
              >.
            </template>
          </p>
          <p v-if="box.warning" :id="box.noteId" class="ms-6 text-sm text-warning">
            <template v-if="box.warning === 'NotOffered'">
              This deployment offers no credential kind for them, so none of them gets secrets.
            </template>
            <template v-else>No credential kind for them is enabled, so none of them gets secrets.</template>
            <template v-if="editable">
              You can untick the box<template v-if="box.warning !== 'NotOffered'"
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
      <UAlert v-if="failure" color="error" variant="subtle" icon="i-lucide-circle-alert" :description="failure" />
      <UAlert
        v-if="notApplied"
        color="warning"
        variant="subtle"
        icon="i-lucide-triangle-alert"
        title="The API did not store the machines you picked"
        :description="`You picked ${deliveryInWords(notApplied.picked)}. Stored is ${deliveryInWords(notApplied.stored)}. The API may be older than this page. The rest of the policy is saved.`"
      />

      <div v-if="editable" class="flex justify-end">
        <UButton label="Save secrets policy" :disabled="!dirty" :loading="saving" @click="save" />
      </div>
    </div>
  </UCard>
</template>
