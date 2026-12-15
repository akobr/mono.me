import { describe, expect, it } from 'vitest'
import type { CurrentAgreements } from '@42for.net/2splatform.sdk'
import {
  isSignUpComplete,
  signUpErrors,
  signUpLineSegments,
  signUpRequestOf,
  versionsOf,
  type SignUpLineSegment,
} from '@/utils/agreements'

// The agreements of the exhibition step: the line below the join, which follows the answer and takes its links from
// the deployment; what the join that creates the account sends for each capacity; and the two answers.

const current: Required<CurrentAgreements> = {
  CustomerLicense: { Version: '0.3', Url: 'https://legal.test/customer-license-agreement' },
  DataProcessing: { Version: '0.2', Url: 'https://legal.test/data-processing-agreement' },
  PrivacyPolicyUrl: 'https://legal.test/privacy-policy',
}

const withoutPolicy: CurrentAgreements = {
  CustomerLicense: current.CustomerLicense,
  DataProcessing: current.DataProcessing,
}

const text = (segments: SignUpLineSegment[]) => segments.map((segment) => segment.text).join('')
const links = (segments: SignUpLineSegment[]) =>
  segments.filter((segment) => segment.url !== undefined).map((segment) => [segment.text, segment.url])

describe('the line below the join', () => {
  it('names the Customer License Agreement alone until the person answered', () => {
    const line = signUpLineSegments(undefined, current)

    expect(text(line)).toBe('By joining the exhibition, you agree to the Customer License Agreement.')
    expect(links(line)).toEqual([['Customer License Agreement', 'https://legal.test/customer-license-agreement']])
  })

  it('names both agreements for a business', () => {
    const line = signUpLineSegments('Business', current)

    expect(text(line)).toBe(
      'By joining the exhibition, you agree to the Customer License Agreement and the Data Processing Agreement.',
    )
    expect(links(line)).toEqual([
      ['Customer License Agreement', 'https://legal.test/customer-license-agreement'],
      ['Data Processing Agreement', 'https://legal.test/data-processing-agreement'],
    ])
  })

  it('names the Customer License Agreement for a private person, and says where the Privacy Policy is', () => {
    const line = signUpLineSegments('Consumer', current)

    expect(text(line)).toBe(
      'By joining the exhibition, you agree to the Customer License Agreement. The Privacy Policy says how we handle your personal data.',
    )
    expect(links(line)).toEqual([
      ['Customer License Agreement', 'https://legal.test/customer-license-agreement'],
      ['Privacy Policy', 'https://legal.test/privacy-policy'],
    ])
  })

  it('leaves the sentence about the Privacy Policy out when the deployment names none', () => {
    expect(text(signUpLineSegments('Consumer', withoutPolicy))).toBe(
      'By joining the exhibition, you agree to the Customer License Agreement.',
    )
    // A business never reads it: the Data Processing Agreement covers its data.
    expect(text(signUpLineSegments('Business', current))).not.toContain('Privacy Policy')
  })

  it('is one sentence part after another: every document is a part of its own, with its link', () => {
    expect(signUpLineSegments('Business', current)).toEqual([
      { text: 'By joining the exhibition, you agree to the ' },
      { text: 'Customer License Agreement', url: 'https://legal.test/customer-license-agreement' },
      { text: ' and the ' },
      { text: 'Data Processing Agreement', url: 'https://legal.test/data-processing-agreement' },
      { text: '.' },
    ])
  })
})

describe('what the join that creates the account sends', () => {
  it('is both versions for a business, with the capacity and the age', () => {
    expect(signUpRequestOf(current, 'Business')).toEqual({
      CustomerLicenseVersion: '0.3',
      DataProcessingVersion: '0.2',
      SignedUpAs: 'Business',
      AgeConfirmed: true,
    })
  })

  it('is the version of the Customer License Agreement alone for a private person', () => {
    expect(signUpRequestOf(current, 'Consumer')).toEqual({
      CustomerLicenseVersion: '0.3',
      SignedUpAs: 'Consumer',
      AgeConfirmed: true,
    })
  })

  it('names the versions that the deployment has now', () => {
    const next: CurrentAgreements = {
      ...current,
      CustomerLicense: { ...current.CustomerLicense, Version: '0.4' },
      DataProcessing: { ...current.DataProcessing, Version: '0.5' },
    }

    expect(versionsOf(next, 'Business')).toEqual({ CustomerLicenseVersion: '0.4', DataProcessingVersion: '0.5' })
    expect(versionsOf(next, 'Consumer')).toEqual({ CustomerLicenseVersion: '0.4' })
  })
})

describe('the answers to the question', () => {
  it('are complete with a capacity and the age, and not before', () => {
    expect(isSignUpComplete({ ageConfirmed: false })).toBe(false)
    expect(isSignUpComplete({ signedUpAs: 'Business', ageConfirmed: false })).toBe(false)
    expect(isSignUpComplete({ ageConfirmed: true })).toBe(false)
    expect(isSignUpComplete({ signedUpAs: 'Business', ageConfirmed: true })).toBe(true)
    expect(isSignUpComplete({ signedUpAs: 'Consumer', ageConfirmed: true })).toBe(true)
  })

  it('have an error each while they are missing', () => {
    expect(signUpErrors({ ageConfirmed: false })).toEqual({
      signedUpAs: 'Choose how you sign up.',
      age: 'Confirm that you are at least 18.',
    })
    expect(signUpErrors({ signedUpAs: 'Consumer', ageConfirmed: false })).toEqual({
      age: 'Confirm that you are at least 18.',
    })
    expect(signUpErrors({ ageConfirmed: true })).toEqual({ signedUpAs: 'Choose how you sign up.' })
    expect(signUpErrors({ signedUpAs: 'Business', ageConfirmed: true })).toEqual({})
  })
})
