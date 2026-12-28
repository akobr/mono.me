import {
  http,
  HttpResponse,
  type DefaultBodyType,
  type HttpHandler,
  type HttpResponseResolver,
  type PathParams,
} from 'msw'
import type {
  AccessPoint,
  AccessPointCreate,
  AccessPointUpdate,
  AccountCreate,
  AccountRole,
  BindingCatalog,
  DeletionNotice,
  ProjectSummary,
  View,
  ViewCreate,
  ViewUpdate,
} from '@42for.net/2splatform.sdk'
import { roleRank } from '@42for.net/2splatform.sdk'
import { fallbackFunctions } from '@/utils/binding-language'
import { accountTarget, recordAccessAudit } from './access-audit'
import { checkSignUp } from './agreements'
import { stamp } from './audit'
import { loadDb, saveDb, type MockDb } from './db'
import { deletedView, isDeletedKey, mayManageDeletion } from './deletion'
import {
  newOrganizationType,
  organizationTypeOf,
  otherOrganizationType,
  type MockOrganizationType,
} from './organization-types'
import { mockStepUpConfiguration } from './step-up'
import { projectSettingsOf } from './project-settings'

// Hand-written handlers for the operations the mock scenarios need to be coherent (accounts, access points,
// views, …). Every other operation falls through to the Orval-generated Faker handlers.

const api = '*/api/v1'

export const errorResponse = (status: number, message: string, errorCode?: string, hint?: string) =>
  HttpResponse.json({ Message: message, ErrorCode: errorCode, Hint: hint }, { status })

const deletedCodes = { Organization: 'OrganizationDeleted', Project: 'ProjectDeleted', View: 'ViewDeleted' } as const

/** The day and time of the API's messages: the "u" format of .NET, `2026-12-06 10:00:00Z`. */
export const universalTime = (time: string | undefined) =>
  time ? `${new Date(time).toISOString().slice(0, 19).replace('T', ' ')}Z` : '?'

/**
 * The API's answer to a request into a deleted organization, project or view (424-390): 404 (409 for a write that
 * would create it again) OrganizationDeleted, ProjectDeleted or ViewDeleted, with the notice in Details.
 */
export function deletedTargetResponse(notice: DeletionNotice, status: 404 | 409 = 404) {
  const kind = notice.Kind ?? 'Project'
  const target =
    kind === 'Organization'
      ? `The organization '${notice.Organization}'`
      : kind === 'Project'
        ? `The project '${notice.Organization}.${notice.Project}'`
        : `The view '${notice.View}' of the project '${notice.Organization}.${notice.Project}'`
  return HttpResponse.json(
    {
      Message: `${target} was deleted on ${universalTime(notice.DeletedAt)}; it is restorable until ${universalTime(notice.PurgeAfter)}.`,
      ErrorCode: deletedCodes[kind],
      Details: notice,
    },
    { status },
  )
}

export function roleOf(db: MockDb, key: string): AccountRole {
  return (db.account?.AccessMap?.[key] as AccountRole | undefined) ?? 'None'
}

export function requireRole(db: MockDb, key: string, minimal: AccountRole) {
  return roleRank(roleOf(db, key)) >= roleRank(minimal)
    ? undefined
    : errorResponse(403, `The ${minimal} role on ${key} is required.`, 'AccessDenied')
}

type ResolverInfo<Params extends PathParams> = Parameters<HttpResponseResolver<Params, DefaultBodyType>>[0]

// The handlers' sections over the stored database run one at a time: a handler that awaits (its body, for example)
// between its load and its save would otherwise let a concurrent request load the same old state, and the later
// save would erase the earlier write (424-225: the bulk bar sends four patches at once).
let section: Promise<unknown> = Promise.resolve()

/** Runs a handler against the stored database and saves it afterwards, one handler at a time. */
export const withDb =
  <Params extends PathParams = PathParams>(
    handler: (db: MockDb, info: ResolverInfo<Params>) => Response | Promise<Response>,
  ): HttpResponseResolver<Params, DefaultBodyType> =>
  (info) => {
    const run = section.then(async () => {
      const db = loadDb()
      const before = JSON.stringify(db)
      const response = await handler(db, info)
      // Only writes persist: a read that finishes late must not overwrite a newer write.
      if (JSON.stringify(db) !== before) {
        saveDb(db)
      }
      return response
    })
    section = run.catch(() => undefined)
    return run
  }

/** Reads the stored database in turn with the handlers, without saving: for a check that may let a request through. */
export function peekDb<T>(read: (db: MockDb) => T): Promise<T> {
  const run = section.then(() => read(loadDb()))
  section = run.catch(() => undefined)
  return run
}

const namePattern = /^[a-z0-9][a-z0-9-]{1,62}$/

/**
 * An access point as the API answers it: a project with its settings, the defaults when they were never set (424-266),
 * and an organization with its type (424-458).
 */
export const pointOf = (db: MockDb, point: AccessPoint): AccessPoint => {
  const key = point.Key ?? ''
  return key.includes('.')
    ? { ...point, Settings: projectSettingsOf(db, key) }
    : { ...point, Type: organizationTypeOf(db, key) }
}

/** The description of a project as the API stores it: trimmed, and a blank one is none. */
const normalizeDescription = (description: string | undefined | null) => description?.trim() || undefined

/**
 * The body of PUT /access/points/:key as the API reads it: no body, a blank one or null clears the description, and
 * anything but a project update is undefined (a 400). request.json() would throw on an empty body.
 */
async function readAccessPointUpdate(request: Request): Promise<AccessPointUpdate | undefined> {
  const text = await request.text()
  let body: unknown
  try {
    body = text.trim() ? JSON.parse(text) : null
  } catch {
    return undefined
  }
  if (body === null) {
    return {}
  }
  const description = (body as AccessPointUpdate).Description
  const isUpdate =
    typeof body === 'object' && !Array.isArray(body) && (description == null || typeof description === 'string')
  return isUpdate ? (body as AccessPointUpdate) : undefined
}

/** The access audit record of a new organization or project, whose Owner is the signed-in user (424-263). */
function recordCreated(db: MockDb, key: string) {
  recordAccessAudit(db, key, {
    Action: 'AccessPointCreated',
    Target: accountTarget(db.user.id, db.user.name),
    NewValue: 'Owner',
    Detail: key.includes('.') ? db.accessPoints[key]?.Description : `Type: ${organizationTypeOf(db, key)}`,
  })
}

/** A new organization of the signed-in user, with its record; a personal one is the one the account may have. */
function createOrganization(db: MockDb, organization: string, type: MockOrganizationType) {
  db.accessPoints[organization] = { Key: organization, Type: type, AccessMap: { [db.user.id]: 'Owner' } }
  if (type === 'Personal') {
    db.personalOrganization = organization
  }
  recordCreated(db, organization)
}

export const accessHandlers: HttpHandler[] = [
  http.get(`${api}/auth/configuration`, () =>
    HttpResponse.json({
      Provider: 'AuthKit',
      ClientId: 'client_mock',
      Scopes: [],
      StepUp: mockStepUpConfiguration,
      // Client apps may ask to write (424-335).
      TokenExchange: { Enabled: true, WriteConsents: true },
    }),
  ),

  http.get(
    `${api}/access/account`,
    withDb((db) =>
      db.account ? HttpResponse.json(db.account) : errorResponse(404, 'The account does not exist.', 'NotFound'),
    ),
  ),

  http.post(
    `${api}/access/account`,
    withDb(async (db, { request }) => {
      const body = (await request.json()) as AccountCreate
      if (db.account) {
        return errorResponse(409, 'The account already exists.', 'AccountExists')
      }
      // Creating the account accepts the agreements (424-279): how the person signs up and the age, then only the
      // current versions of that capacity (424-357); the API checks them before the names.
      const checked = db.agreements ? checkSignUp(db.agreements, body, 'Organization') : undefined
      if (checked && 'refusal' in checked) {
        return errorResponse(checked.refusal.status, checked.refusal.message, checked.refusal.code)
      }
      if (!namePattern.test(body.Organization ?? '') || !namePattern.test(body.Project ?? '')) {
        return errorResponse(400, 'The organization or project name is not valid.', 'InvalidName')
      }
      // A user without an account owns no organization: an existing one is somebody else's, refused as in POST
      // /access/points. Creating it again would take it over, the exhibition included.
      if (db.accessPoints[body.Organization!]) {
        return errorResponse(409, `The organization ${body.Organization} already exists.`, 'AccessPointExists')
      }
      const resolved = newOrganizationType(db, body.OrganizationType, checked?.acceptance.SignedUpAs ?? undefined)
      if ('refusal' in resolved) {
        return errorResponse(resolved.refusal.status, resolved.refusal.message, resolved.refusal.code)
      }

      const projectKey = `${body.Organization}.${body.Project}`
      db.account = {
        Id: db.user.id,
        UserName: db.user.email,
        Name: db.user.name,
        AccessMap: { [body.Organization!]: 'Owner', [projectKey]: 'Owner' },
        Agreements: checked ? [checked.acceptance] : [],
        ...(checked ? { SignedUpAs: checked.acceptance.SignedUpAs } : {}),
      }
      createOrganization(db, body.Organization!, resolved.type)
      // Only the project gets the description.
      db.accessPoints[projectKey] = {
        Key: projectKey,
        AccessMap: { [db.user.id]: 'Owner' },
        Description: normalizeDescription(body.ProjectDescription),
      }
      recordCreated(db, projectKey)
      return HttpResponse.json(db.account, { status: 201 })
    }),
  ),

  http.get(
    `${api}/access/points`,
    withDb((db) =>
      HttpResponse.json(
        Object.values(db.accessPoints)
          // deleted points are left out, as in the API (424-390)
          .filter((point) => !isDeletedKey(db, point.Key ?? ''))
          .filter((point) => roleRank(roleOf(db, point.Key ?? '')) >= roleRank('Administrator'))
          .map((point) => pointOf(db, point)),
      ),
    ),
  ),

  http.post(
    `${api}/access/points`,
    withDb(async (db, { request }) => {
      const body = (await request.json()) as AccessPointCreate
      const org = body.Organization ?? ''
      const projectKey = `${org}.${body.Project}`

      if (!namePattern.test(org) || !namePattern.test(body.Project ?? '')) {
        return errorResponse(400, 'The organization or project name is not valid.', 'InvalidName')
      }
      // A deleted name (424-390): its Owners learn of the deletion, anyone else gets the usual refusal.
      const deletion = db.accessPoints[org]?.Deletion ?? db.accessPoints[projectKey]?.Deletion
      if (deletion) {
        return mayManageDeletion(db, deletion.Project ? projectKey : org)
          ? deletedTargetResponse(deletion, 409)
          : errorResponse(409, `The project ${projectKey} already exists.`, 'AccessPointExists')
      }
      if (db.accessPoints[org] && roleOf(db, org) !== 'Owner') {
        return errorResponse(409, `The organization ${org} already exists.`, 'AccessPointExists')
      }
      const otherType = otherOrganizationType(db, body)
      if (otherType) {
        return errorResponse(otherType.status, otherType.message, otherType.code)
      }
      if (db.accessPoints[projectKey]) {
        return errorResponse(409, `The project ${projectKey} already exists.`, 'AccessPointExists')
      }

      // The first project of a new organization creates two access points, and records two.
      if (!db.accessPoints[org]) {
        const resolved = newOrganizationType(db, body.OrganizationType, db.account?.SignedUpAs ?? undefined)
        if ('refusal' in resolved) {
          return errorResponse(resolved.refusal.status, resolved.refusal.message, resolved.refusal.code)
        }
        createOrganization(db, org, resolved.type)
      }
      // Only the project gets the description.
      db.accessPoints[projectKey] = {
        Key: projectKey,
        AccessMap: { [db.user.id]: 'Owner' },
        Description: normalizeDescription(body.ProjectDescription),
      }
      recordCreated(db, projectKey)
      db.account!.AccessMap = {
        ...db.account!.AccessMap,
        [org]: db.account!.AccessMap?.[org] ?? 'Owner',
        [projectKey]: 'Owner',
      }
      return HttpResponse.json(pointOf(db, db.accessPoints[projectKey]!), { status: 201 })
    }),
  ),

  http.get(
    `${api}/access/points/:key`,
    withDb((db, { params }) => {
      const key = String(params.key)
      return (
        requireRole(db, key, 'Administrator') ??
        HttpResponse.json(pointOf(db, db.accessPoints[key] ?? { Key: key, AccessMap: {} }))
      )
    }),
  ),

  http.put(
    `${api}/access/points/:key`,
    withDb(async (db, { params, request }) => {
      const key = String(params.key)
      const denied = requireRole(db, key, 'Administrator')
      if (denied) {
        return denied
      }
      // Only a project has a description.
      if (!key.includes('.')) {
        return errorResponse(400, 'Access point key must be in organization.project format.')
      }
      const body = await readAccessPointUpdate(request)
      if (!body) {
        return errorResponse(400, 'The request body is not a project update.')
      }
      const point = db.accessPoints[key]
      if (!point) {
        return errorResponse(404, `The project '${key}' doesn't exist.`, 'NotFound')
      }
      const before = point.Description
      point.Description = normalizeDescription(body.Description)
      // The same description saved again records nothing.
      if (before !== point.Description) {
        recordAccessAudit(db, key, { Action: 'AccessPointUpdated', OldValue: before, NewValue: point.Description })
      }
      return HttpResponse.json(pointOf(db, point))
    }),
  ),

  http.get(
    `${api}/access/projects`,
    withDb((db) => {
      if (!db.account) {
        return errorResponse(404, 'The account does not exist.', 'NotFound')
      }
      // A project key has a dot, an organization key has none; a key without its access point, and a deleted project
      // or a project of a deleted organization (424-390), is left out, as in the API.
      const projects: ProjectSummary[] = Object.entries(db.account.AccessMap ?? {})
        .filter(
          ([key, role]) =>
            key.includes('.') && roleRank(role) > roleRank('None') && db.accessPoints[key] && !isDeletedKey(db, key),
        )
        .toSorted(([left], [right]) => (left < right ? -1 : 1))
        .map(([key, role]) => ({
          Key: key,
          Role: role,
          Description: db.accessPoints[key]?.Description,
          Settings: projectSettingsOf(db, key),
        }))
      return HttpResponse.json(projects)
    }),
  ),
]

export const viewsOf = (db: MockDb, projectKey: string): View[] =>
  (db.views[projectKey] ??= [{ Name: 'default', IsDefault: true, IsRegistered: false }])

/** The refusal of a write that would register a deleted view again (424-390): 409 ViewDeleted with the notice. */
function viewDeletedConflict(db: MockDb, key: string, view: string | undefined) {
  const deleted = view ? deletedView(db, key, view) : undefined
  return deleted?.Deletion ? deletedTargetResponse(deleted.Deletion, 409) : undefined
}

export const viewHandlers: HttpHandler[] = [
  // Deleted views are left out; with includeDeleted (Administrators) they come after the others, with their Deletion.
  http.get(
    `${api}/:org/:project/views`,
    withDb((db, { params, request }) => {
      const key = `${params.org}.${params.project}`
      const includeDeleted = new URL(request.url).searchParams.get('includeDeleted') === 'true'
      const denied = requireRole(db, key, includeDeleted ? 'Administrator' : 'Reader')
      if (denied) {
        return denied
      }
      const deleted = includeDeleted ? Object.values(db.deletedViews?.[key] ?? {}) : []
      return HttpResponse.json([...viewsOf(db, key), ...deleted])
    }),
  ),

  http.post(
    `${api}/:org/:project/views`,
    withDb(async (db, { params, request }) => {
      const key = `${params.org}.${params.project}`
      const denied = requireRole(db, key, 'Administrator')
      if (denied) {
        return denied
      }

      const body = (await request.json()) as ViewCreate
      if (!namePattern.test(body.Name ?? '')) {
        return errorResponse(400, `The view name '${body.Name}' is not valid.`, 'InvalidName')
      }
      const deleted = viewDeletedConflict(db, key, body.Name)
      if (deleted) {
        return deleted
      }
      // The default view always exists, registered or not.
      if (body.Name === 'default' || viewsOf(db, key).some((view) => view.Name === body.Name && view.IsRegistered)) {
        return errorResponse(409, `The view ${body.Name} already exists.`, 'ViewExists')
      }

      const view: View = {
        Name: body.Name,
        Description: body.Description,
        IsDefault: false,
        IsRegistered: true,
        Created: stamp(db),
      }
      db.views[key] = [...viewsOf(db, key).filter((existing) => existing.Name !== body.Name), view]
      return HttpResponse.json(view, { status: 201 })
    }),
  ),

  http.put(
    `${api}/:org/:project/views/:view`,
    withDb(async (db, { params, request }) => {
      const key = `${params.org}.${params.project}`
      const denied = requireRole(db, key, 'Administrator')
      if (denied) {
        return denied
      }

      const deleted = viewDeletedConflict(db, key, String(params.view))
      if (deleted) {
        return deleted
      }
      const body = (await request.json()) as ViewUpdate
      const existing = viewsOf(db, key).find((view) => view.Name === params.view)
      const view: View = {
        ...existing,
        Name: String(params.view),
        Description: body.Description,
        IsDefault: params.view === 'default',
        IsRegistered: true,
        Created: existing?.Created ?? stamp(db),
      }
      db.views[key] = [...viewsOf(db, key).filter((other) => other.Name !== params.view), view]
      return HttpResponse.json(view)
    }),
  ),
]

// The catalog of a deployment with one Azure Key Vault, as GetBindingCatalog describes it (424-10).
export const mockBindingCatalog: BindingCatalog = {
  Functions: [...fallbackFunctions],
  Sources: [
    {
      Name: 'primaryVault',
      Summary:
        'A secret of the Azure Key Vault registered as `primaryVault`. The path becomes the secret name joined by `--`. Resolved only for callers that may read secrets.',
      IsDefault: false,
      IsSecret: true,
      Examples: [{ Expression: '@(db.password, primaryVault)', Description: 'The secret `db--password`.' }],
    },
  ],
}

export const bindingHandlers: HttpHandler[] = [
  http.get(
    `${api}/:org/:project/bindings`,
    withDb(
      (db, { params }) =>
        requireRole(db, `${params.org}.${params.project}`, 'Reader') ?? HttpResponse.json(mockBindingCatalog),
    ),
  ),
]
