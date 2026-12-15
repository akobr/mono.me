import { http, HttpResponse, type HttpResponseResolver } from 'msw'
import type {
  Account,
  AgreementAcceptance,
  AgreementAcceptanceRequest,
  AuthConfiguration,
  CurrentAgreements,
} from '@42for.net/2splatform.sdk'
import { defineMockModule } from '../registry'
import {
  loadMockSession,
  mockAgreements,
  mockAgreementsVersion,
  mockExhibition,
  mockExhibitionKey,
  mockVisitor,
  updateMockSession,
  type MockSession,
} from '../state'

declare global {
  interface ExhibitionMock {
    /** The next join answers this status (409 or 500 of the API) instead of joining; the one after it works again. */
    failNextJoin: (status?: number) => void
    /**
     * Takes the platform down (false: up again): every call of the mock 2S API answers 503. The app keeps the
     * discovery for five minutes (sessionStorage), so the sign-in of a tab that has it stays available.
     */
    platformDown: (down?: boolean) => void
    /**
     * Changes the current version of both agreements, as a deployment that publishes new ones: a join that names the
     * versions of an open page then answers 409 AgreementVersionsOutdated. `null`: the mock asks for no agreements.
     */
    changeAgreements: (version?: string | null) => void
  }
}

// The calls of the 2S API that the exhibition makes: the anonymous discovery, and the four calls of a signed-in
// person. They answer as the API does: 401 without a body to a caller without a token, 404 without a body for an
// exhibition that is closed and for a deployment without agreements, and the two refusals of a join that would create
// an account with the API's codes and messages.

const api = '*/api/v1'

const unauthorized = () => new HttpResponse(null, { status: 401 })
const notFound = () => new HttpResponse(null, { status: 404 })
const unavailable = () =>
  HttpResponse.json({ Message: 'The platform is not available.', ErrorCode: 'ServiceUnavailable' }, { status: 503 })

/** A handler of the mock 2S API, which answers 503 while the platform is down. */
const whenUp =
  (answer: (request: Request) => Response | Promise<Response>): HttpResponseResolver =>
  ({ request }) =>
    loadMockSession().down ? unavailable() : answer(request)

/** The user-only calls take the bearer token of a signed-in visitor. */
const isUser = (request: Request) => loadMockSession().signedIn && request.headers.has('Authorization')

/** The current version of both agreements; null: the mock asks for none. */
const agreementsVersionOf = (session: MockSession): string | null =>
  session.agreementsVersion === undefined ? mockAgreementsVersion : session.agreementsVersion

/** What a join sent: the acceptance of the agreements, or nothing (the API takes a join without a body). */
async function acceptanceOf(request: Request): Promise<AgreementAcceptanceRequest> {
  try {
    const body: unknown = await request.json()
    return body !== null && typeof body === 'object' ? body : {}
  } catch {
    return {}
  }
}

const refusal = (status: number, code: string, message: string) =>
  HttpResponse.json({ Message: message, ErrorCode: code }, { status })

/**
 * The check of a join that creates the account, as the API's AgreementSignUpCheck: the capacity and the age first
 * (400 SignUpIncomplete), then the current versions of that capacity (409 AgreementVersionsOutdated): both for a
 * business, the CLA for a private person. Answers the acceptance that the account records, or the refusal.
 */
function signUpOf(sent: AgreementAcceptanceRequest, version: string): AgreementAcceptance | Response {
  const signedUpAs = sent.SignedUpAs === 'Business' || sent.SignedUpAs === 'Consumer' ? sent.SignedUpAs : undefined
  if (!signedUpAs || sent.AgeConfirmed !== true) {
    return refusal(
      400,
      'SignUpIncomplete',
      'Say whether the account signs up as a business or as a private person (SignedUpAs: Business or Consumer), and confirm that the person is at least 18 (AgeConfirmed: true).',
    )
  }

  const business = signedUpAs === 'Business'
  if (sent.CustomerLicenseVersion !== version || (business && sent.DataProcessingVersion !== version)) {
    return refusal(
      409,
      'AgreementVersionsOutdated',
      business
        ? `The agreements changed, or the request did not name them. The current ones are the Customer License Agreement ${version} and the Data Processing Agreement ${version}: review them (GET v1/access/agreements) and send their versions.`
        : `The agreements changed, or the request did not name them. The current one for a private person is the Customer License Agreement ${version}: review it (GET v1/access/agreements) and send its version.`,
    )
  }

  return {
    CustomerLicenseVersion: version,
    ...(business ? { DataProcessingVersion: version } : {}),
    AcceptedAt: new Date().toISOString(),
    Path: 'Exhibition',
    SignedUpAs: signedUpAs,
    AgeConfirmed: true,
  }
}

export default defineMockModule({
  handlers: [
    http.get(
      `${api}/auth/configuration`,
      whenUp(() =>
        HttpResponse.json<AuthConfiguration>({
          Provider: 'AuthKit',
          ClientId: 'client_mock',
          StepUp: { Enabled: false, MaxAge: 600 },
        }),
      ),
    ),

    http.get(
      `${api}/access/account`,
      whenUp((request) => {
        if (!isUser(request)) {
          return unauthorized()
        }

        const { account } = loadMockSession()
        return account
          ? HttpResponse.json<Account>(account)
          : HttpResponse.json({ Message: 'The account does not exist.', ErrorCode: 'AccountNotFound' }, { status: 404 })
      }),
    ),

    http.get(
      `${api}/access/exhibition`,
      whenUp((request) => {
        if (!isUser(request)) {
          return unauthorized()
        }

        return loadMockSession().offered ? HttpResponse.json(mockExhibition) : notFound()
      }),
    ),

    // The agreements of the deployment, also before the account exists; 404 without a body when it asks for none.
    http.get(
      `${api}/access/agreements`,
      whenUp((request) => {
        if (!isUser(request)) {
          return unauthorized()
        }

        const version = agreementsVersionOf(loadMockSession())
        return version === null ? notFound() : HttpResponse.json<CurrentAgreements>(mockAgreements(version))
      }),
    ),

    // The join creates the account when it is missing and keeps a higher role, as the API does. Only a join that
    // creates the account reads the acceptance; for an account that exists it records nothing.
    http.post(
      `${api}/access/exhibition/join`,
      whenUp(async (request) => {
        if (!isUser(request)) {
          return unauthorized()
        }

        const before = loadMockSession()
        if (!before.offered) {
          return notFound()
        }

        if (before.joinFailure !== undefined) {
          const status = before.joinFailure
          updateMockSession((session) => {
            delete session.joinFailure
          })
          return HttpResponse.json(
            status === 409
              ? { Message: 'The members of the exhibition changed too many times at once.', ErrorCode: 'Conflict' }
              : { Message: 'The exhibition has no room for another member.', ErrorCode: 'InternalError' },
            { status },
          )
        }

        const version = agreementsVersionOf(before)
        const acceptance =
          before.account || version === null ? undefined : signUpOf(await acceptanceOf(request), version)
        if (acceptance instanceof Response) {
          return acceptance
        }

        const { account } = updateMockSession((session) => {
          session.account ??= {
            Id: mockVisitor.id,
            UserName: mockVisitor.email,
            Name: mockVisitor.name,
            AccessMap: {},
            ...(acceptance ? { SignedUpAs: acceptance.SignedUpAs, Agreements: [acceptance] } : {}),
          }
          session.account.AccessMap = { [mockExhibitionKey]: 'Reader', ...session.account.AccessMap }
        })
        return HttpResponse.json<Account>(account!)
      }),
    ),
  ],
  methods: {
    failNextJoin: (status = 500) => {
      updateMockSession((session) => {
        session.joinFailure = status
      })
    },
    platformDown: (down = true) => {
      updateMockSession((session) => {
        session.down = down
      })
    },
    changeAgreements: (version = '0.2') => {
      updateMockSession((session) => {
        session.agreementsVersion = version
      })
    },
  },
})
