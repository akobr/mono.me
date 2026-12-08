import { afterEach, describe, expect, it } from 'vitest'
import type { AgreementAcceptance, CurrentAgreements } from '@42for.net/2splatform.sdk'
import {
  acceptanceLines,
  acceptancePaths,
  acceptanceRequestOf,
  agreementDocuments,
  agreementLabels,
  agreementsCardTexts,
  agreementsDialogTexts,
  capacityOf,
  hasAccepted,
  signedUpLine,
  signUpLine,
  signUpLineSegments,
  signUpRequestOf,
  switchToBusinessTexts,
  versionLine,
  versionsOf,
} from '@/utils/agreements'
import { applyDateFormat, formatDateTime } from '@/utils/dates'

// The texts and helpers of the agreements (424-279): the versions come from the API, the wording from this file. A
// business accepts the CLA and the DPA, a private person the CLA, and the Privacy Policy is a link only (424-357).

const current: CurrentAgreements = {
  CustomerLicense: { Version: '0.2', Url: 'https://42for.software/legal/customer-license-agreement' },
  DataProcessing: { Version: '0.1', Url: 'https://42for.software/legal/data-processing-agreement' },
  PrivacyPolicyUrl: 'https://42for.software/legal/privacy-policy',
}
const today = new Date(2026, 11, 1, 12)

afterEach(() => applyDateFormat('yyyy-mm-dd'))

describe('the texts of the agreements', () => {
  it('name the documents as the wizard does', () => {
    expect(agreementLabels).toEqual({
      customerLicense: 'Customer License Agreement',
      dataProcessing: 'Data Processing Agreement',
      privacyPolicy: 'Privacy Policy',
    })
  })

  it('ask a first acceptance and a change apart', () => {
    expect(agreementsDialogTexts).toMatchObject({
      firstTitle: 'Accept the agreements',
      changedTitle: 'Our agreements changed',
      accept: 'Accept and continue',
      signOut: 'Sign out',
    })
    expect(agreementsCardTexts).toEqual({
      heading: 'Agreements',
      none: "You haven't accepted the agreements yet.",
      switchToBusiness: 'Switch to business',
      toPrivatePerson: 'To change to a private person, ask the operator of the platform.',
    })
  })

  it('confirm the switch to business with its own button', () => {
    expect(switchToBusinessTexts).toMatchObject({
      title: 'Switch to business',
      confirm: 'Sign up as a business',
      cancel: 'Cancel',
      done: 'You signed up as a business.',
    })
  })

  it('say how an account accepted, by the paths of the API', () => {
    expect(acceptancePaths).toEqual({
      Organization: 'when you created your organization',
      Exhibition: 'when you joined the exhibition',
      SignIn: 'when you signed in',
      SwitchToBusiness: 'when you switched to business',
    })
  })
})

describe('the line of the wizard', () => {
  it('names the CLA alone until the person answers', () => {
    expect(signUpLine()).toBe(
      'By creating an organization or joining the exhibition, you agree to the Customer License Agreement.',
    )
  })

  it('names the CLA and the DPA for a business', () => {
    expect(signUpLine('Business')).toBe(
      'By creating an organization or joining the exhibition, you agree to the Customer License Agreement and the Data Processing Agreement.',
    )
  })

  it('names the CLA, and where the Privacy Policy is, for a private person', () => {
    expect(signUpLine('Consumer')).toBe(
      'By creating an organization or joining the exhibition, you agree to the Customer License Agreement. The Privacy Policy says how we handle your personal data.',
    )
  })
})

describe('the parts of the line of the wizard', () => {
  const current = {
    CustomerLicense: { Version: '0.1', Url: 'https://example.com/cla' },
    DataProcessing: { Version: '0.1', Url: 'https://example.com/dpa' },
    PrivacyPolicyUrl: 'https://example.com/privacy',
  }
  const textOf = (segments: { text: string }[]) => segments.map((segment) => segment.text).join('')

  it('links the Privacy Policy for a private person when the deployment names one', () => {
    expect(signUpLineSegments('Consumer', current)).toContainEqual({
      text: 'Privacy Policy',
      url: 'https://example.com/privacy',
    })
  })

  it('leaves out the Privacy Policy when the deployment names none', () => {
    expect(textOf(signUpLineSegments('Consumer', { ...current, PrivacyPolicyUrl: undefined }))).toBe(
      'By creating an organization or joining the exhibition, you agree to the Customer License Agreement.',
    )
  })
})

describe('the capacity of an account', () => {
  it('is its latest capacity, and Business for an account that accepted nothing', () => {
    expect(capacityOf({ SignedUpAs: 'Consumer' })).toBe('Consumer')
    expect(capacityOf({ SignedUpAs: 'Business' })).toBe('Business')
    expect(capacityOf({})).toBe('Business')
    expect(capacityOf(null)).toBe('Business')
    // A capacity this build doesn't know is not a private person's.
    expect(capacityOf({ SignedUpAs: 'Charity' })).toBe('Business')
  })

  it('says how the account signed up, and nothing without an acceptance', () => {
    expect(signedUpLine({ SignedUpAs: 'Business' })).toBe('You signed up as a business.')
    expect(signedUpLine({ SignedUpAs: 'Consumer' })).toBe('You signed up as a private person.')
    expect(signedUpLine({})).toBeUndefined()
    expect(signedUpLine({ SignedUpAs: 'Charity' })).toBeUndefined()
    expect(signedUpLine(null)).toBeUndefined()
  })
})

describe('what is sent', () => {
  it('sends both versions for a business and the CLA for a private person, none for a deployment that asks for none', () => {
    expect(versionsOf(current, 'Business')).toEqual({ CustomerLicenseVersion: '0.2', DataProcessingVersion: '0.1' })
    expect(versionsOf(current, 'Consumer')).toEqual({ CustomerLicenseVersion: '0.2' })
    expect(versionsOf(null, 'Business')).toBeUndefined()
    expect(versionsOf(undefined, 'Consumer')).toBeUndefined()
  })

  it('names the capacity with an acceptance, and confirms the age with a sign-up', () => {
    expect(acceptanceRequestOf(current, 'Consumer')).toEqual({ CustomerLicenseVersion: '0.2', SignedUpAs: 'Consumer' })
    expect(acceptanceRequestOf(current, 'Business')).toEqual({
      CustomerLicenseVersion: '0.2',
      DataProcessingVersion: '0.1',
      SignedUpAs: 'Business',
    })
    expect(signUpRequestOf(current, 'Consumer')).toEqual({
      CustomerLicenseVersion: '0.2',
      SignedUpAs: 'Consumer',
      AgeConfirmed: true,
    })
    expect(signUpRequestOf(current, 'Business')).toEqual({
      CustomerLicenseVersion: '0.2',
      DataProcessingVersion: '0.1',
      SignedUpAs: 'Business',
      AgeConfirmed: true,
    })
    expect(acceptanceRequestOf(null, 'Business')).toBeUndefined()
    expect(signUpRequestOf(null, 'Consumer')).toBeUndefined()
  })
})

describe('hasAccepted', () => {
  const entry = (customerLicense: string, dataProcessing?: string): AgreementAcceptance => ({
    CustomerLicenseVersion: customerLicense,
    ...(dataProcessing ? { DataProcessingVersion: dataProcessing } : {}),
    AcceptedAt: '2026-11-30T10:00:00Z',
    Path: 'SignIn',
    SignedUpAs: dataProcessing ? 'Business' : 'Consumer',
  })

  it('needs both current versions in one acceptance of a business', () => {
    const business = (...agreements: AgreementAcceptance[]) => ({ Agreements: agreements, SignedUpAs: 'Business' })
    expect(hasAccepted(business(entry('0.1', '0.1'), entry('0.2', '0.1')), current)).toBe(true)
    expect(hasAccepted(business(entry('0.2', '0.0'), entry('0.1', '0.1')), current)).toBe(false)
    expect(hasAccepted({ Agreements: [] }, current)).toBe(false)
    expect(hasAccepted({}, current)).toBe(false)
    expect(hasAccepted(null, current)).toBe(false)
  })

  it('needs the current CLA of a private person, who accepts no DPA', () => {
    const consumer = (...agreements: AgreementAcceptance[]) => ({ Agreements: agreements, SignedUpAs: 'Consumer' })
    expect(hasAccepted(consumer(entry('0.2')), current)).toBe(true)
    expect(hasAccepted(consumer(entry('0.1')), current)).toBe(false)
  })

  it('asks a private person who switched to business for the DPA again', () => {
    // The switch is the latest acceptance: a business now, whose CLA-only acceptance doesn't count.
    expect(hasAccepted({ Agreements: [entry('0.2'), entry('0.2', '0.0')], SignedUpAs: 'Business' }, current)).toBe(
      false,
    )
  })
})

describe('the version line of a document', () => {
  it('names the date a version applies from while it is ahead, in the date format in effect', () => {
    applyDateFormat('d mmm yyyy')

    expect(versionLine({ ...current.CustomerLicense, EffectiveFrom: '2027-01-15' }, today)).toBe(
      'Version 0.2, applies from 15 Jan 2027',
    )
  })

  it('names no date that has come, nor one it cannot read', () => {
    expect(versionLine({ ...current.CustomerLicense, EffectiveFrom: '2026-12-01' }, today)).toBe('Version 0.2')
    expect(versionLine({ ...current.CustomerLicense, EffectiveFrom: '2026-11-30' }, today)).toBe('Version 0.2')
    expect(versionLine({ ...current.CustomerLicense, EffectiveFrom: 'soon' }, today)).toBe('Version 0.2')
    expect(versionLine(current.CustomerLicense, today)).toBe('Version 0.2')
  })
})

describe('the documents of a question', () => {
  it('lists the CLA and the DPA with their links for a business', () => {
    expect(agreementDocuments(current, 'Business', today)).toEqual([
      {
        label: 'Customer License Agreement',
        url: 'https://42for.software/legal/customer-license-agreement',
        line: 'Version 0.2',
      },
      {
        label: 'Data Processing Agreement',
        url: 'https://42for.software/legal/data-processing-agreement',
        line: 'Version 0.1',
      },
    ])
    expect(agreementDocuments(null, 'Business')).toEqual([])
  })

  it('lists the CLA and the Privacy Policy, a link without a version, for a private person', () => {
    expect(agreementDocuments(current, 'Consumer', today)).toEqual([
      {
        label: 'Customer License Agreement',
        url: 'https://42for.software/legal/customer-license-agreement',
        line: 'Version 0.2',
      },
      { label: 'Privacy Policy', url: 'https://42for.software/legal/privacy-policy' },
    ])
    // Without the deployment's privacy policy, the CLA alone.
    expect(agreementDocuments({ ...current, PrivacyPolicyUrl: undefined }, 'Consumer', today)).toEqual([
      {
        label: 'Customer License Agreement',
        url: 'https://42for.software/legal/customer-license-agreement',
        line: 'Version 0.2',
      },
    ])
  })
})

describe('an acceptance of the Account page', () => {
  const at = '2026-12-01T08:15:00Z'

  it('names the documents and the capacity, then when and how', () => {
    expect(
      acceptanceLines({
        CustomerLicenseVersion: '0.2',
        DataProcessingVersion: '0.1',
        AcceptedAt: at,
        Path: 'SwitchToBusiness',
        SignedUpAs: 'Business',
      }),
    ).toEqual({
      documents: 'Customer License Agreement 0.2 and Data Processing Agreement 0.1 as a business',
      when: `Accepted ${formatDateTime(new Date(at))} when you switched to business`,
    })
    expect(
      acceptanceLines({ CustomerLicenseVersion: '0.2', AcceptedAt: at, Path: 'Organization', SignedUpAs: 'Consumer' }),
    ).toEqual({
      documents: 'Customer License Agreement 0.2 as a private person',
      when: `Accepted ${formatDateTime(new Date(at))} when you created your organization`,
    })
  })

  it("names no capacity it doesn't know", () => {
    expect(
      acceptanceLines({
        CustomerLicenseVersion: '0.2',
        DataProcessingVersion: '0.1',
        AcceptedAt: at,
        Path: 'SignIn',
        SignedUpAs: 'Charity',
      }).documents,
    ).toBe('Customer License Agreement 0.2 and Data Processing Agreement 0.1')
  })
})
