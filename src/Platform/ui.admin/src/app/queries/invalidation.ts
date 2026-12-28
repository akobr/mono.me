import type { QueryClient } from '@tanstack/vue-query'
import type { KeyValuePolicy, ViewArchiveContent, ViewImport } from '@42for.net/2splatform.sdk'
import { invalidateByPath, pathToQueryKey, removeByPath } from '@42for.net/2splatform.sdk/vue-query'
import type { Scope } from '@/stores/context'
import { recreatedAnnotations, writtenConfigurations, writtenContents } from '@/utils/transfers'

// Path-prefix invalidation after mutations (spec section 6). Query keys are the path segments of the request,
// so a prefix covers a resource and everything below it (versions, diffs, resolved).

const base = (scope: Scope) => `/v1/${scope.org}/${scope.project}/${scope.view}`
const projectKeyValues = (org: string, project: string) => `/v1/${org}/${project}/key-values`
/** The access audit trail of the organization of an access point key (`org` or `org.project`, 424-263). */
const organizationAudit = (accessPointKey: string) => `/v1/access/points/${accessPointKey.split('.')[0]}/audit`

export function invalidateAnnotation(client: QueryClient, scope: Scope, key: string): Promise<void> {
  return invalidateByPath(client, `${base(scope)}/annotations/${key}`)
}

export function forgetAnnotation(client: QueryClient, scope: Scope, key: string): void {
  removeByPath(client, `${base(scope)}/annotations/${key}`)
}

/** Every annotation query of the view: the annotations, their histories, and the deleted ones. */
export function invalidateAnnotations(client: QueryClient, scope: Scope): Promise<void> {
  return invalidateByPath(client, `${base(scope)}/annotations`)
}

/** The lists and the entries of deleted annotations (`/annotations/deleted…`). */
export function invalidateDeleted(client: QueryClient, scope: Scope): Promise<void> {
  return invalidateByPath(client, `${base(scope)}/annotations/deleted`)
}

export async function invalidateConfiguration(client: QueryClient, scope: Scope, key: string): Promise<void> {
  await Promise.all([
    invalidateByPath(client, `${base(scope)}/configuration/${key}`),
    invalidateByPath(client, `${base(scope)}/configurations`),
    // a configuration save is an entry in the annotation's history
    invalidateByPath(client, `${base(scope)}/annotations/${key}/history`),
  ])
}

/** Every configuration of the view (a template or schema change alters their effective documents). */
export async function invalidateAllConfigurations(client: QueryClient, scope: Scope): Promise<void> {
  await Promise.all([
    invalidateByPath(client, `${base(scope)}/configuration`),
    invalidateByPath(client, `${base(scope)}/configurations`),
  ])
}

export async function invalidateTemplate(client: QueryClient, scope: Scope, type: string): Promise<void> {
  await Promise.all([
    invalidateByPath(client, `${base(scope)}/template/${type}`),
    invalidateByPath(client, `${base(scope)}/templates`),
  ])
}

/** Every template of the view, their versions, and the list. */
export async function invalidateTemplates(client: QueryClient, scope: Scope): Promise<void> {
  await Promise.all([
    invalidateByPath(client, `${base(scope)}/template`),
    invalidateByPath(client, `${base(scope)}/templates`),
  ])
}

/** Every schema kind, and the combined schemas (`/configuration-schema/{key}/definition`) below the same prefix. */
export async function invalidateSchemas(client: QueryClient, scope: Scope): Promise<void> {
  await Promise.all([
    invalidateByPath(client, `${base(scope)}/configuration-schema`),
    invalidateByPath(client, `${base(scope)}/configuration-schemas`),
  ])
}

/**
 * After a real import (spec 4.5 of the Export and Import of a View), the queries of the kinds it wrote. Returns them.
 * - annotations: every annotation query;
 * - schemas: the schema queries and every configuration query, since validation changes;
 * - templates: the template queries and every effective document (`/configuration/{key}`);
 * - configurations: the configurations it wrote, as after a save.
 */
export async function invalidateImport(
  client: QueryClient,
  scope: Scope,
  state: ViewImport,
): Promise<ReadonlySet<ViewArchiveContent>> {
  const written = writtenContents(state)
  const tasks: Promise<void>[] = []

  if (written.has('Annotations')) {
    tasks.push(invalidateAnnotations(client, scope))
  }

  if (written.has('Schemas')) {
    tasks.push(invalidateSchemas(client, scope))
  }

  if (written.has('Templates')) {
    tasks.push(invalidateTemplates(client, scope))
  }

  // A re-created annotation empties its configuration, and a truncated list may not name every configuration written.
  if (
    written.has('Schemas') ||
    written.has('Templates') ||
    recreatedAnnotations(state) ||
    (written.has('Configurations') && !!state.AreItemsTruncated)
  ) {
    tasks.push(invalidateAllConfigurations(client, scope))
  }

  tasks.push(...writtenConfigurations(state).map((key) => invalidateConfiguration(client, scope, key)))

  await Promise.all(tasks)
  return written
}

/**
 * After an access change: the access point (its members, invitations, machine authentication and own audit), the
 * project's machines, issuers and certificates, and the organization's access audit, which records every change.
 */
export async function invalidateAccess(
  client: QueryClient,
  accessPointKey: string,
  org?: string,
  project?: string,
): Promise<void> {
  await Promise.all([
    invalidateByPath(client, `/v1/access/points/${accessPointKey}`),
    org && project ? invalidateByPath(client, `/v1/${org}/${project}/access`) : Promise.resolve(),
    invalidateByPath(client, organizationAudit(accessPointKey)),
  ])
}

/**
 * After a client app was allowed to write in a project, or no longer is (424-335): the person's consents, and the
 * organization's access audit, which records both.
 */
export async function invalidateAiApps(client: QueryClient, accessPointKey: string): Promise<void> {
  await Promise.all([
    invalidateByPath(client, '/v1/access/account/write-consents'),
    invalidateByPath(client, organizationAudit(accessPointKey)),
  ])
}

/**
 * After a change of the project's machine authentication: the access, and the key/value policy, whose answer says which
 * machines can be chosen for the secrets by the enabled credential kinds (424-480).
 */
export async function invalidateMachineAuthentication(
  client: QueryClient,
  org: string,
  project: string,
): Promise<void> {
  await Promise.all([
    invalidateAccess(client, `${org}.${project}`, org, project),
    invalidateByPath(client, `${projectKeyValues(org, project)}/policy`),
  ])
}

/**
 * The type of an organization (424-458): the access points, with their types and the features of the organization and of
 * its projects (`/v1/access/points/{key}/features`), and its audit below the same path.
 */
export function invalidateOrganizationType(client: QueryClient): Promise<void> {
  return invalidateByPath(client, '/v1/access/points')
}

/** The description of a project: the caller's projects, the project's access point and the organization's audit. */
export async function invalidateProject(client: QueryClient, key: string): Promise<void> {
  await Promise.all([
    invalidateByPath(client, '/v1/access/projects'),
    invalidateByPath(client, `/v1/access/points/${key}`),
    invalidateByPath(client, organizationAudit(key)),
  ])
}

/**
 * A project the caller left (424-271): its cached data goes, as nothing may show it any more, and the caller's projects,
 * the access point and the organization's audit are read again.
 */
export async function forgetProject(client: QueryClient, org: string, project: string): Promise<void> {
  removeByPath(client, `/v1/${org}/${project}`)
  await invalidateProject(client, `${org}.${project}`)
}

/**
 * A deleted organization (424-390): the cached data of the organization, of its projects and of their access points goes,
 * as nothing may show them any more; there is no one path prefix of `org` and `org.*` keys, so a predicate picks them.
 * The caller's projects and deletions are read again.
 */
export async function forgetOrganization(client: QueryClient, org: string): Promise<void> {
  client.removeQueries({
    predicate: ({ queryKey }) => {
      const [version, first, second, key] = queryKey
      return (
        version === 'v1' &&
        (first === org ||
          (first === 'access' &&
            second === 'points' &&
            typeof key === 'string' &&
            (key === org || key.startsWith(`${org}.`))))
      )
    },
  })
  await invalidateDeletions(client)
  await invalidateByPath(client, '/v1/access/projects')
}

/** The open deletions of the caller (Recently deleted, the organizations on /orgs), after a delete, restore or purge. */
export function invalidateDeletions(client: QueryClient): Promise<void> {
  return invalidateByPath(client, '/v1/access/deletions')
}

/** The views of a project, every variant of the list (with discovered or deleted views) and their deletions. */
export function invalidateViews(client: QueryClient, org: string, project: string): Promise<void> {
  return invalidateByPath(client, `/v1/${org}/${project}/views`)
}

/** The settings of a project (424-266), and the caller's projects, whose summaries carry them. */
export async function invalidateProjectSettings(client: QueryClient, org: string, project: string): Promise<void> {
  await Promise.all([
    invalidateByPath(client, `/v1/${org}/${project}/settings`),
    invalidateByPath(client, '/v1/access/projects'),
  ])
}

/**
 * Every pair of the view, their versions and diffs; and the project's policy while the cached one has no Standard key:
 * the API records the key with the project's first Standard secret (424-167), and Settings shows it then.
 */
export async function invalidateKeyValues(client: QueryClient, scope: Scope): Promise<void> {
  const policyPath = `${projectKeyValues(scope.org, scope.project)}/policy`
  const policy = client.getQueryData<KeyValuePolicy>(pathToQueryKey(policyPath))
  const awaitsStandardKey =
    !!policy && !policy.Standard && (policy.AllowedProtections ?? ['Standard']).includes('Standard')
  await Promise.all([
    invalidateByPath(client, `${base(scope)}/key-values`),
    awaitsStandardKey ? invalidateByPath(client, policyPath) : undefined,
  ])
}

/**
 * The project's key/value policy, its recipients, and the lists (a level change shows up there); and the organization's
 * access audit, which records a change of the policy's access view (424-263).
 */
export async function invalidateKeyValuePolicy(client: QueryClient, org: string, project: string): Promise<void> {
  await Promise.all([
    invalidateByPath(client, projectKeyValues(org, project)),
    invalidateByPath(client, organizationAudit(org)),
  ])
}
