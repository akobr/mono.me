<script setup lang="ts">
import type { ValueMarks } from '@/utils/changes'
import type { CadSettings } from './cad-schemas'
import { formatDuration, formatWeight } from './cad-simulation'
import { cadTexts, forecastOf } from './cad-texts'

/**
 * The job card of the worker: the JobInstance of the tenant's GravitySuspensionWorker, which the application reads
 * as a document of its own and shows as `job` of the settings. What it scans for and from which weight decides
 * whether a part is held; its hang time decides for how long. Nothing here can be pressed.
 */
defineProps<{ settings: CadSettings; marks: ValueMarks }>()

const texts = cadTexts.worker
const duration = (value: unknown) => (typeof value === 'number' ? formatDuration(value) : String(value))
const seconds = (value: unknown) => (typeof value === 'number' ? formatDuration(value * 1000) : String(value))
const weight = (value: unknown) => (typeof value === 'number' ? formatWeight(value) : String(value))
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-bot" :description="texts.lead" data-test="cad-worker">
    <p v-if="!settings.job" class="text-sm text-toned" data-test="worker-missing">{{ texts.missing }}</p>
    <template v-else>
      <p class="text-sm text-toned" data-test="worker-forecast">{{ forecastOf(settings) }}</p>
      <dl class="-mx-2 mt-2 grid grid-cols-2 gap-x-2 gap-y-0.5">
        <CadFact class="col-span-2" :label="texts.scans" paths="job.scan.objects" :marks="marks">
          <span v-if="(settings.job.scan?.objects ?? []).length === 0">{{ texts.nothing }}</span>
          <span v-else class="mt-0.5 flex flex-wrap gap-1.5 font-normal">
            <UBadge
              v-for="kind in settings.job.scan?.objects"
              :key="kind"
              :label="kind"
              icon="i-lucide-scan-eye"
              color="neutral"
              variant="subtle"
              data-test="scan-kind"
            />
          </span>
        </CadFact>
        <CadFact
          :label="texts.holds"
          :value="
            settings.job.suspend?.hangTimeMs === undefined
              ? cadTexts.notSet
              : formatDuration(settings.job.suspend.hangTimeMs)
          "
          paths="job.suspend.hangTimeMs"
          :marks="marks"
          :format="duration"
          big
        />
        <CadFact
          :label="texts.minWeight"
          :value="
            settings.job.scan?.minWeightKg === undefined ? cadTexts.notSet : formatWeight(settings.job.scan.minWeightKg)
          "
          paths="job.scan.minWeightKg"
          :marks="marks"
          :format="weight"
          big
        />
        <CadFact
          :label="texts.interval"
          :value="
            settings.job.scan?.intervalSeconds === undefined
              ? cadTexts.notSet
              : formatDuration(settings.job.scan.intervalSeconds * 1000)
          "
          paths="job.scan.intervalSeconds"
          :marks="marks"
          :format="seconds"
        />
        <CadFact
          :label="texts.until"
          :value="settings.job.suspend?.until ?? cadTexts.notSet"
          paths="job.suspend.until"
          :marks="marks"
        />
        <CadFact
          class="col-span-2"
          :label="texts.onTimeout"
          :value="settings.job.onTimeout ?? cadTexts.notSet"
          paths="job.onTimeout"
          :marks="marks"
        />
      </dl>
    </template>
  </AppPanel>
</template>
