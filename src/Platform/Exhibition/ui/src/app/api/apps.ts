import { getAppConfig } from '@/boot/app-config'
import { appSessionHeader, appSessionId } from '@/utils/app-session'
import { appCards, type AppName } from '@/utils/apps'
import {
  actionAnswerSchema,
  appAnswerSchema,
  appRootSchema,
  configurationAnswerSchema,
  tenantsAnswerSchema,
  type ActionAnswer,
  type AppAnswer,
  type AppRoot,
  type ConfigurationAnswer,
  type TenantsAnswer,
} from './app-schemas'
import { backendRequest, type BackendRequest } from './http'

/**
 * The client of one application backend (spec 3.1). An application takes no token: it serves the demo data of a
 * public repository. Every call carries the tab's session, under which the application keeps what the visitor did.
 * A failure is a BackendError.
 */
export interface AppClient {
  readonly app: AppName
  /** GET /: answered without a read of the platform. The wake-up call of a sleeping application. */
  root(options?: { timeoutMs?: number }): Promise<AppRoot>
  /** GET /api/app: the Solution, the stage, the two read speeds and the application's fixed choices. */
  getApp(): Promise<AppAnswer>
  /** GET /api/tenants: every tenant with its settings and the visitor's state. */
  getTenants(): Promise<TenantsAnswer>
  /** GET /api/tenants/{key}/configuration: the resolved document as the application read it. */
  getConfiguration(key: string): Promise<ConfigurationAnswer>
  /**
   * POST /api/tenants/{key}/{action}. Done and Refused are both answers; an inactive tenant (409), a wrong input
   * (400) and a limit (429) are BackendErrors.
   */
  postAction(key: string, action: string, body?: unknown): Promise<ActionAnswer>
}

export function appClient(app: AppName): AppClient {
  const call = <T>(request: Pick<BackendRequest<T>, 'path' | 'schema' | 'method' | 'body' | 'timeoutMs'>) =>
    backendRequest({
      backend: app,
      label: appCards[app].title,
      // Read at the call: a test, and the mock, may set the configuration after the client was made.
      baseUrl: getAppConfig().apps[app],
      headers: { [appSessionHeader]: appSessionId() },
      ...request,
    })

  const tenant = (key: string) => `/api/tenants/${encodeURIComponent(key)}`

  return {
    app,
    root: (options) => call({ path: '/', schema: appRootSchema, timeoutMs: options?.timeoutMs }),
    getApp: () => call({ path: '/api/app', schema: appAnswerSchema }),
    getTenants: () => call({ path: '/api/tenants', schema: tenantsAnswerSchema }),
    getConfiguration: (key) => call({ path: `${tenant(key)}/configuration`, schema: configurationAnswerSchema }),
    postAction: (key, action, body) =>
      call({
        path: `${tenant(key)}/${encodeURIComponent(action)}`,
        method: 'POST',
        schema: actionAnswerSchema,
        body,
      }),
  }
}
