import { isNavigationFailure, useRouter } from 'vue-router'
import { useQueryClient } from '@tanstack/vue-query'
import {
  getAccount,
  getRole,
  hasRole,
  restoreAccessPoint,
  restoreView,
  type AccessPointDeletion,
  type Account,
  type ViewDeletion,
} from '@42for.net/2splatform.sdk'
import { leaveWithoutPrompt } from '@/composables/useUnsavedChanges'
import {
  forgetOrganization,
  forgetProject,
  invalidateDeletions,
  invalidateProject,
  invalidateViews,
} from '@/queries/invalidation'
import { forgetCatalogSnapshots, useCatalogStore } from '@/stores/catalog'
import { usePreferencesStore } from '@/stores/preferences'
import { useProjectSettingsStore } from '@/stores/project-settings'
import { useSessionStore } from '@/stores/session'
import { formatDate } from '@/utils/dates'
import {
  accessPointKeyOf,
  confirmationNameOf,
  deletionErrorMessage,
  kindNoun,
  type DeletionTarget,
} from '@/utils/deletion'
import { writeFailureTitle } from '@/utils/errors'
import { removeLegacyProjectSettings } from '@/utils/legacy-project-settings'
import { hasOrganization, withoutMembership, withoutOrganization } from '@/utils/memberships'
import { defaultViewName } from '@/utils/views'

const capitalized = (text: string) => `${text.charAt(0).toUpperCase()}${text.slice(1)}`

/** "Project acme.billing", "Organization acme", "View staging". */
const named = (target: DeletionTarget) => `${capitalized(kindNoun(target.kind))} ${confirmationNameOf(target)}`

/**
 * Where a deleted target stays restorable from, for the toast of its delete: a project in its organization's settings
 * for an Owner of the organization, else on Organizations, which lists the deleted projects no settings page shows.
 */
const restorableFrom = (target: DeletionTarget, ownsOrganization: boolean) =>
  target.kind === 'Organization'
    ? 'Restorable on Organizations'
    : target.kind === 'View'
      ? 'Restorable on Views (Show deleted)'
      : ownsOrganization
        ? "Restorable in the organization's settings"
        : 'Restorable on Organizations'

export const deletionTexts = {
  deleted: (target: DeletionTarget) => `${named(target)} deleted`,
  restorable: (target: DeletionTarget, purgeAfter: string | undefined, ownsOrganization = true) =>
    purgeAfter ? `${restorableFrom(target, ownsOrganization)} until ${formatDate(new Date(purgeAfter))}.` : undefined,
  restored: (target: DeletionTarget) => `${named(target)} restored`,
  restoreFailed: (target: DeletionTarget) => `${named(target)} was not restored`,
  undoFailed: 'Undo failed',
  purgeRequested: (target: DeletionTarget) =>
    `The purge of ${kindNoun(target.kind)} ${confirmationNameOf(target)} starts`,
  purgeRequestedText: 'Everything in it is removed for good within a few minutes; it can no longer be restored.',
} as const

/**
 * Deleting, restoring and purging organizations, projects and views in the admin UI (424-390, spec section 19), after
 * the deletion dialog called the API: the account read again (the API leaves deleted targets out of it), what the browser
 * keeps of a deleted project forgotten, the page left, the queries of the target removed, and a toast with Undo while
 * the deletion is Pending. Undo is a restore with the typed name the caller already knows (decision 11).
 */
export function useTargetDeletion() {
  const router = useRouter()
  const queryClient = useQueryClient()
  const session = useSessionStore()
  const toast = useToast()

  /** The account as the API has it now; when that read fails, the old one changed as the delete or restore changed it. */
  async function refreshAccount(fallback: (account: Account) => Account): Promise<Account | undefined> {
    const account = session.account
    if (!account) {
      return undefined
    }
    const fresh = await getAccount().catch(() => fallback(account))
    session.setAccount(fresh)
    return fresh
  }

  /** The project settings, the old settings and the catalog snapshots this browser keeps of deleted projects. */
  async function forgetInBrowser(org: string, projectKeys: string[], wholeOrganization: boolean): Promise<void> {
    const settings = useProjectSettingsStore()
    for (const key of projectKeys) {
      settings.forget(key)
      removeLegacyProjectSettings(key)
    }
    const catalog = useCatalogStore()
    const shown = catalog.scope
    if (shown && shown.org === org && (wholeOrganization || projectKeys.includes(`${shown.org}.${shown.project}`))) {
      catalog.reset()
    }
    await (wholeOrganization
      ? forgetCatalogSnapshots(org)
      : Promise.all(projectKeys.map((key) => forgetCatalogSnapshots(org, key.slice(key.indexOf('.') + 1)))))
  }

  /** Ends the page of a deleted target: a guard that stops the navigation, or a page that did not load, ends in a full load. */
  async function leaveTo(path: string): Promise<void> {
    let failed: boolean
    try {
      failed = isNavigationFailure(await router.replace(path))
    } catch {
      failed = true
    }
    if (failed) {
      leaveWithoutPrompt()
      window.location.replace(router.resolve(path).href)
    }
  }

  /** The toast after a delete: what is gone, until when it is restorable, and Undo while the deletion is Pending. */
  function toastDeleted(
    target: DeletionTarget,
    deletion: { PurgeAfter?: string; Status?: string },
    onUndone?: () => void,
  ) {
    // Deleting a project leaves the organization's entry of the account as it was.
    const ownsOrganization = hasRole(getRole(session.accessMap, target.org), 'Owner')
    toast.add({
      title: deletionTexts.deleted(target),
      description: deletionTexts.restorable(target, deletion.PurgeAfter, ownsOrganization),
      color: 'success',
      icon: 'i-lucide-trash-2',
      duration: 10_000,
      actions:
        deletion.Status === 'Pending'
          ? [
              {
                label: 'Undo',
                icon: 'i-lucide-undo-2',
                color: 'neutral',
                variant: 'outline',
                onClick: () => void restore(target, { undo: true }).then((done) => done && onUndone?.()),
              },
            ]
          : undefined,
    })
  }

  /**
   * After a project's delete (copying the order of Leave project): the account read again, the project forgotten in this
   * browser, the page left for the organization's overview (Organizations when nothing of the organization is left),
   * then the project's queries removed, once no page reads it any more, and the toast.
   */
  async function projectDeleted(target: DeletionTarget, deletion: AccessPointDeletion): Promise<void> {
    const key = accessPointKeyOf(target)
    const fresh = await refreshAccount((account) => withoutMembership(account, key))
    await forgetInBrowser(target.org, [key], false)
    // The role is gone with the account, so the page's drafts no longer count as unsaved and nothing asks.
    await leaveTo(hasOrganization(fresh?.AccessMap, target.org) ? `/${target.org}` : '/orgs')
    void forgetProject(queryClient, target.org, target.project!)
    void invalidateDeletions(queryClient)
    toastDeleted(target, deletion)
  }

  /** After an organization's delete: the organization and every project of it go from the account, then the same. */
  async function organizationDeleted(target: DeletionTarget, deletion: AccessPointDeletion): Promise<void> {
    const before = Object.keys(session.accessMap).filter((key) => key.startsWith(`${target.org}.`))
    const projects = [...new Set([...before, ...(deletion.Projects ?? [])])]
    await refreshAccount((account) => withoutOrganization(account, target.org))
    await forgetInBrowser(target.org, projects, true)
    await leaveTo('/orgs')
    void forgetOrganization(queryClient, target.org)
    toastDeleted(target, deletion)
  }

  /**
   * After a view's delete on Views: the views read again, and a remembered context in the view ("/" and the sidebar)
   * falls back to the default view.
   */
  async function viewDeleted(target: DeletionTarget, deletion: ViewDeletion): Promise<void> {
    forgetView(target)
    await Promise.all([invalidateViews(queryClient, target.org, target.project!), invalidateDeletions(queryClient)])
    toastDeleted(target, deletion)
  }

  function forgetView(target: DeletionTarget): void {
    const preferences = usePreferencesStore()
    const last = preferences.state.lastContext
    if (last?.org === target.org && last.project === target.project && last.view === target.view) {
      preferences.rememberContext({ ...last, view: defaultViewName })
    }
  }

  /**
   * Restores a deleted target (Restore, or Undo of the toast) and reads again what shows it: the account for an
   * organization or a project, the views for a view. True when it is restored; a failure is a toast.
   */
  async function restore(target: DeletionTarget, options: { undo?: boolean } = {}): Promise<boolean> {
    const name = confirmationNameOf(target)
    try {
      if (target.kind === 'View') {
        await restoreView(target.org, target.project!, target.view!, { confirm: name })
        await invalidateViews(queryClient, target.org, target.project!)
      } else {
        await restoreAccessPoint(name, { confirm: name })
        await refreshAccount((account) => account)
        await Promise.all([invalidateProject(queryClient, name), invalidateDeletions(queryClient)])
      }
      toast.add({ title: deletionTexts.restored(target), color: 'success', icon: 'i-lucide-undo-2' })
      return true
    } catch (error) {
      toast.add({
        title: writeFailureTitle(error, options.undo ? deletionTexts.undoFailed : deletionTexts.restoreFailed(target)),
        description: deletionErrorMessage(error, target),
        color: 'error',
      })
      return false
    }
  }

  /** After "Delete now": the purge starts; the lists are read again. */
  async function purgeRequested(target: DeletionTarget): Promise<void> {
    toast.add({
      title: deletionTexts.purgeRequested(target),
      description: deletionTexts.purgeRequestedText,
      color: 'success',
      icon: 'i-lucide-trash-2',
    })
    await Promise.all([
      invalidateDeletions(queryClient),
      target.kind === 'View' ? invalidateViews(queryClient, target.org, target.project!) : undefined,
    ])
  }

  return {
    projectDeleted,
    organizationDeleted,
    viewDeleted,
    restore,
    purgeRequested,
    refreshAccount,
    leaveTo,
  }
}
