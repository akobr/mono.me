import { delay, http, HttpResponse, type HttpResponseResolver } from 'msw'
import type { AppName } from '@/utils/apps'
import {
  appHooks,
  forgetMockAppSessions,
  isMockApp,
  mockActionAt,
  mockAppAt,
  mockConfigurationAt,
  mockProblems,
  mockTenantsAt,
  resetMockApps,
  sessionOf,
  setAppHooks,
  type MockAnswer,
} from '../apps'
import { defineMockModule } from '../registry'

declare global {
  interface ExhibitionMock {
    /** The next GET / of the application answers this many seconds late, once: an application that wakes up. */
    appAsleep: (app: AppName, seconds?: number) => void
    /** Takes an application's platform away (false: back): every route below /api answers 503. */
    appDown: (app: AppName, down?: boolean) => void
    /** The next GET /api/tenants of the application answers 429 with this many seconds to wait, once. */
    appLimited: (app: AppName, seconds?: number) => void
    /** The applications forget every visitor, as after twenty quiet minutes or a restart. */
    forgetAppSessions: () => void
  }
}

// The routes of the four applications (spec 3.1), below the addresses of .env.e2e: /mock/cad, /mock/crm, /mock/hr
// and /mock/social. One pattern for all of them; the path is routed here, so a tenant key keeps its dots.
const route = /\/mock\/(cad|crm|hr|social)(\/.*)?$/

const send = (answer: MockAnswer) =>
  HttpResponse.json(answer.body as object, { status: answer.status, headers: answer.headers })

async function readBody(request: Request): Promise<{ ok: true; body: unknown } | { ok: false }> {
  const text = await request.text()
  if (text.trim() === '') {
    return { ok: true, body: undefined }
  }
  try {
    return { ok: true, body: JSON.parse(text) as unknown }
  } catch {
    return { ok: false }
  }
}

const handle: HttpResponseResolver = async ({ request }) => {
  const url = new URL(request.url)
  const [, name, rest = '/'] = route.exec(url.pathname) ?? []
  if (!isMockApp(name)) {
    return send(mockProblems.notFound())
  }

  const app = name
  const now = Date.now()
  const hooks = appHooks(app)
  const segments = rest.split('/').filter(Boolean).map(decodeURIComponent)
  const session = sessionOf(request)

  // GET /: the wake-up call, answered without the platform.
  if (request.method === 'GET' && segments.length === 0) {
    if (hooks.asleepMs !== undefined) {
      setAppHooks(app, (next) => {
        delete next.asleepMs
      })
      await delay(hooks.asleepMs)
    }
    return HttpResponse.json({ app, solution: `rst.${app}`, version: '0.0.0-mock' })
  }

  if (segments[0] !== 'api') {
    return send(mockProblems.notFound())
  }
  if (hooks.down) {
    return send(mockProblems.platformUnavailable())
  }
  // A session that is no GUID is refused on a read too.
  if (session === null) {
    return send(mockProblems.session())
  }

  if (request.method === 'GET') {
    if (segments.length === 2 && segments[1] === 'app') {
      return HttpResponse.json(mockAppAt(app, now))
    }

    if (segments.length === 2 && segments[1] === 'tenants') {
      if (hooks.limitSeconds !== undefined) {
        setAppHooks(app, (next) => {
          delete next.limitSeconds
        })
        return send(mockProblems.rateLimited(hooks.limitSeconds))
      }
      return HttpResponse.json(mockTenantsAt(app, session, now))
    }

    if (segments.length === 4 && segments[1] === 'tenants' && segments[3] === 'configuration') {
      const configuration = mockConfigurationAt(app, segments[2]!, now)
      return configuration ? HttpResponse.json(configuration) : send(mockProblems.tenantNotFound())
    }

    return send(mockProblems.notFound())
  }

  if (segments.length === 4 && segments[1] === 'tenants') {
    const body = await readBody(request)
    return send(body.ok ? mockActionAt(app, segments[2]!, segments[3]!, session, body.body, now) : mockProblems.body())
  }

  return send(mockProblems.notFound())
}

export default defineMockModule({
  handlers: [http.get(route, handle), http.post(route, handle)],
  methods: {
    appAsleep: (app, seconds = 5) => {
      setAppHooks(app, (hooks) => {
        hooks.asleepMs = seconds * 1000
      })
    },
    appDown: (app, down = true) => {
      setAppHooks(app, (hooks) => {
        hooks.down = down
      })
    },
    appLimited: (app, seconds = 5) => {
      setAppHooks(app, (hooks) => {
        hooks.limitSeconds = seconds
      })
    },
    forgetAppSessions: forgetMockAppSessions,
  },
  reset: resetMockApps,
})
