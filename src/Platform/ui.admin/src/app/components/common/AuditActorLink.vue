<script setup lang="ts">
import { computed } from 'vue'
import type { AuditActor } from '@42for.net/2splatform.sdk'
import { useContextStore } from '@/stores/context'
import { actorName } from '@/utils/audit'

/**
 * Who made a change (spec 4.3, and the audit stamps of every record). An account links to its row on the members
 * page for Administrators and shows its id in a tooltip for everyone else; a machine links to its page for
 * Contributors; System is plain text. Subtle renders it as muted text, for table cells and version lists. A change that
 * a client app made for the person through an actor says "via mcp", with the client id in its title (424-335), so it
 * doesn't look like the person's own.
 */
const props = defineProps<{ actor?: AuditActor; subtle?: boolean }>()

const context = useContextStore()
const canManageAccess = useCan('manageAccess')
const canSeeMachines = useCan('machines')

const name = computed(() => actorName(props.actor))
const to = computed(() => {
  const id = props.actor?.Id
  if (!id || !context.org || !context.project) {
    return undefined
  }
  if (props.actor?.Kind === 'Account' && canManageAccess.value) {
    return { path: `/${context.org}/${context.project}/members`, query: { highlight: id } }
  }
  if (props.actor?.Kind === 'Machine' && canSeeMachines.value) {
    return `/${context.org}/${context.project}/machines/${id}`
  }
  return undefined
})
const tooltip = computed(() =>
  props.actor?.Kind === 'Account' && props.actor.Id && props.actor.Name ? props.actor.Id : undefined,
)
// ph-no-capture: the text is a person's name or e-mail (or a machine id), so no PostHog click may carry it.
const textClass = computed(() => ['ph-no-capture', props.subtle ? 'text-muted' : 'font-medium text-highlighted'])
</script>

<template>
  <RouterLink v-if="to" :to="to" :class="[textClass, 'hover:underline']">{{ name }}</RouterLink>
  <UTooltip v-else-if="tooltip" :text="tooltip">
    <span :class="textClass">{{ name }}</span>
  </UTooltip>
  <span v-else :class="textClass">{{ name }}</span>
  <span v-if="actor?.Via" class="ph-no-capture text-muted" :title="actor.ViaClient"> via {{ actor.Via }}</span>
</template>
