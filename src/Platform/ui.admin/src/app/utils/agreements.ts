import type {
  Account,
  AgreementAcceptance,
  AgreementDocument,
  AgreementVersions,
  CurrentAgreements,
} from '@42for.net/2splatform.sdk'
import { formatDate, formatDateParts, formatDateTime } from '@/utils/dates'

/**
 * The agreements an account accepts (424-279): the Customer License Agreement and the Data Processing Agreement. Their
 * versions and links come from the API (GET v1/access/agreements), so a new version needs no change here; only the
 * wording of the question and of the Account page is this file.
 */

/** The names of the two documents, in the order every text names them. */
export const agreementLabels = {
  customerLicense: 'Customer License Agreement',
  dataProcessing: 'Data Processing Agreement',
} as const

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
} as const

/** How an account accepted, by the path the API recorded; a path this build doesn't know shows no reason. */
export const acceptancePaths: Readonly<Record<string, string>> = {
  Organization: 'when you created your organization',
  Exhibition: 'when you joined the exhibition',
  SignIn: 'when you signed in',
}

/** The versions to send for the agreements a screen shows; none for a deployment that asks for none. */
export function versionsOf(current: CurrentAgreements | null | undefined): AgreementVersions | undefined {
  return current
    ? {
        CustomerLicenseVersion: current.CustomerLicense.Version,
        DataProcessingVersion: current.DataProcessing.Version,
      }
    : undefined
}

/** Whether the account accepted both current versions together, in one acceptance. */
export function hasAccepted(account: Account | null | undefined, current: CurrentAgreements): boolean {
  return (account?.Agreements ?? []).some(
    (entry) =>
      entry.CustomerLicenseVersion === current.CustomerLicense.Version &&
      entry.DataProcessingVersion === current.DataProcessing.Version,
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

/** The two documents as the question lists them. */
export function agreementDocuments(current: CurrentAgreements | null | undefined, today: Date = new Date()) {
  return current
    ? [
        {
          label: agreementLabels.customerLicense,
          url: current.CustomerLicense.Url,
          line: versionLine(current.CustomerLicense, today),
        },
        {
          label: agreementLabels.dataProcessing,
          url: current.DataProcessing.Url,
          line: versionLine(current.DataProcessing, today),
        },
      ]
    : []
}

/** An acceptance of the Account page: what was accepted, and when (in the date format in effect) and how. */
export function acceptanceLines(entry: AgreementAcceptance) {
  const how = acceptancePaths[entry.Path]
  return {
    documents: `${agreementLabels.customerLicense} ${entry.CustomerLicenseVersion} and ${agreementLabels.dataProcessing} ${entry.DataProcessingVersion}`,
    when: `Accepted ${formatDateTime(new Date(entry.AcceptedAt))}${how ? ` ${how}` : ''}`,
  }
}
