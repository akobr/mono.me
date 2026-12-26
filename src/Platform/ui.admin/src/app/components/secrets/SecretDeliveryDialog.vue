<script setup lang="ts">
import { computed, useTemplateRef, type ComponentPublicInstance } from 'vue'
import type { MachineCredentialKind } from '@42for.net/2splatform.sdk'
import {
  boxesInWords,
  deliverySentence,
  kindsInWords,
  secretDeliveryLabels,
  secretDeliveryTitle,
  secretsRights,
  startSentence,
  type LostDelivery,
  type SecretDeliveryKind,
} from '@/utils/secret-delivery'

/**
 * Asked before the last credential kind of a ticked box of "Only these machines get secrets" is turned off (424-480).
 * Turning a kind off never opens the secrets by itself, so someone has to choose: untick the box, which opens the
 * secrets to every machine when no other box is left, or keep it. Opened through useOverlay; emits close with the
 * answer, and a dismissal is Cancel, which saves nothing.
 */
const props = defineProps<{
  /** The ticked boxes as they are stored. */
  ticked: SecretDeliveryKind[]
  change: LostDelivery
  /** The credential kinds that stay enabled. */
  enabled: MachineCredentialKind[]
}>()
const emit = defineEmits<{ close: [answer: 'untick' | 'keep' | 'cancel'] }>()

const lost = computed(() => boxesInWords(props.change.lost))
const opens = computed(() => props.change.left.length === 0)
const boxNames = computed(() => props.change.lost.map((kind) => `"${secretDeliveryLabels[kind]}"`).join(' and '))

// The answer that opens nothing has the focus. The autofocus attribute works once per page load, so a dialog needs this.
const keep = useTemplateRef<ComponentPublicInstance>('keep')
function focusKeep(event: Event) {
  event.preventDefault()
  ;(keep.value?.$el as HTMLElement | undefined)?.focus()
}
</script>

<template>
  <UModal
    :title="`No kind for ${lost} is left`"
    :description="`This project gives its secrets only to ${boxesInWords(ticked)}. You turn off the last credential kind for ${lost}.`"
    :content="{ onOpenAutoFocus: focusKeep }"
    :ui="{ footer: 'flex-wrap justify-end' }"
    @update:open="(open) => !open && emit('close', 'cancel')"
  >
    <template #body>
      <div class="space-y-4 text-sm" data-testid="secret-delivery-question">
        <template v-if="opens">
          <div>
            <p class="font-medium text-default">Open secrets to every machine</p>
            <p>
              Unticks {{ boxNames }} in "{{ secretDeliveryTitle }}". Every machine with a Secrets scope then gets
              secrets. {{ startSentence(kindsInWords(change.gaining)) }} will {{ secretsRights }}.
            </p>
          </div>
          <div>
            <p class="font-medium text-default">Keep them closed</p>
            <p>No machine gets secrets until you enable a kind for {{ lost }} again, or change the setting.</p>
          </div>
        </template>
        <template v-else>
          <p>Nothing opens to other machines, whichever you choose.</p>
          <div>
            <p class="font-medium text-default">Untick the box</p>
            <p>
              Unticks {{ boxNames }} in "{{ secretDeliveryTitle }}". From then on,
              {{ deliverySentence(change.left, enabled) }}
            </p>
          </div>
          <div>
            <p class="font-medium text-default">Keep it ticked</p>
            <p>{{ startSentence(lost) }} get secrets again once you enable a kind for them.</p>
          </div>
        </template>
      </div>
    </template>
    <template #footer>
      <UButton label="Cancel" color="neutral" variant="ghost" @click="emit('close', 'cancel')" />
      <UButton
        :label="opens ? 'Open secrets to every machine' : 'Untick the box'"
        :color="opens ? 'warning' : 'neutral'"
        variant="outline"
        @click="emit('close', 'untick')"
      />
      <UButton ref="keep" :label="opens ? 'Keep them closed' : 'Keep it ticked'" @click="emit('close', 'keep')" />
    </template>
  </UModal>
</template>
