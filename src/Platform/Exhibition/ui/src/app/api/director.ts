import { getAppConfig } from '@/boot/app-config'
import { useSessionStore } from '@/stores/session'
import {
  directorRootSchema,
  runSchema,
  scenariosAnswerSchema,
  stageSchema,
  type DirectorRoot,
  type RunView,
  type ScenariosAnswer,
  type StageView,
} from './director-schemas'
import { isBackendError } from './errors'
import { backendRequest, type BackendRequest } from './http'

/** The name of the Director in a BackendError and in a sentence. */
export const directorBackend = 'director'
const directorLabel = 'The Director'

/**
 * The client of the Director (spec 4.3 and 4.4). The three GET routes take no credential. The two POST routes carry
 * the access token of the signed-in visitor, and nothing else ever does: the Director validates it and never sends
 * it on. A failure is a BackendError.
 */
export interface DirectorClient {
  /** GET /: wakes a sleeping Director. */
  root(options?: { timeoutMs?: number }): Promise<DirectorRoot>
  /** GET /api/scenarios: the catalog. It names the view of the stage, which the session takes for its links. */
  getScenarios(): Promise<ScenariosAnswer>
  /** GET /api/stage. */
  getStage(): Promise<StageView>
  /**
   * POST /api/runs: answers the run in `Applying`. 409 `StageBusy` carries the stage in `error.stage`; every 429 has
   * `retryAfterSeconds`; a 401 ends the session with a notice; a 503 leaves it alone.
   */
  startRun(scenarioId: string): Promise<RunView>
  /** POST /api/runs/{id}/restore: puts the visitor's own run back before its hold ends. */
  restoreRun(runId: string): Promise<RunView>
}

export function directorClient(): DirectorClient {
  const call = <T>(request: Pick<BackendRequest<T>, 'path' | 'schema' | 'method' | 'body' | 'timeoutMs' | 'headers'>) =>
    backendRequest({
      backend: directorBackend,
      label: directorLabel,
      baseUrl: getAppConfig().directorUrl,
      stageSchema: stageSchema,
      ...request,
    })

  /**
   * A POST as the signed-in visitor. A 401 is tried once more with a fresh token, as the SDK does for the 2S API; a
   * second one ends the session: the visitor is signed out with a notice, and nothing redirects.
   */
  async function asVisitor(path: string, body?: unknown): Promise<RunView> {
    const session = useSessionStore()

    const send = async (forceRefresh: boolean) => {
      const token = await session.getAccessToken({ forceRefresh })
      return await call({
        path,
        method: 'POST',
        schema: runSchema,
        body,
        headers: token ? { Authorization: `Bearer ${token}` } : undefined,
      })
    }

    try {
      return await send(false)
    } catch (error) {
      if (!isBackendError(error) || error.status !== 401) {
        throw error
      }
    }

    try {
      return await send(true)
    } catch (error) {
      if (isBackendError(error) && error.status === 401) {
        session.expire()
      }
      throw error
    }
  }

  return {
    root: (options) => call({ path: '/', schema: directorRootSchema, timeoutMs: options?.timeoutMs }),
    getScenarios: async () => {
      const answer = await call({ path: '/api/scenarios', schema: scenariosAnswerSchema })
      useSessionStore().setStageView(answer.stage.view)
      return answer
    },
    getStage: () => call({ path: '/api/stage', schema: stageSchema }),
    startRun: (scenarioId) => asVisitor('/api/runs', { scenario: scenarioId }),
    restoreRun: (runId) => asVisitor(`/api/runs/${encodeURIComponent(runId)}/restore`),
  }
}
