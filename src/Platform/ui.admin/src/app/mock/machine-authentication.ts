import type {
  KeyValuePolicy,
  KeyValuePolicyUpdate,
  MachineAuthenticationPolicy,
  MachineCredentialKind,
  SecretDeliveryOption,
} from '@42for.net/2splatform.sdk'
import type { MockDb } from './db'

// The credential kinds of a project's machines (424-14) and the machines that get its secrets (424-480), with the rules
// of the API: MachineAuthenticationPolicies and SecretDelivery of Backend.Core.

/** The credential kinds in the order of the API's enum. */
export const credentialKinds: MachineCredentialKind[] = [
  'ApiKey',
  'Certificate',
  'CertificateAndApiKey',
  'ClientCredentials',
  'Federated',
]
export const deploymentLifetime = { min: 1, max: 3650, default: 365 }

/** The kinds a policy asks for; a policy from before the list names only its one kind. */
const requestedKinds = (policy: MachineAuthenticationPolicy | undefined): MachineCredentialKind[] =>
  policy?.EnabledCredentialKinds?.length
    ? policy.EnabledCredentialKinds
    : policy?.CredentialKind
      ? [policy.CredentialKind]
      : []

/**
 * The policy as the API resolves it (424-14): the enabled kinds in enum order without the ones the deployment turns
 * off, a default among them, a lifetime. Only a project that asked for no kind gets the deployment's default; one whose
 * kinds are all turned off gets none and no default (424-480).
 */
export function effectivePolicy(
  stored: MachineAuthenticationPolicy | undefined,
  turnedOff: readonly MachineCredentialKind[] = [],
): MachineAuthenticationPolicy {
  const asked = requestedKinds(stored)
  const listed = asked.length ? asked : ['ApiKey' as const]
  const enabled = credentialKinds.filter((kind) => listed.includes(kind) && !turnedOff.includes(kind))
  return {
    EnabledCredentialKinds: enabled,
    CredentialKind:
      stored?.CredentialKind && enabled.includes(stored.CredentialKind)
        ? stored.CredentialKind
        : (listed.find((kind) => enabled.includes(kind)) ?? null),
    CertificateLifetimeDays: Math.min(
      Math.max(stored?.CertificateLifetimeDays ?? deploymentLifetime.default, deploymentLifetime.min),
      deploymentLifetime.max,
    ),
  }
}

/** The effective policy of a project or an organization in the database. */
export const effectivePolicyOf = (db: MockDb, key: string) =>
  effectivePolicy(db.accessPoints[key]?.MachineAuthentication, db.turnedOffCredentialKinds)

/** The 400 messages of PUT …/machine-authentication. */
export function policyError(
  policy: MachineAuthenticationPolicy,
  turnedOff: readonly MachineCredentialKind[] = [],
): string | undefined {
  const kinds = requestedKinds(policy)
  // Found by its place, because an empty name is unknown too.
  const unknown = kinds.findIndex((kind) => !credentialKinds.includes(kind))
  const off = kinds.find((kind) => turnedOff.includes(kind))
  const days = policy.CertificateLifetimeDays
  if (kinds.length === 0) {
    return 'Enable at least one machine credential kind.'
  }
  if (unknown >= 0) {
    return `The machine credential kind ${kinds[unknown]} doesn't exist.`
  }
  if (off) {
    return `The machine credential kind ${off} is turned off in this deployment.`
  }
  if (policy.CredentialKind && !kinds.includes(policy.CredentialKind)) {
    return `The default credential kind ${policy.CredentialKind} is not one of the enabled kinds.`
  }
  if (days != null && (days < deploymentLifetime.min || days > deploymentLifetime.max)) {
    return `The certificate lifetime must be between ${deploymentLifetime.min} and ${deploymentLifetime.max} days.`
  }
  return undefined
}

type DeliveryKind = 'Certificate' | 'Federated'

const deliveryKinds: DeliveryKind[] = ['Certificate', 'Federated']
const admittedKinds: Record<DeliveryKind, MachineCredentialKind[]> = {
  Certificate: ['Certificate', 'CertificateAndApiKey'],
  Federated: ['Federated'],
}

/** The chosen machines of a stored policy; one from before 424-480 has only RequireMtlsForSecretDelivery. */
export const storedDelivery = (policy: KeyValuePolicy): DeliveryKind[] =>
  policy.SecretDeliveryKinds ?? (policy.RequireMtlsForSecretDelivery ? ['Certificate'] : [])

/** Whether the setting lets a machine of this kind have secrets; one without a kind is an API key machine. */
export const deliversTo = (kinds: readonly DeliveryKind[], credentialKind?: MachineCredentialKind | null) =>
  kinds.length === 0 || kinds.some((kind) => admittedKinds[kind].includes(credentialKind ?? 'ApiKey'))

/** Per box whether it can be ticked now, by the kinds of the project and of the deployment. */
export function deliveryOptions(db: MockDb, projectKey: string): SecretDeliveryOption[] {
  const enabled = effectivePolicyOf(db, projectKey).EnabledCredentialKinds ?? []
  return deliveryKinds.map((kind) => {
    const offered = admittedKinds[kind].filter((entry) => !db.turnedOffCredentialKinds?.includes(entry))
    return {
      Kind: kind,
      Availability:
        offered.length === 0
          ? 'NotOffered'
          : offered.some((entry) => enabled.includes(entry))
            ? 'Available'
            : 'NotEnabledInProject',
    }
  })
}

/** The policy as the API answers it: the old member computed from the new one, and the options, which are not stored. */
export function policyAnswer(db: MockDb, projectKey: string, policy: KeyValuePolicy): KeyValuePolicy {
  const kinds = storedDelivery(policy)
  return {
    ...policy,
    SecretDeliveryKinds: kinds,
    RequireMtlsForSecretDelivery: kinds.length > 0,
    SecretDeliveryOptions: deliveryOptions(db, projectKey),
  }
}

export interface DeliveryRefusal {
  status: 400 | 409
  message: string
  code: string
}

/**
 * The machines an update asks for; undefined when it says nothing about them. An older client sends only
 * RequireMtlsForSecretDelivery, which it was shown as true for any limit, so its true keeps a limit that is there.
 */
export function requestedDelivery(
  current: KeyValuePolicy,
  update: KeyValuePolicyUpdate,
): { kinds?: DeliveryKind[]; refusal?: DeliveryRefusal } {
  const kinds = update.SecretDeliveryKinds
  const required = update.RequireMtlsForSecretDelivery
  if (!kinds) {
    const limit = storedDelivery(current)
    return required == null
      ? {}
      : { kinds: required ? (limit.length ? limit : ['Certificate']) : [] }
  }
  const unknown = kinds.findIndex((kind) => !deliveryKinds.includes(kind))
  if (unknown >= 0) {
    return {
      refusal: {
        status: 400,
        message: `Secrets can't be limited to the machines '${kinds[unknown]}'; the known ones are Certificate and Federated.`,
        code: 'InvalidSecretDelivery',
      },
    }
  }
  if (required != null && required !== kinds.length > 0) {
    return {
      refusal: {
        status: 400,
        message:
          'SecretDeliveryKinds and RequireMtlsForSecretDelivery contradict each other: RequireMtlsForSecretDelivery is true exactly when SecretDeliveryKinds is not empty. Send SecretDeliveryKinds alone.',
        code: 'InvalidSecretDelivery',
      },
    }
  }
  return { kinds: deliveryKinds.filter((kind) => kinds.includes(kind)) }
}

/** The 409 of a newly ticked box that no credential kind serves; a box that is ticked already stays. */
export function unavailableDelivery(
  db: MockDb,
  projectKey: string,
  added: readonly DeliveryKind[],
): DeliveryRefusal | undefined {
  const option = deliveryOptions(db, projectKey).find(
    (entry) => added.includes(entry.Kind!) && entry.Availability !== 'Available',
  )
  return (
    option && {
      status: 409,
      message: `The secrets can't be limited to ${option.Kind === 'Federated' ? 'federated machines' : 'machines with a certificate'}: ${
        option.Availability === 'NotOffered'
          ? 'this deployment offers no machine credential kind for them'
          : 'the project enables no machine credential kind for them'
      }.`,
      code: 'SecretDeliveryKindNotAvailable',
    }
  )
}

/** The 403 of a machine that the setting leaves out, with the reason of the API; undefined when it gets secrets. */
export function withheldDelivery(
  kinds: readonly DeliveryKind[],
  credentialKind?: MachineCredentialKind | null,
): { message: string; code: string } | undefined {
  if (deliversTo(kinds, credentialKind)) {
    return undefined
  }
  if (!kinds.includes('Certificate')) {
    return { message: 'This project gives its secrets only to federated machines.', code: 'FederationRequired' }
  }
  return {
    message: `This project gives its secrets only to machines that present a certificate (mTLS)${kinds.includes('Federated') ? ' and to federated machines' : ''}.`,
    code: 'MtlsRequired',
  }
}
