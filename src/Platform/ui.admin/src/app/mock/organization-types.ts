import type { AccessPointCreate } from '@42for.net/2splatform.sdk'
import type { MockDb } from './db'

// The type of an organization (424-458), with the rules of the API (OrganizationTypeRules of Backend.Core): a private
// person gets a personal organization, everybody else a commercial one, and an account has one personal organization.

export type MockOrganizationType = 'Personal' | 'Commercial'

export interface OrganizationTypeRefusal {
  status: 400 | 409
  message: string
  code: string
}

const isType = (value: unknown): value is MockOrganizationType => value === 'Personal' || value === 'Commercial'

/** The type of a stored organization: one without a type is commercial. */
export const organizationTypeOf = (db: MockDb, organization: string): MockOrganizationType =>
  db.accessPoints[organization]?.Type === 'Personal' ? 'Personal' : 'Commercial'

/** The 400 of a type that doesn't exist. */
export const invalidOrganizationType = (type: unknown): OrganizationTypeRefusal | undefined =>
  isType(type)
    ? undefined
    : {
        status: 400,
        message: `'${String(type ?? '')}' is no type of an organization: use Personal or Commercial.`,
        code: 'InvalidOrganizationType',
      }

/** The 409 of a commercial organization for an account that signed up as a private person. */
export const needsBusinessAccount = (signedUpAs: string | undefined): OrganizationTypeRefusal | undefined =>
  signedUpAs === 'Consumer'
    ? {
        status: 409,
        message:
          'A commercial organization needs a business account, and this account signed up as a private person: accept the agreements as a business first.',
        code: 'BusinessAccountRequired',
      }
    : undefined

/** A type sent with a project for an existing organization has to be the one it has. */
export function otherOrganizationType(db: MockDb, body: AccessPointCreate): OrganizationTypeRefusal | undefined {
  const organization = body.Organization ?? ''
  if (body.OrganizationType == null || !db.accessPoints[organization]) {
    return undefined
  }
  const current = organizationTypeOf(db, organization)
  return (
    invalidOrganizationType(body.OrganizationType) ??
    (body.OrganizationType === current
      ? undefined
      : {
          status: 400,
          message: `The organization '${organization}' exists and is ${current}: its type is not changed by adding a project to it.`,
          code: 'InvalidOrganizationType',
        })
  )
}

/** The type of a new organization of the signed-in user, or why it can't have it. */
export function newOrganizationType(
  db: MockDb,
  requested: string | null | undefined,
  signedUpAs: string | undefined,
): { type: MockOrganizationType } | { refusal: OrganizationTypeRefusal } {
  const invalid = requested == null ? undefined : invalidOrganizationType(requested)
  if (invalid) {
    return { refusal: invalid }
  }
  const type = (requested as MockOrganizationType | null | undefined) ?? (signedUpAs === 'Consumer' ? 'Personal' : 'Commercial')
  if (type === 'Commercial') {
    const refusal = needsBusinessAccount(signedUpAs)
    return refusal ? { refusal } : { type }
  }
  // The name counts only while that organization is personal, also deleted: a switch to commercial and a purge free it.
  const personal = db.personalOrganization
  const purgeAfter = personal ? db.accessPoints[personal]?.Deletion?.PurgeAfter : undefined
  const wayOut = purgeAfter
    ? `It is deleted, but counts until it is purged: after ${purgeAfter.slice(0, 19).replace('T', ' ')}Z, or a few minutes after you delete it for good. You can also restore it and switch it to a commercial one.`
    : 'An account has one: switch it to a commercial one first.'
  return personal && organizationTypeOf(db, personal) === 'Personal'
    ? {
        refusal: {
          status: 409,
          message: `The account '${db.user.id}' has a personal organization already, '${personal}'. ${wayOut}`,
          code: 'PersonalOrganizationExists',
        },
      }
    : { type }
}
