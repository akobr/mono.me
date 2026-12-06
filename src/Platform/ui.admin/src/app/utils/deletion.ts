import {
  isDeletedTarget,
  isForbidden,
  isStepUpRequired,
  isStorytellerError,
  stepUpMaxAge,
  type AccessPointDeletion,
  type AuditActor,
  type DeletionNotice,
  type ViewDeletion,
} from '@42for.net/2splatform.sdk'
import { actorName } from '@/utils/audit'
import { formatDate } from '@/utils/dates'
import { errorMessage, stepUpText } from '@/utils/errors'

// The deletion of organizations, projects and views in the admin UI (424-390): what a deletion addresses, the texts of
// a deleted target, and the readable refusals of the lifecycle routes.

export type DeletionKind = 'Organization' | 'Project' | 'View'

/** What a deletion addresses: an organization, a project of it, or a view of a project. */
export interface DeletionTarget {
  kind: DeletionKind
  org: string
  project?: string
  view?: string
}

/** The access point key of a target: the organization, or `org.project` (the project's for a view). */
export const accessPointKeyOf = (target: DeletionTarget) =>
  target.project ? `${target.org}.${target.project}` : target.org

/** What the person types to confirm, as the API checks `confirm`: the key of an access point, the name of a view. */
export const confirmationNameOf = (target: DeletionTarget) =>
  target.kind === 'View' ? target.view! : accessPointKeyOf(target)

const nouns: Record<DeletionKind, string> = { Organization: 'organization', Project: 'project', View: 'view' }

export const kindNoun = (kind: DeletionKind) => nouns[kind]

/** "the project acme.billing", "the view staging of acme.billing", "the organization acme". */
export function targetLabel(target: DeletionTarget): string {
  return target.kind === 'View'
    ? `the view ${target.view} of ${target.org}.${target.project}`
    : `the ${nouns[target.kind]} ${confirmationNameOf(target)}`
}

/** The target of an access point key: an organization, or a project. */
export function accessPointTarget(key: string): DeletionTarget {
  const dot = key.indexOf('.')
  return dot < 0
    ? { kind: 'Organization', org: key }
    : { kind: 'Project', org: key.slice(0, dot), project: key.slice(dot + 1) }
}

/** A deleted target as the deleted-target page shows it. */
export interface DeletedTarget {
  target: DeletionTarget
  deletionId?: string
  deletedAt?: string
  deletedBy?: AuditActor
  purgeAfter?: string
  /** Pending until the purge claims it; unknown when only the notice of a 404 …Deleted is known. */
  status?: string
  purgeRequestedAt?: string | null
  completedAt?: string | null
  /** The caller may restore it now (CanRestore of the API). */
  canRestore: boolean
  /** The caller may ask for its purge: the API gives its details (Progress, Projects) only to those who may. */
  canPurge: boolean
  /** The projects an organization's deletion removes, for those who may manage it. */
  projects?: string[]
  /** Whether the API's deletion was read (CanRestore and the details are known), not only the notice of a refusal. */
  detailed: boolean
}

/** The notice in Details of a 404 (or 409) OrganizationDeleted, ProjectDeleted or ViewDeleted. */
export function deletionNoticeOf(error: unknown): DeletionNotice | undefined {
  if (!isDeletedTarget(error)) {
    return undefined
  }
  const body = error.body
  const details = typeof body === 'object' && body !== null ? (body as { Details?: unknown }).Details : undefined
  if (typeof details !== 'object' || details === null) {
    return undefined
  }
  const notice = details as DeletionNotice
  return typeof notice.Organization === 'string' && typeof notice.Kind === 'string' ? notice : undefined
}

/** The target a notice names. */
export function noticeTarget(notice: DeletionNotice): DeletionTarget {
  const kind = (notice.Kind ?? 'Project') as DeletionKind
  return {
    kind,
    org: notice.Organization ?? '',
    project: kind === 'Organization' ? undefined : notice.Project,
    view: kind === 'View' ? notice.View : undefined,
  }
}

export function deletedFromNotice(notice: DeletionNotice): DeletedTarget {
  return {
    target: noticeTarget(notice),
    deletionId: notice.DeletionId,
    deletedAt: notice.DeletedAt,
    deletedBy: notice.DeletedBy,
    purgeAfter: notice.PurgeAfter,
    canRestore: false,
    canPurge: false,
    detailed: false,
  }
}

const purgeable = (status: string | undefined) => status === 'Pending' || status === 'Failed'

export function deletedFromAccessPoint(deletion: AccessPointDeletion): DeletedTarget {
  // Only those who may restore or purge the target get its details; Progress is always there for them.
  const manages = !!deletion.Progress || !!deletion.Projects
  return {
    target: accessPointTarget(deletion.Key ?? ''),
    deletionId: deletion.DeletionId,
    deletedAt: deletion.DeletedAt,
    deletedBy: deletion.DeletedBy,
    purgeAfter: deletion.PurgeAfter,
    status: deletion.Status,
    purgeRequestedAt: deletion.PurgeRequestedAt,
    completedAt: deletion.CompletedAt,
    canRestore: !!deletion.CanRestore,
    canPurge: manages && purgeable(deletion.Status),
    projects: deletion.Projects ?? undefined,
    detailed: true,
  }
}

export function deletedFromView(deletion: ViewDeletion): DeletedTarget {
  return {
    target: {
      kind: 'View',
      org: deletion.Organization ?? '',
      project: deletion.Project,
      view: deletion.View,
    },
    deletionId: deletion.DeletionId,
    deletedAt: deletion.DeletedAt,
    deletedBy: deletion.DeletedBy,
    purgeAfter: deletion.PurgeAfter,
    status: deletion.Status,
    purgeRequestedAt: deletion.PurgeRequestedAt,
    completedAt: deletion.CompletedAt,
    canRestore: !!deletion.CanRestore,
    canPurge: !!deletion.Progress && purgeable(deletion.Status),
    detailed: true,
  }
}

const day = (time: string | null | undefined) => (time ? formatDate(new Date(time)) : undefined)

/** "Deleted on 2026-12-06 by Ada Lovelace, restorable until 2026-12-20." and the state of its purge. */
export function deletedSummary(deleted: DeletedTarget): string {
  const by = deleted.deletedBy ? ` by ${actorName(deleted.deletedBy)}` : ''
  const deletedOn = `Deleted on ${day(deleted.deletedAt) ?? 'an unknown day'}${by}`
  switch (deleted.status) {
    case 'Purged':
      return `${deletedOn}, purged on ${day(deleted.completedAt) ?? 'an unknown day'}.`
    case 'Purging':
      return `${deletedOn}. Its purge has started; it can no longer be restored.`
    case 'Failed':
      return `${deletedOn}. Its purge has started and will be tried again; it can no longer be restored.`
    default:
      return deleted.purgeAfter ? `${deletedOn}, restorable until ${day(deleted.purgeAfter)}.` : `${deletedOn}.`
  }
}

/** The title of a deleted target: "The project acme.billing was deleted". */
export function deletedTitle(target: DeletionTarget): string {
  const label = targetLabel(target)
  return `${label.charAt(0).toUpperCase()}${label.slice(1)} was deleted`
}

/** Who may act on a deletion of the kind, for the refusal of a role check (403). */
const managers: Record<DeletionKind, string> = {
  Organization: 'Only an Owner of the organization can delete, restore or purge it.',
  Project: 'Only an Owner of the project or of its organization can delete, restore or purge it.',
  View: 'Only an Administrator of the project can delete, restore or purge its views.',
}

/**
 * A readable refusal of a delete, restore or purge: the typed name, the exhibition, the default view, a purge that has
 * started, a recent sign-in, the role; any other error as the API words it.
 */
export function deletionErrorMessage(error: unknown, target: DeletionTarget): string {
  if (isStepUpRequired(error)) {
    return stepUpText(stepUpMaxAge(error))
  }
  if (isForbidden(error)) {
    return managers[target.kind]
  }
  if (!isStorytellerError(error)) {
    return errorMessage(error)
  }
  const noun = nouns[target.kind]
  switch (error.errorCode) {
    case 'ConfirmationRequired':
      return `Type ${confirmationNameOf(target)} exactly to confirm.`
    case 'ExhibitionInUse':
      return `The exhibition of this deployment uses this ${noun}, so it cannot be deleted or purged.`
    case 'DefaultViewProtected':
      return 'The default view always exists; it cannot be deleted.'
    case 'DeletionInProgress':
      return `The purge of this ${noun} has started; it can no longer be restored.`
    case 'TargetNotDeleted':
      return `This ${noun} is not deleted.`
    default:
      return errorMessage(error)
  }
}
