<script setup lang="ts">
import { computed } from 'vue'
import type { ValueMarks } from '@/utils/changes'
import { formatAmount } from './crm-desk'
import type { CrmSettings } from './crm-schemas'
import { crmPaths, crmTexts } from './crm-texts'

/**
 * The ransom of a LairForce CRM tenant: the default amount and its currency. The amount is beyond 32 bits, so it is
 * written with separators and never in exponent form: a hundred billion must read as one.
 */
const props = defineProps<{
  ransom: NonNullable<CrmSettings['ransom']>
  application: string
  marks: ValueMarks
}>()

const texts = crmTexts.ransom

const amount = computed(() =>
  props.ransom.defaultAmount === undefined ? undefined : formatAmount(props.ransom.defaultAmount),
)
const note = computed(() => texts.note(props.ransom.currency))
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-gem" :description="texts.lead(application)" data-test="crm-ransom">
    <dl class="grid gap-2">
      <CrmFact :label="texts.amount" :path="crmPaths.ransomAmount" :mark="marks[crmPaths.ransomAmount]">
        <span class="text-2xl font-bold leading-tight tabular-nums" data-test="ransom-amount">
          {{ amount ?? crmTexts.notSet }}
        </span>
      </CrmFact>
      <CrmFact :label="texts.currency" :path="crmPaths.ransomCurrency" :mark="marks[crmPaths.ransomCurrency]">
        <span data-test="ransom-currency">{{ ransom.currency ?? crmTexts.notSet }}</span>
        <span v-if="note" class="block font-normal text-muted">{{ note }}</span>
      </CrmFact>
    </dl>
    <p class="mt-3 text-sm text-muted">{{ texts.unpaid }}</p>
  </AppPanel>
</template>
