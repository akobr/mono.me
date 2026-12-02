<script setup lang="ts">
import { computed } from 'vue'
import type { TenantStatus } from '@/api/app-schemas'
import type { ActResult } from '@/composables/useAppPage'
import type { ValueMarks } from '@/utils/changes'
import { formatValue } from '@/utils/values'
import { heartsOf, initialsOf, nextMethod, reconstitutionMeter } from './hr-logic'
import type { HrSettings, HrState, IncidentResult } from './hr-schemas'
import { hrTexts } from './hr-texts'

/**
 * The roster of a tenant: four employees, each a card. In ToonDayHR a card has the employee's hearts and the button
 * that costs one; the outcome of an incident shows in the card it happened in. HammockHR has the same roster without
 * hearts: its configuration has no survival settings, so the same button gets the application's refusal there.
 *
 * Nothing here decides anything. The hearts are the tenant's `survival.livesPerEmployee` minus the lives the visitor
 * took, the meter is `reconstitution.maxPerDay`, and the paths stand beside them in small print.
 */
const props = defineProps<{
  application: string
  department: string
  settings: HrSettings
  state: HrState
  active: boolean
  status: TenantStatus
  marks: ValueMarks
  /** An action of the page is on its way: no second one starts. */
  busy: boolean
  /** The employee whose incident is on its way. */
  pending?: string
  /** The last incident of the visitor in this tenant, and who it was about. */
  last?: { employee: string; outcome: ActResult<IncidentResult, HrState> }
  /** The settings that decide an incident changed since that answer. */
  outdated?: boolean
}>()

defineEmits<{ report: [employee: string] }>()

const texts = hrTexts.roster
/** A result is a snapshot of its moment: its values are never marked as changed. */
const noMarks: ValueMarks = {}

const survival = computed(() => props.settings.survival)
const reconstitution = computed(() => props.settings.reconstitution)
const meter = computed(() => reconstitutionMeter(props.settings, props.state))
const upNext = computed(() => nextMethod(reconstitution.value?.methods, props.state.reconstitutionsToday))

const cards = computed(() =>
  props.state.employees.map((employee) => ({
    employee,
    initials: initialsOf(employee.name),
    hearts: heartsOf(props.settings, employee),
    last: props.last?.employee === employee.id ? props.last.outcome : undefined,
  })),
)

const untouched = computed(() => props.last === undefined && props.state.reconstitutionsToday === 0)

const onOff = (value: boolean | undefined) => (value === undefined ? hrTexts.notSet : value ? hrTexts.on : hrTexts.off)
const text = (value: unknown) => (value === undefined ? hrTexts.notSet : formatValue(value))
</script>

<template>
  <AppPanel
    :title="texts.title"
    icon="i-lucide-heart-pulse"
    :description="survival ? texts.lead(department) : texts.leadWithoutLives(department, application)"
    data-test="hr-roster"
  >
    <!-- The two numbers the roster runs on: the hearts of everybody, and the day's reconstitutions against the limit. -->
    <dl v-if="survival || reconstitution" class="-mx-2 mb-3 grid grid-cols-2 gap-x-2">
      <HrFact
        v-if="survival"
        big
        :label="texts.facts.lives"
        :value="text(survival.livesPerEmployee)"
        paths="survival.livesPerEmployee"
        :marks="marks"
        data-test="lives-per-employee"
      />
      <HrFact
        v-if="reconstitution"
        big
        :label="texts.meter.label"
        paths="reconstitution.maxPerDay"
        :marks="marks"
        data-test="reconstitution-meter"
        :data-used="meter.used"
        :data-full="meter.full ? 'true' : undefined"
      >
        <span class="flex flex-wrap items-center gap-x-2.5 gap-y-1">
          <span data-test="meter-count">
            {{ meter.max === undefined ? texts.meter.noLimit(meter.used) : texts.meter.of(meter.used, meter.max) }}
          </span>
          <span v-if="meter.marks.length > 0" class="flex gap-1" aria-hidden="true">
            <span
              v-for="(used, index) in meter.marks"
              :key="index"
              class="h-2.5 w-5 rounded-full ring-1 ring-inset"
              :class="used ? 'bg-inverted ring-inverted' : 'bg-default ring-accented'"
            />
          </span>
        </span>
        <span v-if="meter.full" class="mt-0.5 flex items-center gap-1 text-xs font-medium text-toned">
          <UIcon name="i-lucide-hand" class="size-3.5 shrink-0" aria-hidden="true" />
          {{ texts.meter.full }}
        </span>
      </HrFact>
    </dl>

    <p v-if="!active" class="mb-3 flex items-start gap-2 text-sm text-toned" data-test="roster-inactive">
      <UIcon name="i-lucide-ban" class="mt-0.5 size-4 shrink-0" aria-hidden="true" />
      {{ survival ? texts.inactive(application, status) : texts.inactiveWithoutLives(application, status) }}
    </p>

    <ul class="grid gap-3 sm:grid-cols-2">
      <li
        v-for="card in cards"
        :key="card.employee.id"
        class="flex min-w-0 flex-col rounded-lg border border-default p-3"
        data-test="employee"
        :data-employee="card.employee.id"
      >
        <div class="flex items-center gap-3">
          <BrandFill
            as="span"
            :color="settings.branding.primaryColor"
            class="flex size-9 shrink-0 items-center justify-center rounded-full text-xs font-bold"
            aria-hidden="true"
          >
            {{ card.initials }}
          </BrandFill>
          <div class="min-w-0">
            <h4 class="truncate text-sm font-semibold text-highlighted">{{ card.employee.name }}</h4>
            <p class="truncate text-xs text-muted">{{ card.employee.role }}</p>
          </div>
        </div>

        <HrHearts v-if="card.hearts" :hearts="card.hearts" class="mt-3" />
        <p v-else class="mt-3 flex items-center gap-1.5 text-xs font-medium text-toned" data-test="no-lives">
          <UIcon name="i-lucide-heart-off" class="size-5 shrink-0 text-dimmed" aria-hidden="true" />
          {{ texts.noLives }}
        </p>

        <div v-if="active" class="mt-3">
          <UButton
            :label="texts.report"
            :aria-label="texts.reportFor(card.employee.name)"
            icon="i-lucide-siren"
            size="sm"
            :color="survival ? 'primary' : 'neutral'"
            :variant="survival ? 'solid' : 'outline'"
            :loading="pending === card.employee.id"
            :disabled="busy"
            data-test="report-incident"
            @click="$emit('report', card.employee.id)"
          />
        </div>

        <!-- What the last incident came to, in the card it happened in. The page says it to a screen reader
             (HrApp): a block that comes with its text is no live region. -->
        <template v-if="card.last">
          <div
            v-if="card.last.kind === 'done'"
            class="mt-3 space-y-2"
            data-test="incident-result"
            :data-alert="card.last.result.alert ? 'true' : undefined"
          >
            <UAlert
              v-if="card.last.result.alert"
              color="warning"
              variant="subtle"
              icon="i-lucide-megaphone"
              :title="texts.alert.title(card.last.result.alertChannel)"
              :ui="{ root: 'p-3' }"
              data-test="incident-alert"
            >
              <template #description>
                {{ texts.alert.text(card.last.result.name, card.last.result.livesLost, survival?.alertAfterLosses) }}
                <span class="mt-1 flex flex-wrap gap-x-2">
                  <ValuePath path="survival.alertAfterLosses" />
                  <ValuePath path="survival.alertChannel" />
                </span>
              </template>
            </UAlert>
            <div class="rounded-md bg-elevated px-3 py-2.5 text-sm">
              <p class="font-medium text-highlighted">
                {{
                  texts.result.lost(
                    card.last.result.name,
                    card.last.result.livesLeft,
                    card.last.result.livesLeft + card.last.result.livesLost,
                  )
                }}
              </p>
              <p class="mt-0.5 text-toned" data-test="incident-message">{{ card.last.result.message }}</p>
              <dl
                v-if="card.last.result.method !== undefined || card.last.result.form !== undefined"
                class="-mx-2 mt-1.5 grid gap-x-1"
              >
                <HrFact
                  v-if="card.last.result.method !== undefined"
                  :label="texts.result.method"
                  :value="card.last.result.method"
                  paths="reconstitution.methods"
                  :marks="noMarks"
                  data-test="incident-method"
                />
                <HrFact
                  v-if="card.last.result.form !== undefined"
                  :label="texts.result.form"
                  :value="card.last.result.form"
                  paths="reconstitution.requiresForm"
                  :marks="noMarks"
                  data-test="incident-form"
                />
              </dl>
            </div>
          </div>
          <ActNotice v-else class="mt-3" :result="card.last" />

          <p v-if="outdated" class="mt-2 flex items-start gap-1.5 text-xs text-toned" data-test="incident-outdated">
            <UIcon name="i-lucide-history" class="mt-0.5 size-3.5 shrink-0" aria-hidden="true" />
            {{ texts.outdated }}
          </p>
        </template>
      </li>
    </ul>

    <p v-if="active && untouched" class="mt-3 text-sm text-muted" data-test="roster-empty">
      {{ survival ? texts.empty : texts.emptyWithoutLives }}
    </p>

    <h4 class="mt-4 text-sm font-semibold text-highlighted">{{ texts.facts.heading }}</h4>
    <dl class="-mx-2 mt-1 grid gap-x-2 gap-y-0.5 sm:grid-cols-2" data-test="roster-facts">
      <template v-if="survival">
        <HrFact
          :label="texts.facts.tracking"
          :value="onOff(survival.enabled)"
          paths="survival.enabled"
          :marks="marks"
        />
        <HrFact
          :label="texts.facts.reset"
          :value="text(survival.resetCycle)"
          paths="survival.resetCycle"
          :marks="marks"
        />
        <HrFact
          :label="texts.facts.alertAfter"
          :value="
            survival.alertAfterLosses === undefined
              ? hrTexts.notSet
              : texts.facts.alertAfterValue(survival.alertAfterLosses)
          "
          paths="survival.alertAfterLosses"
          :marks="marks"
        />
        <HrFact
          :label="texts.facts.alertChannel"
          :value="text(survival.alertChannel)"
          paths="survival.alertChannel"
          :marks="marks"
        />
      </template>
      <HrFact
        v-else
        :label="texts.facts.tracking"
        :value="texts.facts.trackingAbsent"
        paths="survival"
        :marks="marks"
      />

      <template v-if="reconstitution">
        <HrFact
          class="sm:col-span-2"
          :label="texts.facts.methods"
          paths="reconstitution.methods"
          :marks="marks"
          data-test="methods"
        >
          <template v-if="reconstitution.methods.length === 0">{{ text(reconstitution.methods) }}</template>
          <span v-else class="mt-0.5 flex flex-wrap gap-1.5">
            <UBadge
              v-for="method in reconstitution.methods"
              :key="method"
              :color="method === upNext ? 'primary' : 'neutral'"
              variant="subtle"
              :icon="method === upNext ? 'i-lucide-arrow-right' : undefined"
              :data-next="method === upNext ? 'true' : undefined"
            >
              {{ method }}<template v-if="method === upNext"> · {{ texts.facts.next }}</template>
            </UBadge>
          </span>
        </HrFact>
        <HrFact
          class="sm:col-span-2"
          :label="texts.facts.form"
          :value="text(reconstitution.requiresForm)"
          paths="reconstitution.requiresForm"
          :marks="marks"
        />
      </template>
    </dl>
  </AppPanel>
</template>
