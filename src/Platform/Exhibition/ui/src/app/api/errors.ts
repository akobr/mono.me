/**
 * The one error of the exhibition's own backends: the four applications and the Director. Every failure of a call
 * becomes one, so a page reads the same four members whatever went wrong.
 */

/** The codes the SPA makes itself, for a call that got no answer it can use. Every other code is the backend's. */
export const clientErrorCodes = {
  /** No answer at all: the network failed, or the service is not there. */
  unreachable: 'Unreachable',
  /** No answer in time. */
  timeout: 'Timeout',
  /** An answer that is not the JSON this page was built against. Nothing of it is shown. */
  invalidAnswer: 'InvalidAnswer',
  /** A failure without a problem document, such as the 502 of an ingress. */
  failed: 'Failed',
} as const

/** What a problem may carry beside its text. */
export interface BackendErrorExtras {
  /** How long to wait before the next try: every 429 has it. */
  retryAfterSeconds?: number
  /** Of a 409 TenantInactive: Disabled, Scheduled or Expired. */
  tenantStatus?: string
  /** Of a 409 StageBusy of the Director: the whole stage, already checked against its schema. */
  stage?: unknown
}

export class BackendError extends Error {
  override readonly name = 'BackendError'
  /** Which backend failed: `director`, or the name of an application. */
  readonly backend: string
  /** The HTTP status, or 0 when no answer came. */
  readonly status: number
  /** The code of the problem (`TenantInactive`, `StageBusy`, `RateLimited`, ...), or one of `clientErrorCodes`. */
  readonly code: string
  /** The sentence for the visitor: the problem's detail, or a fixed text of the SPA. Never a raw body. */
  readonly detail: string
  readonly retryAfterSeconds?: number
  readonly tenantStatus?: string
  readonly stage?: unknown

  constructor(backend: string, status: number, code: string, detail: string, extras: BackendErrorExtras = {}) {
    super(detail)
    this.backend = backend
    this.status = status
    this.code = code
    this.detail = detail
    this.retryAfterSeconds = extras.retryAfterSeconds
    this.tenantStatus = extras.tenantStatus
    this.stage = extras.stage
  }

  /** True when no answer came: the network, or the time limit. */
  get unanswered(): boolean {
    return this.status === 0
  }
}

export const isBackendError = (error: unknown): error is BackendError => error instanceof BackendError

/** Any thrown value as a BackendError, so a catch block has one shape to read. */
export function asBackendError(error: unknown, backend = 'exhibition'): BackendError {
  return isBackendError(error)
    ? error
    : new BackendError(backend, 0, clientErrorCodes.failed, error instanceof Error ? error.message : String(error))
}
