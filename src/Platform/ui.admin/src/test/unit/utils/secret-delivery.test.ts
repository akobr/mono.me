import { describe, expect, it } from 'vitest'
import type { MachineAccess, MachineCredentialKind } from '@42for.net/2splatform.sdk'
import { credentialKinds } from '@/utils/machines'
import {
  auditedDelivery,
  boxesWithoutKind,
  deliversTo,
  deliveryAvailability,
  deliveryInWords,
  deliveryKindsOf,
  deliverySentence,
  deliveryUpdate,
  gainingKinds,
  hasUnknownLimit,
  kindsInWords,
  losingKinds,
  lostDelivery,
  machineInWords,
  machinesLosingSecrets,
  missesSecrets,
  policyChangeDetail,
  sameDelivery,
  shortList,
  workingBoxes,
  type SecretDeliveryKind,
} from '@/utils/secret-delivery'

// "Only these machines get secrets" (424-480): which machines the setting admits, what a change does, and the words.

const both: SecretDeliveryKind[] = ['Certificate', 'Federated']

describe('the boxes of a policy', () => {
  it('reads the new member, in the order of the API and without a box it does not know', () => {
    expect(deliveryKindsOf({ SecretDeliveryKinds: [] })).toEqual([])
    expect(deliveryKindsOf({ SecretDeliveryKinds: ['Federated', 'Certificate'] })).toEqual(both)
    expect(deliveryKindsOf({ SecretDeliveryKinds: ['Federated', 'Passkey' as never] })).toEqual(['Federated'])
    // the new member wins over the old one
    expect(deliveryKindsOf({ SecretDeliveryKinds: ['Federated'], RequireMtlsForSecretDelivery: true })).toEqual([
      'Federated',
    ])
  })

  it('reads an older API by its only member, whose default is true', () => {
    expect(deliveryKindsOf({ RequireMtlsForSecretDelivery: true })).toEqual(['Certificate'])
    expect(deliveryKindsOf({ RequireMtlsForSecretDelivery: false })).toEqual([])
    expect(deliveryKindsOf({})).toEqual(['Certificate'])
    expect(deliveryKindsOf(undefined)).toEqual(['Certificate'])
  })

  it('knows a limit that has no box here from no limit', () => {
    expect(hasUnknownLimit({ SecretDeliveryKinds: ['Passkey' as never], RequireMtlsForSecretDelivery: true })).toBe(true)
    expect(hasUnknownLimit({ SecretDeliveryKinds: ['Federated'], RequireMtlsForSecretDelivery: true })).toBe(false)
    expect(hasUnknownLimit({ SecretDeliveryKinds: [], RequireMtlsForSecretDelivery: false })).toBe(false)
    // an older API has only the old member
    expect(hasUnknownLimit({ RequireMtlsForSecretDelivery: true })).toBe(false)
    expect(hasUnknownLimit({ RequireMtlsForSecretDelivery: false })).toBe(false)
    expect(hasUnknownLimit(undefined)).toBe(false)
  })

  it('sends both members, which never contradict each other', () => {
    expect(deliveryUpdate([])).toEqual({ SecretDeliveryKinds: [], RequireMtlsForSecretDelivery: false })
    expect(deliveryUpdate(['Federated'])).toEqual({
      SecretDeliveryKinds: ['Federated'],
      RequireMtlsForSecretDelivery: true,
    })
    expect(deliveryUpdate(['Federated', 'Certificate']).SecretDeliveryKinds).toEqual(both)
  })

  it('compares two settings whatever their order', () => {
    expect(sameDelivery(['Federated', 'Certificate'], both)).toBe(true)
    expect(sameDelivery(['Federated'], both)).toBe(false)
    expect(sameDelivery([], [])).toBe(true)
  })
})

describe('who gets secrets', () => {
  it.each<[SecretDeliveryKind[], MachineCredentialKind[]]>([
    [[], ['ApiKey', 'Certificate', 'CertificateAndApiKey', 'ClientCredentials', 'Federated']],
    [['Certificate'], ['Certificate', 'CertificateAndApiKey']],
    [['Federated'], ['Federated']],
    [both, ['Certificate', 'CertificateAndApiKey', 'Federated']],
  ])('%j admits %j', (kinds, admitted) => {
    expect(credentialKinds.filter((kind) => deliversTo(kinds, kind))).toEqual(admitted)
  })

  it('takes a machine without a stored kind as an API key machine', () => {
    expect(deliversTo([], undefined)).toBe(true)
    expect(deliversTo(both, undefined)).toBe(false)
    expect(deliversTo(['Certificate'], null)).toBe(false)
  })

  it('names the enabled kinds that gain and lose, and every kind while they are unknown', () => {
    expect(gainingKinds(['Federated'], [], ['ApiKey', 'Federated'])).toEqual(['ApiKey'])
    expect(gainingKinds(['Federated'], [])).toEqual([
      'ApiKey',
      'Certificate',
      'CertificateAndApiKey',
      'ClientCredentials',
    ])
    expect(gainingKinds(['Certificate'], ['Federated'], ['Certificate', 'Federated'])).toEqual(['Federated'])
    expect(losingKinds(['Certificate'], ['Federated'], ['Certificate', 'Federated'])).toEqual(['Certificate'])
    expect(losingKinds([], ['Federated'], ['ApiKey', 'Federated'])).toEqual(['ApiKey'])
    expect(losingKinds(both, [], credentialKinds)).toEqual([])
  })

  it('names the machines with a Secrets scope that lose them', () => {
    const machines: MachineAccess[] = [
      { Id: 'reader', CredentialKind: 'ApiKey', Scopes: ['SecretsRead'] },
      { Id: 'writer', CredentialKind: 'ApiKey', Scopes: ['SecretsWrite'] },
      { Id: 'old', Scopes: ['SecretsRead'] },
      { Id: 'no-scope', CredentialKind: 'ApiKey', Scopes: ['ConfigurationRead'] },
      { Id: 'stopped', CredentialKind: 'ClientCredentials', Scopes: ['SecretsRead'] },
      { Id: 'pipeline', CredentialKind: 'Federated', Scopes: ['SecretsRead'] },
    ]
    const names = (enabled?: MachineCredentialKind[]) =>
      machinesLosingSecrets(machines, [], ['Federated'], enabled).map((machine) => machine.Id)

    // a machine of a kind that is not enabled can't sign in, so it loses nothing
    expect(names(['ApiKey', 'Federated'])).toEqual(['reader', 'writer', 'old'])
    expect(names()).toEqual(['reader', 'writer', 'old', 'stopped'])
  })

  it('tells a machine that misses its secrets from one that never asked for them', () => {
    expect(missesSecrets(['Federated'], ['ConfigurationRead', 'SecretsRead'], 'ApiKey')).toBe(true)
    expect(missesSecrets(['Certificate'], ['SecretsWrite'], 'Federated')).toBe(true)
    expect(missesSecrets(['Federated'], ['ConfigurationRead'], 'ApiKey')).toBe(false)
    expect(missesSecrets(['Federated'], ['SecretsRead'], 'Federated')).toBe(false)
    expect(missesSecrets([], ['SecretsRead'], 'ApiKey')).toBe(false)
    expect(missesSecrets(['Federated'], undefined, 'ApiKey')).toBe(false)
  })
})

describe('the credential kinds behind the boxes', () => {
  it('finds the ticked boxes without an enabled kind', () => {
    expect(boxesWithoutKind(both, ['ApiKey', 'CertificateAndApiKey'])).toEqual(['Federated'])
    expect(boxesWithoutKind(both, ['ApiKey'])).toEqual(both)
    expect(boxesWithoutKind([], ['ApiKey'])).toEqual([])
  })

  it('finds what a change of the enabled kinds takes from the boxes', () => {
    // the last kind of the only box: every enabled kind would gain
    expect(lostDelivery(['Federated'], ['ApiKey', 'Federated'], ['ApiKey', 'ClientCredentials'])).toEqual({
      lost: ['Federated'],
      left: [],
      gaining: ['ApiKey', 'ClientCredentials'],
    })
    // another box is left: nothing opens
    expect(lostDelivery(both, ['Certificate', 'Federated'], ['ApiKey', 'Certificate'])).toEqual({
      lost: ['Federated'],
      left: ['Certificate'],
      gaining: [],
    })
    // both at once
    expect(lostDelivery(both, ['Certificate', 'Federated'], ['ApiKey'])).toEqual({
      lost: both,
      left: [],
      gaining: ['ApiKey'],
    })
  })

  it('finds nothing while a box keeps a kind, had none before, or nothing is ticked', () => {
    expect(
      lostDelivery(['Certificate'], ['Certificate', 'CertificateAndApiKey'], ['CertificateAndApiKey']),
    ).toBeUndefined()
    expect(lostDelivery(['Certificate'], ['ApiKey', 'Federated'], ['ApiKey'])).toBeUndefined()
    expect(lostDelivery([], ['ApiKey', 'Federated'], ['ApiKey'])).toBeUndefined()
  })

  it('takes from a fresh policy which boxes had a kind before, when the page holds older kinds', () => {
    const options = (availability: string) => ({
      SecretDeliveryOptions: [{ Kind: 'Federated' as const, Availability: availability as never }],
    })
    // someone else enabled the kind meanwhile
    expect(lostDelivery(['Federated'], ['ApiKey'], ['ApiKey'], options('Available'))?.lost).toEqual(['Federated'])
    // or turned it off
    expect(
      lostDelivery(['Federated'], ['ApiKey', 'Federated'], ['ApiKey'], options('NotEnabledInProject')),
    ).toBeUndefined()
    // an older API, and a reason of a newer one, say nothing about it
    expect(lostDelivery(['Federated'], ['ApiKey', 'Federated'], ['ApiKey'], {})?.lost).toEqual(['Federated'])
    expect(lostDelivery(['Federated'], ['ApiKey', 'Federated'], ['ApiKey'], options('NotInPlan'))?.lost).toEqual([
      'Federated',
    ])
    expect(lostDelivery(['Federated'], ['ApiKey'], ['ApiKey'], options('NotInPlan'))).toBeUndefined()
  })

  it('finds the boxes that work by the API, also for a Reader who sees no enabled kinds', () => {
    const policy = {
      SecretDeliveryOptions: [
        { Kind: 'Certificate' as const, Availability: 'NotOffered' as const },
        { Kind: 'Federated' as const, Availability: 'Available' as const },
      ],
    }
    expect(workingBoxes(both, policy)).toEqual(['Federated'])
    expect(workingBoxes(['Certificate'], policy)).toEqual([])
    // the options come with the policy; the enabled kinds may be older ones that the page still holds
    expect(workingBoxes(both, policy, ['ApiKey'])).toEqual(['Federated'])
    expect(workingBoxes(both, {}, ['ApiKey', 'Certificate'])).toEqual(['Certificate'])
    expect(workingBoxes(both)).toEqual(both)
  })

  it('takes the availability from the API, else from the enabled kinds, else leaves it open', () => {
    const policy = { SecretDeliveryOptions: [{ Kind: 'Certificate' as const, Availability: 'NotOffered' as const }] }
    expect(deliveryAvailability('Certificate', policy, ['Certificate'])).toBe('NotOffered')
    expect(deliveryAvailability('Federated', policy, ['ApiKey'])).toBe('NotEnabledInProject')
    expect(deliveryAvailability('Federated', {}, ['Federated'])).toBe('Available')
    expect(deliveryAvailability('Federated', {}, undefined)).toBeUndefined()
  })
})

describe('the words', () => {
  it.each<[SecretDeliveryKind[], MachineCredentialKind[] | undefined, string]>([
    [[], ['ApiKey'], 'every machine with a Secrets scope gets secrets.'],
    [[], undefined, 'every machine with a Secrets scope gets secrets.'],
    [['Federated'], undefined, 'only federated machines get secrets.'],
    [
      ['Federated'],
      ['ApiKey', 'ClientCredentials', 'Federated'],
      'only federated machines get secrets; machines with an API key and machines with client credentials do not.',
    ],
    [['Certificate'], ['Certificate'], 'only machines with a certificate get secrets.'],
    // a box without a kind gives nobody anything
    [
      both,
      ['ApiKey', 'Federated'],
      'only federated machines get secrets; machines with an API key do not.',
    ],
    [['Certificate'], ['ApiKey'], 'no machine gets secrets: machines with an API key are left out.'],
    [['Certificate'], [], 'no machine gets secrets: the project enables no credential kind for its machines.'],
    [[], [], 'no machine gets secrets: the project enables no credential kind for its machines.'],
  ])('%j with the enabled kinds %j', (kinds, enabled, sentence) => {
    expect(deliverySentence(kinds, enabled)).toBe(sentence)
  })

  it('says that no machine gets secrets when no ticked box works', () => {
    expect(deliverySentence(['Certificate'], undefined, [])).toBe('no machine gets secrets.')
    expect(deliverySentence(both, undefined, ['Federated'])).toBe('only federated machines get secrets.')
    expect(deliverySentence(['Certificate'], ['ApiKey', 'Certificate'], [])).toBe(
      'no machine gets secrets: machines with an API key are left out.',
    )
  })

  it('names settings, kinds and one machine', () => {
    expect(deliveryInWords(both)).toBe('only machines with a certificate and federated machines')
    expect(deliveryInWords([])).toBe('every machine with a Secrets scope')
    expect(kindsInWords(['ApiKey', 'CertificateAndApiKey', 'Federated'])).toBe(
      'machines with an API key, machines with a certificate and an API key and federated machines',
    )
    expect(machineInWords('Federated')).toBe('a federated machine')
    expect(machineInWords(undefined)).toBe('a machine with an API key')
    expect(machineInWords('Passkey' as never)).toBe('a machine of the kind Passkey')
  })

  it('shortens a long list with the count of the rest', () => {
    const names = Array.from({ length: 9 }, (_, index) => `m${index + 1}`)
    expect(shortList(names)).toBe('m1, m2, m3, m4, m5 and 4 more')
    // one more name is as short as "1 more"
    expect(shortList(names.slice(0, 6))).toBe('m1, m2, m3, m4, m5 and m6')
    expect(shortList(['m1'])).toBe('m1')
    expect(shortList([])).toBe('')
  })

  it.each([
    ['machines=any', 'secrets for every machine with a Secrets scope'],
    ['+Hsm, machines=Federated', '+Hsm, secrets only for federated machines'],
    [
      'default=Standard, machines=Certificate+Federated, byok=cleared',
      'default=Standard, secrets only for machines with a certificate and federated machines, byok=cleared',
    ],
    // the records from before the setting
    ['default=Standard, mtls=True', 'default=Standard, secrets only for machines with a certificate'],
    ['mtls=False', 'secrets for every machine with a Secrets scope'],
    // nothing about the machines, and a value of a newer API
    ['+Hyok, default=Hsm', '+Hyok, default=Hsm'],
    ['machines=Certificate+Passkey', 'machines=Certificate+Passkey'],
    ['', ''],
  ])('writes the detail %j of a policy change as %j', (detail, words) => {
    expect(policyChangeDetail(detail)).toBe(words)
  })

  it('reads the access view of a policy, also of a record that has only the old member', () => {
    expect(auditedDelivery({ RequireMtlsForSecretDelivery: true, SecretDeliveryKinds: ['Federated'] })).toBe(
      'only federated machines',
    )
    expect(auditedDelivery({ RequireMtlsForSecretDelivery: true })).toBe('only machines with a certificate')
    expect(auditedDelivery({ RequireMtlsForSecretDelivery: false })).toBe('every machine with a Secrets scope')
    expect(auditedDelivery({ SecretDeliveryKinds: ['Passkey'] })).toBeUndefined()
    expect(auditedDelivery({ AllowedProtections: ['Public'] })).toBeUndefined()
    expect(auditedDelivery(undefined)).toBeUndefined()
  })
})
