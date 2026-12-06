import type { RouteLocationNormalized, Router } from 'vue-router'
import { getAccessPointDeletion, roleRank } from '@42for.net/2splatform.sdk'
import { useContextStore } from '@/stores/context'
import { usePreferencesStore } from '@/stores/preferences'
import { useSessionStore } from '@/stores/session'
import { deletedFromAccessPoint, type DeletedTarget } from '@/utils/deletion'
import { hasOrganization } from '@/utils/memberships'
import { accessibleContext, mergeContext } from '@/utils/navigation'

const param = (value: unknown): string | undefined =>
  typeof value === 'string' && value.length > 0 ? value : undefined

/** As long as the lookup of a deletion may hold a navigation up: a slow answer shows "No access" instead. */
const deletionLookupTimeoutMs = 5_000

// The navigation the guard decides now: a lookup that ends after a newer navigation started decides nothing.
let navigation = 0

/**
 * The deletion of an organization or a project the account does not list (424-390): the account leaves deleted targets
 * out, so a deep link into one asks the API. It answers its members and the Owners of its organization (for a project of
 * a deleted organization, with the organization's deletion), and 404 to everyone else; a restored target is no deletion
 * any more. Silent: any failure is "No access".
 */
async function lookUpDeletion(accessPointKey: string): Promise<DeletedTarget | undefined> {
  try {
    const deletion = await getAccessPointDeletion(accessPointKey, undefined, { timeoutMs: deletionLookupTimeoutMs })
    return deletion.Status === 'Restored' ? undefined : deletedFromAccessPoint(deletion)
  } catch {
    return undefined
  }
}

/**
 * Reads :org, :project and :view, checks them against Account.AccessMap and sets the context store.
 * Project access is checked against the exact "{org}.{project}" key (an organization role does not grant it);
 * a route outside the caller's memberships renders the 403 state instead of the page, or the deleted target when the API
 * knows the organization or project as deleted (the lookup holds the navigation up until it answers).
 * An allowed context is merged into `preferences.lastContext`, which the navigation menu and "/" use.
 */
export async function contextGuard(to: RouteLocationNormalized): Promise<true> {
  const params = to.params as Record<string, unknown>
  const org = param(params.org)
  const project = param(params.project)
  const view = param(params.view)
  const context = useContextStore()
  const run = ++navigation

  if (!org) {
    context.set({})
    return true
  }

  const accessMap = useSessionStore().accessMap
  const allowed = project ? roleRank(accessMap[`${org}.${project}`]) > 0 : hasOrganization(accessMap, org)

  if (allowed) {
    context.set({ org, project, view }, 'ok')
    const preferences = usePreferencesStore()
    preferences.rememberContext(
      mergeContext({ org, project, view }, accessibleContext(preferences.state.lastContext, accessMap)),
    )
    return true
  }

  const deleted = await lookUpDeletion(project ? `${org}.${project}` : org)
  if (run === navigation) {
    context.set({ org, project, view }, deleted ? 'deleted' : 'forbidden', deleted)
  }
  return true
}

export function installContextGuard(router: Router): void {
  router.beforeEach(contextGuard)
}
