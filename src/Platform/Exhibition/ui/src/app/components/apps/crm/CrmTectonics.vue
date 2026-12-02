<script setup lang="ts">
import { computed } from 'vue'
import type { ActResult } from '@/composables/useAppPage'
import type { ValueMarks } from '@/utils/changes'
import { formatAmount } from './crm-desk'
import { crmActions, type CrmSettings, type CrmState, type TectonicResult } from './crm-schemas'
import { crmPaths, crmTexts } from './crm-texts'

/**
 * "Adjust the tectonic plates": the one threat of LairForce CRM, which works only while the tenant's configuration
 * enables it. The answer is a tremor, drawn as the line of a seismograph, and the application's report.
 *
 * A desk without the setting (BoomDesk) shows the same button as something that is not part of it. Pressing it is
 * the way to see the application turn an action down: its reason comes back as its own answer, not as an error.
 */
const props = defineProps<{
  /** The tenant's switch of the threat; undefined for an Application that has none. */
  threats?: CrmSettings['threats']
  /** The name of the tenant's Application: "LairForce CRM". */
  application: string
  /** False for a tenant that takes no work: the button is left out. */
  active: boolean
  marks: ValueMarks
  /** The action that is on its way, of any part of the page. */
  acting?: string
  /** What the last press in this tenant came to. */
  last?: ActResult<TectonicResult, CrmState>
  /** How many times the button was pressed in this tenant: every answer draws its line anew. */
  presses?: number
}>()

const emit = defineEmits<{ adjust: [] }>()

const texts = crmTexts.tectonics

const moving = computed(() => props.acting === crmActions.tectonics)
const tremor = computed(() => (props.last?.kind === 'done' ? props.last.result : undefined))
const refusal = computed(() => (props.last?.kind === 'refused' ? props.last.message : undefined))

/** Said once in a polite live region; empty while a press is on its way, so the same answer is said again. */
const announcement = computed(() => {
  if (moving.value) {
    return ''
  }
  if (tremor.value) {
    return texts.moves(formatAmount(tremor.value.magnitude), formatAmount(tremor.value.platesMovedCentimeters))
  }
  return refusal.value === undefined ? '' : `${crmTexts.answers(props.application)}: ${refusal.value}`
})
</script>

<template>
  <AppPanel
    :title="threats ? texts.title : texts.elsewhere.title"
    icon="i-lucide-mountain"
    :description="threats ? texts.lead : texts.elsewhere.lead"
    data-test="crm-tectonics"
  >
    <dl class="grid gap-2">
      <CrmFact :label="texts.setting" :path="crmPaths.tectonics" :mark="marks[crmPaths.tectonics]">
        <span class="inline-flex items-center gap-1.5" data-test="tectonics-setting">
          <template v-if="threats">
            <UIcon
              :name="threats.tectonicDisruption ? 'i-lucide-toggle-right' : 'i-lucide-toggle-left'"
              class="size-4 shrink-0"
              aria-hidden="true"
            />
            {{ threats.tectonicDisruption ? texts.enabled : texts.off }}
          </template>
          <template v-else>
            <UIcon name="i-lucide-circle-slash" class="size-4 shrink-0" aria-hidden="true" />
            {{ crmTexts.notSet }}
          </template>
        </span>
      </CrmFact>
    </dl>

    <!-- The main action of a desk that has the threat; a side door of one that has not. -->
    <UButton
      v-if="active"
      class="mt-3"
      :label="texts.button"
      icon="i-lucide-activity"
      :color="threats ? 'primary' : 'neutral'"
      :variant="threats ? 'solid' : 'outline'"
      :size="threats ? 'md' : 'sm'"
      :loading="moving"
      :disabled="acting !== undefined && !moving"
      data-test="tectonics-button"
      @click="emit('adjust')"
    />
    <p v-else class="mt-3 text-sm text-muted" data-test="tectonics-closed">{{ texts.closed }}</p>

    <div v-if="tremor" class="mt-3 space-y-3" data-test="tectonics-result">
      <!-- Keyed by the press, so every answer writes its line again. -->
      <CrmSeismograph :key="presses" :magnitude="tremor.magnitude" />
      <dl class="grid grid-cols-2 gap-2">
        <CrmFact :label="texts.magnitude">
          <span class="tabular-nums" data-test="tectonics-magnitude">{{ formatAmount(tremor.magnitude) }}</span>
        </CrmFact>
        <CrmFact :label="texts.moved">
          <span class="tabular-nums" data-test="tectonics-moved">
            {{ texts.centimeters(formatAmount(tremor.platesMovedCentimeters)) }}
          </span>
        </CrmFact>
      </dl>
      <CrmSpeech :who="texts.reports(application)" :text="tremor.message" />
    </div>
    <CrmSpeech
      v-else-if="refusal !== undefined"
      class="mt-3"
      refused
      :who="crmTexts.answers(application)"
      :text="refusal"
    />
    <p v-else-if="threats && active && !last" class="mt-3 text-sm text-muted" data-test="tectonics-empty">
      {{ texts.empty }}
    </p>

    <!-- Everything that is neither an answer nor a refusal of the application: a failed call, a tenant that closed. -->
    <ActNotice v-if="last && last.kind !== 'refused'" class="mt-3" :result="last" />
    <p class="sr-only" role="status" data-test="tectonics-said">{{ announcement }}</p>
  </AppPanel>
</template>
