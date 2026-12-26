import type {
  KeyValuePolicy,
  KeyValuePolicyUpdate,
  MachineAccess,
  MachineCredentialKind,
  MachineScope,
  SecretDeliveryOptionAvailability,
} from '@42for.net/2splatform.sdk'
import { credentialKinds, isSecretsScope, scopeLabel } from '@/utils/machines'

// Which machines get the secrets of a project (424-480): the setting "Only these machines get secrets" of the key/value
// policy. With nothing ticked every machine with a Secrets scope gets them; a ticked box admits only its credential
// kinds. The API decides; the UI shows the setting, warns, and asks before a change.

/** A box of the setting. */
export type SecretDeliveryKind = 'Certificate' | 'Federated'

/** The boxes, in the order of the API. */
export const secretDeliveryKinds: readonly SecretDeliveryKind[] = ['Certificate', 'Federated']

/** The name of the setting, wherever a text points to it. */
export const secretDeliveryTitle = 'Only these machines get secrets'

export const secretDeliveryLabels: Record<SecretDeliveryKind, string> = {
  Certificate: 'Machines with a certificate',
  Federated: 'Federated machines',
}

/** The credential kinds each box admits. */
const admittedKinds: Record<SecretDeliveryKind, readonly MachineCredentialKind[]> = {
  Certificate: ['Certificate', 'CertificateAndApiKey'],
  Federated: ['Federated'],
}

const boxWords: Record<SecretDeliveryKind, string> = {
  Certificate: 'machines with a certificate',
  Federated: 'federated machines',
}

const kindWords: Record<MachineCredentialKind, string> = {
  ApiKey: 'machines with an API key',
  Certificate: 'machines with a certificate',
  CertificateAndApiKey: 'machines with a certificate and an API key',
  ClientCredentials: 'machines with client credentials',
  Federated: 'federated machines',
}

const oneMachineWords: Record<MachineCredentialKind, string> = {
  ApiKey: 'a machine with an API key',
  Certificate: 'a machine with a certificate',
  CertificateAndApiKey: 'a machine with a certificate and an API key',
  ClientCredentials: 'a machine with client credentials',
  Federated: 'a federated machine',
}

type DeliveryPolicy = Pick<KeyValuePolicy, 'SecretDeliveryKinds' | 'RequireMtlsForSecretDelivery' | 'SecretDeliveryOptions'>

/** The known boxes among these values, distinct and in the order of the API. */
const inOrder = (kinds: readonly string[]) => secretDeliveryKinds.filter((kind) => kinds.includes(kind))

/**
 * The ticked boxes of a policy. An older API answers only RequireMtlsForSecretDelivery, where true means machines with a
 * certificate, also when it says nothing (its default).
 */
export function deliveryKindsOf(
  policy?: Pick<DeliveryPolicy, 'SecretDeliveryKinds' | 'RequireMtlsForSecretDelivery'> | null,
): SecretDeliveryKind[] {
  if (policy?.SecretDeliveryKinds) {
    return inOrder(policy.SecretDeliveryKinds)
  }
  return (policy?.RequireMtlsForSecretDelivery ?? true) ? ['Certificate'] : []
}

/**
 * Whether the policy limits the secrets only to machines that this version does not know (a box of a newer API). Its
 * boxes read as if nothing were ticked, but the secrets are not open to every machine.
 */
export const hasUnknownLimit = (
  policy?: Pick<DeliveryPolicy, 'SecretDeliveryKinds' | 'RequireMtlsForSecretDelivery'> | null,
) => policy?.RequireMtlsForSecretDelivery === true && deliveryKindsOf(policy).length === 0

export const sameDelivery = (left: readonly SecretDeliveryKind[], right: readonly SecretDeliveryKind[]) =>
  inOrder(left).join() === inOrder(right).join()

/**
 * The members of a policy update that save these boxes. Both go: an older API reads only the second one, so it keeps
 * the secrets closed instead of ignoring the limit. A save that does not change the boxes sends neither, and the API
 * keeps what it has, also a box that this version does not know.
 */
export const deliveryUpdate = (
  kinds: readonly SecretDeliveryKind[],
): Pick<KeyValuePolicyUpdate, 'SecretDeliveryKinds' | 'RequireMtlsForSecretDelivery'> => ({
  SecretDeliveryKinds: inOrder(kinds),
  RequireMtlsForSecretDelivery: kinds.length > 0,
})

/** Whether a machine of this kind gets secrets; one without a stored kind is an API key machine, as in the API. */
export const deliversTo = (kinds: readonly SecretDeliveryKind[], credentialKind?: MachineCredentialKind | null) =>
  kinds.length === 0 || kinds.some((kind) => admittedKinds[kind].includes(credentialKind ?? 'ApiKey'))

/** The credential kinds in question: the ones the project enables, or every kind while they are not known. */
const candidates = (enabled?: readonly MachineCredentialKind[] | null) =>
  credentialKinds.filter((kind) => !enabled || enabled.includes(kind))

/** The enabled kinds whose machines get secrets after a change and did not before. */
export const gainingKinds = (
  before: readonly SecretDeliveryKind[],
  after: readonly SecretDeliveryKind[],
  enabled?: readonly MachineCredentialKind[] | null,
) => candidates(enabled).filter((kind) => !deliversTo(before, kind) && deliversTo(after, kind))

/** The enabled kinds whose machines stop getting secrets. */
export const losingKinds = (
  before: readonly SecretDeliveryKind[],
  after: readonly SecretDeliveryKind[],
  enabled?: readonly MachineCredentialKind[] | null,
) => gainingKinds(after, before, enabled)

/** Whether the project enables a kind that this box admits. */
const hasEnabledKind = (kind: SecretDeliveryKind, enabled: readonly MachineCredentialKind[]) =>
  admittedKinds[kind].some((entry) => enabled.includes(entry))

/** The ticked boxes that no enabled credential kind belongs to: nobody gets secrets through them. */
export const boxesWithoutKind = (kinds: readonly SecretDeliveryKind[], enabled: readonly MachineCredentialKind[]) =>
  kinds.filter((kind) => !hasEnabledKind(kind, enabled))

/**
 * The ticked boxes that a machine can get secrets through now, by the availability that the API answers, else by the
 * enabled kinds. A box counts while neither says anything about its kinds.
 */
export const workingBoxes = (
  kinds: readonly SecretDeliveryKind[],
  policy?: DeliveryPolicy | null,
  enabled?: readonly MachineCredentialKind[] | null,
) =>
  kinds.filter((kind) => {
    switch (deliveryAvailability(kind, policy, enabled)) {
      case 'Available':
        return true
      case 'NotEnabledInProject':
      case 'NotOffered':
        return false
      default:
        return !enabled || hasEnabledKind(kind, enabled)
    }
  })

export interface LostDelivery {
  /** The ticked boxes whose last credential kind goes away. */
  lost: SecretDeliveryKind[]
  /** The ticked boxes that stay when the lost ones are unticked; none opens the secrets to every machine. */
  left: SecretDeliveryKind[]
  /** The kinds enabled after the change that get secrets once the lost boxes are unticked, and would not before. */
  gaining: MachineCredentialKind[]
}

/**
 * What a change of the enabled kinds does to the ticked boxes; undefined when every box keeps a kind. A box that had no
 * kind before the change does not count: it is shown at the setting, and this change did not cause it. A policy that was
 * just read knows better than `before` which boxes had one: the page may hold older kinds.
 */
export function lostDelivery(
  kinds: readonly SecretDeliveryKind[],
  before: readonly MachineCredentialKind[],
  after: readonly MachineCredentialKind[],
  policy?: DeliveryPolicy | null,
): LostDelivery | undefined {
  const working = workingBoxes(kinds, policy, before)
  const lost = boxesWithoutKind(kinds, after).filter((kind) => working.includes(kind))
  if (lost.length === 0) {
    return undefined
  }
  const left = kinds.filter((kind) => !lost.includes(kind))
  return { lost, left, gaining: gainingKinds(kinds, left, after) }
}

/**
 * Whether a box can be ticked. The API answers it with the policy; an older one does not, so it follows from the enabled
 * kinds when they are known, and stays undefined otherwise (the API then decides).
 */
export function deliveryAvailability(
  kind: SecretDeliveryKind,
  policy?: DeliveryPolicy | null,
  enabled?: readonly MachineCredentialKind[] | null,
): SecretDeliveryOptionAvailability | undefined {
  const answered = policy?.SecretDeliveryOptions?.find((option) => option.Kind === kind)?.Availability
  if (answered) {
    return answered
  }
  return enabled ? (hasEnabledKind(kind, enabled) ? 'Available' : 'NotEnabledInProject') : undefined
}

/** The machines with a Secrets scope that get secrets before a change and not after it. */
export const machinesLosingSecrets = (
  machines: readonly MachineAccess[],
  before: readonly SecretDeliveryKind[],
  after: readonly SecretDeliveryKind[],
  enabled?: readonly MachineCredentialKind[] | null,
) => {
  const losing = losingKinds(before, after, enabled)
  return machines.filter(
    (machine) => machine.Scopes?.some(isSecretsScope) && losing.includes(machine.CredentialKind ?? 'ApiKey'),
  )
}

/** "a", "a and b", "a, b and c". */
export function listWords(words: readonly string[]): string {
  return words.length < 2 ? (words[0] ?? '') : `${words.slice(0, -1).join(', ')} and ${words.at(-1)}`
}

/** The first names of a long list, with the count of the rest. */
export function shortList(names: readonly string[], limit = 5): string {
  return names.length > limit + 1
    ? listWords([...names.slice(0, limit), `${names.length - limit} more`])
    : listWords(names)
}

/** "machines with a certificate and federated machines": the machines of these boxes. */
export const boxesInWords = (kinds: readonly SecretDeliveryKind[]) =>
  listWords(inOrder(kinds).map((kind) => boxWords[kind]))

/** "machines with an API key and federated machines": the machines of these credential kinds. */
export const kindsInWords = (kinds: readonly MachineCredentialKind[]) =>
  listWords(kinds.map((kind) => kindWords[kind] ?? kind))

/** Who gets secrets, as the object of a sentence. */
export const deliveryInWords = (kinds: readonly SecretDeliveryKind[]) =>
  kinds.length === 0 ? 'every machine with a Secrets scope' : `only ${boxesInWords(kinds)}`

/** Who gets secrets while hasUnknownLimit, as deliverySentence says it. */
export const unknownLimitSentence =
  'the secrets are limited to machines that this version of the page does not know. Reload the page to see and change the limit.'

/**
 * One sentence about who gets secrets with these boxes, without its first word ("Now …", "After you save, …"). It names
 * the enabled kinds that do not get them, when the enabled kinds are known. `working` are the boxes that have a kind.
 */
export function deliverySentence(
  kinds: readonly SecretDeliveryKind[],
  enabled?: readonly MachineCredentialKind[] | null,
  working: readonly SecretDeliveryKind[] = workingBoxes(kinds, undefined, enabled),
): string {
  if (enabled?.length === 0) {
    return 'no machine gets secrets: the project enables no credential kind for its machines.'
  }
  if (kinds.length === 0) {
    return 'every machine with a Secrets scope gets secrets.'
  }
  const excluded = enabled ? candidates(enabled).filter((kind) => !deliversTo(kinds, kind)) : []
  if (working.length === 0) {
    return `no machine gets secrets${excluded.length > 0 ? `: ${kindsInWords(excluded)} are left out` : ''}.`
  }
  const rest = excluded.length > 0 ? `; ${kindsInWords(excluded)} do not` : ''
  return `only ${boxesInWords(working)} get secrets${rest}.`
}

/** Whether a machine with these scopes misses its secrets because the setting leaves out its credential kind. */
export const missesSecrets = (
  kinds: readonly SecretDeliveryKind[],
  scopes: readonly MachineScope[] | null | undefined,
  credentialKind?: MachineCredentialKind | null,
) => !!scopes?.some(isSecretsScope) && !deliversTo(kinds, credentialKind)

/** "a machine with an API key": one machine of this kind. */
export const machineInWords = (credentialKind?: MachineCredentialKind | null) =>
  oneMachineWords[credentialKind ?? 'ApiKey'] ?? `a machine of the kind ${credentialKind}`

/** What the machines that gain secrets may do with them. */
export const secretsRights = `read secrets with ${scopeLabel('SecretsRead')} and write them with ${scopeLabel('SecretsWrite')}`

/** "Federated machines …": a sentence that starts with a description in words. */
export const startSentence = (text: string) => text.charAt(0).toUpperCase() + text.slice(1)

/** The part of a policy change about the machines, in words. */
const changeInWords = (kinds: readonly SecretDeliveryKind[]) =>
  kinds.length === 0 ? 'secrets for every machine with a Secrets scope' : `secrets only for ${boxesInWords(kinds)}`

/**
 * The detail of a policy change in the key/value audit, with its part about the machines in words: `machines=…`, and
 * `mtls=…` of the records from before 424-480. A value this version does not know stays as it is.
 */
export function policyChangeDetail(detail: string): string {
  return detail
    .split(', ')
    .map((part) => {
      const [name, value = ''] = part.split('=')
      if (name === 'mtls' && /^(true|false)$/i.test(value)) {
        return changeInWords(value.toLowerCase() === 'true' ? ['Certificate'] : [])
      }
      if (name === 'machines') {
        const kinds = value === 'any' ? [] : value.split('+')
        const known = inOrder(kinds)
        return known.length === kinds.length ? changeInWords(known) : part
      }
      return part
    })
    .join(', ')
}

/**
 * Who gets secrets by the access view of a policy in the access audit; undefined when the value says nothing about it.
 * A record from before 424-480 has only the old member.
 */
export function auditedDelivery(value: Record<string, unknown> | undefined): string | undefined {
  const kinds = value?.SecretDeliveryKinds
  if (Array.isArray(kinds)) {
    const known = inOrder(kinds as string[])
    return known.length === kinds.length ? deliveryInWords(known) : undefined
  }
  const required = value?.RequireMtlsForSecretDelivery
  return typeof required === 'boolean' ? deliveryInWords(required ? ['Certificate'] : []) : undefined
}
