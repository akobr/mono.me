<script setup lang="ts">
import { shallowRef, watch } from 'vue'
import { useAppPage, type ActResult } from '@/composables/useAppPage'
import {
  cadActions,
  cadSettingsSchema,
  cadStateSchema,
  simulationResultSchema,
  type CadState,
  type SimulationResult,
} from './cad-schemas'

/**
 * LooneyCAD, the CAD of Fourth Wall Software as Acme Corp runs it: a ledge, a catalog of heavy parts, and a worker
 * that holds a part in mid-air for as long as its JobInstance says. One action, a drop, and the configuration
 * decides all of it: whether the worker holds the part, for how long, and whether the part then falls or drifts.
 *
 * The page changes nothing in the configuration. It shows what the settings do, with the path of each beside it,
 * and follows them between two polls: a scenario that plays changes the cards and the next drop without a reload.
 */
const page = useAppPage('cad', { settings: cadSettingsSchema, state: cadStateSchema })

/** What the last drop of the visitor in the tenant that is shown came to. */
const last = shallowRef<ActResult<SimulationResult, CadState>>()

// An answer belongs to the tenant it came from.
watch(page.tenantKey, () => {
  last.value = undefined
})
// The application forgot the visitor (twenty quiet minutes, a restart): the list of drops starts anew, and a
// verdict of before would stand over a list that no longer has its drop.
watch(
  () => page.state.value?.startedAt,
  (now, before) => {
    if (before && !now) {
      last.value = undefined
    }
  },
)

async function drop(part: string): Promise<void> {
  if (page.acting.value !== undefined) {
    return
  }

  const tenant = page.tenantKey.value
  const outcome = await page.act(cadActions.simulations, { part }, simulationResultSchema)
  // The visitor may have moved on to another tenant while the application answered.
  if (page.tenantKey.value === tenant) {
    last.value = outcome
    // A drop that was done is told by the verdict under the scene, once the scene is through. Anything else is said
    // here: its notice is no live region.
    page.announce(outcome)
  }
}
</script>

<template>
  <AppShell :page="page">
    <template #default="{ tenant, settings, state, active }">
      <CadLedge
        :settings="settings"
        :state="state"
        :active="active"
        :status="tenant.status"
        :marks="page.marks.value"
        :pending="page.acting.value === cadActions.simulations"
        :last="last"
        @drop="drop"
      />
      <div class="grid gap-4 sm:grid-cols-2">
        <CadWorker :settings="settings" :marks="page.marks.value" />
        <CadPhysics :settings="settings" :marks="page.marks.value" />
        <CadInventory :settings="settings" :marks="page.marks.value" />
        <CadSafety :settings="settings" :marks="page.marks.value" />
      </div>
    </template>
  </AppShell>
</template>
