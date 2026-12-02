<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useAppPage, type ActResult } from '@/composables/useAppPage'
import { departmentName } from '@/utils/tenants'
import { keepingFocus } from './hr-focus'
import { rulesOf } from './hr-logic'
import { incidentSaid, leaveSaid } from './hr-texts'
import {
  hrActions,
  hrSettingsSchema,
  hrStateSchema,
  incidentResultSchema,
  leaveResultSchema,
  type HrState,
  type IncidentResult,
  type LeaveResult,
} from './hr-schemas'

/**
 * The HR of Fourth Wall Software, sold twice: ToonDayHR for the Departments of Acme Corp, which counts the lives of
 * its employees, and HammockHR for Globex, which relocates them. One page for both: which parts show follows the
 * settings of the tenant (hearts where there are survival settings, perks where there are any), never its name.
 *
 * The page changes nothing in the configuration. It shows what the settings do, with the path of each beside it,
 * and has two actions whose outcome depends on them: an incident, and a leave request.
 */
const page = useAppPage('hr', { settings: hrSettingsSchema, state: hrStateSchema })

// The settings that decide each action, as one text. An answer is of its moment: when a scenario changes one of
// these under it, the page says that the answer is from before, and the visitor tries again.
const incidentRules = computed(() => rulesOf(page.settings.value?.survival, page.settings.value?.reconstitution))
const leaveRules = computed(() => rulesOf(page.settings.value?.leave))

/** The last incident of the visitor in the tenant that is shown: who it was about, and what it came to. */
const incident = ref<{ employee: string; outcome: ActResult<IncidentResult, HrState>; rules: string }>()
/** The last leave request there. */
const leave = ref<{ outcome: ActResult<LeaveResult, HrState>; rules: string }>()
/** The employee whose incident is on its way. */
const reporting = ref<string>()

function forget(): void {
  incident.value = undefined
  leave.value = undefined
}

// An answer belongs to the tenant it came from.
watch(page.tenantKey, forget)
// The application forgot the visitor (twenty quiet minutes, a restart): the roster starts anew, and an answer of
// before would stand beside hearts that it no longer explains.
watch(
  () => page.state.value?.startedAt,
  (now, before) => {
    // Null is a session that has not started. Undefined is no tenant to show at all, which forgets nothing.
    if (before && now === null) {
      forget()
    }
  },
)

async function report(employee: string): Promise<void> {
  if (page.acting.value !== undefined) {
    return
  }

  const tenant = page.tenantKey.value
  const outcome = await keepingFocus(async () => {
    reporting.value = employee
    const answer = await page.act(hrActions.incidents, { employee }, incidentResultSchema)
    reporting.value = undefined
    // The visitor may have moved on to another tenant while the application answered.
    if (page.tenantKey.value !== tenant) {
      return undefined
    }
    incident.value = { employee, outcome: answer, rules: incidentRules.value }
    return answer
  })
  // Said once the focus is back on the button: a screen reader that is told of the focus right after the answer
  // would cut the answer short.
  if (outcome) {
    page.announce(outcome, incidentSaid)
  }
}

async function request(employee: string, days: number): Promise<void> {
  if (page.acting.value !== undefined) {
    return
  }

  const tenant = page.tenantKey.value
  const outcome = await keepingFocus(async () => {
    const answer = await page.act(hrActions.leaveRequests, { employee, days }, leaveResultSchema)
    if (page.tenantKey.value !== tenant) {
      return undefined
    }
    leave.value = { outcome: answer, rules: leaveRules.value }
    return answer
  })
  if (outcome) {
    page.announce(outcome, leaveSaid)
  }
}
</script>

<template>
  <AppShell :page="page">
    <template #default="{ tenant, settings, state, active }">
      <HrPerks
        v-if="settings.relocation || settings.dressCode || settings.payroll.bonusDelivery !== undefined"
        :application="settings.application.name ?? page.card.title"
        :settings="settings"
        :marks="page.marks.value"
      />
      <HrRoster
        :application="settings.application.name ?? page.card.title"
        :department="departmentName(tenant)"
        :settings="settings"
        :state="state"
        :active="active"
        :status="tenant.status"
        :marks="page.marks.value"
        :busy="page.acting.value !== undefined"
        :pending="reporting"
        :last="incident"
        :outdated="incident !== undefined && incident.rules !== incidentRules"
        @report="report"
      />
      <HrLeaveDesk
        :application="settings.application.name ?? page.card.title"
        :settings="settings"
        :state="state"
        :active="active"
        :status="tenant.status"
        :marks="page.marks.value"
        :busy="page.acting.value !== undefined"
        :pending="page.acting.value === hrActions.leaveRequests"
        :last="leave?.outcome"
        :outdated="leave !== undefined && leave.rules !== leaveRules"
        @request="request"
      />
      <HrPolicy :settings="settings" :marks="page.marks.value" />
    </template>
  </AppShell>
</template>
