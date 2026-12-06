import { useContextStore } from '@/stores/context'
import { usePreferencesStore } from '@/stores/preferences'
import { deletedFromNotice, deletionNoticeOf, noticeTarget } from '@/utils/deletion'
import { defaultViewName } from '@/utils/views'

/**
 * A read answered 404 OrganizationDeleted, ProjectDeleted or ViewDeleted (424-390): when the deleted target is the
 * route's context (its organization, its project, or its view on a view route), the page gives way to the deleted
 * target; a deleted view that "/" would open again falls back to the default view. A deletion of anything else (another
 * view a page compares with, a transfer of another project) is the screen's to show. True when the context is deleted.
 */
export function markDeletedContext(error: unknown): boolean {
  const notice = deletionNoticeOf(error)
  if (!notice) {
    return false
  }

  const context = useContextStore()
  const target = noticeTarget(notice)
  const inContext =
    !!context.org &&
    context.org === target.org &&
    (target.kind === 'Organization' ||
      (context.project === target.project && (target.kind === 'Project' || context.view === target.view)))
  if (!inContext) {
    return false
  }

  // The same deletion read in full already (the guard's lookup) stays.
  if (context.access !== 'deleted' || context.deletion?.deletionId !== notice.DeletionId) {
    context.markDeleted(deletedFromNotice(notice))
  }

  if (target.kind === 'View') {
    const preferences = usePreferencesStore()
    const last = preferences.state.lastContext
    if (last?.org === target.org && last.project === target.project && last.view === target.view) {
      preferences.rememberContext({ ...last, view: defaultViewName })
    }
  }
  return true
}
