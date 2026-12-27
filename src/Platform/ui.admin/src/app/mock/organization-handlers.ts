import { http, HttpResponse, type HttpHandler } from 'msw'
import type { OrganizationTypeUpdate } from '@42for.net/2splatform.sdk'
import { recordAccessAudit } from './access-audit'
import { endLostFeatures, featuresAnswer } from './features'
import { errorResponse, pointOf, requireRole, withDb } from './handlers'
import { invalidOrganizationType, needsBusinessAccount, organizationTypeOf } from './organization-types'

// The type of an organization and the features it can use (424-458), in the order of the API's checks
// (OrganizationsHttp).

const api = '*/api/v1'

export const organizationHandlers: HttpHandler[] = [
  // Any role on the organization or on the project of the key; the answer is about the organization either way.
  http.get<{ key: string }>(
    `${api}/access/points/:key/features`,
    withDb((db, { params }) => {
      const key = params.key.trim().toLowerCase()
      const organization = key.split('.')[0]!
      return (
        requireRole(db, key, 'Reader') ??
        (db.accessPoints[organization]
          ? HttpResponse.json(featuresAnswer(db, organization))
          : errorResponse(404, `The organization '${organization}' doesn't exist.`, 'NotFound'))
      )
    }),
  ),

  // A personal organization becomes a commercial one, never back.
  http.put<{ key: string }>(
    `${api}/access/points/:key/type`,
    withDb(async (db, { params, request }) => {
      const key = params.key.trim().toLowerCase()
      const denied = requireRole(db, key, 'Owner')
      if (denied) {
        return denied
      }
      if (key.includes('.')) {
        return errorResponse(400, 'Only an organization has a type: the key is the name of the organization.')
      }
      const body = (await request.json().catch(() => null)) as OrganizationTypeUpdate | null
      if (!body) {
        return errorResponse(400, 'The type of the organization is missing.')
      }
      const invalid = invalidOrganizationType(body.Type)
      if (invalid) {
        return errorResponse(invalid.status, invalid.message, invalid.code)
      }
      const point = db.accessPoints[key]!
      const current = organizationTypeOf(db, key)
      if (body.Type === current) {
        return HttpResponse.json(pointOf(db, point))
      }
      if (body.Type === 'Personal') {
        return errorResponse(
          409,
          `The organization '${key}' is commercial: only the operator of the platform makes it a personal one.`,
          'OrganizationTypeChangeRefused',
        )
      }
      const refusal = needsBusinessAccount(db.account?.SignedUpAs)
      if (refusal) {
        return errorResponse(refusal.status, refusal.message, refusal.code)
      }
      endLostFeatures(db, key, () => (point.Type = body.Type))
      recordAccessAudit(db, key, { Action: 'OrganizationTypeChanged', OldValue: current, NewValue: body.Type })
      return HttpResponse.json(pointOf(db, point))
    }),
  ),
]
