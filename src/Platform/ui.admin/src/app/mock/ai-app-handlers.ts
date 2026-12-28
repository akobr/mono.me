import { http, HttpResponse, type HttpHandler } from 'msw'
import { hasRole } from '@42for.net/2splatform.sdk'
import { recordAccessAudit } from './access-audit'
import {
  aiAppsOf,
  clientAppTarget,
  consentValue,
  findConsentRequest,
  giveConsent,
  heldConsents,
  waitingRequest,
} from './ai-apps'
import { deletedAncestorOrSelf, pointRole } from './deletion'
import { deletedTargetResponse, errorResponse, withDb } from './handlers'
import { requireRecentSignIn } from './step-up'

// The write consents of the mock API (424-335), in the order of the API's checks (WriteConsentsHttp): the body, the
// request behind the code, the role, a deleted project, and a recent sign-in last.

const api = '*/api/v1'

/** The hours of an approval without any, and the most the API takes (WriteConsentRules). */
const defaultHours = 24
const maxHours = 168

/** A body as the API reads it: null without one, the object, or undefined for anything else (a 400). */
async function readBody(request: Request): Promise<Record<string, unknown> | null | undefined> {
  const text = await request.text()
  try {
    const body = (text.trim() ? JSON.parse(text) : null) as unknown
    return body === null || (typeof body === 'object' && !Array.isArray(body))
      ? (body as Record<string, unknown> | null)
      : undefined
  } catch {
    return undefined
  }
}

const isText = (value: unknown): value is string | null | undefined => value == null || typeof value === 'string'
const isInteger = (value: unknown): value is number | null | undefined => value == null || Number.isInteger(value)

/** No body at all; a body without a code finds no request. */
const missingCode = () => errorResponse(400, 'The code is missing.')

const noRequest = () =>
  errorResponse(
    404,
    'No request waits with this code: it is wrong, used, older than 15 minutes, or the client app is signed in as somebody else. Ask the app for a new one.',
    'WriteConsentRequestNotFound',
  )

export const aiAppHandlers: HttpHandler[] = [
  // Only a client app asks; the admin UI calls the API itself, so there is nothing to ask for.
  http.post(`${api}/access/account/write-consents`, () =>
    errorResponse(
      409,
      'There is nothing to ask for: the token needs no write consent, the role of the person alone decides what it may write.',
      'Conflict',
    ),
  ),

  http.get(
    `${api}/access/account/write-consents`,
    withDb((db) => HttpResponse.json(heldConsents(db))),
  ),

  // Only takes access away, so it needs no recent sign-in.
  http.delete<{ id: string }>(
    `${api}/access/account/write-consents/:id`,
    withDb((db, { params }) => {
      const revoked = heldConsents(db).find((entry) => entry.Id === params.id)
      if (!revoked) {
        return errorResponse(404, 'There is no such write consent; it may have ended.', 'NotFound')
      }
      const apps = aiAppsOf(db)
      apps.consents = apps.consents.filter((entry) => entry.Id !== revoked.Id)
      recordAccessAudit(db, `${revoked.Organization}.${revoked.Project}`, {
        Action: 'WriteConsentRevoked',
        Target: clientAppTarget(revoked.ClientId),
        OldValue: consentValue(revoked),
      })
      return new HttpResponse(null, { status: 204 })
    }),
  ),

  http.post(
    `${api}/access/write-consents/lookup`,
    withDb(async (db, { request }) => {
      const body = await readBody(request)
      if (body === undefined || !isText(body?.Code)) {
        return errorResponse(400, 'The request body is not a code.')
      }
      if (body === null) {
        return missingCode()
      }
      const waiting = findConsentRequest(db, body.Code as string | null | undefined)
      return waiting
        ? HttpResponse.json(waitingRequest(waiting), { headers: { 'Cache-Control': 'no-store' } })
        : noRequest()
    }),
  ),

  http.post(
    `${api}/access/write-consents/approve`,
    withDb(async (db, { request }) => {
      const body = await readBody(request)
      if (body === undefined || !isText(body?.Code) || !isInteger(body?.ExpiresInHours)) {
        return errorResponse(400, 'The request body is not an approval of a write consent.')
      }
      if (body === null) {
        return missingCode()
      }
      const hours = (body.ExpiresInHours as number | null | undefined) ?? defaultHours
      if (hours < 1 || hours > maxHours) {
        return errorResponse(400, `ExpiresInHours must be 1 to ${maxHours}.`)
      }
      const waiting = findConsentRequest(db, body.Code as string | null | undefined)
      if (!waiting) {
        return noRequest()
      }
      const key = `${waiting.Organization}.${waiting.Project}`
      // The role as the project keeps it: the account of a member has none on a deleted project, which answers its 404.
      if (!hasRole(pointRole(db, key), 'Contributor')) {
        return errorResponse(403, `No Contributor access to '${key}'.`, 'AccessDenied')
      }
      const deleted = deletedAncestorOrSelf(db, waiting.Organization, waiting.Project)
      if (deleted) {
        return deletedTargetResponse(deleted)
      }
      const stale = requireRecentSignIn()
      if (stale) {
        return stale
      }

      const { given, earlier } = giveConsent(db, waiting, hours)
      recordAccessAudit(db, key, {
        Action: 'WriteConsentGiven',
        Target: clientAppTarget(given.ClientId),
        OldValue: earlier && consentValue(earlier),
        NewValue: consentValue(given),
      })
      return HttpResponse.json(given)
    }),
  ),
]
