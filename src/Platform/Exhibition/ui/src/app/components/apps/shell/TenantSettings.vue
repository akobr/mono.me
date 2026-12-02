<script setup lang="ts">
import { computed, ref, useId } from 'vue'
import type { TenantView } from '@/api/app-schemas'
import type { AppName } from '@/utils/apps'
import { watchedValues, type ValueMarks } from '@/utils/changes'
import { shellTexts } from '@/utils/shell-texts'
import { applicationName } from '@/utils/tenants'
import { formatValue } from '@/utils/values'

/**
 * "What the platform says" (spec 5.5): the tenant's settings as a flat list of paths and values. The paths are the
 * ones the scenarios name. A value that changed since the previous poll is marked for ten seconds with the old
 * value beside it; the mark is a word and an icon as well as a tint, and it flashes once unless motion is reduced.
 * The list is grouped by the first segment of the path, the application's own settings first; a long list shows its
 * start, and every marked value whatever its place.
 */
const props = defineProps<{ app: AppName; tenant: TenantView; marks: ValueMarks }>()

const texts = shellTexts.settings
const listId = useId()
const expanded = ref(false)

/** Rows a collapsed list shows before the button. */
const collapsedRows = 10
/** Items of a list value that show while the panel is collapsed. */
const collapsedItems = 4

/** The settings that every application has; they go last, after the application's own. */
const commonGroups = new Set(['application', 'branding', 'support', 'features'])

interface Row {
  path: string
  group: string
  value: unknown
}

const rows = computed<Row[]>(() => {
  const all = [...watchedValues(props.tenant)].map(([path, value]): Row => {
    const [first, ...rest] = path.split('.')
    // A value at the top (the status, the seats, the channel) belongs to the tenant itself.
    return { path, value, group: rest.length === 0 && !commonGroups.has(first!) ? '' : first! }
  })

  const rank = (row: Row) => (row.group === '' ? 0 : commonGroups.has(row.group) ? 2 : 1)
  // A stable sort: within a rank the order of the document stays.
  return all.toSorted((left, right) => rank(left) - rank(right))
})

const collapsible = computed(() => rows.value.length > collapsedRows + 2)

const visible = computed(() =>
  !collapsible.value || expanded.value
    ? rows.value
    : rows.value.filter((row, index) => index < collapsedRows || props.marks[row.path] !== undefined),
)

/** The visible rows in their groups, in the order of their first row. */
const groups = computed(() => {
  const grouped = new Map<string, Row[]>()
  for (const row of visible.value) {
    grouped.set(row.group, [...(grouped.get(row.group) ?? []), row])
  }
  return [...grouped].map(([name, members]) => ({ name, rows: members }))
})

/** A list shows its first items while the panel is collapsed; the rest are counted. */
function shown(value: unknown): { text: string; more: number } {
  if (Array.isArray(value) && collapsible.value && !expanded.value && value.length > collapsedItems + 1) {
    return { text: formatValue(value.slice(0, collapsedItems)), more: value.length - collapsedItems }
  }
  return { text: formatValue(value), more: 0 }
}
</script>

<template>
  <AppPanel
    :title="texts.heading"
    :description="texts.lead(applicationName(tenant, app))"
    icon="i-lucide-list-tree"
    data-test="tenant-settings"
  >
    <p v-if="!tenant.settings" class="text-sm text-muted">{{ texts.empty }}</p>

    <div :id="listId" class="space-y-3">
      <dl v-for="group in groups" :key="group.name" class="space-y-0.5" :data-group="group.name || 'tenant'">
        <div
          v-for="row in group.rows"
          :key="row.path"
          class="-mx-2 grid grid-cols-1 gap-x-3 gap-y-0.5 rounded-md px-2 py-1 sm:grid-cols-[minmax(0,5fr)_minmax(0,6fr)]"
          :class="marks[row.path] ? 'value-marked bg-primary/10 ring-1 ring-primary/40' : undefined"
          :data-path="row.path"
          :data-marked="marks[row.path] ? 'true' : undefined"
        >
          <dt class="min-w-0"><ValuePath :path="row.path" /></dt>
          <dd class="min-w-0 break-words text-sm leading-5 text-highlighted">
            <span data-test="value">{{ shown(row.value).text }}</span>
            <span v-if="shown(row.value).more > 0" class="text-muted">, {{ texts.more(shown(row.value).more) }}</span>
            <span
              v-if="marks[row.path]"
              class="ms-1.5 inline-flex items-center gap-1 align-baseline text-xs font-medium text-toned"
              data-test="mark"
            >
              <UIcon name="i-lucide-sparkles" class="size-3.5 shrink-0 text-primary" aria-hidden="true" />
              {{ texts.changed }}, {{ texts.was(formatValue(marks[row.path]!.old)) }}
            </span>
          </dd>
        </div>
      </dl>
    </div>

    <UButton
      v-if="collapsible"
      class="mt-3"
      :label="expanded ? texts.showLess : texts.showAll(rows.length)"
      :trailing-icon="expanded ? 'i-lucide-chevron-up' : 'i-lucide-chevron-down'"
      color="neutral"
      variant="outline"
      size="sm"
      :aria-expanded="expanded"
      :aria-controls="listId"
      data-test="settings-toggle"
      @click="expanded = !expanded"
    />
  </AppPanel>
</template>

<style scoped>
/* A changed value flashes once, then keeps its tint for the rest of its ten seconds. Reduced motion ends the
   animation at once (main.css), which leaves the tint: the still form of the mark. The flash starts no darker than
   a quarter of the accent, so the text on it keeps its contrast while it fades. */
@keyframes value-flash {
  from {
    background-color: color-mix(in oklab, var(--ui-primary) 25%, transparent);
  }
}

.value-marked {
  animation: value-flash 1.2s ease-out 1;
}
</style>
