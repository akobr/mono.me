<script setup lang="ts">
import { computed } from 'vue'
import { formatAgo } from '@/utils/values'
import type { CrmTicket } from './crm-schemas'
import { crmTexts } from './crm-texts'

/**
 * The tickets of the session in the tenant: the last ten, newest first. A ticket keeps what it got when it was
 * filed, so after a scenario the list shows both: BOOM-000001 above it, KABOOM-000002 on top.
 */
const props = defineProps<{
  /** As the application keeps them: the oldest first. */
  tickets: readonly CrmTicket[]
  /** The number that the next ticket gets, for the line of an empty list. */
  next: string
  /** The application's time now in milliseconds; undefined before its first answer. */
  now?: number
}>()

const texts = crmTexts.session

const newestFirst = computed(() => props.tickets.toReversed())

const ago = (ticket: CrmTicket) =>
  props.now === undefined ? undefined : texts.filedAgo(formatAgo(props.now - Date.parse(ticket.createdAt)))
</script>

<template>
  <AppPanel :title="texts.title" icon="i-lucide-list-ordered" :description="texts.lead" data-test="crm-tickets">
    <template v-if="tickets.length > 0" #actions>
      <UBadge :label="texts.count(tickets.length)" color="neutral" variant="subtle" data-test="crm-ticket-count" />
    </template>

    <ul v-if="tickets.length > 0" class="divide-y divide-default">
      <li
        v-for="ticket in newestFirst"
        :key="ticket.number"
        class="flex flex-wrap items-center gap-x-3 gap-y-1 py-2 first:pt-0 last:pb-0"
        data-test="crm-ticket-row"
      >
        <span class="font-mono text-sm font-semibold text-highlighted" data-test="number">{{ ticket.number }}</span>
        <span class="min-w-0 text-sm text-toned wrap-anywhere">{{ ticket.category }}</span>
        <CrmPriority :priority="ticket.priority" size="sm" />
        <span v-if="ago(ticket)" class="ms-auto text-xs text-muted" data-test="filed-ago">{{ ago(ticket) }}</span>
      </li>
    </ul>

    <p v-else class="text-sm text-muted" data-test="crm-tickets-empty">
      <!-- The number stays in one piece: BOOM-000001 must not break at its dash. -->
      {{ texts.empty }} {{ texts.first }}
      <span class="whitespace-nowrap font-mono font-medium text-toned" data-test="first-number">{{ next }}</span
      >.
    </p>
  </AppPanel>
</template>
