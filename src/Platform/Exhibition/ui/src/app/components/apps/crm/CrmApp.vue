<script setup lang="ts">
import { computed, ref, shallowRef, watch } from 'vue'
import { useAppPage, type ActResult } from '@/composables/useAppPage'
import { useTick } from '@/composables/useTick'
import { nextTicketNumber } from './crm-desk'
import {
  crmActions,
  crmSettingsSchema,
  crmStateSchema,
  tectonicResultSchema,
  ticketResultSchema,
  type CrmState,
  type TectonicResult,
  type TicketResult,
} from './crm-schemas'

/**
 * The CRM of Fourth Wall Software, sold twice: BoomDesk for the Departments of Acme Corp, which files what went
 * wrong with a product, and LairForce CRM for Globex, which files candidates beside a ransom and a threat. One page
 * for both: which parts show follows the settings of the tenant (a customer of record where there is one, a ransom
 * where there is one), never its name.
 *
 * The page changes nothing in the configuration. It shows what the settings do, with the path of each beside it,
 * and has two actions whose outcome depends on them: a ticket, and a tectonic disruption.
 */
const page = useAppPage('crm', { settings: crmSettingsSchema, state: crmStateSchema })
const tick = useTick()

/** What the visitor's last actions in one tenant came to. */
interface DeskAnswers {
  ticket?: ActResult<TicketResult, CrmState>
  tremor?: ActResult<TectonicResult, CrmState>
  /** How often the plates were asked to move: every answer writes its line anew. */
  presses: number
}

// An answer belongs to the tenant it came from, so each tenant keeps its own: a visitor who compares two desks
// finds the ticket of each where it was filed. The record is replaced, never changed in place.
const answers = shallowRef<Readonly<Record<string, DeskAnswers>>>({})
/** The category whose ticket is on its way. */
const filing = ref<string>()

const here = computed(() => (page.tenantKey.value === undefined ? undefined : answers.value[page.tenantKey.value]))

/** The application's time, moving with the tick, for "filed 12 s ago". */
const now = computed(() => {
  void tick.value
  return page.feed.serverNow()
})

function keep(tenant: string, change: (kept: DeskAnswers) => DeskAnswers): void {
  answers.value = { ...answers.value, [tenant]: change(answers.value[tenant] ?? { presses: 0 }) }
}

/**
 * The desk and the plates say a done action and a refusal themselves, in a region of their own that is always
 * there. What is left (a failed call, an input the application does not take, a tenant that closed) shows as a
 * notice, which is no live region, so it is said here, for the tenant that is still shown.
 */
function say(tenant: string, outcome: ActResult<unknown, CrmState>): void {
  if (outcome.kind !== 'refused' && page.tenantKey.value === tenant) {
    page.announce(outcome)
  }
}

// The application forgot the visitor (twenty quiet minutes, a restart): the desk starts anew, and an answer of
// before would stand beside a list that no longer has its ticket.
watch(
  () => new Map(page.feed.tenants.value.map((tenant) => [tenant.key, tenant.state.startedAt])),
  (started, before) => {
    const forgotten = [...started].filter(([key, at]) => at === null && before.get(key)).map(([key]) => key)
    if (forgotten.length > 0) {
      answers.value = Object.fromEntries(Object.entries(answers.value).filter(([key]) => !forgotten.includes(key)))
    }
  },
)

async function file(category: string): Promise<void> {
  const tenant = page.tenantKey.value
  if (tenant === undefined || page.acting.value !== undefined) {
    return
  }

  filing.value = category
  const ticket = await page.act(crmActions.tickets, { category }, ticketResultSchema)
  filing.value = undefined
  keep(tenant, (kept) => ({ ...kept, ticket }))
  say(tenant, ticket)
}

async function adjust(): Promise<void> {
  const tenant = page.tenantKey.value
  if (tenant === undefined || page.acting.value !== undefined) {
    return
  }

  const tremor = await page.act(crmActions.tectonics, undefined, tectonicResultSchema)
  keep(tenant, (kept) => ({ ...kept, tremor, presses: kept.presses + 1 }))
  say(tenant, tremor)
}
</script>

<template>
  <AppShell :page="page">
    <template #default="{ tenant, settings, state, active }">
      <CrmDesk
        :settings="settings"
        :state="state"
        :application="settings.application.name ?? page.card.title"
        :status="tenant.status"
        :active="active"
        :marks="page.marks.value"
        :acting="page.acting.value"
        :filing="filing"
        :last="here?.ticket"
        @file="file"
      />
      <CrmTickets :tickets="state.tickets" :next="nextTicketNumber(settings.tickets, state.tickets)" :now="now" />
      <div class="grid items-start gap-4 sm:grid-cols-2">
        <CrmCustomer v-if="settings.customers" :customers="settings.customers" :marks="page.marks.value" />
        <CrmRansom
          v-if="settings.ransom"
          :ransom="settings.ransom"
          :application="settings.application.name ?? page.card.title"
          :marks="page.marks.value"
        />
        <CrmTectonics
          :threats="settings.threats"
          :application="settings.application.name ?? page.card.title"
          :active="active"
          :marks="page.marks.value"
          :acting="page.acting.value"
          :last="here?.tremor"
          :presses="here?.presses"
          @adjust="adjust"
        />
      </div>
    </template>
  </AppShell>
</template>
