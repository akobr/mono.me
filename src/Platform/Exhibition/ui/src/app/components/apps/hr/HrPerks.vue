<script setup lang="ts">
import type { ValueMarks } from '@/utils/changes'
import { formatValue } from '@/utils/values'
import type { HrSettings } from './hr-schemas'
import { currencyText, hrTexts } from './hr-texts'

/**
 * What HammockHR has in place of hearts: the relocation package, the dress code and a payroll in gold. Each is a
 * small card of its own, with the paths of the settings it reads. A part that the configuration does not have is
 * left out, so the panel follows the tenant and not the name of its Application.
 */
defineProps<{ application: string; settings: HrSettings; marks: ValueMarks }>()

const texts = hrTexts.perks
const text = (value: unknown) => (value === undefined ? hrTexts.notSet : formatValue(value))
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-gift" :description="texts.lead(application)" data-test="hr-perks">
    <div class="grid gap-3 sm:grid-cols-2">
      <section
        v-if="settings.relocation"
        class="min-w-0 rounded-lg border border-default p-3 sm:col-span-2"
        data-test="perk-relocation"
      >
        <h4 class="flex items-center gap-2.5 text-sm font-semibold text-highlighted">
          <BrandFill
            as="span"
            :color="settings.branding.primaryColor"
            class="flex size-8 shrink-0 items-center justify-center rounded-full"
            aria-hidden="true"
          >
            <UIcon name="i-lucide-truck" class="size-4" />
          </BrandFill>
          {{ texts.relocation }}
        </h4>
        <dl class="-mx-2 mt-2 grid gap-x-2 gap-y-0.5 sm:grid-cols-2">
          <HrFact
            big
            :label="texts.package"
            :value="text(settings.relocation.package)"
            paths="relocation.package"
            :marks="marks"
          />
          <HrFact
            big
            :label="texts.target"
            :value="text(settings.relocation.quarterlyTarget)"
            paths="relocation.quarterlyTarget"
            :marks="marks"
          />
          <HrFact
            class="sm:col-span-2"
            :label="texts.includes"
            paths="relocation.includes"
            :marks="marks"
            data-test="relocation-includes"
          >
            <template v-if="settings.relocation.includes.length === 0">
              {{ text(settings.relocation.includes) }}
            </template>
            <span v-else class="mt-0.5 flex flex-wrap gap-1.5">
              <UBadge
                v-for="item in settings.relocation.includes"
                :key="item"
                :label="item"
                icon="i-lucide-check"
                color="neutral"
                variant="subtle"
              />
            </span>
          </HrFact>
        </dl>
      </section>

      <section v-if="settings.dressCode" class="min-w-0 rounded-lg border border-default p-3" data-test="perk-dress">
        <h4 class="flex items-center gap-2.5 text-sm font-semibold text-highlighted">
          <BrandFill
            as="span"
            :color="settings.branding.primaryColor"
            class="flex size-8 shrink-0 items-center justify-center rounded-full"
            aria-hidden="true"
          >
            <UIcon name="i-lucide-shirt" class="size-4" />
          </BrandFill>
          {{ texts.dressCode }}
        </h4>
        <dl class="-mx-2 mt-2 grid gap-y-0.5">
          <HrFact
            :label="texts.dressDefault"
            :value="text(settings.dressCode.default)"
            paths="dressCode.default"
            :marks="marks"
          />
          <HrFact
            :label="texts.neckties"
            :value="text(settings.dressCode.neckties)"
            paths="dressCode.neckties"
            :marks="marks"
          />
          <HrFact :label="texts.shoes" :value="text(settings.dressCode.shoes)" paths="dressCode.shoes" :marks="marks" />
        </dl>
      </section>

      <section class="min-w-0 rounded-lg border border-default p-3" data-test="perk-payroll">
        <h4 class="flex items-center gap-2.5 text-sm font-semibold text-highlighted">
          <BrandFill
            as="span"
            :color="settings.branding.primaryColor"
            class="flex size-8 shrink-0 items-center justify-center rounded-full"
            aria-hidden="true"
          >
            <UIcon name="i-lucide-coins" class="size-4" />
          </BrandFill>
          {{ texts.payroll }}
        </h4>
        <dl class="-mx-2 mt-2 grid gap-y-0.5">
          <HrFact
            big
            :label="texts.currency"
            :value="settings.payroll.currency === undefined ? hrTexts.notSet : currencyText(settings.payroll.currency)"
            paths="payroll.currency"
            :marks="marks"
          />
          <HrFact
            :label="texts.bonus"
            :value="text(settings.payroll.bonusDelivery)"
            paths="payroll.bonusDelivery"
            :marks="marks"
          />
        </dl>
      </section>
    </div>
  </AppPanel>
</template>
