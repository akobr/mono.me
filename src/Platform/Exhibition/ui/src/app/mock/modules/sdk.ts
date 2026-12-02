import { http, HttpResponse, type HttpResponseResolver } from 'msw'
import type { Account, AuthConfiguration } from '@42for.net/2splatform.sdk'
import { defineMockModule } from '../registry'
import { loadMockSession, mockExhibition, mockExhibitionKey, mockVisitor, updateMockSession } from '../state'

declare global {
  interface ExhibitionMock {
    /** The next join answers this status (409 or 500 of the API) instead of joining; the one after it works again. */
    failNextJoin: (status?: number) => void
    /**
     * Takes the platform down (false: up again): every call of the mock 2S API answers 503. The app keeps the
     * discovery for five minutes (sessionStorage), so the sign-in of a tab that has it stays available.
     */
    platformDown: (down?: boolean) => void
  }
}

// The calls of the 2S API that the exhibition makes: the anonymous discovery, and the three calls of a signed-in
// person. They answer as the API does: 401 without a body to a caller without a token, and 404 without a body for an
// exhibition that is closed.

const api = '*/api/v1'

const unauthorized = () => new HttpResponse(null, { status: 401 })
const notFound = () => new HttpResponse(null, { status: 404 })
const unavailable = () =>
  HttpResponse.json({ Message: 'The platform is not available.', ErrorCode: 'ServiceUnavailable' }, { status: 503 })

/** A handler of the mock 2S API, which answers 503 while the platform is down. */
const whenUp =
  (answer: (request: Request) => Response): HttpResponseResolver =>
  ({ request }) =>
    loadMockSession().down ? unavailable() : answer(request)

/** The user-only calls take the bearer token of a signed-in visitor. */
const isUser = (request: Request) => loadMockSession().signedIn && request.headers.has('Authorization')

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

    // The join creates the account when it is missing and keeps a higher role, as the API does.
    http.post(
      `${api}/access/exhibition/join`,
      whenUp((request) => {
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

        const { account } = updateMockSession((session) => {
          session.account ??= { Id: mockVisitor.id, UserName: mockVisitor.email, Name: mockVisitor.name, AccessMap: {} }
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
  },
})
