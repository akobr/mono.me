<script setup lang="ts">
import { computed } from 'vue'
import type { ValueMarks } from '@/utils/changes'
import type { CadSettings } from './cad-schemas'
import { formatNumber } from './cad-simulation'
import { cadTexts, stockOf } from './cad-texts'

/**
 * The anvil stock of the Department against its reorder level, as a bar with the level marked on it. Whether the
 * stock is fine is said in words and with an icon beside the bar, never by its color alone.
 */
const props = defineProps<{ settings: CadSettings; marks: ValueMarks }>()

const texts = cadTexts.inventory
const tons = (value: unknown) => (typeof value === 'number' ? texts.tons(formatNumber(value)) : String(value))

const stock = computed(() => stockOf(props.settings.inventory))
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-warehouse" :description="texts.lead" data-test="cad-inventory">
    <p v-if="!settings.inventory" class="text-sm text-toned" data-test="inventory-missing">{{ texts.missing }}</p>
    <template v-else>
      <template v-if="stock">
        <div class="relative mt-1 pb-5">
          <div
            class="h-4 overflow-hidden rounded-full bg-elevated ring-1 ring-accented"
            role="meter"
            :aria-label="texts.meter"
            aria-valuemin="0"
            :aria-valuemax="stock.max"
            :aria-valuenow="stock.stock"
            :aria-valuetext="texts.meterText(tons(stock.stock), tons(stock.reorder))"
            data-test="stock-meter"
          >
            <div
              class="h-full rounded-full"
              :class="stock.low ? 'bg-warning' : 'bg-success'"
              :style="{ width: `${stock.stockPercent}%` }"
              data-test="stock-fill"
            />
          </div>
          <!-- The reorder level: a tick through the bar, named under it. -->
          <div
            class="absolute -top-1 h-6 w-0.5 -translate-x-1/2 bg-inverted"
            :style="{ left: `${stock.reorderPercent}%` }"
            aria-hidden="true"
            data-test="stock-reorder"
          />
          <span
            class="absolute bottom-0 text-xs text-muted"
            :class="stock.reorderPercent > 70 ? '-translate-x-full pr-1.5' : 'pl-1.5'"
            :style="{ left: `${stock.reorderPercent}%` }"
            aria-hidden="true"
          >
            {{ texts.marker }}
          </span>
        </div>
        <p class="flex items-center gap-1.5 text-sm font-medium text-highlighted" data-test="stock-verdict">
          <UIcon
            :name="stock.low ? 'i-lucide-triangle-alert' : 'i-lucide-circle-check'"
            class="size-4 shrink-0"
            :class="stock.low ? 'text-warning' : 'text-success'"
            aria-hidden="true"
          />
          {{ stock.low ? texts.low : texts.fine }}
        </p>
      </template>
      <dl class="-mx-2 mt-2 grid grid-cols-2 gap-x-2 gap-y-0.5">
        <CadFact
          :label="texts.stock"
          :value="
            settings.inventory.anvilStockTons === undefined ? cadTexts.notSet : tons(settings.inventory.anvilStockTons)
          "
          paths="inventory.anvilStockTons"
          :marks="marks"
          :format="tons"
          big
        />
        <CadFact
          :label="texts.reorder"
          :value="
            settings.inventory.reorderAtTons === undefined ? cadTexts.notSet : tons(settings.inventory.reorderAtTons)
          "
          paths="inventory.reorderAtTons"
          :marks="marks"
          :format="tons"
          big
        />
      </dl>
    </template>
  </AppPanel>
</template>
