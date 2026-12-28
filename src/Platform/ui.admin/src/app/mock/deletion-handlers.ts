import { http, HttpResponse, type HttpHandler } from 'msw'
import type {
  AccessPointDeletion,
  DeletionPreview,
  DeletionProgress,
  DeletionReport,
  View,
  ViewDeletion,
} from '@42for.net/2splatform.sdk'
import { roleRank } from '@42for.net/2splatform.sdk'
import { recordAccessAudit } from './access-audit'
import { syncAccount } from './access-handlers'
import { mockActor } from './audit'
import { annotationsOf, type MockDb } from './db'
import {
  deletedAncestorOrSelf,
  deletedView,
  findDeletion,
  isPointMember,
  latestDeletion,
  latestViewDeletion,
  mayManageDeletion,
  newAccessPointDeletion,
  newViewDeletion,
  organizationOf,
  pointRole,
  projectKeysOf,
  stampAccessPoint,
  stampView,
} from './deletion'
import { deleteDocument, documentIds } from './documents'
import {
  deletedTargetResponse,
  errorResponse,
  peekDb,
  pointOf,
  requireRole,
  universalTime,
  viewsOf,
  withDb,
} from './handlers'
import { isSecret, latest, storeOf } from './key-values'
import { requireRecentSignIn } from './step-up'

// The deletion of organizations, projects and views in the mock API (424-390, spec sections 5, 13 and 14): the gate
// that answers 404 …Deleted for requests into a deleted target, and the lifecycle routes with the API's order of checks
// (the role, the exhibition or default, the typed name, a recent sign-in, then the target's state). The API purges in
// the background, at the earliest two minutes after the delete; the mock purges at once when "Delete now" asks for it,
// and never on its own.

const api = '*/api/v1'

/** The segments after a project that name no view: the project's own routes (NameRules' reserved names). */
const projectRoutes: ReadonlySet<string> = new Set([
  'access',
  'views',
  'members',
  'invitations',
  'machines',
  'certificates',
  'settings',
  'key-values',
  'audit',
  'usage',
  'bindings',
])

/** The routes of an access point that are its lifecycle: they decide about the deletion themselves. */
const lifecycleRoutes: ReadonlySet<string> = new Set(['deletion', 'deletion-preview', 'restore', 'purge'])

const openStatuses: ReadonlySet<string> = new Set(['Pending', 'Purging', 'Failed'])

const normalizeKey = (key: unknown) => String(key).trim().toLowerCase()

function splitKey(key: string): { org: string; project?: string } {
  const dot = key.indexOf('.')
  return dot < 0 ? { org: key } : { org: key.slice(0, dot), project: key.slice(dot + 1) }
}

const noun = (key: string) => (key.includes('.') ? `project '${key}'` : `organization '${key}'`)

/**
 * The gate (spec section 14): a request into a deleted organization or project, or into a deleted view (also the second
 * view of a configuration diff), answers 404 OrganizationDeleted, ProjectDeleted or ViewDeleted. Only to a member of
 * the target: everyone else falls through to the handler, which refuses them as before. Every other request falls
 * through too (a resolver that returns nothing passes the request on to the next handler).
 */
function gate(db: MockDb, segments: string[], method: string): Response | undefined {
  if (segments[0] === 'access') {
    if (segments[1] !== 'points' || !segments[2]) {
      return undefined
    }
    const key = normalizeKey(decodeURIComponent(segments[2]))
    const sub = segments[3]
    // The lifecycle routes decide themselves, and DELETE of the point is the delete.
    if ((sub && lifecycleRoutes.has(sub)) || (!sub && method === 'DELETE') || !isPointMember(db, key)) {
      return undefined
    }
    const { org, project } = splitKey(key)
    const notice = deletedAncestorOrSelf(db, org, project)
    return notice ? deletedTargetResponse(notice) : undefined
  }

  const [org, project, first, ...rest] = segments.map(decodeURIComponent)
  if (!org || !project || org === 'auth' || !isPointMember(db, `${org}.${project}`)) {
    return undefined
  }
  const notice = deletedAncestorOrSelf(db, org, project)
  if (notice) {
    return deletedTargetResponse(notice)
  }
  if (!first || projectRoutes.has(first)) {
    return undefined
  }
  const views = rest[0] === 'configuration' && rest[2] === 'diff' && rest[3] ? [first, rest[3]] : [first]
  for (const view of views) {
    const deleted = deletedView(db, `${org}.${project}`, view)
    if (deleted?.Deletion) {
      return deletedTargetResponse(deleted.Deletion)
    }
  }
  return undefined
}

/** The first handler of the mock API: the gate of deleted targets, which lets every other request through. */
export const deletionGate: HttpHandler[] = [
  http.all(`${api}/*`, async ({ request }) => {
    const path = new URL(request.url).pathname
    const start = path.indexOf('/api/v1/')
    if (start < 0) {
      return undefined
    }
    const segments = path
      .slice(start + '/api/v1/'.length)
      .split('/')
      .filter(Boolean)
    return peekDb((db) => gate(db, segments, request.method))
  }),
]

// --- the checks of the lifecycle routes, in the API's order ---

function manageRefusal(db: MockDb, key: string): Response | undefined {
  return mayManageDeletion(db, key)
    ? undefined
    : errorResponse(
        403,
        key.includes('.')
          ? `The Owner role on '${key}' or on its organization is required.`
          : `The Owner role on '${key}' is required.`,
        'AccessDenied',
      )
}

/** The exhibition's organization and project are never deleted or purged while the deployment offers them. */
function exhibitionRefusal(db: MockDb, key: string): Response | undefined {
  const exhibition = db.exhibition
  return exhibition && (key === exhibition.Organization || key === `${exhibition.Organization}.${exhibition.Project}`)
    ? errorResponse(409, 'The exhibition uses this target.', 'ExhibitionInUse')
    : undefined
}

const defaultViewRefusal = (view: string) =>
  view === 'default'
    ? errorResponse(409, "The view 'default' always exists; it is never deleted.", 'DefaultViewProtected')
    : undefined

/** The name typed again: confirm must be the normalized key, or the view's name as routed. */
function confirmRefusal(request: Request, expected: string, action: string): Response | undefined {
  const confirm = new URL(request.url).searchParams.get('confirm')
  if (confirm === expected) {
    return undefined
  }
  return errorResponse(
    400,
    confirm
      ? `The parameter confirm names another target than '${expected}'; the ${action} is not confirmed.`
      : `Confirm the ${action} of '${expected}': send its name in the parameter confirm.`,
    'ConfirmationRequired',
  )
}

const notFound = (what: string) => errorResponse(404, `The ${what} doesn't exist.`, 'NotFound')

// --- what a reader gets ---

function progressOf(job: { Status?: string }): DeletionProgress {
  return { Stage: job.Status === 'Purged' ? 'Done' : 'Machines', Attempts: 0, NextAttemptAt: null }
}

/** A job for the caller: the details (Projects, Progress, Report) only for those who may manage it, and CanRestore. */
function readable(db: MockDb, job: AccessPointDeletion): AccessPointDeletion {
  const manage = mayManageDeletion(db, job.Key!)
  const ancestorDeleted = job.Kind === 'Project' && !!db.accessPoints[organizationOf(job.Key!)]?.Deletion
  return {
    ...job,
    Projects: manage ? job.Projects : undefined,
    Progress: manage ? progressOf(job) : undefined,
    Report: manage ? job.Report : undefined,
    CanRestore: manage && job.Status === 'Pending' && !ancestorDeleted,
  }
}

function readableView(db: MockDb, job: ViewDeletion): ViewDeletion {
  const manage = roleRank(pointRole(db, `${job.Organization}.${job.Project}`)) >= roleRank('Administrator')
  return {
    ...job,
    Progress: manage ? progressOf(job) : undefined,
    Report: manage ? job.Report : undefined,
    CanRestore: manage && job.Status === 'Pending',
  }
}

// --- the preview ---

interface Counts {
  views: number
  annotations: number
  configurations: number
  keyValues: number
  secrets: number
}

function countView(db: MockDb, org: string, project: string, view: string): Counts {
  const scope = { org, project, view }
  const pairs = Object.values(storeOf(db, scope).pairs).filter((stored) => !stored.Deleted)
  const secrets = pairs.filter((stored) => isSecret(latest(stored).Protection)).length
  return {
    views: 1,
    annotations: annotationsOf(db, org, project, view).size,
    configurations: documentIds(db, scope, 'configuration:').length,
    keyValues: pairs.length - secrets,
    secrets,
  }
}

function sum(counts: Counts[]): Counts {
  return counts.reduce(
    (total, next) => ({
      views: total.views + next.views,
      annotations: total.annotations + next.annotations,
      configurations: total.configurations + next.configurations,
      keyValues: total.keyValues + next.keyValues,
      secrets: total.secrets + next.secrets,
    }),
    { views: 0, annotations: 0, configurations: 0, keyValues: 0, secrets: 0 },
  )
}

function countProject(db: MockDb, projectKey: string): Counts {
  const { org, project } = splitKey(projectKey)
  return sum(viewsOf(db, projectKey).map((view) => countView(db, org, project!, view.Name!)))
}

function preview(db: MockDb, kind: DeletionPreview['Kind'], key: string, points: string[], counts: Counts) {
  const members = new Set(points.flatMap((point) => Object.keys(db.accessPoints[point]?.AccessMap ?? {})))
  const pointSet = new Set(points)
  return {
    Kind: kind,
    Key: key,
    Projects: kind === 'Organization' ? points.filter((point) => point.includes('.')) : [],
    Views: counts.views,
    Annotations: counts.annotations,
    Configurations: counts.configurations,
    KeyValues: counts.keyValues,
    Secrets: counts.secrets,
    Machines: points.reduce((total, point) => total + (db.machines?.[point]?.length ?? 0), 0),
    Members: kind === 'View' ? 0 : members.size,
    Invitations: (db.invitations ?? []).filter(
      (invitation) => invitation.Status === 'Pending' && pointSet.has(invitation.AccessPointKey ?? ''),
    ).length,
    CountedAt: new Date().toISOString(),
  } satisfies DeletionPreview
}

// --- the purge ---

/**
 * Empties a purged view: the mock builds the data of a scope from seeds by its name, so removing the stored changes
 * would bring the seeded data back; every seeded annotation and document is marked deleted for good, and the values
 * store is empty. A view or project created again under the name starts empty, as after the API's purge.
 */
function emptyScope(db: MockDb, org: string, project: string, view: string): void {
  const scope = { org, project, view }
  db.annotations[`${org}/${project}/${view}`] = {
    upserts: {},
    deleted: [...annotationsOf(db, org, project, view).keys()],
  }
  for (const id of documentIds(db, scope, '')) {
    deleteDocument(db, scope, id)
  }
  ;(db.keyValues ??= {})[`${org}/${project}/${view}`] = { seeded: true, pairs: {} }
}

/** The names of every view of a project, deleted ones included. */
const viewNamesOf = (db: MockDb, projectKey: string) => [
  ...new Set([
    ...viewsOf(db, projectKey).map((view) => view.Name!),
    ...Object.keys(db.deletedViews?.[projectKey] ?? {}),
  ]),
]

/** Removes what belongs to the access points and to the scopes under a prefix (`org/` or `org/project/`). */
function purgeData(db: MockDb, points: string[], scopePrefix: string): void {
  const views = points
    .filter((key) => key.includes('.'))
    .flatMap((key) => viewNamesOf(db, key).map((view) => [...key.split('.'), view] as [string, string, string]))
  purgeScopes(db, scopePrefix)
  for (const [org, project, view] of views) {
    emptyScope(db, org, project, view)
  }
  for (const key of points) {
    delete db.accessPoints[key]
    delete db.views[key]
    delete db.deletedViews?.[key]
    delete db.machines?.[key]
    delete db.certificates?.[key]
    delete db.issuers?.[key]
    delete db.keyValuePolicies?.[key]
    delete db.keyValueAudit?.[key]
    delete db.plans?.[key]
  }
  const pointSet = new Set(points)
  db.invitations = (db.invitations ?? []).filter((invitation) => !pointSet.has(invitation.AccessPointKey ?? ''))
}

/** Removes the stored data of the scopes (`org/project/view`) under a prefix, or of one scope without a trailing slash. */
function purgeScopes(db: MockDb, scopePrefix: string): void {
  const matches = (scope: string) => (scopePrefix.endsWith('/') ? scope.startsWith(scopePrefix) : scope === scopePrefix)
  for (const store of [db.annotations, db.documents, db.keyValues]) {
    for (const scope of Object.keys(store ?? {})) {
      if (matches(scope)) {
        delete store![scope]
      }
    }
  }
}

const report = (projects: number, items: number): DeletionReport => ({
  Projects: projects,
  Machines: 0,
  Credentials: 0,
  Items: { rst: items },
  Keys: 0,
  Archives: 0,
  Invitations: 0,
  Accounts: 0,
  RequestCharge: 0,
})

function purgeAccessPoint(db: MockDb, job: AccessPointDeletion): void {
  const now = new Date().toISOString()
  const key = job.Key!
  const { org, project } = splitKey(key)
  const points = project ? [key] : [org, ...projectKeysOf(db, org)]
  const counts = sum(points.filter((point) => point.includes('.')).map((point) => countProject(db, point)))
  purgeData(db, points, project ? `${org}/${project}/` : `${org}/`)
  Object.assign(job, {
    PurgeRequestedAt: job.PurgeRequestedAt ?? now,
    PurgeRequestedBy: job.PurgeRequestedBy ?? mockActor(db),
    StartedAt: now,
    CompletedAt: now,
    Status: 'Purged',
    Report: report(points.length - (project ? 0 : 1), counts.annotations),
  } satisfies Partial<AccessPointDeletion>)
  // The projects of an organization that were deleted on their own before go with it.
  for (const other of db.deletions ?? []) {
    if (other !== job && points.includes(other.Key ?? '') && openStatuses.has(other.Status ?? '')) {
      Object.assign(other, { Status: 'Purged', CompletedAt: now })
    }
  }
  recordAccessAudit(db, key, {
    Action: 'AccessPointPurged',
    NewValue: JSON.stringify(job.Report),
    Detail: 'purged at once',
  })
  syncAccount(db)
}

function purgeView(db: MockDb, job: ViewDeletion): void {
  const now = new Date().toISOString()
  const projectKey = `${job.Organization}.${job.Project}`
  const counts = countView(db, job.Organization!, job.Project!, job.View!)
  delete db.deletedViews?.[projectKey]?.[job.View!]
  purgeScopes(db, `${job.Organization}/${job.Project}/${job.View}`)
  emptyScope(db, job.Organization!, job.Project!, job.View!)
  Object.assign(job, {
    PurgeRequestedAt: job.PurgeRequestedAt ?? now,
    PurgeRequestedBy: job.PurgeRequestedBy ?? mockActor(db),
    StartedAt: now,
    CompletedAt: now,
    Status: 'Purged',
    Report: report(0, counts.annotations),
  } satisfies Partial<ViewDeletion>)
  recordAccessAudit(db, projectKey, {
    Action: 'ViewPurged',
    Target: { Kind: 'View', Id: job.View },
    NewValue: JSON.stringify(job.Report),
    Detail: 'purged at once',
  })
}

/** Whether a view exists in a project: registered (default always), or with annotations of its own. */
function findView(db: MockDb, projectKey: string, view: string): View | undefined {
  const registered = viewsOf(db, projectKey).find((candidate) => candidate.Name === view)
  if (registered) {
    return registered
  }
  const { org, project } = splitKey(projectKey)
  return annotationsOf(db, org, project!, view).size > 0
    ? { Name: view, IsDefault: false, IsRegistered: false }
    : undefined
}

export const deletionHandlers: HttpHandler[] = [
  http.get(
    `${api}/access/deletions`,
    withDb((db) => {
      const items = (db.deletions ?? [])
        .filter((job) => openStatuses.has(job.Status ?? '') && mayManageDeletion(db, job.Key!))
        .toSorted((a, b) => (b.DeletedAt ?? '').localeCompare(a.DeletedAt ?? ''))
        .map((job) => readable(db, job))
      return HttpResponse.json({ Items: items })
    }),
  ),

  http.get<{ key: string }>(
    `${api}/access/points/:key/deletion-preview`,
    withDb((db, { params }) => {
      const key = normalizeKey(params.key)
      const denied = manageRefusal(db, key)
      if (denied) {
        return denied
      }
      const { org, project } = splitKey(key)
      const notice = deletedAncestorOrSelf(db, org, project)
      if (notice) {
        return deletedTargetResponse(notice)
      }
      if (!db.accessPoints[key]) {
        return notFound(`access point '${key}'`)
      }
      if (project) {
        return HttpResponse.json(preview(db, 'Project', key, [key], countProject(db, key)))
      }
      const projects = projectKeysOf(db, org)
      return HttpResponse.json(
        preview(db, 'Organization', key, [org, ...projects], sum(projects.map((point) => countProject(db, point)))),
      )
    }),
  ),

  // The latest deletion of the target, or the one with id; for a project of a deleted organization, the organization's.
  // For its members and the Owner of its organization, and at any time for who deleted it or asked for its purge.
  http.get<{ key: string }>(
    `${api}/access/points/:key/deletion`,
    withDb((db, { params, request }) => {
      const key = normalizeKey(params.key)
      const { org, project } = splitKey(key)
      const id = new URL(request.url).searchParams.get('id') ?? undefined
      const organizationStamp = project ? db.accessPoints[org]?.Deletion : undefined
      const byId = findDeletion(db, id)
      const job = organizationStamp
        ? findDeletion(db, organizationStamp.DeletionId)
        : id
          ? byId?.Key === key
            ? byId
            : undefined
          : latestDeletion(db, key)
      const isActor = !!job && (job.DeletedBy?.Id === db.user.id || job.PurgeRequestedBy?.Id === db.user.id)
      const mayRead = isPointMember(db, key) || pointRole(db, org) === 'Owner'
      return job && (isActor || mayRead)
        ? HttpResponse.json(readable(db, job))
        : errorResponse(404, `No deletion of '${key}' was found.`, 'NotFound')
    }),
  ),

  http.delete<{ key: string }>(
    `${api}/access/points/:key`,
    withDb((db, { params, request }) => {
      const key = normalizeKey(params.key)
      const refused =
        manageRefusal(db, key) ??
        exhibitionRefusal(db, key) ??
        confirmRefusal(request, key, 'deletion') ??
        requireRecentSignIn()
      if (refused) {
        return refused
      }
      const { org, project } = splitKey(key)
      const organizationStamp = project ? db.accessPoints[org]?.Deletion : undefined
      if (organizationStamp) {
        return deletedTargetResponse(organizationStamp)
      }
      const point = db.accessPoints[key]
      if (!point) {
        return notFound(`access point '${key}'`)
      }
      // A repeated delete returns the deletion there is and records nothing.
      const existing = point.Deletion ? findDeletion(db, point.Deletion.DeletionId) : undefined
      if (existing) {
        return HttpResponse.json(readable(db, existing), { status: 202 })
      }
      const job = newAccessPointDeletion(db, key, mockActor(db))
      stampAccessPoint(db, job)
      recordAccessAudit(db, key, {
        Action: 'AccessPointDeleted',
        NewValue: JSON.stringify({ DeletionId: job.DeletionId, PurgeAfter: job.PurgeAfter, Projects: job.Projects }),
        Detail: `Restorable until ${universalTime(job.PurgeAfter)}.`,
      })
      syncAccount(db)
      return HttpResponse.json(readable(db, job), { status: 202 })
    }),
  ),

  http.post<{ key: string }>(
    `${api}/access/points/:key/restore`,
    withDb((db, { params, request }) => {
      const key = normalizeKey(params.key)
      const refused = manageRefusal(db, key) ?? confirmRefusal(request, key, 'restore') ?? requireRecentSignIn()
      if (refused) {
        return refused
      }
      const { org, project } = splitKey(key)
      const organizationStamp = project ? db.accessPoints[org]?.Deletion : undefined
      if (organizationStamp) {
        return deletedTargetResponse(organizationStamp)
      }
      const point = db.accessPoints[key]
      if (!point) {
        return notFound(`access point '${key}'`)
      }
      // A target that is not deleted is answered as it is.
      const job = point.Deletion ? findDeletion(db, point.Deletion.DeletionId) : undefined
      if (!job) {
        delete point.Deletion
        return HttpResponse.json(pointOf(db, point))
      }
      if (job.Status !== 'Pending') {
        return errorResponse(
          409,
          `The purge of the ${noun(key)} has started; it can no longer be restored.`,
          'DeletionInProgress',
        )
      }
      delete point.Deletion
      Object.assign(job, {
        Status: 'Restored',
        RestoredAt: new Date().toISOString(),
        RestoredBy: mockActor(db),
      } satisfies Partial<AccessPointDeletion>)
      recordAccessAudit(db, key, {
        Action: 'AccessPointRestored',
        OldValue: JSON.stringify({ DeletionId: job.DeletionId, PurgeAfter: job.PurgeAfter }),
      })
      syncAccount(db)
      return HttpResponse.json(pointOf(db, point))
    }),
  ),

  // Delete now: the API's worker claims the job within a minute; the mock purges at once.
  http.post<{ key: string }>(
    `${api}/access/points/:key/purge`,
    withDb((db, { params, request }) => {
      const key = normalizeKey(params.key)
      const refused =
        manageRefusal(db, key) ??
        exhibitionRefusal(db, key) ??
        confirmRefusal(request, key, 'purge') ??
        requireRecentSignIn()
      if (refused) {
        return refused
      }
      const { org, project } = splitKey(key)
      const organizationStamp = project ? db.accessPoints[org]?.Deletion : undefined
      if (organizationStamp) {
        return deletedTargetResponse(organizationStamp)
      }
      const point = db.accessPoints[key]
      if (!point) {
        return notFound(`access point '${key}'`)
      }
      const job = point.Deletion ? findDeletion(db, point.Deletion.DeletionId) : undefined
      if (!job) {
        return errorResponse(409, `The ${noun(key)} is not deleted; delete it first.`, 'TargetNotDeleted')
      }
      if (job.Status === 'Pending') {
        purgeAccessPoint(db, job)
      }
      return HttpResponse.json(readable(db, job), { status: 202 })
    }),
  ),

  http.get<{ org: string; project: string; view: string }>(
    `${api}/:org/:project/views/:view/deletion-preview`,
    withDb((db, { params }) => {
      const projectKey = `${params.org}.${params.project}`
      const refused = requireRole(db, projectKey, 'Administrator')
      if (refused) {
        return refused
      }
      const deleted = deletedView(db, projectKey, params.view)
      if (deleted?.Deletion) {
        return deletedTargetResponse(deleted.Deletion)
      }
      const protectedView = defaultViewRefusal(params.view)
      if (protectedView) {
        return protectedView
      }
      if (!findView(db, projectKey, params.view)) {
        return notFound(`view '${params.view}' of the project '${projectKey}'`)
      }
      return HttpResponse.json(
        preview(db, 'View', `${projectKey}.${params.view}`, [], countView(db, params.org, params.project, params.view)),
      )
    }),
  ),

  http.get<{ org: string; project: string; view: string }>(
    `${api}/:org/:project/views/:view/deletion`,
    withDb((db, { params, request }) => {
      const projectKey = `${params.org}.${params.project}`
      const refused = requireRole(db, projectKey, 'Administrator')
      if (refused) {
        return refused
      }
      const id = new URL(request.url).searchParams.get('id')
      const job = id
        ? db.viewDeletions?.find(
            (candidate) =>
              candidate.DeletionId === id &&
              `${candidate.Organization}.${candidate.Project}` === projectKey &&
              candidate.View === params.view,
          )
        : latestViewDeletion(db, projectKey, params.view)
      return job
        ? HttpResponse.json(readableView(db, job))
        : errorResponse(404, `No deletion of the view '${params.view}' was found.`, 'NotFound')
    }),
  ),

  http.delete<{ org: string; project: string; view: string }>(
    `${api}/:org/:project/views/:view`,
    withDb((db, { params, request }) => {
      const projectKey = `${params.org}.${params.project}`
      const refused =
        requireRole(db, projectKey, 'Administrator') ??
        defaultViewRefusal(params.view) ??
        confirmRefusal(request, params.view, 'deletion') ??
        requireRecentSignIn()
      if (refused) {
        return refused
      }
      const deleted = deletedView(db, projectKey, params.view)
      const existing = deleted?.Deletion
        ? db.viewDeletions?.find((job) => job.DeletionId === deleted.Deletion!.DeletionId)
        : undefined
      if (existing) {
        return HttpResponse.json(readableView(db, existing), { status: 202 })
      }
      const view = findView(db, projectKey, params.view)
      if (!view) {
        return notFound(`view '${params.view}' of the project '${projectKey}'`)
      }
      const job = newViewDeletion(projectKey, params.view, !!view.IsRegistered, mockActor(db))
      stampView(db, job, view)
      recordAccessAudit(db, projectKey, {
        Action: 'ViewDeleted',
        Target: { Kind: 'View', Id: params.view },
        NewValue: JSON.stringify({ DeletionId: job.DeletionId, PurgeAfter: job.PurgeAfter }),
        Detail: `Restorable until ${universalTime(job.PurgeAfter)}.`,
      })
      return HttpResponse.json(readableView(db, job), { status: 202 })
    }),
  ),

  http.post<{ org: string; project: string; view: string }>(
    `${api}/:org/:project/views/:view/restore`,
    withDb((db, { params, request }) => {
      const projectKey = `${params.org}.${params.project}`
      const refused =
        requireRole(db, projectKey, 'Administrator') ??
        defaultViewRefusal(params.view) ??
        confirmRefusal(request, params.view, 'restore') ??
        requireRecentSignIn()
      if (refused) {
        return refused
      }
      const deleted = deletedView(db, projectKey, params.view)
      const job = deleted?.Deletion
        ? db.viewDeletions?.find((candidate) => candidate.DeletionId === deleted.Deletion!.DeletionId)
        : undefined
      if (!deleted || !job) {
        // A view that is not deleted is answered as it is.
        const view = findView(db, projectKey, params.view)
        return view ? HttpResponse.json(view) : notFound(`view '${params.view}' of the project '${projectKey}'`)
      }
      if (job.Status !== 'Pending') {
        return errorResponse(
          409,
          `The purge of the view '${params.view}' has started; it can no longer be restored.`,
          'DeletionInProgress',
        )
      }
      const { Deletion: _deletion, ...view } = deleted
      delete db.deletedViews![projectKey]![params.view]
      if (job.WasRegistered) {
        db.views[projectKey] = [...viewsOf(db, projectKey), { ...view, IsRegistered: true }]
      }
      Object.assign(job, {
        Status: 'Restored',
        RestoredAt: new Date().toISOString(),
        RestoredBy: mockActor(db),
      } satisfies Partial<ViewDeletion>)
      recordAccessAudit(db, projectKey, {
        Action: 'ViewRestored',
        Target: { Kind: 'View', Id: params.view },
        OldValue: JSON.stringify({ DeletionId: job.DeletionId, PurgeAfter: job.PurgeAfter }),
      })
      return HttpResponse.json(view)
    }),
  ),

  http.post<{ org: string; project: string; view: string }>(
    `${api}/:org/:project/views/:view/purge`,
    withDb((db, { params, request }) => {
      const projectKey = `${params.org}.${params.project}`
      const refused =
        requireRole(db, projectKey, 'Administrator') ??
        defaultViewRefusal(params.view) ??
        confirmRefusal(request, params.view, 'purge') ??
        requireRecentSignIn()
      if (refused) {
        return refused
      }
      const deleted = deletedView(db, projectKey, params.view)
      const job = deleted?.Deletion
        ? db.viewDeletions?.find((candidate) => candidate.DeletionId === deleted.Deletion!.DeletionId)
        : undefined
      if (!job) {
        return findView(db, projectKey, params.view)
          ? errorResponse(409, `The view '${params.view}' is not deleted; delete it first.`, 'TargetNotDeleted')
          : notFound(`view '${params.view}' of the project '${projectKey}'`)
      }
      if (job.Status === 'Pending') {
        purgeView(db, job)
      }
      return HttpResponse.json(readableView(db, job), { status: 202 })
    }),
  ),
]
