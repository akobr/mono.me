import { http, HttpResponse, type HttpHandler } from 'msw'
import { agreementVersionsOutdatedCode } from '@42for.net/2splatform.sdk'
import { acceptanceOf, invalidVersionsMessage, isCurrent, outdatedMessage, readAgreementVersions } from './agreements'
import { errorResponse, withDb } from './handlers'

// The agreements of the mock API (424-279): what the deployment asks for, and the acceptance of an account that exists
// (the admin UI's one-time question), in the order of the API's checks.

const api = '*/api/v1'

export const agreementHandlers: HttpHandler[] = [
  // A deployment that asks for none answers 404 without a body, as the API does.
  http.get(
    `${api}/access/agreements`,
    withDb((db) => (db.agreements ? HttpResponse.json(db.agreements) : new HttpResponse(null, { status: 404 }))),
  ),

  // Only the current versions are recorded, once: the same versions again change nothing.
  http.post(
    `${api}/access/account/agreements`,
    withDb(async (db, { request }) => {
      const current = db.agreements
      if (!current) {
        return errorResponse(404, 'This deployment asks for no agreements.', 'NotFound')
      }
      const versions = await readAgreementVersions(request)
      if (versions === undefined) {
        return errorResponse(400, invalidVersionsMessage)
      }
      if (versions === null) {
        return errorResponse(400, 'The versions of the agreements are missing.')
      }
      if (!isCurrent(current, versions)) {
        return errorResponse(409, outdatedMessage(current), agreementVersionsOutdatedCode)
      }
      if (!db.account) {
        return errorResponse(404, 'The account does not exist.', 'NotFound')
      }
      const record = db.account.Agreements ?? []
      if (!record.some((entry) => isCurrent(current, entry))) {
        db.account.Agreements = [...record, acceptanceOf(current, 'SignIn')]
      }
      return HttpResponse.json(db.account)
    }),
  ),
]
