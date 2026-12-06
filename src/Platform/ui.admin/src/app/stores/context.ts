import { computed, ref, shallowRef } from 'vue'
import { defineStore } from 'pinia'
import type { DeletedTarget } from '@/utils/deletion'

export interface Scope {
  org: string
  project: string
  view: string
}

/**
 * The access to the route's context: `forbidden` outside the caller's memberships, `deleted` inside a deleted
 * organization, project or view (424-390), whose deletion is then in `deletion`.
 */
export type ContextAccess = 'ok' | 'forbidden' | 'deleted'

/** The organization, project and view of the current route, set by the context guard. */
export const useContextStore = defineStore('context', () => {
  const org = ref<string>()
  const project = ref<string>()
  const view = ref<string>()
  const access = ref<ContextAccess>('ok')
  const deletion = shallowRef<DeletedTarget>()

  const projectKey = computed(() => (org.value && project.value ? `${org.value}.${project.value}` : undefined))
  const scope = computed<Scope | undefined>(() =>
    org.value && project.value && view.value ? { org: org.value, project: project.value, view: view.value } : undefined,
  )

  function set(
    next: { org?: string; project?: string; view?: string },
    nextAccess: ContextAccess = 'ok',
    deleted?: DeletedTarget,
  ): void {
    org.value = next.org
    project.value = next.project
    view.value = next.view
    access.value = nextAccess
    deletion.value = nextAccess === 'deleted' ? deleted : undefined
  }

  /** The context turned out to be deleted (a 404 …Deleted of a request into it): its pages give way to the deletion. */
  function markDeleted(deleted: DeletedTarget): void {
    access.value = 'deleted'
    deletion.value = deleted
  }

  return { org, project, view, access, deletion, projectKey, scope, set, markDeleted }
})
