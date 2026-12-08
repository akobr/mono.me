import type {
  Account,
  AgreementAcceptance,
  AgreementAcceptanceRequest,
  AgreementDocument,
  CurrentAgreements,
} from '@42for.net/2splatform.sdk'
import { formatDate, formatDateParts, formatDateTime } from '@/utils/dates'

/**
 * The agreements an account accepts (424-279): the Customer License Agreement and the Data Processing Agreement. Their
 * versions and links come from the API (GET v1/access/agreements), so a new version needs no change here; only the
 * wording of the question and of the Account page is this file. A person signs up as a business or as a private person
 * (424-357, CLA 1 and 2): a business accepts both, a private person the CLA only, and the Privacy Policy is a link,
 * never an acceptance.
 */

/** The capacity in which an account accepts the agreements, as the API names it (AgreementSignUps). */
export type SignedUpAs = 'Business' | 'Consumer'

/** The names of the documents, in the order every text names them. */
export const agreementLabels = {
  customerLicense: 'Customer License Agreement',
  dataProcessing: 'Data Processing Agreement',
  privacyPolicy: 'Privacy Policy',
} as const

/** How an account signed up, after "You signed up" and after an acceptance on the Account page. */
export const capacityLabels: Readonly<Record<SignedUpAs, string>> = {
  Business: 'as a business',
  Consumer: 'as a private person',
}

/** The question of an account that hasn't accepted the current versions. */
export const agreementsDialogTexts = {
  /** The account has accepted nothing yet (created before the agreements, or through an invitation). */
  firstTitle: 'Accept the agreements',
  firstDescription: 'Before you continue, read and accept the agreements of the 2S Platform.',
  /** The account accepted older versions. */
  changedTitle: 'Our agreements changed',
  changedDescription: 'New versions of the agreements apply to your account. Read them, then accept them to continue.',
  accept: 'Accept and continue',
  signOut: 'Sign out',
  changedAgain: 'The agreements changed again while this question was open. Read the new versions, then accept them.',
  failed: 'Accepting the agreements failed',
} as const

/** The card of the Account page. */
export const agreementsCardTexts = {
  heading: 'Agreements',
  none: "You haven't accepted the agreements yet.",
  /** A private person may become a business customer; the way back is the operator's only. */
  switchToBusiness: 'Switch to business',
  toPrivatePerson: 'To change to a private person, ask the operator of the platform.',
} as const

/** The confirmation of "Switch to business" on the Account page. */
export const switchToBusinessTexts = {
  title: 'Switch to business',
  description: 'A business customer accepts the Data Processing Agreement too. Read it, then sign up as a business.',
  final: 'Only the operator of the platform can change a business account back to a private person.',
  cancel: 'Cancel',
  confirm: 'Sign up as a business',
  changedAgain: 'The agreements changed while this question was open. Read the new versions, then sign up again.',
  failed: 'Signing up as a business failed',
  done: 'You signed up as a business.',
} as const

/**
 * The line of the wizard's last step, which follows the answer to "How do you sign up?": the CLA alone without an
 * answer, the CLA and the DPA for a business, the CLA and the Privacy Policy for a private person.
 */
export const signUpLineTexts = {
  start: 'By creating an organization or joining the exhibition, you agree to the',
  and: 'and the',
  privacyPolicyStart: 'The',
  privacyPolicyEnd: 'says how we handle your personal data.',
} as const

/** A part of the line: a text, or a document with its link (none when the deployment names no address). */
export interface SignUpLineSegment {
  text: string
  url?: string
}

/**
 * The line as the page renders it, part by part with its spaces, the documents as links where the deployment names
 * them; without the agreements, the texts alone. A private person reads where the Privacy Policy is only when the
 * deployment names one: a sentence about a policy nobody can open helps nobody.
 */
export function signUpLineSegments(signedUpAs?: SignedUpAs, current?: CurrentAgreements | null): SignUpLineSegment[] {
  const { start, and, privacyPolicyStart, privacyPolicyEnd } = signUpLineTexts
  const segments: SignUpLineSegment[] = [
    { text: `${start} ` },
    { text: agreementLabels.customerLicense, url: current?.CustomerLicense.Url },
  ]
  if (signedUpAs === 'Business') {
    segments.push({ text: ` ${and} ` }, { text: agreementLabels.dataProcessing, url: current?.DataProcessing.Url })
  }
  segments.push({ text: '.' })
  if (signedUpAs === 'Consumer' && (current === undefined || current?.PrivacyPolicyUrl)) {
    segments.push(
      { text: ` ${privacyPolicyStart} ` },
      { text: agreementLabels.privacyPolicy, url: current?.PrivacyPolicyUrl ?? undefined },
      { text: ` ${privacyPolicyEnd}` },
    )
  }
  return segments
}

/** The line of the wizard as it reads for an answer, or for none yet. */
export const signUpLine = (signedUpAs?: SignedUpAs): string =>
  signUpLineSegments(signedUpAs)
    .map((segment) => segment.text)
    .join('')

/** How an account accepted, by the path the API recorded; a path this build doesn't know shows no reason. */
export const acceptancePaths: Readonly<Record<string, string>> = {
  Organization: 'when you created your organization',
  Exhibition: 'when you joined the exhibition',
  SignIn: 'when you signed in',
  SwitchToBusiness: 'when you switched to business',
}

/**
 * The capacity of an account, as the API reads it: Account.SignedUpAs, the capacity of its latest acceptance, and
 * Business for an account that accepted nothing yet (invited, seeded): it acts for a business customer.
 */
export const capacityOf = (account: Account | null | undefined): SignedUpAs =>
  account?.SignedUpAs === 'Consumer' ? 'Consumer' : 'Business'

/** The versions a capacity accepts: both for a business, the CLA for a private person; none for a deployment without. */
export function versionsOf(
  current: CurrentAgreements | null | undefined,
  signedUpAs: SignedUpAs,
): AgreementAcceptanceRequest | undefined {
  if (!current) {
    return undefined
  }
  return signedUpAs === 'Consumer'
    ? { CustomerLicenseVersion: current.CustomerLicense.Version }
    : {
        CustomerLicenseVersion: current.CustomerLicense.Version,
        DataProcessingVersion: current.DataProcessing.Version,
      }
}

/** The acceptance of an account that exists: the versions of the capacity, and the capacity. */
export function acceptanceRequestOf(
  current: CurrentAgreements | null | undefined,
  signedUpAs: SignedUpAs,
): AgreementAcceptanceRequest | undefined {
  const versions = versionsOf(current, signedUpAs)
  return versions && { ...versions, SignedUpAs: signedUpAs }
}

/** What a sign-up sends (creating the account, or the join that creates it): the acceptance, and the age confirmed. */
export function signUpRequestOf(
  current: CurrentAgreements | null | undefined,
  signedUpAs: SignedUpAs,
): AgreementAcceptanceRequest | undefined {
  const acceptance = acceptanceRequestOf(current, signedUpAs)
  return acceptance && { ...acceptance, AgeConfirmed: true }
}

/**
 * Whether the account accepted the current versions of its capacity in one acceptance: both for a business, the CLA
 * for a private person.
 */
export function hasAccepted(account: Account | null | undefined, current: CurrentAgreements): boolean {
  const consumer = capacityOf(account) === 'Consumer'
  return (account?.Agreements ?? []).some(
    (entry) =>
      entry.CustomerLicenseVersion === current.CustomerLicense.Version &&
      (consumer || entry.DataProcessingVersion === current.DataProcessing.Version),
  )
}

/** "Version 0.2", with "applies from <date>" while that date is still ahead (the API's EffectiveFrom, yyyy-MM-dd). */
export function versionLine(document: AgreementDocument, today: Date = new Date()): string {
  const version = `Version ${document.Version}`
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(document.EffectiveFrom ?? '')
  // Both dates are yyyy-mm-dd, so the strings compare as the dates do.
  if (!match || document.EffectiveFrom! <= formatDate(today, undefined, 'yyyy-mm-dd')) {
    return version
  }
  return `${version}, applies from ${formatDateParts(Number(match[1]), Number(match[2]), Number(match[3]))}`
}

/** A document of a question: its name, its link and its version line; the Privacy Policy has no version. */
export interface AgreementDocumentItem {
  label: string
  url: string
  line?: string
}

/**
 * The documents a question lists for a capacity: the CLA and the DPA for a business; the CLA for a private person, and
 * the Privacy Policy as a link only when the deployment names one.
 */
export function agreementDocuments(
  current: CurrentAgreements | null | undefined,
  signedUpAs: SignedUpAs,
  today: Date = new Date(),
): AgreementDocumentItem[] {
  if (!current) {
    return []
  }
  const customerLicense = {
    label: agreementLabels.customerLicense,
    url: current.CustomerLicense.Url,
    line: versionLine(current.CustomerLicense, today),
  }
  if (signedUpAs === 'Consumer') {
    return current.PrivacyPolicyUrl
      ? [customerLicense, { label: agreementLabels.privacyPolicy, url: current.PrivacyPolicyUrl }]
      : [customerLicense]
  }
  return [
    customerLicense,
    {
      label: agreementLabels.dataProcessing,
      url: current.DataProcessing.Url,
      line: versionLine(current.DataProcessing, today),
    },
  ]
}

/** The label of a capacity the API recorded; nothing for one this build doesn't know. */
const capacityLabel = (signedUpAs: string | null | undefined): string | undefined =>
  signedUpAs === 'Business' || signedUpAs === 'Consumer' ? capacityLabels[signedUpAs] : undefined

/**
 * An acceptance of the Account page: what was accepted and in which capacity, and when (in the date format in effect)
 * and how. A private person's has no DPA version.
 */
export function acceptanceLines(entry: AgreementAcceptance) {
  const how = acceptancePaths[entry.Path]
  const capacity = capacityLabel(entry.SignedUpAs)
  const documents = entry.DataProcessingVersion
    ? `${agreementLabels.customerLicense} ${entry.CustomerLicenseVersion} and ${agreementLabels.dataProcessing} ${entry.DataProcessingVersion}`
    : `${agreementLabels.customerLicense} ${entry.CustomerLicenseVersion}`
  return {
    documents: capacity ? `${documents} ${capacity}` : documents,
    when: `Accepted ${formatDateTime(new Date(entry.AcceptedAt))}${how ? ` ${how}` : ''}`,
  }
}

/** "You signed up as a business." or "… as a private person."; nothing for an account without an acceptance. */
export function signedUpLine(account: Account | null | undefined): string | undefined {
  const capacity = capacityLabel(account?.SignedUpAs)
  return capacity && `You signed up ${capacity}.`
}
