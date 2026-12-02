import { http, HttpResponse, type HttpResponseResolver } from 'msw'
import { mockProblem, type MockAnswer } from '../apps'
import { defineMockModule } from '../registry'
import {
  failNextMockRun,
  failNextMockStart,
  mockCatalog,
  mockStageAt,
  resetMockStage,
  restoreMockRun,
  setMockHold,
  setMockPreparing,
  startMockRun,
  type MockStartFailure,
} from '../stage'
import { loadMockSession } from '../state'

declare global {
  interface ExhibitionMock {
    /**
     * Another visitor starts a scenario: the stage is busy with a run that is not this tab's. False when the stage
     * is not free, or the catalog has no such scenario.
     */
    startRunAsOther: (scenario: string) => boolean
    /**
     * The hold of the runs that start from now on, in seconds, so a test need not wait a minute. Without a value
     * each scenario holds its own time again.
     */
    setHold: (seconds?: number) => void
    /** The next start answers this problem instead of starting, once. */
    failNextStart: (code: 'TooSoon' | 'PlatformUnavailable' | 'ScenarioUnavailable') => void
    /** The next run fails: the platform turns its first write down, the run is Failed and everything is put back. */
    failNextRun: () => void
    /** The stage is still being set (false: it is ready): its state is Preparing, and a start answers 409 StageBusy. */
    stagePreparing: (preparing?: boolean) => void
  }
}

// The routes of the Director (spec 4.3), below /mock/director of .env.e2e. The catalog is the fixture
// scenarios.json; the stage is worked out from the clock (../stage.ts).
const route = /\/mock\/director(\/.*)?$/

const send = (answer: MockAnswer) =>
  HttpResponse.json(answer.body as object, { status: answer.status, headers: answer.headers })

/** The problems of the Director, in its own words. */
const problems = {
  unauthorized: () => mockProblem(401, 'Unauthorized', 'Sign in first. The stage door has a list.'),
  invalidInput: () => mockProblem(400, 'InvalidInput', 'Name a scenario: { "scenario": "kaboom" }.'),
  notFound: () => mockProblem(404, 'NotFound', 'Nothing lives at this address.'),
  notYours: () => mockProblem(403, 'NotYours', `That run is somebody else's. Only they can put it back early.`),
  runNotApplied: () =>
    mockProblem(409, 'RunNotApplied', 'That run is not waiting on stage, so there is nothing to put back.'),
  start: (code: MockStartFailure, now: number): MockAnswer => {
    switch (code) {
      case 'ScenarioNotFound':
        return mockProblem(404, code, 'The catalog is short, and that scenario is not in it.')
      case 'StageBusy': {
        // The stage travels with the refusal, so the page shows what plays instead.
        const stage = mockStageAt(now)
        const detail =
          stage.state === 'Preparing'
            ? 'The stage is still being set. Give it a moment.'
            : 'Another scenario is on stage. One anvil at a time.'
        return mockProblem(409, code, detail, { stage })
      }
      case 'ScenarioUnavailable':
        return mockProblem(
          409,
          code,
          'The platform turned a write of this scenario down. It rests until the Director starts again.',
        )
      case 'PlatformUnavailable':
        return mockProblem(503, code, 'The Director has no key to the platform, so nothing can be played.')
      case 'TooSoon':
        return mockProblem(429, code, 'The stage needs a breath between two runs.', { retryAfterSeconds: 20 })
    }
  },
}

/** The two POST routes take the token of a signed-in visitor; the mock knows only whether there is one. */
const isVisitor = (request: Request) => loadMockSession().signedIn && request.headers.has('Authorization')

const handle: HttpResponseResolver = async ({ request }) => {
  const [, rest = '/'] = route.exec(new URL(request.url).pathname) ?? []
  const segments = rest.split('/').filter(Boolean).map(decodeURIComponent)
  const path = segments.join('/')
  const now = Date.now()

  if (request.method === 'GET') {
    if (segments.length === 0) {
      return HttpResponse.json({ app: 'director', version: '0.0.0-mock' })
    }
    if (path === 'api/scenarios') {
      return HttpResponse.json({ ...mockCatalog(), now: new Date(now).toISOString() })
    }
    if (path === 'api/stage') {
      return HttpResponse.json(mockStageAt(now))
    }
    return send(problems.notFound())
  }

  // POST /api/runs
  if (path === 'api/runs') {
    if (!isVisitor(request)) {
      return send(problems.unauthorized())
    }

    let scenario: unknown
    try {
      scenario = ((await request.json()) as { scenario?: unknown } | null)?.scenario
    } catch {
      scenario = undefined
    }
    if (typeof scenario !== 'string' || scenario === '') {
      return send(problems.invalidInput())
    }

    const started = startMockRun(scenario, 'me', now)
    return started.ok ? HttpResponse.json(started.run, { status: 201 }) : send(problems.start(started.code, now))
  }

  // POST /api/runs/{id}/restore
  if (segments.length === 4 && segments[0] === 'api' && segments[1] === 'runs' && segments[3] === 'restore') {
    if (!isVisitor(request)) {
      return send(problems.unauthorized())
    }

    const restored = restoreMockRun(segments[2]!, 'me', now)
    if (restored.ok) {
      return HttpResponse.json(restored.run, { status: 202 })
    }
    return send(restored.code === 'NotYours' ? problems.notYours() : problems.runNotApplied())
  }

  return send(problems.notFound())
}

export default defineMockModule({
  handlers: [http.get(route, handle), http.post(route, handle)],
  methods: {
    startRunAsOther: (scenario) => startMockRun(scenario, 'other', Date.now()).ok,
    setHold: (seconds) => setMockHold(seconds),
    failNextStart: (code) => failNextMockStart(code),
    failNextRun: () => failNextMockRun(),
    stagePreparing: (preparing = true) => setMockPreparing(preparing),
  },
  reset: resetMockStage,
})
