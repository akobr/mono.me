<script setup lang="ts">
import { computed, useId } from 'vue'
import type { MachineCredentialKind } from '@42for.net/2splatform.sdk'
import { useOrganizationFeatures } from '@/composables/useOrganizationFeatures'
import { useContextStore } from '@/stores/context'
import { credentialKindDescriptions, credentialKinds } from '@/utils/machines'
import { enabledKindText, featureReason, isRestricted, turnedOffKindText } from '@/utils/organization-features'

/**
 * The credential kinds that a project enables, with why one can't be picked (424-458). A kind that the deployment
 * doesn't offer, or that the plan of the organization doesn't include, can't be enabled. One that the project has
 * already can still be turned off, and says until when its machines work. A kind that the deployment turned off stays
 * in the project and can't be changed. A deployment can leave out the kinds it doesn't offer and the project doesn't have
 * (424-607).
 */
const props = defineProps<{
  /** The kinds that are saved as enabled: each can be ticked again until its removal is saved. */
  saved: readonly MachineCredentialKind[]
  /** The kinds that the project has and the deployment turned off; `kinds` never has them. */
  turnedOff: readonly MachineCredentialKind[]
}>()
const kinds = defineModel<MachineCredentialKind[]>({ required: true })

const context = useContextStore()
const { kindState, isHidden } = useOrganizationFeatures(() => context.projectKey)
const id = useId()

const boxes = computed(() =>
  credentialKinds.flatMap((kind) => {
    const state = kindState(kind)
    const kept = props.turnedOff.includes(kind)
    const saved = props.saved.includes(kind)
    const ticked = kept || kinds.value.includes(kind)
    if (isHidden(state) && !ticked && !saved) {
      return []
    }
    return {
      kind,
      ticked,
      disabled: kept || (isRestricted(state) && !ticked && !saved),
      note: kept ? turnedOffKindText : saved ? enabledKindText(state) : featureReason(state),
      isWarning: ticked || saved,
      noteId: `${id}-${kind}`,
    }
  }),
)

const error = computed(() => {
  if (kinds.value.length > 0) {
    return undefined
  }
  return props.turnedOff.length > 0
    ? 'Enable at least one kind that this deployment offers.'
    : 'Enable at least one kind.'
})

function tick(kind: MachineCredentialKind, on: boolean) {
  kinds.value = credentialKinds.filter((entry) => (entry === kind ? on : kinds.value.includes(entry)))
}
</script>

<template>
  <fieldset class="text-sm" :aria-describedby="`${id}-help`">
    <legend class="font-medium text-default">Enabled credential kinds</legend>
    <div class="mt-1 space-y-1">
      <div v-for="box in boxes" :key="box.kind" class="space-y-1">
        <UCheckbox
          :model-value="box.ticked"
          :disabled="box.disabled"
          :label="box.kind"
          :description="credentialKindDescriptions[box.kind]"
          :color="error ? 'error' : undefined"
          :highlight="!!error || undefined"
          :aria-describedby="box.note ? box.noteId : undefined"
          @update:model-value="(value) => tick(box.kind, value === true)"
        />
        <!-- outside the checkbox: a disabled one fades everything inside it -->
        <p v-if="box.note" :id="box.noteId" class="ms-6" :class="box.isWarning ? 'text-warning' : 'text-muted'">
          {{ box.note }}
        </p>
      </div>
    </div>
    <p :id="`${id}-help`" class="mt-2" :class="error ? 'text-error' : 'text-muted'">
      {{ error ?? 'Each new machine picks one of these.' }}
    </p>
  </fieldset>
</template>
