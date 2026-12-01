import {
  agreementVersionsOutdatedCode,
  businessToConsumerRefusedCode,
  signUpIncompleteCode,
  type Account,
  type AgreementAcceptance,
  type AgreementAcceptanceRequest,
  type CurrentAgreements,
} from '@42for.net/2splatform.sdk'

// The agreements of the mock deployment (424-279), with the rules of the API (Api.Functions/src/Agreements/
// AgreementSignUpCheck.cs): the current versions are compared as written, and a missing one is outdated. Creating an
// account (POST /access/account, or the join of the exhibition that creates one) needs how the person signs up and the
// age first (424-357), then the versions of that capacity: both for a business, the CLA for a private person. An
// invitation records nothing, and its account is asked once, as a business.

/** The paths the API records with an acceptance. */
export type AcceptancePath = 'Organization' | 'Exhibition' | 'SignIn' | 'SwitchToBusiness'

/** The capacities of an acceptance, as the API names them (AgreementSignUps). */
export type SignUpCapacity = 'Business' | 'Consumer'

/** Where the mock deployment's privacy policy is (Legal:PrivacyPolicyUrl): the link of a private person. */
export const privacyPolicyUrl = 'https://42for.software/legal/privacy-policy'

/**
 * What the deployment of the mock asks for: version 0.1 of both, as the wizard showed them before the record, and the
 * privacy policy. A new object each time, so a dataset that changes its own leaves the others as they are.
 */
export const mockAgreements = (): CurrentAgreements => ({
  CustomerLicense: { Version: '0.1', Url: 'https://42for.software/legal/customer-license-agreement' },
  DataProcessing: { Version: '0.1', Url: 'https://42for.software/legal/data-processing-agreement' },
  PrivacyPolicyUrl: privacyPolicyUrl,
})

/** A capacity as written, or undefined for anything else. */
const known = (value: unknown): SignUpCapacity | undefined =>
  value === 'Business' || value === 'Consumer' ? value : undefined

/** The versions the capacity needs are the current ones: both for a business, the CLA for a private person. */
export const isCurrent = (
  current: CurrentAgreements,
  request: AgreementAcceptanceRequest | null | undefined,
  signedUpAs: SignUpCapacity = 'Business',
) =>
  request?.CustomerLicenseVersion === current.CustomerLicense.Version &&
  (signedUpAs === 'Consumer' || request?.DataProcessingVersion === current.DataProcessing.Version)

/** The message of the API's 409 AgreementVersionsOutdated, which names the current versions of the capacity. */
export const outdatedMessage = (current: CurrentAgreements, signedUpAs: SignUpCapacity = 'Business') =>
  signedUpAs === 'Consumer'
    ? `The agreements changed, or the request did not name them. The current one for a private person is the Customer License Agreement ${current.CustomerLicense.Version}: review it (GET v1/access/agreements) and send its version.`
    : `The agreements changed, or the request did not name them. The current ones are the Customer License Agreement ${current.CustomerLicense.Version} and the Data Processing Agreement ${current.DataProcessing.Version}: review them (GET v1/access/agreements) and send their versions.`

/** The message of the API's 400 SignUpIncomplete of a sign-up. */
export const signUpIncompleteMessage =
  'Say whether the account signs up as a business or as a private person (SignedUpAs: Business or Consumer), and confirm that the person is at least 18 (AgeConfirmed: true).'

/** The message of the API's 400 SignUpIncomplete of an acceptance with an unknown capacity. */
export const unknownSignUpMessage = "SignedUpAs is Business or Consumer; leave it out to keep the account's own."

/** The message of the API's 409 BusinessToConsumerRefused. */
export const businessToConsumerRefusedMessage =
  "A business account becomes a private person's only through the operator of the platform."

/**
 * The acceptance of the current versions of a capacity, as the API records it: a private person's has no DPA version,
 * and only a sign-up records the age.
 */
export const acceptanceOf = (
  current: CurrentAgreements,
  path: AcceptancePath,
  {
    signedUpAs = 'Business',
    ageConfirmed,
    at = new Date().toISOString(),
  }: { signedUpAs?: SignUpCapacity; ageConfirmed?: boolean; at?: string } = {},
): AgreementAcceptance => ({
  CustomerLicenseVersion: current.CustomerLicense.Version,
  ...(signedUpAs === 'Business' ? { DataProcessingVersion: current.DataProcessing.Version } : {}),
  AcceptedAt: at,
  Path: path,
  SignedUpAs: signedUpAs,
  ...(ageConfirmed ? { AgeConfirmed: true } : {}),
})

/**
 * The record of a seeded account: it signed up as a business, at least 18, and accepted the agreements of the mock when
 * it created its first organization.
 */
export const seededAgreements = (at: string): AgreementAcceptance[] => [
  acceptanceOf(mockAgreements(), 'Organization', { signedUpAs: 'Business', ageConfirmed: true, at }),
]

/** Account.SignedUpAs as the API computes it: the capacity of the latest acceptance, none without one. */
export const signedUpAsOf = (record: AgreementAcceptance[] | null | undefined): string | undefined =>
  record?.at(-1)?.SignedUpAs

/** Adds an acceptance to the account's record, unless one with the same versions and capacity is there already. */
export function recordAcceptance(account: Account, acceptance: AgreementAcceptance): void {
  const record = account.Agreements ?? []
  const same = record.some(
    (entry) =>
      entry.CustomerLicenseVersion === acceptance.CustomerLicenseVersion &&
      entry.DataProcessingVersion === acceptance.DataProcessingVersion &&
      entry.SignedUpAs === acceptance.SignedUpAs,
  )
  if (!same) {
    account.Agreements = [...record, acceptance]
  }
  account.SignedUpAs = signedUpAsOf(account.Agreements)
}

/** A refusal of the API: its status, message and ErrorCode. */
export interface AgreementRefusal {
  status: number
  message: string
  code?: string
}

/** What a check decides: the acceptance to record, or the refusal. */
export type AgreementCheck = { acceptance: AgreementAcceptance } | { refusal: AgreementRefusal }

/**
 * Where an account is created: the capacity and the age first (400 SignUpIncomplete), then the versions of the capacity
 * (409 AgreementVersionsOutdated); a private person's DPA version is not recorded.
 */
export function checkSignUp(
  current: CurrentAgreements,
  request: AgreementAcceptanceRequest | null | undefined,
  path: AcceptancePath,
): AgreementCheck {
  const signedUpAs = known(request?.SignedUpAs)
  if (!signedUpAs || request?.AgeConfirmed !== true) {
    return { refusal: { status: 400, message: signUpIncompleteMessage, code: signUpIncompleteCode } }
  }
  if (!isCurrent(current, request, signedUpAs)) {
    return {
      refusal: { status: 409, message: outdatedMessage(current, signedUpAs), code: agreementVersionsOutdatedCode },
    }
  }
  return { acceptance: acceptanceOf(current, path, { signedUpAs, ageConfirmed: true }) }
}

/**
 * The acceptance of an account that exists: the capacity of the body, else the account's, else Business. A business
 * never becomes a private person (409 BusinessToConsumerRefused); a private person who accepts as a business switches
 * (the path SwitchToBusiness). The age is not read.
 */
export function checkAcceptance(
  current: CurrentAgreements,
  account: Account,
  request: AgreementAcceptanceRequest,
): AgreementCheck {
  const isConsumer = account.SignedUpAs === 'Consumer'
  let signedUpAs: SignUpCapacity
  if (request.SignedUpAs == null) {
    signedUpAs = isConsumer ? 'Consumer' : 'Business'
  } else {
    const named = known(request.SignedUpAs)
    if (!named) {
      return { refusal: { status: 400, message: unknownSignUpMessage, code: signUpIncompleteCode } }
    }
    signedUpAs = named
  }
  if (signedUpAs === 'Consumer' && !isConsumer) {
    return {
      refusal: { status: 409, message: businessToConsumerRefusedMessage, code: businessToConsumerRefusedCode },
    }
  }
  if (!isCurrent(current, request, signedUpAs)) {
    return {
      refusal: { status: 409, message: outdatedMessage(current, signedUpAs), code: agreementVersionsOutdatedCode },
    }
  }
  const path = isConsumer && signedUpAs === 'Business' ? 'SwitchToBusiness' : 'SignIn'
  return { acceptance: acceptanceOf(current, path, { signedUpAs }) }
}

/**
 * A body of an acceptance of the agreements, as the API reads it: null without one (no body, blank or `null`), the
 * acceptance, or undefined for anything else (a 400). request.json() would throw on an empty body.
 */
export async function readAcceptanceRequest(request: Request): Promise<AgreementAcceptanceRequest | null | undefined> {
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
  const acceptance = body as Record<string, unknown>
  const isText = (value: unknown) => value == null || typeof value === 'string'
  const isFlag = (value: unknown) => value == null || typeof value === 'boolean'
  return isText(acceptance.CustomerLicenseVersion) &&
    isText(acceptance.DataProcessingVersion) &&
    isText(acceptance.SignedUpAs) &&
    isFlag(acceptance.AgeConfirmed)
    ? (body as AgreementAcceptanceRequest)
    : undefined
}

/** The message of the API's 400 for a body that is not an acceptance of the agreements. */
export const invalidAcceptanceMessage = 'The request body is not an acceptance of the agreements.'
