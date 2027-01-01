import { describe, expect, it } from 'vitest'
import { StorytellerError, type FeatureState, type OrganizationFeatures } from '@42for.net/2splatform.sdk'
import { formatDate } from '@/utils/dates'
import {
  allowedLevelText,
  enabledKindText,
  featureLabel,
  featureLines,
  featureReason,
  isFeatureRefusal,
  isRestricted,
  levelCardText,
  machinesEndText,
  organizationTypeOf,
  planSummary,
  worksUntilText,
} from '@/utils/organization-features'

// The words about the type, the plan and the features of an organization (424-458).

const now = new Date('2027-01-10T12:00:00Z')
/** The day of noon UTC on this date, in the time zone of the machine that runs the test. */
const shown = (date: string) => formatDate(new Date(`${date}T12:00:00Z`))
const available: FeatureState = { Name: 'Byok', State: 'Available', IsAddOn: false }
const notOffered: FeatureState = { Name: 'Hyok', State: 'NotOffered', IsAddOn: false }
const notInPlan: FeatureState = { Name: 'Certificates', State: 'NotInPlan', IsAddOn: false }
const addable: FeatureState = { Name: 'Hsm', State: 'NotInPlan', IsAddOn: true }
const unknown: FeatureState = { Name: 'Byok', State: 'Paused', IsAddOn: false }

const answer = (plan: OrganizationFeatures['Plan'], ...features: FeatureState[]): OrganizationFeatures => ({
  Organization: 'acme',
  Type: 'Commercial',
  Plan: plan,
  Features: features,
})

describe('the type of an organization', () => {
  it('is one that this build knows, or nothing', () => {
    expect(organizationTypeOf('Personal')).toBe('Personal')
    expect(organizationTypeOf('Commercial')).toBe('Commercial')
    expect(organizationTypeOf('Charity')).toBeUndefined()
    expect(organizationTypeOf(undefined)).toBeUndefined()
  })
})

describe('the reason of a feature', () => {
  it('says why it can not be chosen', () => {
    expect(featureReason(notOffered)).toBe("This deployment doesn't offer it.")
    expect(featureReason(notInPlan)).toBe("The plan of the organization doesn't include it.")
    expect(featureReason(addable)).toBe(
      "The plan of the organization doesn't include it, but the operator of the platform can add it.",
    )
    expect([notOffered, notInPlan, addable].every(isRestricted)).toBe(true)
  })

  it.each([
    ['available', available],
    ['in a state this build does not know', unknown],
    ['not known', undefined],
  ])('says nothing, and restricts nothing, about one that is %s', (_case, state) => {
    expect(featureReason(state)).toBeUndefined()
    expect(isRestricted(state)).toBe(false)
    expect(worksUntilText(state, now)).toBeUndefined()
  })

  it('names the last day of the existing machines, ahead or past', () => {
    expect(worksUntilText({ ...notInPlan, WorksUntil: '2027-03-01T12:00:00Z' }, now)).toBe(
      `Existing machines work until ${shown('2027-03-01')}.`,
    )
    expect(worksUntilText({ ...notInPlan, WorksUntil: '2027-01-02T12:00:00Z' }, now)).toBe(
      `Existing machines stopped working on ${shown('2027-01-02')}.`,
    )
    expect(worksUntilText(notInPlan, now)).toBeUndefined()
  })
})

describe('what a project keeps although nothing new can use it', () => {
  const ahead = { ...notInPlan, WorksUntil: '2027-03-01T12:00:00Z' }
  const past = { ...notInPlan, WorksUntil: '2027-01-02T12:00:00Z' }

  it('is an enabled kind that can only be turned off', () => {
    expect(enabledKindText(ahead, now)).toBe(
      `The plan of the organization doesn't include it. Existing machines work until ${shown('2027-03-01')}. If you turn it off and save, you can't turn it on again.`,
    )
    expect(enabledKindText(past, now)).toContain(`Existing machines stopped working on ${shown('2027-01-02')}.`)
    expect(enabledKindText(notOffered, now)).toBe(
      "This deployment doesn't offer it. If you turn it off and save, you can't turn it on again.",
    )
  })

  it('is an allowed level, whose secrets go on without the plan and stop without the deployment', () => {
    expect(allowedLevelText(notInPlan, true)).toBe(
      "The plan of the organization doesn't include it. Its secrets keep working, but no new secret can have it. If you turn it off and save, you can't turn it on again.",
    )
    expect(allowedLevelText(notOffered, false)).toBe(
      "This deployment doesn't offer it. Its secrets are kept, but none can be read or written now.",
    )
  })

  it('is the key or the recipients of a level', () => {
    expect(levelCardText(notInPlan, { isAllowed: true, hasSaved: true })).toBe(
      "The plan of the organization doesn't include it. Its secrets keep working, but no new secret can have it.",
    )
    expect(levelCardText(notOffered, { isAllowed: false, hasSaved: true })).toBe(
      "This deployment doesn't offer it. What is saved here stays.",
    )
    expect(levelCardText(notOffered, { isAllowed: false, hasSaved: false })).toBe("This deployment doesn't offer it.")
  })

  it('is the machines of a kind, with their last day', () => {
    expect(machinesEndText(ahead, false, now)).toBe(`These machines work until ${shown('2027-03-01')}, then they stop.`)
    expect(machinesEndText(ahead, true, now)).toBe(`This machine works until ${shown('2027-03-01')}, then it stops.`)
    expect(machinesEndText(past, false, now)).toBe(`These machines stopped working on ${shown('2027-01-02')}.`)
    expect(machinesEndText(past, true, now)).toBe(`This machine stopped working on ${shown('2027-01-02')}.`)
    expect(machinesEndText(notInPlan, false, now)).toBeUndefined()
  })

  it.each([
    ['available', available],
    ['in a state this build does not know', unknown],
    ['not known', undefined],
  ])('is nothing to talk about when it is %s', (_case, state) => {
    expect(enabledKindText(state, now)).toBeUndefined()
    expect(allowedLevelText(state, true)).toBeUndefined()
    expect(levelCardText(state, { isAllowed: true, hasSaved: true })).toBeUndefined()
    expect(machinesEndText(state, false, now)).toBeUndefined()
  })
})

describe('a refusal of the API', () => {
  const refusal = (errorCode: string) => new StorytellerError({ status: 409, errorCode, message: 'No.' })

  it('is about a feature by its code', () => {
    expect(isFeatureRefusal(refusal('FeatureNotOffered'))).toBe(true)
    expect(isFeatureRefusal(refusal('FeatureNotInPlan'))).toBe(true)
    expect(isFeatureRefusal(refusal('ProtectionNotAllowed'))).toBe(false)
    expect(isFeatureRefusal(new Error('FeatureNotInPlan'))).toBe(false)
  })
})

describe('the lines of the features', () => {
  it('say the state, the add-on and the end of each', () => {
    const lines = featureLines(
      answer(
        { State: 'Current', Title: 'Business' },
        { Name: 'ApiKeys', State: 'Available', IsAddOn: false },
        { ...available, ExpiresAt: '2027-08-24T12:00:00Z' },
        { Name: 'Hyok', State: 'Available', IsAddOn: true, ExpiresAt: '2027-04-01T12:00:00Z' },
        { ...notInPlan, WorksUntil: '2027-03-01T12:00:00Z' },
        addable,
        { Name: 'Sso', State: 'NotOffered', IsAddOn: false },
        unknown,
      ),
      { now },
    )
    expect(lines.map((line) => [line.label, line.status, line.details.join(' ')])).toEqual([
      ['Machines with an API key', 'Included', ''],
      ['BYOK secrets', 'Included', `Ends on ${shown('2027-08-24')}.`],
      ['HYOK secrets', 'Add-on', `Ends on ${shown('2027-04-01')}.`],
      ['Machines with a certificate', 'Not in the plan', `Existing machines work until ${shown('2027-03-01')}.`],
      ['HSM secrets', 'Not in the plan', 'Can be added.'],
      ['Single sign-on', 'Not offered', ''],
    ])
  })

  it('call a feature available when no plan includes it', () => {
    expect(featureLines(answer({ State: 'None' }, available)).map((line) => line.status)).toEqual(['Available'])
  })

  it('leave out what the deployment does not offer when it hides that, and never what the plan lacks', () => {
    const features = answer(
      { State: 'Current', Title: 'Business' },
      available,
      notInPlan,
      addable,
      { Name: 'Sso', State: 'NotOffered', IsAddOn: false },
    )
    const statuses = (showNotOffered?: boolean) => featureLines(features, { showNotOffered }).map((line) => line.status)

    expect(statuses()).toEqual(['Included', 'Not in the plan', 'Not in the plan', 'Not offered'])
    expect(statuses(true)).toEqual(statuses())
    expect(statuses(false)).toEqual(['Included', 'Not in the plan', 'Not in the plan'])
  })

  it('keep the name of a feature this build does not know', () => {
    expect(featureLabel('QuantumKeys')).toBe('QuantumKeys')
    expect(featureLines(undefined)).toEqual([])
  })
})

describe('the plan in words', () => {
  it('has its title and its end', () => {
    expect(
      planSummary(answer({ State: 'Current', Name: 'CommercialBusiness', Title: 'Business', ExpiresAt: '2027-08-24T12:00:00Z' })),
    ).toEqual({
      heading: 'Plan and features',
      title: 'Business',
      end: `Ends on ${shown('2027-08-24')}.`,
      note: undefined,
      help: 'To change the plan or to add a feature, ask the operator of the platform.',
      isUnread: false,
    })
    // a definition without a title
    expect(planSummary(answer({ State: 'Current', Name: 'CommercialBusiness' }))?.title).toBe('CommercialBusiness')
  })

  it('says that the last known plan decides, or that none can be read', () => {
    expect(planSummary(answer({ State: 'LastKnown', Title: 'Business' }))).toMatchObject({
      title: 'Business',
      note: "The plan can't be read now, so the last known one decides.",
      isUnread: true,
    })
    const note =
      "The plan can't be read now. Until it can, anything new follows the free plan, and what exists keeps working."
    expect(planSummary(answer({ State: 'Unknown' }))).toMatchObject({ note, isUnread: true })
    expect(planSummary(answer({ State: 'LastKnown' }))).toMatchObject({ note, isUnread: true })
  })

  it('is only the features without a plan, and nothing without an answer that this build knows', () => {
    // also when the deployment offers every feature
    for (const features of [[available, notOffered], [available]]) {
      expect(planSummary(answer({ State: 'None' }, ...features))).toEqual({
        heading: 'Features',
        note: 'No plan limits this organization: it can use everything that this deployment offers.',
        isUnread: false,
      })
    }
    expect(planSummary(answer({ State: 'Suspended' }, notOffered))).toBeUndefined()
    expect(planSummary(undefined)).toBeUndefined()
  })
})
