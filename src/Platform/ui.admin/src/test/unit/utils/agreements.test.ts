import { afterEach, describe, expect, it } from 'vitest'
import type { CurrentAgreements } from '@42for.net/2splatform.sdk'
import {
  acceptancePaths,
  agreementDocuments,
  agreementLabels,
  agreementsCardTexts,
  agreementsDialogTexts,
  hasAccepted,
  versionLine,
  versionsOf,
} from '@/utils/agreements'
import { applyDateFormat } from '@/utils/dates'

// The texts and helpers of the agreements (424-279): the versions come from the API, the wording from this file.

const current: CurrentAgreements = {
  CustomerLicense: { Version: '0.2', Url: 'https://42for.software/legal/customer-license-agreement' },
  DataProcessing: { Version: '0.1', Url: 'https://42for.software/legal/data-processing-agreement' },
}
const today = new Date(2026, 11, 1, 12)

afterEach(() => applyDateFormat('yyyy-mm-dd'))

describe('the texts of the agreements', () => {
  it('name the two documents as the wizard does', () => {
    expect(agreementLabels).toEqual({
      customerLicense: 'Customer License Agreement',
      dataProcessing: 'Data Processing Agreement',
    })
  })

  it('ask a first acceptance and a change apart', () => {
    expect(agreementsDialogTexts).toMatchObject({
      firstTitle: 'Accept the agreements',
      changedTitle: 'Our agreements changed',
      accept: 'Accept and continue',
      signOut: 'Sign out',
    })
    expect(agreementsCardTexts).toEqual({ heading: 'Agreements', none: "You haven't accepted the agreements yet." })
  })

  it('say how an account accepted, by the paths of the API', () => {
    expect(acceptancePaths).toEqual({
      Organization: 'when you created your organization',
      Exhibition: 'when you joined the exhibition',
      SignIn: 'when you signed in',
    })
  })
})

describe('versionsOf', () => {
  it('sends the versions a screen shows, and none for a deployment that asks for none', () => {
    expect(versionsOf(current)).toEqual({ CustomerLicenseVersion: '0.2', DataProcessingVersion: '0.1' })
    expect(versionsOf(null)).toBeUndefined()
    expect(versionsOf(undefined)).toBeUndefined()
  })
})

describe('hasAccepted', () => {
  const entry = (customerLicense: string, dataProcessing: string) => ({
    CustomerLicenseVersion: customerLicense,
    DataProcessingVersion: dataProcessing,
    AcceptedAt: '2026-11-30T10:00:00Z',
    Path: 'SignIn',
  })

  it('needs both current versions in one acceptance', () => {
    expect(hasAccepted({ Agreements: [entry('0.1', '0.1'), entry('0.2', '0.1')] }, current)).toBe(true)
    expect(hasAccepted({ Agreements: [entry('0.2', '0.0'), entry('0.1', '0.1')] }, current)).toBe(false)
    expect(hasAccepted({ Agreements: [] }, current)).toBe(false)
    expect(hasAccepted({}, current)).toBe(false)
    expect(hasAccepted(null, current)).toBe(false)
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

  it('lists both documents with their links', () => {
    expect(agreementDocuments(current, today)).toEqual([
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
    expect(agreementDocuments(null)).toEqual([])
  })
})
