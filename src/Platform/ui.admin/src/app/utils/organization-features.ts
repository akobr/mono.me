import {
  featureNotInPlanCode,
  featureNotOfferedCode,
  hasErrorCode,
  type FeatureState,
  type OrganizationFeatures,
  type OrganizationPlanState,
} from '@42for.net/2splatform.sdk'
import { formatDate } from '@/utils/dates'

// The type of an organization, its plan and the features it can use (424-458, docs/Platform/Storyteller/plans.md), in
// the words of the admin UI. The API decides them; a state or a type that this build doesn't know says nothing.

export type OrganizationType = 'Personal' | 'Commercial'

export const organizationTypes: Readonly<Record<OrganizationType, { label: string; description: string }>> = {
  Personal: { label: 'Personal', description: 'For yourself, outside any business. You can have one.' },
  Commercial: { label: 'Commercial', description: 'For a company, a sole trader, or your employer.' },
}

const isOrganizationType = (type: unknown): type is OrganizationType => type === 'Personal' || type === 'Commercial'

/** The type the API answered; undefined for one this build doesn't know. */
export const organizationTypeOf = (type: string | null | undefined): OrganizationType | undefined =>
  isOrganizationType(type) ? type : undefined

/** The question of the dialog "New organization". */
export const organizationTypeTexts = {
  legend: 'Type',
  /** Below the choices of a private person, before the link to the account page. */
  needsBusiness: 'You signed up as a private person. For a commercial organization,',
  switchLink: 'switch your account to business',
} as const

/** "Switch to commercial" on the page of a personal organization. */
export const switchToCommercialTexts = {
  title: 'Switch to commercial',
  /** What the switch is for, next to its button. */
  hint: 'Is this organization for a business?',
  /** The same place for a private person, before the link to the account page. */
  needsBusiness: 'Is this organization for a business? You signed up as a private person, so first',
  switchLink: 'switch your account to business',
  /** Said while a plan decides: a plan is only for organizations of its type, and the free one may include less. */
  freePlan:
    'Its personal plan ends. Then it has the free commercial plan, until the operator of the platform gives it another one. That plan can include less: nothing new can use what is missing, and machines of a missing kind, for example federated machines, stop working after a while.',
  final: 'Only the operator of the platform can change a commercial organization back to a personal one.',
  failed: 'The organization is still personal',
  /** Without an answer the change may be made or not. */
  unanswered: 'The API did not answer; the organization may be commercial already',
  description: (organization: string) => `${organization} becomes a commercial organization.`,
  done: (organization: string) => `${organization} is a commercial organization now`,
} as const

const featureLabels: Readonly<Record<string, string>> = {
  ApiKeys: 'Machines with an API key',
  ClientCredentials: 'Machines with client credentials',
  FederatedMachines: 'Federated machines',
  Certificates: 'Machines with a certificate',
  Hsm: 'HSM secrets',
  Byok: 'BYOK secrets',
  Hyok: 'HYOK secrets',
  ExternalStores: 'External secret stores',
  Sso: 'Single sign-on',
}

/** The name of a feature in a list; a feature this build doesn't know keeps the name of the API. */
export const featureLabel = (name: string | undefined): string => (name && featureLabels[name]) || name || 'Unknown'

/** Whether nothing new can use the feature, kind or level: the API would refuse it with a 409. */
export const isRestricted = (state: FeatureState | undefined): boolean =>
  state?.State === 'NotOffered' || state?.State === 'NotInPlan'

/**
 * Why a feature, credential kind or secret level can't be chosen, for the text next to a disabled control; undefined
 * for one that can, and for one nothing is known about.
 */
export function featureReason(state: FeatureState | undefined): string | undefined {
  switch (state?.State) {
    case 'NotOffered':
      return "This deployment doesn't offer it."
    case 'NotInPlan':
      return state.IsAddOn
        ? "The plan of the organization doesn't include it, but the operator of the platform can add it."
        : "The plan of the organization doesn't include it."
    default:
      return undefined
  }
}

/** Whether the API refused something that the deployment doesn't offer or the plan doesn't include. */
export const isFeatureRefusal = (error: unknown): boolean =>
  hasErrorCode(error, featureNotOfferedCode) || hasErrorCode(error, featureNotInPlanCode)

/** The last day of the machines of a feature that is not in the plan; undefined when the API names none. */
const lastDay = (state: FeatureState | undefined) =>
  state?.State === 'NotInPlan' && state.WorksUntil ? new Date(state.WorksUntil) : undefined

/** Until when the machines of a feature that is not in the plan go on; undefined when the API names no day. */
export function worksUntilText(state: FeatureState | undefined, now: Date = new Date()): string | undefined {
  const end = lastDay(state)
  if (!end) {
    return undefined
  }
  return end > now
    ? `Existing machines work until ${formatDate(end)}.`
    : `Existing machines stopped working on ${formatDate(end)}.`
}

/** The same next to the machines themselves, or to the one that is shown. */
export function machinesEndText(
  state: FeatureState | undefined,
  single = false,
  now: Date = new Date(),
): string | undefined {
  const end = lastDay(state)
  if (!end) {
    return undefined
  }
  const [subject, work, stop] = single ? ['This machine', 'works', 'it stops'] : ['These machines', 'work', 'they stop']
  return end > now
    ? `${subject} ${work} until ${formatDate(end)}, then ${stop}.`
    : `${subject} stopped working on ${formatDate(end)}.`
}

// A project keeps a machine kind or a secret level that nothing new can use any more (424-458): it can only be turned
// off, because the API takes it back only once the deployment offers it and the plan includes it.

/** Next to a machine kind that the project has and the deployment turned off; no save takes it away. */
export const turnedOffKindText =
  "This deployment turned it off, so its machines don't work now. The project keeps it, and they work again once it is offered again."

const notAgainText = "If you turn it off and save, you can't turn it on again."

const sentences = (...parts: (string | false | undefined)[]) => parts.filter(Boolean).join(' ')

/** Next to an enabled machine kind that no new machine can have; undefined for any other. */
export function enabledKindText(state: FeatureState | undefined, now?: Date): string | undefined {
  const reason = featureReason(state)
  return reason && sentences(reason, worksUntilText(state, now), notAgainText)
}

/** What becomes of the secrets that a level has already. */
const existingSecretsText = (state: FeatureState | undefined) =>
  state?.State === 'NotOffered'
    ? 'Its secrets are kept, but none can be read or written now.'
    : 'Its secrets keep working, but no new secret can have it.'

/**
 * Next to an allowed secret level that no new secret can have; undefined for any other. Only who can change the policy
 * reads that there is no way back.
 */
export function allowedLevelText(state: FeatureState | undefined, editable: boolean): string | undefined {
  const reason = featureReason(state)
  return reason && sentences(reason, existingSecretsText(state), editable && notAgainText)
}

/**
 * On the card of what a level needs, its key or its recipients: `isAllowed` when the project may have secrets of the
 * level, `hasSaved` when there is a key or a recipient.
 */
export function levelCardText(
  state: FeatureState | undefined,
  { isAllowed, hasSaved }: { isAllowed: boolean; hasSaved: boolean },
): string | undefined {
  const reason = featureReason(state)
  return (
    reason && sentences(reason, isAllowed ? existingSecretsText(state) : hasSaved && 'What is saved here stays.')
  )
}

/** A line of the section "Plan and features". */
export interface FeatureLine {
  name: string
  label: string
  status: string
  color: 'success' | 'primary' | 'neutral'
  /** The end of the feature, that it can be added, or until when its machines go on. */
  details: string[]
}

const endText = (expiresAt: string | null | undefined) =>
  expiresAt ? [`Ends on ${formatDate(new Date(expiresAt))}.`] : []

/**
 * One line per feature, in the order of the API, without the ones whose state this build doesn't know, and without the
 * ones that the deployment doesn't offer when it hides them (424-607).
 */
export function featureLines(
  features: OrganizationFeatures | undefined,
  { now = new Date(), showNotOffered = true }: { now?: Date; showNotOffered?: boolean } = {},
): FeatureLine[] {
  const hasPlan = planTitle(features?.Plan) !== undefined || features?.Plan?.State === 'Unknown'
  return (features?.Features ?? []).flatMap((state): FeatureLine[] => {
    const line = { name: state.Name ?? '', label: featureLabel(state.Name) }
    switch (state.State) {
      case 'Available':
        return [
          {
            ...line,
            status: state.IsAddOn ? 'Add-on' : hasPlan ? 'Included' : 'Available',
            color: state.IsAddOn ? 'primary' : 'success',
            details: endText(state.ExpiresAt),
          },
        ]
      case 'NotInPlan': {
        const until = worksUntilText(state, now)
        return [
          {
            ...line,
            status: 'Not in the plan',
            color: 'neutral',
            details: [...(state.IsAddOn ? ['Can be added.'] : []), ...(until ? [until] : [])],
          },
        ]
      }
      case 'NotOffered':
        return showNotOffered ? [{ ...line, status: 'Not offered', color: 'neutral', details: [] }] : []
      default:
        return []
    }
  })
}

/** The name people see of the plan; undefined while no plan decides, or while none can be read. */
export const planTitle = (plan: OrganizationPlanState | undefined): string | undefined =>
  plan?.State === 'Current' || plan?.State === 'LastKnown' ? plan.Title || plan.Name || undefined : undefined

/** What the section "Plan and features" says about the plan. */
export interface PlanSummary {
  heading: string
  /** "Business"; undefined without a plan, or while none can be read. */
  title?: string
  /** "Ends on 2027-08-24." */
  end?: string
  /** What people should know: the plan can't be read, or no plan decides. */
  note?: string
  /** What people can do about it. */
  help?: string
  isUnread: boolean
}

const planTexts = {
  heading: 'Plan and features',
  headingWithoutPlan: 'Features',
  none: 'No plan limits this organization: it can use everything that this deployment offers.',
  lastKnown: "The plan can't be read now, so the last known one decides.",
  unknown:
    "The plan can't be read now. Until it can, anything new follows the free plan, and what exists keeps working.",
  help: 'To change the plan or to add a feature, ask the operator of the platform.',
} as const

/**
 * The plan of an organization in words. Undefined when there is nothing to say: no answer, or a state this build
 * doesn't know.
 */
export function planSummary(features: OrganizationFeatures | undefined): PlanSummary | undefined {
  const plan = features?.Plan
  const title = planTitle(plan)
  if (title) {
    return {
      heading: planTexts.heading,
      title,
      end: endText(plan?.ExpiresAt)[0],
      note: plan?.State === 'LastKnown' ? planTexts.lastKnown : undefined,
      help: planTexts.help,
      isUnread: plan?.State === 'LastKnown',
    }
  }
  switch (plan?.State) {
    case 'LastKnown':
    case 'Unknown':
      return { heading: planTexts.heading, note: planTexts.unknown, isUnread: true }
    case 'None':
      return { heading: planTexts.headingWithoutPlan, note: planTexts.none, isUnread: false }
    default:
      return undefined
  }
}
