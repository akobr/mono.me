import { computed, ref, shallowRef } from 'vue'
import { defineStore } from 'pinia'
import { directorBackend, directorClient } from '@/api/director'
import type { AdminEntry, Scenario, ScenariosAnswer } from '@/api/director-schemas'
import { asBackendError, type BackendError } from '@/api/errors'
import { getAppConfig } from '@/boot/app-config'
import { adminLink } from '@/utils/admin-links'

/** From this long without an answer the catalog says that the Director is waking up. */
export const directorSlowAfterMs = 2000

/**
 * The catalog of scenarios (GET /api/scenarios), read once for the whole app and again on demand: `available` of a
 * scenario moves when the platform turned one of its writes down, and back when the Director starts again. So a
 * catalog in which a scenario rests is read again by every page that opens it; one in which all play is kept. The
 * catalog also names the stage, from which the links to the admin UI are built; they work for a visitor who is
 * signed out, too.
 */
export const useScenariosStore = defineStore('scenarios', () => {
  const answer = shallowRef<ScenariosAnswer>()
  const failure = shallowRef<BackendError>()
  const loading = ref(false)
  /** The Director did not answer within two seconds: it is probably waking up. */
  const slow = ref(false)

  let pending: Promise<void> | undefined

  const scenarios = computed<readonly Scenario[]>(() => answer.value?.scenarios ?? [])
  /** Where the stage is, once the Director said so. */
  const stageScope = computed(() => answer.value?.stage)
  /** The first scenario of the catalog: the one the wizard plays in place. */
  const first = computed(() => scenarios.value[0])
  const status = computed<'idle' | 'loading' | 'ready' | 'failed'>(() =>
    answer.value ? 'ready' : failure.value ? 'failed' : loading.value ? 'loading' : 'idle',
  )

  async function read(): Promise<void> {
    loading.value = true
    slow.value = false
    const slowTimer = setTimeout(() => {
      slow.value = true
    }, directorSlowAfterMs)

    try {
      answer.value = await directorClient().getScenarios()
      failure.value = undefined
    } catch (error) {
      failure.value = asBackendError(error, directorBackend)
    } finally {
      clearTimeout(slowTimer)
      loading.value = false
      slow.value = false
      pending = undefined
    }
  }

  /**
   * Reads the catalog unless it is there already with every scenario available; calls at the same time share one
   * read. A scenario that rests comes back only when the Director starts again, and nothing in an open tab would
   * tell: so each page that opens asks again while one rests. Never throws.
   */
  function load(): Promise<void> {
    return answer.value && scenarios.value.every((scenario) => scenario.available) ? Promise.resolve() : reload()
  }

  /** Reads the catalog again, keeping the old one while the read runs and when it fails. */
  function reload(): Promise<void> {
    pending ??= read()
    return pending
  }

  const byId = (id: string | undefined): Scenario | undefined =>
    id === undefined ? undefined : scenarios.value.find((scenario) => scenario.id === id)

  /** The scenario after this one in the catalog, and the first one after the last: Next scenario. */
  function next(id: string): Scenario | undefined {
    const index = scenarios.value.findIndex((scenario) => scenario.id === id)
    return index < 0 ? undefined : scenarios.value[(index + 1) % scenarios.value.length]
  }

  /** The address of an `admin` entry of a scenario, in the view of the stage; undefined before the catalog came. */
  function adminLinkOf(entry: Pick<AdminEntry, 'path'>): string | undefined {
    return stageScope.value ? adminLink(getAppConfig().adminUrl, stageScope.value, entry.path) : undefined
  }

  return { answer, failure, loading, slow, status, scenarios, stageScope, first, load, reload, byId, next, adminLinkOf }
})
