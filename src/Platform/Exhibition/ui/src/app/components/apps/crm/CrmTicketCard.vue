<script setup lang="ts">
import { computed } from 'vue'
import { formatMinutes, priorityLook } from './crm-desk'
import type { CrmSettings, TicketResult } from './crm-schemas'
import { crmPaths, crmTexts } from './crm-texts'

/**
 * The ticket that the desk just filed, as the application answered it: its number on a band in the Company's brand
 * color, its priority, where it goes, and the automatic reply as the application's own words. Everything on it was
 * decided by the configuration at the moment of filing; a later change of a setting does not rewrite it. Only the
 * digest is the tenant's setting of now: a ticket does not carry it.
 */
const props = defineProps<{ ticket: TicketResult; settings: CrmSettings; application: string }>()

const texts = crmTexts.ticket
const look = computed(() => priorityLook(props.ticket.priority))
const routed = computed(() => props.ticket.queue !== undefined || props.ticket.escalateTo !== undefined)
</script>

<template>
  <article
    class="crm-ticket overflow-hidden rounded-xl border border-default"
    :aria-label="`${texts.label} ${ticket.number}`"
    data-test="crm-ticket"
  >
    <!-- The stub: the number on the brand color, which is only ever a fill. A rebrand repaints it at once. -->
    <BrandFill
      v-slot="{ chipStyle, neutral }"
      :color="settings.branding.primaryColor"
      class="flex items-center justify-between gap-3 px-4 py-3"
    >
      <div class="min-w-0">
        <p class="text-[0.6875rem] font-semibold uppercase tracking-wide">{{ texts.label }}</p>
        <p class="font-mono text-lg font-bold leading-tight wrap-anywhere" data-test="ticket-number">
          {{ ticket.number }}
        </p>
      </div>
      <span
        class="inline-flex shrink-0 items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-semibold"
        :class="neutral ? 'bg-inverted text-inverted' : undefined"
        :style="chipStyle"
        data-test="ticket-priority"
      >
        <UIcon :name="look.icon" class="size-3.5 shrink-0" aria-hidden="true" />
        {{ ticket.priority }}
      </span>
    </BrandFill>

    <div class="space-y-3 border-t border-dashed border-accented px-4 py-3">
      <!-- As many to a row as fit: all five beside the shell's panels, two or three on a phone. -->
      <dl class="flex flex-wrap gap-x-6 gap-y-2">
        <div class="min-w-0">
          <dt class="text-xs text-muted">{{ texts.category }}</dt>
          <dd class="text-sm font-medium text-highlighted wrap-anywhere" data-test="ticket-category">
            {{ ticket.category }}
          </dd>
        </div>
        <div v-if="ticket.queue !== undefined" class="min-w-0">
          <dt class="text-xs text-muted">{{ texts.queue }}</dt>
          <dd class="text-sm font-medium text-highlighted wrap-anywhere" data-test="ticket-queue">
            {{ ticket.queue }}
          </dd>
        </div>
        <div v-if="ticket.escalateTo !== undefined" class="min-w-0">
          <dt class="text-xs text-muted">{{ texts.escalateTo }}</dt>
          <dd class="text-sm font-medium text-highlighted wrap-anywhere" data-test="ticket-escalate">
            {{ ticket.escalateTo }}
          </dd>
        </div>
        <div v-if="ticket.respondWithinMinutes !== undefined" class="min-w-0">
          <dt class="text-xs text-muted">{{ texts.respondWithin }}</dt>
          <dd class="text-sm font-medium text-highlighted" data-test="ticket-respond">
            {{ formatMinutes(ticket.respondWithinMinutes) }}
          </dd>
        </div>
        <div v-if="settings.tickets.digest !== undefined" class="min-w-0">
          <dt class="text-xs text-muted">{{ texts.digest }}</dt>
          <dd class="text-sm font-medium text-highlighted wrap-anywhere" data-test="ticket-digest">
            {{ settings.tickets.digest }}
          </dd>
        </div>
      </dl>
      <p v-if="!routed" class="text-xs text-muted" data-test="ticket-unrouted">{{ texts.noRouting }}</p>

      <CrmSpeech
        v-if="ticket.autoReply !== undefined"
        :who="texts.replies(application)"
        :text="ticket.autoReply"
        :path="crmPaths.autoReply"
      />
      <p v-else class="text-xs text-muted" data-test="ticket-no-reply">{{ texts.noReply(application) }}</p>
    </div>
  </article>
</template>

<style scoped>
/* A new ticket drops out of the desk. It only moves and never fades, so its text keeps its contrast on the way.
   Reduced motion ends the animation at once (main.css): the ticket is simply there. */
@keyframes crm-ticket-out {
  from {
    transform: translateY(-0.75rem) scale(0.98);
  }
}

.crm-ticket {
  animation: crm-ticket-out 0.3s ease-out 1;
}
</style>
