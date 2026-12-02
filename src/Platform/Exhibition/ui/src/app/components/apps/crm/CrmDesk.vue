<script setup lang="ts">
import { computed, useId } from 'vue'
import type { TenantStatus } from '@/api/app-schemas'
import type { ActResult } from '@/composables/useAppPage'
import type { ValueMark, ValueMarks } from '@/utils/changes'
import { deskKind, formatAmount, formatMinutes, formatTicketNumber, nextTicketNumber, ticketsFiled } from './crm-desk'
import { crmActions, type CrmSettings, type CrmState, type TicketResult } from './crm-schemas'
import { crmPaths, crmTexts } from './crm-texts'

/**
 * The ticket desk of a tenant. On top stands what the next ticket gets, each value with the setting that decides it,
 * so a visitor sees what a scenario changed before filing anything: the number, the priority, where the ticket
 * goes. Then the categories of the tenant, one button each: a click files a ticket, and the application's answer
 * shows as a card. A tenant that takes no work shows the same values and a closed desk in place of the buttons.
 */
const props = defineProps<{
  settings: CrmSettings
  state: CrmState
  /** The name of the tenant's Application: "BoomDesk". */
  application: string
  status: TenantStatus
  /** False for a tenant that is disabled, scheduled or expired: the desk shows what it would do, and no button. */
  active: boolean
  /** The settings that changed with the last poll, by path. */
  marks: ValueMarks
  /** The action that is on its way, of any part of the page. */
  acting?: string
  /** The category that is being filed. */
  filing?: string
  /** What the last filing in this tenant came to. */
  last?: ActResult<TicketResult, CrmState>
}>()

const emit = defineEmits<{ file: [category: string] }>()

const texts = crmTexts.desk
const fileId = useId()

const tickets = computed(() => props.settings.tickets)
const kind = computed(() => deskKind(props.settings))
const next = computed(() => nextTicketNumber(tickets.value, props.state.tickets))

/**
 * The rules after the number and the priority go three to a row. Four of them (or one) would leave one alone in
 * the last row, so they go in pairs instead.
 */
const pairs = computed(() => {
  const others = [
    tickets.value.queue,
    tickets.value.escalateTo,
    props.settings.support.responseMinutes,
    tickets.value.autoCloseAfterMinutes,
    tickets.value.digest,
  ].filter((value) => value !== undefined).length
  return others % 3 === 1
})

const oldText = (mark: ValueMark | undefined) => (typeof mark?.old === 'string' ? mark.old : undefined)
const oldMinutes = (mark: ValueMark | undefined) =>
  typeof mark?.old === 'number' ? formatMinutes(mark.old) : undefined

/**
 * The number that the next ticket would have got before the change: a scenario changes the format, and the visitor
 * reads "KABOOM-000002, was BOOM-000002".
 */
const numberMark = computed(() => props.marks[crmPaths.numberFormat] ?? props.marks[crmPaths.prefix])
const numberWas = computed(() => {
  const format = props.marks[crmPaths.numberFormat]
  const prefix = props.marks[crmPaths.prefix]
  if (!format && !prefix) {
    return undefined
  }

  return formatTicketNumber(
    format ? oldText(format) : tickets.value.numberFormat,
    prefix ? oldText(prefix) : tickets.value.prefix,
    ticketsFiled(props.state.tickets, tickets.value.numberFormat) + 1,
  )
})

/**
 * The ticket of the last filing, while the session still has it. An application that forgot the visitor answers an
 * empty list, and the card goes with it: the page shows no ticket that the application no longer knows.
 */
const newest = computed(() => {
  const last = props.last
  return last?.kind === 'done' && props.state.tickets.some((ticket) => ticket.number === last.result.number)
    ? last.result
    : undefined
})

/** The application turned the filing down: its reason is its own answer, not an error. */
const refusal = computed(() => (props.last?.kind === 'refused' ? props.last.message : undefined))

/**
 * Said in a polite live region: that a filing is on its way, then what it came to. The words of the way there
 * stand between two answers, so the same answer is said again when it comes again.
 */
const announcement = computed(() => {
  if (props.acting === crmActions.tickets) {
    return props.filing === undefined ? '' : texts.filing(props.filing)
  }
  if (refusal.value !== undefined) {
    return `${crmTexts.answers(props.application)}: ${refusal.value}`
  }
  return newest.value ? texts.filed(newest.value.number, newest.value.priority) : ''
})
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-ticket" :description="texts.lead[kind]" data-test="crm-desk">
    <template v-if="settings.seats !== undefined" #actions>
      <UBadge
        :label="texts.seats(formatAmount(settings.seats))"
        icon="i-lucide-armchair"
        color="neutral"
        variant="subtle"
        data-test="crm-seats"
      />
    </template>

    <h4 class="text-sm font-semibold text-highlighted">{{ active ? texts.rules : texts.rulesClosed }}</h4>
    <dl class="crm-rules mt-2" :class="pairs ? 'crm-rules-pairs' : undefined" data-test="crm-rules">
      <CrmFact
        class="crm-rule-main"
        :label="texts.number"
        :path="crmPaths.numberFormat"
        :mark="numberMark"
        :was="numberWas"
      >
        <span class="font-mono font-semibold" data-test="next-number">{{ next }}</span>
      </CrmFact>
      <CrmFact class="crm-rule-main" :label="texts.priority" :path="crmPaths.priority" :mark="marks[crmPaths.priority]">
        <CrmPriority :priority="tickets.priority" />
      </CrmFact>
      <CrmFact
        v-if="tickets.queue !== undefined"
        :label="texts.queue"
        :path="crmPaths.queue"
        :mark="marks[crmPaths.queue]"
      >
        {{ tickets.queue }}
      </CrmFact>
      <CrmFact
        v-if="tickets.escalateTo !== undefined"
        :label="texts.escalateTo"
        :path="crmPaths.escalateTo"
        :mark="marks[crmPaths.escalateTo]"
      >
        {{ tickets.escalateTo }}
      </CrmFact>
      <CrmFact
        v-if="settings.support.responseMinutes !== undefined"
        :label="texts.respondWithin"
        :path="crmPaths.responseMinutes"
        :mark="marks[crmPaths.responseMinutes]"
        :was="oldMinutes(marks[crmPaths.responseMinutes])"
      >
        {{ formatMinutes(settings.support.responseMinutes) }}
      </CrmFact>
      <CrmFact
        v-if="tickets.autoCloseAfterMinutes !== undefined"
        :label="texts.autoClose"
        :path="crmPaths.autoClose"
        :mark="marks[crmPaths.autoClose]"
        :was="oldMinutes(marks[crmPaths.autoClose])"
      >
        {{ formatMinutes(tickets.autoCloseAfterMinutes) }}
      </CrmFact>
      <CrmFact
        v-if="tickets.digest !== undefined"
        :label="texts.digest"
        :path="crmPaths.digest"
        :mark="marks[crmPaths.digest]"
      >
        {{ tickets.digest }}
      </CrmFact>
    </dl>

    <template v-if="active">
      <div class="mt-5 flex flex-wrap items-baseline gap-x-3 gap-y-0.5">
        <h4 :id="fileId" class="text-sm font-semibold text-highlighted">{{ texts.file }}</h4>
        <p class="text-xs text-muted">
          {{ texts.fileHint }}
          <span class="sr-only">{{ crmTexts.decidedBy }}&nbsp;</span><ValuePath :path="crmPaths.categories" />
        </p>
        <!-- The tint around the buttons is never the only sign of a change. -->
        <p
          v-if="marks[crmPaths.categories]"
          class="flex items-center gap-1 text-xs font-medium text-toned"
          data-test="categories-mark"
        >
          <UIcon name="i-lucide-sparkles" class="size-3.5 shrink-0 text-primary" aria-hidden="true" />
          {{ crmTexts.changed }}
        </p>
      </div>
      <div
        v-if="tickets.categories.length > 0"
        role="group"
        :aria-labelledby="fileId"
        class="mt-2 flex flex-wrap gap-2"
        :class="marks[crmPaths.categories] ? '-m-1 rounded-lg bg-primary/10 p-1 ring-1 ring-primary/40' : undefined"
        data-test="crm-categories"
      >
        <UButton
          v-for="category in tickets.categories"
          :key="category"
          :label="category"
          icon="i-lucide-ticket-plus"
          :loading="filing === category"
          :disabled="acting !== undefined && filing !== category"
          :data-category="category"
          @click="emit('file', category)"
        />
      </div>
      <p v-else class="mt-2 text-sm text-muted" data-test="crm-no-categories">{{ texts.noCategories }}</p>
    </template>

    <!-- A tenant that takes no work: what the desk would do stands above; the buttons are left out. -->
    <div v-else class="mt-5 rounded-lg border border-dashed border-accented p-4" data-test="crm-closed">
      <h4 class="flex items-center gap-2 text-sm font-semibold text-highlighted">
        <UIcon name="i-lucide-door-closed" class="size-4.5 shrink-0 text-muted" aria-hidden="true" />
        {{ texts.closed.title }}
      </h4>
      <p class="mt-1 text-sm text-muted">{{ texts.closed.text(application, status) }}</p>
      <ul class="mt-2 flex flex-wrap gap-1.5" data-test="crm-closed-categories">
        <li v-for="category in tickets.categories" :key="category">
          <UBadge :label="category" color="neutral" variant="outline" />
        </li>
      </ul>
    </div>

    <!-- A refusal is the application's own answer. Everything else that is no ticket is a notice: a failed call, an
         input it does not take, a tenant that closed meanwhile. -->
    <CrmSpeech v-if="refusal !== undefined" class="mt-3" refused :who="crmTexts.answers(application)" :text="refusal" />
    <ActNotice v-else class="mt-3" :result="last" />
    <p class="sr-only" role="status" data-test="crm-filed">{{ announcement }}</p>

    <template v-if="newest || active">
      <h4 class="mt-5 text-sm font-semibold text-highlighted">{{ texts.newest }}</h4>
      <!-- Keyed by its number, so every new ticket drops in. -->
      <CrmTicketCard
        v-if="newest"
        :key="newest.number"
        class="mt-2"
        :ticket="newest"
        :settings="settings"
        :application="application"
      />
      <p
        v-else
        class="mt-2 flex items-start gap-2 rounded-lg border border-dashed border-accented p-4 text-sm text-muted"
        data-test="crm-no-ticket"
      >
        <UIcon name="i-lucide-ticket" class="mt-0.5 size-4 shrink-0" aria-hidden="true" />
        {{ state.tickets.length > 0 ? texts.newestKept(state.tickets.at(-1)!.number) : texts.newestEmpty }}
      </p>
    </template>
  </AppPanel>
</template>

<style scoped>
/* The rules as rows that are always full: one to a row on a phone, where a path needs the whole width, then two,
   then three. The number and the priority, which the scenarios change, come first and share a row of their own. */
.crm-rules {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
}

.crm-rules > * {
  flex: 1 1 100%;
}

@media (min-width: 30rem) {
  .crm-rules > * {
    flex-basis: calc(50% - 0.5rem);
  }
}

@media (min-width: 40rem) {
  .crm-rules > * {
    flex-basis: calc(33.333% - 0.5rem);
  }

  .crm-rules > .crm-rule-main,
  .crm-rules-pairs > * {
    flex-basis: calc(50% - 0.5rem);
  }
}
</style>
