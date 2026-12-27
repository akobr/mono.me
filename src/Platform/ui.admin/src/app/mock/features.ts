import type {
  FeatureState,
  KeyValueProtection,
  MachineCredentialKind,
  OrganizationFeatures,
  OrganizationPlanState,
} from '@42for.net/2splatform.sdk'
import { featureNotInPlanCode, featureNotOfferedCode } from '@42for.net/2splatform.sdk'
import type { MockDb } from './db'
import { organizationTypeOf, type MockOrganizationType } from './organization-types'

// What an organization can use (424-458), with the rules of the API: PlatformFeatures, PlanEvaluation and FeatureErrors
// of Backend.Core, OrganizationFeatureStates of the API. The answer of GET …/features and the refusals of the other
// handlers read the same state here, so they never disagree.

/** The features that a plan decides. API keys are in every plan, client credentials are a matter of the deployment. */
export type PlannedFeature = 'FederatedMachines' | 'Certificates' | 'Hsm' | 'Byok' | 'Hyok' | 'ExternalStores' | 'Sso'
type PlatformFeature = 'ApiKeys' | 'ClientCredentials' | PlannedFeature

const allFeatures: PlatformFeature[] = [
  'ApiKeys',
  'ClientCredentials',
  'FederatedMachines',
  'Certificates',
  'Hsm',
  'Byok',
  'Hyok',
  'ExternalStores',
  'Sso',
]
const plannedFeatures = allFeatures.slice(2) as PlannedFeature[]

const featureOfKind: Record<MachineCredentialKind, PlatformFeature> = {
  ApiKey: 'ApiKeys',
  Certificate: 'Certificates',
  CertificateAndApiKey: 'Certificates',
  ClientCredentials: 'ClientCredentials',
  Federated: 'FederatedMachines',
}
const kinds = Object.keys(featureOfKind) as MachineCredentialKind[]

/** The secret levels a deployment can turn off and a plan can leave out; Standard is always there. */
export type PlannedLevel = Extract<PlannedFeature, KeyValueProtection>
const plannedLevels: PlannedLevel[] = ['Hsm', 'Byok', 'Hyok']
const isPlannedLevel = (level: KeyValueProtection): level is PlannedLevel =>
  (plannedLevels as KeyValueProtection[]).includes(level)

interface PlanDefinition {
  Title: string
  OrganizationType: MockOrganizationType
  Included: PlannedFeature[]
  /** What can be added to the plan. */
  AddOns: PlannedFeature[]
}

/** The plans of the data set `plans` (DbCreator, rst.storyteller). */
export const planDefinitions = {
  PersonalFree: { Title: 'Free', OrganizationType: 'Personal', Included: ['FederatedMachines'], AddOns: [] },
  PersonalPlus: {
    Title: 'Plus',
    OrganizationType: 'Personal',
    Included: ['FederatedMachines', 'Certificates', 'Byok'],
    AddOns: ['ExternalStores'],
  },
  CommercialFree: { Title: 'Free', OrganizationType: 'Commercial', Included: [], AddOns: [] },
  CommercialStarter: {
    Title: 'Starter',
    OrganizationType: 'Commercial',
    Included: ['FederatedMachines'],
    AddOns: [],
  },
  CommercialBusiness: {
    Title: 'Business',
    OrganizationType: 'Commercial',
    Included: ['FederatedMachines', 'Certificates', 'Byok', 'Hyok'],
    AddOns: ['Hsm', 'Sso', 'ExternalStores'],
  },
} as const satisfies Record<string, PlanDefinition>
export type PlanName = keyof typeof planDefinitions

/** What the operator assigned to an organization (usg.{organization}.storyteller), and what the API knows about it. */
export interface MockPlan {
  /** Without a plan, after its end, or with one of the other type, the organization has the free plan of its type. */
  Plan?: PlanName
  ExpiresAt?: string
  AddOns?: Partial<Record<PlannedFeature, { ExpiresAt?: string }>>
  /**
   * When the plans were introduced: no plan decides before, and the machines of a feature that the organization never
   * had work for 60 days from then.
   */
  IntroducedAt: string
  /** When a feature ended that the organization had before. */
  EndedAt?: Partial<Record<PlannedFeature, string>>
  /**
   * The plan can't be read: this one is the last known plan, which decides with the ends it had and never becomes the
   * free one, or nothing is known about the organization.
   */
  State?: 'LastKnown' | 'Unknown'
}

interface EvaluatedFeature {
  included: boolean
  addOn: boolean
  expiresAt?: string
  worksUntil?: string
}

interface EvaluatedPlan {
  state: OrganizationPlanState
  features: Record<PlannedFeature, EvaluatedFeature>
}

const graceDays = 60
const hasPassed = (time: string | undefined) => time !== undefined && Date.parse(time) <= Date.now()
const latest = (times: (string | undefined)[]) =>
  Math.max(...times.filter((time) => time !== undefined).map((time) => Date.parse(time)))
const toIso = (time: number) => new Date(time).toISOString()

const organizationOf = (accessPointKey: string) => accessPointKey.split('.')[0]!

/** The plan of an organization now; undefined for one without: no plan decides, and it has every feature. */
function evaluatePlan(db: MockDb, organization: string): EvaluatedPlan | undefined {
  const plan = db.plans?.[organization]
  if (!plan || !hasPassed(plan.IntroducedAt)) {
    return undefined
  }
  const type = organizationTypeOf(db, organization)
  const free: PlanDefinition = planDefinitions[`${type}Free`]
  if (plan.State === 'Unknown') {
    return {
      state: { State: 'Unknown' },
      features: byFeature((name) => ({ included: free.Included.includes(name), addOn: false })),
    }
  }

  const isLastKnown = plan.State === 'LastKnown'
  const named: PlanDefinition | undefined = plan.Plan && planDefinitions[plan.Plan]
  const assigned = isLastKnown || named?.OrganizationType === type ? named : undefined
  const isAssigned = assigned !== undefined && (isLastKnown || !hasPassed(plan.ExpiresAt))
  const current = isAssigned ? assigned : free
  const planEnd = isAssigned ? plan.ExpiresAt : undefined

  return {
    state: {
      State: plan.State ?? 'Current',
      Name: isAssigned ? plan.Plan : `${type}Free`,
      Title: current.Title,
      ExpiresAt: isLastKnown ? undefined : planEnd,
    },
    features: byFeature((name) => {
      const inPlan = current.Included.includes(name) && !hasPassed(planEnd)
      const added = plan.AddOns?.[name]
      const isAdded = added !== undefined && !hasPassed(added.ExpiresAt)
      if (inPlan || isAdded) {
        // With both, the feature ends with the later of the two.
        const ends = [...(inPlan ? [planEnd] : []), ...(isAdded ? [added.ExpiresAt] : [])]
        return {
          included: true,
          addOn: !inPlan && !isLastKnown,
          expiresAt: ends.includes(undefined) ? undefined : toIso(latest(ends)),
        }
      }
      const ended = latest([
        plan.IntroducedAt,
        plan.EndedAt?.[name],
        assigned?.Included.includes(name) ? plan.ExpiresAt : undefined,
        added?.ExpiresAt,
      ])
      return {
        included: false,
        addOn: current.AddOns.includes(name) && !isLastKnown,
        worksUntil: toIso(ended + graceDays * 86_400_000),
      }
    }),
  }
}

const byFeature = (evaluate: (name: PlannedFeature) => EvaluatedFeature) =>
  Object.fromEntries(plannedFeatures.map((name) => [name, evaluate(name)])) as Record<PlannedFeature, EvaluatedFeature>

/** Remembers when each feature ended that a change of the organization takes away, as the API does. */
export function endLostFeatures(db: MockDb, organization: string, change: () => void): void {
  const before = evaluatePlan(db, organization)
  change()
  const after = evaluatePlan(db, organization)
  if (before && after) {
    const plan = db.plans![organization]!
    for (const name of plannedFeatures) {
      if (before.features[name].included && !after.features[name].included) {
        ;(plan.EndedAt ??= {})[name] = new Date().toISOString()
      }
    }
  }
}

const isKindOffered = (db: MockDb, kind: MachineCredentialKind) => !db.turnedOffCredentialKinds?.includes(kind)
const isLevelOffered = (db: MockDb, level: KeyValueProtection) =>
  !isPlannedLevel(level) || !db.turnedOffProtections?.includes(level)

const isPlanned = (feature: PlatformFeature | undefined): feature is PlannedFeature =>
  (plannedFeatures as (PlatformFeature | undefined)[]).includes(feature)

function stateOf(
  name: string,
  feature: PlatformFeature | undefined,
  offered: boolean,
  plan: EvaluatedPlan | undefined,
): FeatureState {
  if (!offered) {
    return { Name: name, State: 'NotOffered', IsAddOn: false }
  }
  const found = isPlanned(feature) ? plan?.features[feature] : undefined
  if (!found) {
    return { Name: name, State: 'Available', IsAddOn: false }
  }
  if (found.included) {
    return { Name: name, State: 'Available', IsAddOn: found.addOn, ExpiresAt: found.expiresAt }
  }
  // Existing secrets go on without an end, so only the machines have a last day.
  const isOfMachines = feature === 'FederatedMachines' || feature === 'Certificates'
  return {
    Name: name,
    State: 'NotInPlan',
    IsAddOn: found.addOn,
    WorksUntil: isOfMachines ? found.worksUntil : undefined,
  }
}

/** GET v1/access/points/{key}/features. */
export function featuresAnswer(db: MockDb, organization: string): OrganizationFeatures {
  const plan = evaluatePlan(db, organization)
  const offered = new Set<PlatformFeature>([
    ...kinds.filter((kind) => isKindOffered(db, kind)).map((kind) => featureOfKind[kind]),
    ...plannedLevels.filter((level) => isLevelOffered(db, level)),
  ])
  return {
    Organization: organization,
    Type: organizationTypeOf(db, organization),
    Plan: plan?.state ?? { State: 'None' },
    // No deployment offers ExternalStores and Sso: they have only a place in the plans.
    Features: allFeatures.map((feature) => stateOf(feature, feature, offered.has(feature), plan)),
    MachineCredentialKinds: kinds.map((kind) => stateOf(kind, featureOfKind[kind], isKindOffered(db, kind), plan)),
    SecretProtections: (['Standard', ...plannedLevels] as const).map((level) =>
      stateOf(level, level === 'Standard' ? undefined : level, isLevelOffered(db, level), plan),
    ),
  }
}

export interface FeatureRefusal {
  status: 409
  message: string
  code: string
}

const kindWords: Record<MachineCredentialKind, string> = {
  ApiKey: 'machines with an API key',
  Certificate: 'machines with a certificate',
  CertificateAndApiKey: 'machines with a certificate and an API key',
  ClientCredentials: 'machines with client credentials',
  Federated: 'federated machines',
}

const notInPlan = (
  db: MockDb,
  accessPointKey: string,
  feature: PlatformFeature,
  words: string,
): FeatureRefusal | undefined => {
  const organization = organizationOf(accessPointKey)
  const plan = evaluatePlan(db, organization)
  return !isPlanned(feature) || !plan || plan.features[feature].included
    ? undefined
    : {
        status: 409,
        message: `The plan of the organization '${organization}' doesn't include ${words} (${feature}).`,
        code: featureNotInPlanCode,
      }
}

/** The 409 of a credential kind that the deployment turned off. */
export const kindNotOffered = (db: MockDb, kind: MachineCredentialKind): FeatureRefusal | undefined =>
  isKindOffered(db, kind)
    ? undefined
    : {
        status: 409,
        message: `This deployment doesn't offer ${kindWords[kind]} (${kind}).`,
        code: featureNotOfferedCode,
      }

/** The 409 of something new that needs the credential kind: a machine, a shared certificate, a kind of a project. */
export const kindNotInPlan = (db: MockDb, accessPointKey: string, kind: MachineCredentialKind) =>
  notInPlan(db, accessPointKey, featureOfKind[kind], kindWords[kind])

/** The 409 of a secret level that the deployment turned off: its values can be neither read nor written. */
export const levelNotOffered = (db: MockDb, level: KeyValueProtection): FeatureRefusal | undefined =>
  isLevelOffered(db, level)
    ? undefined
    : {
        status: 409,
        message: `This deployment doesn't offer the protection level '${level}' now. The stored values are kept, but none can be read or written.`,
        code: featureNotOfferedCode,
      }

/** The 409 of a new secret of the level, or of enabling the level in a project. */
export const levelNotInPlan = (db: MockDb, accessPointKey: string, level: KeyValueProtection) =>
  isPlannedLevel(level) ? notInPlan(db, accessPointKey, level, `the protection level '${level}'`) : undefined
