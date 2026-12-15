import type { AgreementAcceptanceRequest, CurrentAgreements } from '@42for.net/2splatform.sdk'
import { wizardTexts } from './wizard'

/**
 * The agreements a visitor accepts with the account that the join creates: the Customer License Agreement and the Data
 * Processing Agreement. Their versions and links come from the API (GET v1/access/agreements), so a new version needs
 * no change here. A person signs up as a business or as a private person: a business accepts both, a private person
 * the CLA only, and the Privacy Policy is a link, never an acceptance. The admin UI's app/utils/agreements.ts and
 * app/utils/onboarding.ts have the same rules and the same wording: change them together.
 */

/** The capacity in which an account accepts the agreements, as the API names it. */
export type SignedUpAs = 'Business' | 'Consumer'

/** The answers to "How do you sign up?" and to the age; none at first. */
export interface SignUpAnswer {
  signedUpAs?: SignedUpAs
  ageConfirmed: boolean
}

/** Both are answered: a capacity, and the age confirmed. */
export const isSignUpComplete = (answer: SignUpAnswer): boolean =>
  answer.signedUpAs !== undefined && answer.ageConfirmed

/** The field error of each answer that is missing. */
export function signUpErrors(answer: SignUpAnswer): { signedUpAs?: string; age?: string } {
  const texts = wizardTexts.exhibition.signUp
  return {
    ...(answer.signedUpAs === undefined ? { signedUpAs: texts.missingAnswer } : {}),
    ...(answer.ageConfirmed ? {} : { age: texts.missingAge }),
  }
}

/** A part of the line below the join: a text, or a document with its link. */
export interface SignUpLineSegment {
  text: string
  url?: string
}

/**
 * The line below the join as the step renders it, part by part with its spaces, the documents as the links of the
 * deployment. It follows the answer: the CLA alone without one, the CLA and the DPA for a business, the CLA and where
 * the Privacy Policy is for a private person. A private person reads that sentence only when the deployment names a
 * policy: a sentence about a policy nobody can open helps nobody.
 */
export function signUpLineSegments(
  signedUpAs: SignedUpAs | undefined,
  current: CurrentAgreements,
): SignUpLineSegment[] {
  const texts = wizardTexts.exhibition.agreements
  const segments: SignUpLineSegment[] = [
    { text: `${texts.lineStart} ` },
    { text: texts.customerLicense, url: current.CustomerLicense.Url },
  ]
  if (signedUpAs === 'Business') {
    segments.push({ text: ` ${texts.lineAnd} ` }, { text: texts.dataProcessing, url: current.DataProcessing.Url })
  }
  segments.push({ text: '.' })
  if (signedUpAs === 'Consumer' && current.PrivacyPolicyUrl) {
    segments.push(
      { text: ` ${texts.privacyPolicyStart} ` },
      { text: texts.privacyPolicy, url: current.PrivacyPolicyUrl },
      { text: ` ${texts.privacyPolicyEnd}` },
    )
  }
  return segments
}

/** The versions a capacity accepts: both for a business, the CLA for a private person. */
export function versionsOf(current: CurrentAgreements, signedUpAs: SignedUpAs): AgreementAcceptanceRequest {
  return signedUpAs === 'Consumer'
    ? { CustomerLicenseVersion: current.CustomerLicense.Version }
    : {
        CustomerLicenseVersion: current.CustomerLicense.Version,
        DataProcessingVersion: current.DataProcessing.Version,
      }
}

/** What the join that creates the account sends: the versions of the capacity, the capacity, and the age confirmed. */
export function signUpRequestOf(current: CurrentAgreements, signedUpAs: SignedUpAs): AgreementAcceptanceRequest {
  return { ...versionsOf(current, signedUpAs), SignedUpAs: signedUpAs, AgeConfirmed: true }
}
