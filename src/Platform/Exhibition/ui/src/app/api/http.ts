import { z } from 'zod'
import { BackendError, clientErrorCodes, type BackendErrorExtras } from './errors'

/** The longest a read of an application or of the Director may take. A first read may wake the platform. */
export const backendReadTimeoutMs = 30_000

/** The longest an action or a start may take. */
export const backendWriteTimeoutMs = 30_000

/**
 * The problem document of the exhibition's backends (`application/problem+json`): the five members of every problem,
 * and the ones of a case. `stage` is checked by the caller that knows its schema.
 */
export const problemSchema = z.object({
  type: z.string().optional(),
  title: z.string().optional(),
  status: z.number().optional(),
  code: z.string(),
  detail: z.string(),
  retryAfterSeconds: z.number().optional(),
  tenantStatus: z.string().optional(),
  stage: z.unknown().optional(),
})

export type Problem = z.infer<typeof problemSchema>

export interface BackendRequest<T> {
  /** `director`, or the name of an application: who failed, in a BackendError. */
  backend: string
  /** The name of the backend in a sentence: "The Director", "BoomDesk and LairForce CRM". */
  label: string
  /** The address of the backend without a trailing slash. */
  baseUrl: string
  /** The path below it, with its slash. */
  path: string
  method?: 'GET' | 'POST'
  /** Every answer goes through a schema: nothing of a backend reaches a page unchecked. */
  schema: z.ZodType<T>
  headers?: Record<string, string>
  /** The body of a POST, written as JSON. */
  body?: unknown
  timeoutMs?: number
  /** The schema of `stage` in a problem (the Director's 409 StageBusy); without it the member is dropped. */
  stageSchema?: z.ZodType<unknown>
}

/** Where a value did not fit its schema: the path of the first issue and what was wrong there. */
export function firstIssue(error: z.ZodError): string {
  const issue = error.issues[0]
  if (!issue) {
    return 'unknown'
  }

  const path = issue.path.map(String).join('.')
  return path ? `${path}: ${issue.message}` : issue.message
}

/** Retry-After in seconds; the backends write whole seconds. */
function retryAfterOf(response: Response): number | undefined {
  const seconds = Number(response.headers.get('Retry-After'))
  return Number.isFinite(seconds) && seconds > 0 ? seconds : undefined
}

async function readJson(response: Response): Promise<unknown> {
  try {
    return await response.json()
  } catch {
    return undefined
  }
}

/** The error of an answer that is no success: the backend's problem when it sent one, a fixed text otherwise. */
function failureOf<T>(request: BackendRequest<T>, response: Response, body: unknown): BackendError {
  const problem = problemSchema.safeParse(body)
  const retryAfterSeconds = retryAfterOf(response)

  if (!problem.success) {
    return new BackendError(
      request.backend,
      response.status,
      clientErrorCodes.failed,
      `${request.label} answered ${response.status}.`,
      { retryAfterSeconds },
    )
  }

  const extras: BackendErrorExtras = {
    retryAfterSeconds: problem.data.retryAfterSeconds ?? retryAfterSeconds,
    tenantStatus: problem.data.tenantStatus,
  }

  if (problem.data.stage !== undefined && request.stageSchema) {
    const stage = request.stageSchema.safeParse(problem.data.stage)
    extras.stage = stage.success ? stage.data : undefined
  }

  return new BackendError(request.backend, response.status, problem.data.code, problem.data.detail, extras)
}

/**
 * One call of a backend of the exhibition. It always ends: with the answer checked against its schema, or with a
 * BackendError. A network failure is `Unreachable`, a call over its time `Timeout`, an answer of another shape
 * `InvalidAnswer`; a problem document keeps its own code and detail.
 */
export async function backendRequest<T>(request: BackendRequest<T>): Promise<T> {
  const method = request.method ?? 'GET'
  const timeoutMs = request.timeoutMs ?? (method === 'GET' ? backendReadTimeoutMs : backendWriteTimeoutMs)
  const abort = new AbortController()
  let timedOut = false
  const timer = setTimeout(() => {
    timedOut = true
    abort.abort()
  }, timeoutMs)

  try {
    let response: Response
    let body: unknown

    try {
      response = await fetch(`${request.baseUrl}${request.path}`, {
        method,
        headers: {
          Accept: 'application/json',
          ...(request.body === undefined ? {} : { 'Content-Type': 'application/json' }),
          ...request.headers,
        },
        body: request.body === undefined ? undefined : JSON.stringify(request.body),
        signal: abort.signal,
        // A poll must reach the service: the answers move with every read.
        cache: 'no-store',
      })
      body = await readJson(response)
    } catch {
      throw timedOut
        ? new BackendError(request.backend, 0, clientErrorCodes.timeout, `${request.label} did not answer in time.`)
        : new BackendError(request.backend, 0, clientErrorCodes.unreachable, `${request.label} cannot be reached.`)
    }

    if (!response.ok) {
      throw failureOf(request, response, body)
    }

    const parsed = request.schema.safeParse(body)
    if (!parsed.success) {
      throw new BackendError(
        request.backend,
        response.status,
        clientErrorCodes.invalidAnswer,
        `${request.label} answered something this page does not understand (${firstIssue(parsed.error)}).`,
      )
    }

    return parsed.data
  } finally {
    clearTimeout(timer)
  }
}
