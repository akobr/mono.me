<script setup lang="ts">
import type { ValueMarks } from '@/utils/changes'
import type { CrmSettings } from './crm-schemas'
import { crmPaths, crmTexts } from './crm-texts'

/**
 * The customer of record of a BoomDesk tenant. BoomDesk runs in single customer mode: the whole desk works for one
 * customer, whom the configuration names.
 */
defineProps<{ customers: NonNullable<CrmSettings['customers']>; marks: ValueMarks }>()

const texts = crmTexts.customer
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-contact" data-test="crm-customer">
    <dl class="grid gap-2">
      <CrmFact :label="texts.name" :path="crmPaths.customerOfRecord" :mark="marks[crmPaths.customerOfRecord]">
        <span class="flex items-center gap-2.5 py-0.5">
          <span class="flex size-9 shrink-0 items-center justify-center rounded-full bg-accented" aria-hidden="true">
            <UIcon name="i-lucide-user-round" class="size-5 text-toned" />
          </span>
          <span class="min-w-0 text-base font-semibold" data-test="customer-name">
            {{ customers.customerOfRecord ?? texts.none }}
          </span>
        </span>
      </CrmFact>
      <CrmFact
        v-if="customers.singleCustomerMode !== undefined"
        :label="texts.mode"
        :path="crmPaths.singleCustomerMode"
        :mark="marks[crmPaths.singleCustomerMode]"
      >
        <span class="inline-flex items-center gap-1.5" data-test="customer-mode">
          <UIcon
            :name="customers.singleCustomerMode ? 'i-lucide-toggle-right' : 'i-lucide-toggle-left'"
            class="size-4 shrink-0"
            aria-hidden="true"
          />
          {{ customers.singleCustomerMode ? texts.on : texts.off }}
        </span>
        <span class="block font-normal text-muted">
          {{ customers.singleCustomerMode ? texts.single : texts.many }}
        </span>
      </CrmFact>
    </dl>
  </AppPanel>
</template>
