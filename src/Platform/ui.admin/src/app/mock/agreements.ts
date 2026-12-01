import type { AgreementAcceptance, AgreementVersions, CurrentAgreements } from '@42for.net/2splatform.sdk'

// The agreements of the mock deployment (424-279), with the rules of the API: the current versions are compared as
// written, and a missing one is outdated. Creating an account (POST /access/account, or the join of the exhibition that
// creates one) records them with the account; an invitation records nothing, and its account is asked once.

/** The paths the API records with an acceptance. */
export type AcceptancePath = 'Organization' | 'Exhibition' | 'SignIn'

/**
 * What the deployment of the mock asks for: version 0.1 of both, as the wizard showed them before the record. A new
 * object each time, so a dataset that changes its own leaves the others as they are.
 */
export const mockAgreements = (): CurrentAgreements => ({
  CustomerLicense: { Version: '0.1', Url: 'https://42for.software/legal/customer-license-agreement' },
  DataProcessing: { Version: '0.1', Url: 'https://42for.software/legal/data-processing-agreement' },
})

/** Both versions are the current ones. */
export const isCurrent = (current: CurrentAgreements, versions: AgreementVersions | null | undefined) =>
  versions?.CustomerLicenseVersion === current.CustomerLicense.Version &&
  versions?.DataProcessingVersion === current.DataProcessing.Version

/** The message of the API's 409 AgreementVersionsOutdated, which names the current versions. */
export const outdatedMessage = (current: CurrentAgreements) =>
  `The agreements changed, or the request did not name them. The current ones are the Customer License Agreement ${current.CustomerLicense.Version} and the Data Processing Agreement ${current.DataProcessing.Version}: review them (GET v1/access/agreements) and send their versions.`

/** The acceptance of the current versions, as the API records it. */
export const acceptanceOf = (
  current: CurrentAgreements,
  path: AcceptancePath,
  at: string = new Date().toISOString(),
): AgreementAcceptance => ({
  CustomerLicenseVersion: current.CustomerLicense.Version,
  DataProcessingVersion: current.DataProcessing.Version,
  AcceptedAt: at,
  Path: path,
})

/** The record of a seeded account: it accepted the agreements of the mock when it created its first organization. */
export const seededAgreements = (at: string): AgreementAcceptance[] => [
  acceptanceOf(mockAgreements(), 'Organization', at),
]

/**
 * A body of the versions of the agreements, as the API reads it: null without one (no body, blank or `null`), the
 * versions, or undefined for anything else (a 400). request.json() would throw on an empty body.
 */
export async function readAgreementVersions(request: Request): Promise<AgreementVersions | null | undefined> {
  const text = await request.text()
  let body: unknown
  try {
    body = text.trim() ? JSON.parse(text) : null
  } catch {
    return undefined
  }
  if (body === null) {
    return null
  }
  if (typeof body !== 'object' || Array.isArray(body)) {
    return undefined
  }
  const versions = body as Record<string, unknown>
  const isVersion = (value: unknown) => value == null || typeof value === 'string'
  return isVersion(versions.CustomerLicenseVersion) && isVersion(versions.DataProcessingVersion)
    ? (body as AgreementVersions)
    : undefined
}

/** The message of the API's 400 for a body that is not the versions. */
export const invalidVersionsMessage = 'The request body is not the versions of the agreements.'
