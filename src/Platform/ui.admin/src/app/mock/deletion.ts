import type {
  AccessPointDeletion,
  AccountRole,
  AuditActor,
  DeletionNotice,
  View,
  ViewDeletion,
} from '@42for.net/2splatform.sdk'
import { roleRank } from '@42for.net/2splatform.sdk'
import type { MockDb } from './db'

// The deletion state of the mock API (424-390, spec sections 3 to 6): a deleted organization or project keeps its access
// point with a Deletion (the tombstone) and a job in db.deletions; a deleted view moves from db.views to db.deletedViews
// with its Deletion and a job in db.viewDeletions. An organization stamps only itself: its projects are deleted with it
// ("ancestor first"). This module holds no handlers, so the access handlers and the seeds can use it.

/** The restore window of the mock, as the API's default Deletion:RetentionDays. */
export const deletionRetentionDays = 14

const day = 86_400_000

/** A deletion id as the API writes them: a Guid v7 in the "N" format (32 hexadecimal digits, time first). */
export function newDeletionId(at = Date.now()): string {
  const time = at.toString(16).padStart(12, '0')
  const random = crypto.randomUUID().replaceAll('-', '')
  return `${time}7${random.slice(13, 32)}`.slice(0, 32)
}

export const purgeAfterOf = (deletedAt: string) =>
  new Date(Date.parse(deletedAt) + deletionRetentionDays * day).toISOString()

export const organizationOf = (key: string) => key.split('.')[0]!

/** The role of the user on an access point as the point keeps it, also on a deleted one (the authority for changes). */
export function pointRole(db: MockDb, key: string): AccountRole {
  return (db.accessPoints[key]?.AccessMap?.[db.user.id] as AccountRole | undefined) ?? 'None'
}

export const isPointMember = (db: MockDb, key: string) => roleRank(pointRole(db, key)) > 0

/**
 * Who may delete, restore and purge an access point: the Owner of an organization, and for a project its Owner or the
 * Owner of its organization (decision 2 of the issue).
 */
export function mayManageDeletion(db: MockDb, key: string): boolean {
  const organization = organizationOf(key)
  return pointRole(db, key) === 'Owner' || (key !== organization && pointRole(db, organization) === 'Owner')
}

/** The stamp of the organization, else of the project: what a request into the project meets first. */
export function deletedAncestorOrSelf(db: MockDb, organization: string, project?: string): DeletionNotice | undefined {
  return (
    db.accessPoints[organization]?.Deletion ??
    (project ? db.accessPoints[`${organization}.${project}`]?.Deletion : undefined)
  )
}

/** Whether an access point key is deleted: its own stamp, or the stamp of its organization. */
export function isDeletedKey(db: MockDb, key: string): boolean {
  const dot = key.indexOf('.')
  return dot < 0 ? !!db.accessPoints[key]?.Deletion : !!deletedAncestorOrSelf(db, key.slice(0, dot), key.slice(dot + 1))
}

/** The tombstone of a deleted view of a project. */
export function deletedView(db: MockDb, projectKey: string, view: string): View | undefined {
  return db.deletedViews?.[projectKey]?.[view]
}

/** The project keys of an organization, deleted or not (an organization's deletion lists every one of them). */
export function projectKeysOf(db: MockDb, organization: string): string[] {
  return Object.keys(db.accessPoints)
    .filter((key) => key.startsWith(`${organization}.`))
    .toSorted()
}

/** The latest job of an access point key, whatever its status. */
export function latestDeletion(db: MockDb, key: string): AccessPointDeletion | undefined {
  return db.deletions?.findLast((job) => job.Key === key)
}

export const findDeletion = (db: MockDb, deletionId: string | undefined) =>
  deletionId ? db.deletions?.find((job) => job.DeletionId === deletionId) : undefined

export function latestViewDeletion(db: MockDb, projectKey: string, view: string): ViewDeletion | undefined {
  return db.viewDeletions?.findLast((job) => `${job.Organization}.${job.Project}` === projectKey && job.View === view)
}

/** The notice of a job: the stamp a deleted target carries and the Details of a 404 …Deleted. */
export function noticeOf(job: AccessPointDeletion): DeletionNotice {
  const dot = job.Key!.indexOf('.')
  return {
    Kind: job.Kind,
    Organization: dot < 0 ? job.Key : job.Key!.slice(0, dot),
    Project: dot < 0 ? undefined : job.Key!.slice(dot + 1),
    DeletionId: job.DeletionId,
    DeletedAt: job.DeletedAt,
    DeletedBy: job.DeletedBy,
    PurgeAfter: job.PurgeAfter,
  }
}

export function viewNoticeOf(job: ViewDeletion): DeletionNotice {
  return {
    Kind: 'View',
    Organization: job.Organization,
    Project: job.Project,
    View: job.View,
    DeletionId: job.DeletionId,
    DeletedAt: job.DeletedAt,
    DeletedBy: job.DeletedBy,
    PurgeAfter: job.PurgeAfter,
  }
}

/** A new job of a deleted organization or project, Pending until a restore or the purge. */
export function newAccessPointDeletion(
  db: MockDb,
  key: string,
  deletedBy: AuditActor,
  deletedAt = new Date().toISOString(),
): AccessPointDeletion {
  const organization = organizationOf(key)
  return {
    DeletionId: newDeletionId(Date.parse(deletedAt)),
    Key: key,
    Kind: key === organization ? 'Organization' : 'Project',
    DeletedAt: deletedAt,
    DeletedBy: deletedBy,
    PurgeAfter: purgeAfterOf(deletedAt),
    Status: 'Pending',
    ...(key === organization ? { Projects: projectKeysOf(db, organization) } : {}),
  }
}

export function newViewDeletion(
  projectKey: string,
  view: string,
  wasRegistered: boolean,
  deletedBy: AuditActor,
  deletedAt = new Date().toISOString(),
): ViewDeletion {
  const dot = projectKey.indexOf('.')
  return {
    DeletionId: newDeletionId(Date.parse(deletedAt)),
    Organization: projectKey.slice(0, dot),
    Project: projectKey.slice(dot + 1),
    View: view,
    WasRegistered: wasRegistered,
    DeletedAt: deletedAt,
    DeletedBy: deletedBy,
    PurgeAfter: purgeAfterOf(deletedAt),
    Status: 'Pending',
  }
}

/** Stamps the access point and stores its job: what DELETE access/points/{key} does after its checks. */
export function stampAccessPoint(db: MockDb, job: AccessPointDeletion): void {
  const point = db.accessPoints[job.Key!]
  if (point) {
    point.Deletion = noticeOf(job)
  }
  ;(db.deletions ??= []).push(job)
}

/** Moves the view to the deleted views with its notice and stores its job. */
export function stampView(db: MockDb, job: ViewDeletion, view: View): void {
  const projectKey = `${job.Organization}.${job.Project}`
  db.views[projectKey] = (db.views[projectKey] ?? []).filter((candidate) => candidate.Name !== job.View)
  ;((db.deletedViews ??= {})[projectKey] ??= {})[job.View!] = {
    ...view,
    IsRegistered: job.WasRegistered,
    Deletion: viewNoticeOf(job),
  }
  ;(db.viewDeletions ??= []).push(job)
}
