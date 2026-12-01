import { http, HttpResponse, type HttpHandler } from 'msw'
import { checkAcceptance, invalidAcceptanceMessage, readAcceptanceRequest, recordAcceptance } from './agreements'
import { errorResponse, withDb } from './handlers'

// The agreements of the mock API (424-279): what the deployment asks for, and the acceptance of an account that exists
// (the admin UI's one-time question, and the switch of a private person to business, 424-357), in the order of the
// API's checks.

const api = '*/api/v1'

export const agreementHandlers: HttpHandler[] = [
  // A deployment that asks for none answers 404 without a body, as the API does.
  http.get(
    `${api}/access/agreements`,
    withDb((db) => (db.agreements ? HttpResponse.json(db.agreements) : new HttpResponse(null, { status: 404 }))),
  ),

  // Only the current versions of the capacity are recorded, once: the same versions in the same capacity again change
  // nothing.
  http.post(
    `${api}/access/account/agreements`,
    withDb(async (db, { request }) => {
      const current = db.agreements
      if (!current) {
        return errorResponse(404, 'This deployment asks for no agreements.', 'NotFound')
      }
      const body = await readAcceptanceRequest(request)
      if (body === undefined) {
        return errorResponse(400, invalidAcceptanceMessage)
      }
      if (body === null) {
        return errorResponse(400, 'The acceptance of the agreements is missing.')
      }
      // The capacity comes from the account, so it is read before the checks.
      if (!db.account) {
        return errorResponse(404, `The account '${db.user.id}' doesn't exist.`, 'NotFound')
      }
      const checked = checkAcceptance(current, db.account, body)
      if ('refusal' in checked) {
        return errorResponse(checked.refusal.status, checked.refusal.message, checked.refusal.code)
      }
      recordAcceptance(db.account, checked.acceptance)
      return HttpResponse.json(db.account)
    }),
  ),
]
