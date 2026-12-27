// Errors of the Storyteller API, normalized from ErrorResponse and SchemaValidationErrorResponse bodies.
import type { SchemaValidationErrorDetail } from '../generated/model'

export interface StorytellerErrorInit {
  status: number
  message: string
  hint?: string
  errorCode?: string
  schemaErrors?: SchemaValidationErrorDetail[]
  body?: unknown
  /** True when the request was cancelled through its AbortSignal (status 0). */
  aborted?: boolean
  /** True when the API did not answer in time (status 0). */
  timedOut?: boolean
  cause?: unknown
}

export class StorytellerError extends Error {
  /** HTTP status; 0 for a network failure, a timeout or an aborted request. */
  readonly status: number

  readonly hint?: string

  /**
   * Stable code from ErrorResponse.ErrorCode, for example AccessDenied, LastOwner or PatchTestFailed;
   * for the token endpoint the OAuth error (RFC 6749 §5.2), for example invalid_request or invalid_scope.
   */
  readonly errorCode?: string

  /** Present on 409 responses of schema compliance checks. */
  readonly schemaErrors?: SchemaValidationErrorDetail[]

  /** The parsed error body, when there was one. */
  readonly body?: unknown

  /** True when the request was cancelled through its AbortSignal; such errors are not failures to report. */
  readonly aborted: boolean

  /**
   * True when the API did not answer in time: the request ran past its timeoutMs, or the caller's signal fired a
   * TimeoutError (AbortSignal.timeout). Not aborted, and transient like a network failure.
   */
  readonly timedOut: boolean

  constructor(init: StorytellerErrorInit) {
    super(init.message, { cause: init.cause })
    this.name = 'StorytellerError'
    this.status = init.status
    this.hint = init.hint
    this.errorCode = init.errorCode
    this.schemaErrors = init.schemaErrors
    this.body = init.body
    this.aborted = init.aborted ?? false
    this.timedOut = init.timedOut ?? false
  }

  /** Builds the error from a response status and its (possibly empty or non-JSON) body. */
  static fromResponse(status: number, statusText: string, body: unknown): StorytellerError {
    const record = isRecord(body) ? body : undefined
    // The token endpoint answers with an OAuth error body ({ error, error_description }) instead of ErrorResponse.
    const oauthError = readString(record, 'error')
    const message = readString(record, 'Message')
      ?? (oauthError ? readString(record, 'error_description') : undefined)
      ?? (typeof body === 'string' && body.trim().length > 0 ? body.trim() : undefined)
      ?? `Storyteller API returned ${status}${statusText ? ` ${statusText}` : ''}.`
    const errors = record?.Errors

    // A blank ErrorCode is no code, as for the .NET SDK.
    const errorCode = readString(record, 'ErrorCode')

    return new StorytellerError({
      status,
      message,
      hint: readString(record, 'Hint'),
      errorCode: (errorCode?.trim() ? errorCode : undefined) ?? oauthError,
      schemaErrors: Array.isArray(errors) ? (errors as SchemaValidationErrorDetail[]) : undefined,
      body,
    })
  }
}

export const isStorytellerError = (error: unknown): error is StorytellerError => error instanceof StorytellerError

/** An aborted request (status 0, cancelled through its AbortSignal), as opposed to a network failure. */
export const isAborted = (error: unknown): error is StorytellerError => error instanceof StorytellerError && error.aborted

/** A request the API did not answer in time (status 0: its timeoutMs, or the caller's AbortSignal.timeout), as opposed to a network failure. */
export const isTimedOut = (error: unknown): error is StorytellerError => error instanceof StorytellerError && error.timedOut

const hasStatus = (status: number) => (error: unknown): error is StorytellerError =>
  isStorytellerError(error) && error.status === status

export const isUnauthorized = hasStatus(401)
export const isForbidden = hasStatus(403)
export const isNotFound = hasStatus(404)
export const isConflict = hasStatus(409)
export const isPreconditionFailed = hasStatus(412)

/** True for errors that carry the given ErrorResponse.ErrorCode. */
export const hasErrorCode = (error: unknown, errorCode: string): error is StorytellerError =>
  isStorytellerError(error) && error.errorCode === errorCode

/** The ErrorCode of the 401 that asks for a recent sign-in (step-up), and of the bulk items it refused. */
export const stepUpRequiredCode = 'StepUpRequired'

/**
 * True for the 401 of an operation that needs a recent sign-in: reading or writing secret values, changing roles and
 * members, creating or resetting machine credentials. A token refresh keeps the time of the sign-in, so only signing
 * in again (with max_age) helps; the fetcher neither refreshes nor retries it and calls onStepUpRequired instead.
 */
export const isStepUpRequired = (error: unknown): error is StorytellerError =>
  isUnauthorized(error) && error.errorCode === stepUpRequiredCode

/**
 * The longest a sign-in counts for the step-up, in seconds (Details.MaxAge of the 401, 600 by default on the API);
 * undefined for any other error or when the body has no whole non-negative number there.
 */
export function stepUpMaxAge(error: unknown): number | undefined {
  if (!isStepUpRequired(error) || !isRecord(error.body)) {
    return undefined
  }

  const details = error.body.Details
  const maxAge = isRecord(details) ? details.MaxAge : undefined
  return typeof maxAge === 'number' && Number.isInteger(maxAge) && maxAge >= 0 ? maxAge : undefined
}

/** The ErrorCode of the 409 that refuses versions of the agreements that are not the current ones, or missing. */
export const agreementVersionsOutdatedCode = 'AgreementVersionsOutdated'

/**
 * True for the 409 of a request whose versions of the agreements are not the current ones of the deployment, or that
 * named none: creating an account, the join of the exhibition that creates one, and accepting the agreements. Read the
 * current ones again (getAgreements), show them, and send their versions. Its message names them for a client that
 * can't. A 409 Conflict of the same routes is a concurrent change, worth trying again; this one is not.
 */
export const isAgreementVersionsOutdated = (error: unknown): error is StorytellerError =>
  isConflict(error) && error.errorCode === agreementVersionsOutdatedCode

/** The ErrorCode of the 400 that asks a sign-up for the capacity (SignedUpAs) and the age (AgeConfirmed). */
export const signUpIncompleteCode = 'SignUpIncomplete'

/**
 * True for the 400 of a request that creates an account (creating an account, the join of the exhibition that creates
 * one) in a deployment that asks for the agreements, without SignedUpAs Business or Consumer or without AgeConfirmed
 * true; and of accepting the agreements with a SignedUpAs that is neither. Ask the person, and send the answer with the
 * versions. The API checks it before the versions, so an older client that creates an account with only the versions
 * (in a deployment that asks for the agreements) gets this one.
 */
export const isSignUpIncomplete = (error: unknown): error is StorytellerError =>
  hasStatus(400)(error) && error.errorCode === signUpIncompleteCode

/** The ErrorCode of the 409 that refuses to make a business account a private person's. */
export const businessToConsumerRefusedCode = 'BusinessToConsumerRefused'

/**
 * True for the 409 of accepting the agreements as a private person (SignedUpAs Consumer) for an account that is a
 * business customer, or that accepted nothing yet: only the operator of the platform changes a business into a private
 * person. Trying again gets the same answer; accept as a business instead. A private person may switch to business.
 */
export const isBusinessToConsumerRefused = (error: unknown): error is StorytellerError =>
  isConflict(error) && error.errorCode === businessToConsumerRefusedCode

/** The ErrorCode of a request into a deleted organization, or into a project or view of one. */
export const organizationDeletedCode = 'OrganizationDeleted'

/** The ErrorCode of a request into a deleted project, or into a view of one; a 409 for a new project of the deleted name. */
export const projectDeletedCode = 'ProjectDeleted'

/** The ErrorCode of a request into a deleted view; a 409 for a write that would register it again (createView, updateView). */
export const viewDeletedCode = 'ViewDeleted'

const deletedTargetCodes: ReadonlySet<string> = new Set([organizationDeletedCode, projectDeletedCode, viewDeletedCode])

/**
 * True for the 404 (or 409) of a request into a deleted organization, project or view: the error code is
 * organizationDeletedCode, projectDeletedCode or viewDeletedCode, and Details of the body hold the deletion (Kind,
 * Organization, Project, View, DeletionId, DeletedAt, DeletedBy and PurgeAfter, the end of the restore window). Only a
 * caller who may act on the target learns of the deletion; anyone else gets the usual 403 or 404. A machine of a deleted
 * organization or project gets a 401 without a body instead. Definitive, as every 404: isTransientError is false.
 */
export const isDeletedTarget = (error: unknown): error is StorytellerError =>
  (isNotFound(error) || isConflict(error)) && error.errorCode !== undefined && deletedTargetCodes.has(error.errorCode)

/** The ErrorCode of the 409 of a feature that this deployment turned off. */
export const featureNotOfferedCode = 'FeatureNotOffered'

/**
 * True for the 409 of a machine credential kind or a secret level that this deployment doesn't offer now, for anybody:
 * creating or resetting a machine, enabling the kind or the level, and also a read of a secret of that level, whose
 * value is kept. Neither a plan nor the settings of the project change it. getOrganizationFeatures lists such a
 * feature with the State NotOffered.
 */
export const isFeatureNotOffered = (error: unknown): error is StorytellerError =>
  isConflict(error) && error.errorCode === featureNotOfferedCode

/** The ErrorCode of the 409 of a feature that the plan of the organization doesn't include, and of the 403 below. */
export const featureNotInPlanCode = 'FeatureNotInPlan'

/**
 * True for the 409 of something new (a machine, a secret, an enabled kind or level) that the plan of the organization
 * and its add-ons don't include, and for the 403 of a machine whose credential kind left the plan, once the time its
 * organization had is over (FeatureState.WorksUntil of getOrganizationFeatures). What exists stays readable for users;
 * another plan or an add-on helps, trying again doesn't.
 */
export const isFeatureNotInPlan = (error: unknown): error is StorytellerError =>
  (isConflict(error) || isForbidden(error)) && error.errorCode === featureNotInPlanCode

/**
 * True for a failure worth trying again later, as the .NET configuration provider classifies it: a network failure or
 * a timeout (status 0), 408, 424, 429, a 5xx other than 501 and 505, and a 2xx that was not the answer the SDK
 * expected. A poller keeps its last document and polls again; any other status gets the same answer again. False for
 * an aborted request and for errors that are not StorytellerError, which the SDK cannot classify.
 */
export function isTransientError(error: unknown): boolean {
  if (!isStorytellerError(error) || error.aborted) {
    return false
  }

  const { status } = error

  if (status === 0 || status === 408 || status === 424 || status === 429) {
    return true
  }

  if (status === 501 || status === 505) {
    return false
  }

  return status >= 500 || (status >= 200 && status < 300)
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function readString(record: Record<string, unknown> | undefined, key: string): string | undefined {
  const value = record?.[key]
  return typeof value === 'string' && value.length > 0 ? value : undefined
}
