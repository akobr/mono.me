import { isStorytellerError } from '@42for.net/2splatform.sdk'
import { clientErrorCodes, isBackendError } from '@/api/errors'

export interface ErrorDescription {
  title: string
  message: string
  hint?: string
  status?: number
  /** True only when the API did not answer in time (status 0 too, but not a network failure). */
  timedOut?: true
}

/**
 * A user-facing description of an error of the 2S API, or of one of the exhibition's own backends. Of the API only
 * Message and Hint of its ErrorResponse are shown, never exception details (ErrorResponse.Error can contain stack
 * traces); of an application or the Director only the detail of its problem, or a fixed text of the SPA.
 */
export function describeError(error: unknown, fallbackTitle = 'Something went wrong'): ErrorDescription {
  if (isBackendError(error)) {
    const timedOut = error.code === clientErrorCodes.timeout
    const title = timedOut
      ? 'No answer in time'
      : error.unanswered
        ? 'No answer'
        : error.status === 429
          ? 'Too many requests'
          : error.status >= 500
            ? 'The service failed'
            : fallbackTitle

    return { title, message: error.detail, status: error.status, ...(timedOut ? { timedOut: true as const } : {}) }
  }

  if (isStorytellerError(error)) {
    const title = error.timedOut
      ? 'The platform did not answer in time'
      : error.status === 0
        ? 'The platform is not reachable'
        : error.status === 403
          ? 'No access'
          : error.status === 404
            ? 'Not found'
            : error.status >= 500
              ? 'The platform failed'
              : fallbackTitle

    return {
      title,
      message: error.message,
      hint: error.hint,
      status: error.status,
      ...(error.timedOut ? { timedOut: true as const } : {}),
    }
  }

  return { title: fallbackTitle, message: error instanceof Error ? error.message : String(error ?? 'Unknown error') }
}

/** The message of an error for an alert or a toast. */
export function errorMessage(error: unknown): string {
  const description = describeError(error)
  return description.hint ? `${description.message} ${description.hint}` : description.message
}
