<script setup lang="ts">
import type { ValueMarks } from '@/utils/changes'
import { formatValue } from '@/utils/values'
import { formatDays } from './hr-logic'
import type { HrSettings } from './hr-schemas'
import { currencyText, hrTexts } from './hr-texts'

/**
 * The rest of what the configuration says about working for a tenant: the payroll, the reviews, the onboarding.
 * Nothing here can be pressed; it is the part of the application that only follows the platform.
 */
defineProps<{ settings: HrSettings; marks: ValueMarks }>()

const texts = hrTexts.policy
const text = (value: unknown) => (value === undefined ? hrTexts.notSet : formatValue(value))
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-clipboard-list" :description="texts.lead" data-test="hr-policy">
    <dl class="-mx-2 grid gap-x-2 gap-y-0.5 sm:grid-cols-2">
      <HrFact :label="texts.cycle" :value="text(settings.payroll.cycle)" paths="payroll.cycle" :marks="marks" />
      <HrFact
        :label="texts.payday"
        :value="settings.payroll.payday === undefined ? hrTexts.notSet : texts.paydayValue(settings.payroll.payday)"
        paths="payroll.payday"
        :marks="marks"
      />
      <HrFact
        :label="texts.currency"
        :value="settings.payroll.currency === undefined ? hrTexts.notSet : currencyText(settings.payroll.currency)"
        paths="payroll.currency"
        :marks="marks"
      />
      <HrFact
        :label="texts.reviews"
        :value="text(settings.reviews.frequency)"
        paths="reviews.frequency"
        :marks="marks"
      />
      <HrFact
        :label="texts.onboarding"
        :value="
          settings.onboarding.durationDays === undefined ? hrTexts.notSet : formatDays(settings.onboarding.durationDays)
        "
        paths="onboarding.durationDays"
        :marks="marks"
      />
      <HrFact :label="texts.seats" :value="text(settings.seats)" paths="seats" :marks="marks" />
      <HrFact
        v-if="settings.riskProfile !== undefined"
        :label="texts.risk"
        :value="settings.riskProfile"
        paths="riskProfile"
        :marks="marks"
      />
      <HrFact
        class="sm:col-span-2"
        :label="texts.checklist"
        paths="onboarding.checklist"
        :marks="marks"
        data-test="onboarding-checklist"
      >
        {{ texts.checklistCount(settings.onboarding.checklist.length) }}
        <span v-if="settings.onboarding.checklist.length > 0" class="mt-1 flex flex-wrap gap-1.5 font-normal">
          <UBadge
            v-for="item in settings.onboarding.checklist"
            :key="item"
            :label="item"
            icon="i-lucide-square-check"
            color="neutral"
            variant="subtle"
          />
        </span>
      </HrFact>
    </dl>
  </AppPanel>
</template>
