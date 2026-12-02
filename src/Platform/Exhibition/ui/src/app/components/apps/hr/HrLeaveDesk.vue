<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { TenantStatus } from '@/api/app-schemas'
import type { ActResult } from '@/composables/useAppPage'
import type { ValueMarks } from '@/utils/changes'
import { formatDays, leaveChoices, leaveOf } from './hr-logic'
import type { HrSettings, HrState, LeaveResult } from './hr-schemas'
import { hrTexts } from './hr-texts'

/**
 * The leave desk of a tenant, the same in ToonDayHR and HammockHR: the leave of a year as the configuration adds it
 * up (base + bonus = total), an employee and a number of days to pick, and the application's answer. A request is
 * approved while the days taken stay within `leave.totalDays`, so the scenario that raises the base approves what
 * was refused a moment before.
 */
const props = defineProps<{
  application: string
  settings: HrSettings
  state: HrState
  active: boolean
  status: TenantStatus
  marks: ValueMarks
  /** An action of the page is on its way: no second one starts. */
  busy: boolean
  /** A leave request is on its way. */
  pending: boolean
  /** What the last request of the visitor in this tenant came to. */
  last?: ActResult<LeaveResult, HrState>
  /** The settings that decide a request changed since that answer. */
  outdated?: boolean
}>()

const emit = defineEmits<{ request: [employee: string, days: number] }>()

const texts = hrTexts.leave

const days = (value: number | undefined) => (value === undefined ? hrTexts.notSet : formatDays(value))

const balances = computed(() =>
  props.state.employees.map((employee) => ({ employee, balance: leaveOf(props.settings, employee) })),
)
const balanceOf = (id: unknown) => balances.value.find((entry) => entry.employee.id === id)?.balance

// The choice of the visitor. The first employee and a working week to start with; a roster of another tenant
// starts with its own first employee.
const employee = ref<string>()
const asked = ref<string>(String(leaveChoices[1]))

watch(
  () => props.state.employees.map((entry) => entry.id),
  (ids) => {
    if (employee.value === undefined || !ids.includes(employee.value)) {
      employee.value = ids[0]
    }
  },
  { immediate: true },
)

const employeeItems = computed(() =>
  props.state.employees.map((entry) => ({ value: entry.id, label: entry.name, description: entry.role })),
)
const dayItems = leaveChoices.map((choice) => ({ value: String(choice), label: texts.daysChoice(choice) }))

const nobodyAsked = computed(
  () => props.last === undefined && props.state.employees.every((entry) => entry.leaveDaysTaken === 0),
)

function submit(): void {
  if (employee.value !== undefined && !props.busy) {
    emit('request', employee.value, Number(asked.value))
  }
}
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-tree-palm" :description="texts.lead" data-test="hr-leave">
    <h4 class="sr-only">{{ texts.sum }}</h4>
    <dl class="-mx-2 grid grid-cols-3 gap-x-1" data-test="leave-sum">
      <HrFact big :label="texts.base" :value="days(settings.leave.baseDays)" paths="leave.baseDays" :marks="marks" />
      <HrFact big :label="texts.bonus" :value="days(settings.leave.bonusDays)" paths="leave.bonusDays" :marks="marks" />
      <HrFact big :label="texts.total" :value="days(settings.leave.totalDays)" paths="leave.totalDays" :marks="marks" />
    </dl>

    <!-- The desk itself: who, for how long, and the button. -->
    <form
      v-if="active"
      class="mt-4 grid gap-x-6 gap-y-4 sm:grid-cols-2"
      data-test="leave-form"
      @submit.prevent="submit"
    >
      <URadioGroup
        v-model="employee"
        :legend="texts.who"
        :items="employeeItems"
        variant="table"
        :disabled="busy"
        data-test="leave-employee"
      >
        <template #description="{ item }">
          <span class="block truncate">{{ item.description }}</span>
          <span class="mt-1 block font-medium text-toned" :data-balance="item.value">
            <template v-if="balanceOf(item.value)?.total === undefined">{{ texts.noTotal }}</template>
            <template v-else>
              {{ texts.balance(balanceOf(item.value)!.left!, balanceOf(item.value)!.total!) }}
            </template>
          </span>
          <!-- The part of the year that is gone; the words above say it in numbers. -->
          <span class="mt-1 block h-1.5 overflow-hidden rounded-full bg-accented" aria-hidden="true">
            <span
              class="block h-full rounded-full bg-inverted"
              :style="{ width: `${Math.round((balanceOf(item.value)?.share ?? 0) * 100)}%` }"
            />
          </span>
        </template>
      </URadioGroup>

      <div class="space-y-4">
        <URadioGroup
          v-model="asked"
          :legend="texts.days"
          :items="dayItems"
          variant="card"
          orientation="horizontal"
          :disabled="busy"
          :ui="{ fieldset: 'grid grid-cols-2 gap-2', item: 'p-3' }"
          data-test="leave-days"
        />

        <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
          <UButton
            type="submit"
            :label="texts.request"
            icon="i-lucide-calendar-plus"
            :loading="pending"
            :disabled="busy"
            data-test="request-leave"
          />
          <ValuePath path="leave.totalDays" />
        </div>

        <!-- The page says the answer to a screen reader (HrApp): a block that comes with its text is no live
             region. -->
        <div v-if="last?.kind === 'done'" class="rounded-md bg-elevated px-3 py-2.5 text-sm" data-test="leave-result">
          <p class="flex items-center gap-1.5 font-medium text-highlighted">
            <UIcon name="i-lucide-calendar-check" class="size-4 shrink-0 text-success" aria-hidden="true" />
            {{ last.result.message }}
          </p>
          <p class="mt-0.5 text-toned">
            {{ texts.approved(last.result.name, last.result.days, last.result.leaveDaysLeft, last.result.totalDays) }}
          </p>
        </div>
        <ActNotice v-else :result="last" />
        <p v-if="last && outdated" class="flex items-start gap-1.5 text-xs text-toned" data-test="leave-outdated">
          <UIcon name="i-lucide-history" class="mt-0.5 size-3.5 shrink-0" aria-hidden="true" />
          {{ texts.outdated }}
        </p>

        <p v-if="nobodyAsked" class="text-sm text-muted" data-test="leave-empty">{{ texts.empty }}</p>
      </div>
    </form>

    <!-- A tenant that takes no work: where everybody stands, and why nothing can be asked. -->
    <template v-else>
      <p class="mt-4 flex items-start gap-2 text-sm text-toned" data-test="leave-inactive">
        <UIcon name="i-lucide-ban" class="mt-0.5 size-4 shrink-0" aria-hidden="true" />
        {{ texts.inactive(application, status) }}
      </p>
      <ul class="mt-3 grid gap-x-6 gap-y-2 sm:grid-cols-2" data-test="leave-balances">
        <li v-for="entry in balances" :key="entry.employee.id" class="min-w-0 text-sm">
          <span class="block truncate font-medium text-highlighted">{{ entry.employee.name }}</span>
          <span class="block text-toned">
            <template v-if="entry.balance.total === undefined">{{ texts.noTotal }}</template>
            <template v-else>{{ texts.balance(entry.balance.left!, entry.balance.total) }}</template>
          </span>
        </li>
      </ul>
    </template>

    <dl class="-mx-2 mt-3">
      <HrFact
        :label="texts.carryOver"
        :value="
          settings.leave.carryOver === undefined ? hrTexts.notSet : settings.leave.carryOver ? hrTexts.yes : hrTexts.no
        "
        paths="leave.carryOver"
        :marks="marks"
      />
    </dl>
  </AppPanel>
</template>
