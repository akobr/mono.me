import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { setupServer } from 'msw/node'
import {
  createMachineAccess,
  getAccessAudit,
  getKeyValueAudit,
  getKeyValuePolicy,
  getMachineAuthentication,
  setKeyValuePolicy,
  setMachineAuthentication,
  type KeyValuePolicyUpdate,
  type MachineCredentialKind,
  type MachineScope,
} from '@42for.net/2splatform.sdk'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, saveDb, type MockDb } from '@/mock/db'

// "Only these machines get secrets" (424-480) in the mock API, through the SDK, with the rules of the API: the two
// members, the options per box, the refusals, the audit, and the 403 of a machine that the setting leaves out.
const server = setupServer(...mockHandlers)
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

const [org, project] = ['acme', 'billing']
const key = 'acme.billing'
const save = (update: KeyValuePolicyUpdate) => setKeyValuePolicy(org, project, update)
const enable = (...kinds: MachineCredentialKind[]) =>
  setMachineAuthentication(key, { EnabledCredentialKinds: kinds, CredentialKind: kinds[0] })

function change(edit: (db: MockDb) => void) {
  const db = loadDb()
  edit(db)
  saveDb(db)
}

const turnOff = (...kinds: MachineCredentialKind[]) => change((db) => (db.turnedOffCredentialKinds = kinds))
const availability = async () =>
  Object.fromEntries(
    ((await getKeyValuePolicy(org, project)).SecretDeliveryOptions ?? []).map((option) => [
      option.Kind,
      option.Availability,
    ]),
  )
const details = async () =>
  ((await getKeyValueAudit(org, project, { operation: 'PolicyChange' })).Items ?? []).map((event) => event.Detail)

describe('the setting in the mock', () => {
  it('starts billing with its federated machines, and every other project with every machine', async () => {
    expect(await getKeyValuePolicy(org, project)).toMatchObject({
      SecretDeliveryKinds: ['Federated'],
      RequireMtlsForSecretDelivery: true,
    })
    expect(await getKeyValuePolicy(org, 'shipping')).toMatchObject({
      SecretDeliveryKinds: [],
      RequireMtlsForSecretDelivery: false,
    })
  })

  it('answers whether each box can be ticked, by the kinds of the project and of the deployment', async () => {
    expect(await availability()).toEqual({ Certificate: 'NotEnabledInProject', Federated: 'Available' })

    await enable('ApiKey', 'CertificateAndApiKey')
    expect(await availability()).toEqual({ Certificate: 'Available', Federated: 'NotEnabledInProject' })

    // one of the two kinds of the box is still offered
    turnOff('Certificate')
    expect(await availability()).toMatchObject({ Certificate: 'Available' })
    turnOff('Certificate', 'CertificateAndApiKey')
    expect(await availability()).toMatchObject({ Certificate: 'NotOffered' })

    // the options are answered, never stored
    expect(loadDb().keyValuePolicies?.[key]).not.toHaveProperty('SecretDeliveryOptions')
  })

  it('saves the kinds with the computed old member, and records what changed', async () => {
    await enable('ApiKey', 'Certificate', 'Federated')
    const saved = await save({ SecretDeliveryKinds: ['Federated', 'Certificate'], RequireMtlsForSecretDelivery: true })
    expect(saved).toMatchObject({
      SecretDeliveryKinds: ['Certificate', 'Federated'],
      RequireMtlsForSecretDelivery: true,
    })
    expect((await details())[0]).toBe('machines=Certificate+Federated')

    const opened = await save({ SecretDeliveryKinds: [], RequireMtlsForSecretDelivery: false })
    expect(opened).toMatchObject({ SecretDeliveryKinds: [], RequireMtlsForSecretDelivery: false })
    expect(opened.Version).toBe(saved.Version! + 1)
    expect((await details())[0]).toBe('machines=any')

    const record = (await getAccessAudit('acme', { action: 'KeyValuePolicyChanged' })).Items?.[0]
    expect(JSON.parse(record!.OldValue!)).toMatchObject({ SecretDeliveryKinds: ['Certificate', 'Federated'] })
    expect(JSON.parse(record!.NewValue!)).toMatchObject({
      RequireMtlsForSecretDelivery: false,
      SecretDeliveryKinds: [],
    })
  })

  it('stores no version for an update that changes nothing, and still checks its expected version', async () => {
    const before = await getKeyValuePolicy(org, project)
    expect((await save({ SecretDeliveryKinds: ['Federated'] })).Version).toBe(before.Version)
    expect((await save({ ExpectedVersion: before.Version })).Version).toBe(before.Version)
    await expect(save({ SecretDeliveryKinds: ['Federated'], ExpectedVersion: 1 })).rejects.toMatchObject({
      status: 409,
      errorCode: 'PolicyVersionMismatch',
    })
  })

  it('takes the old member alone from an older client: true keeps a limit, false opens', async () => {
    await enable('Certificate', 'Federated')
    expect((await save({ RequireMtlsForSecretDelivery: true })).SecretDeliveryKinds).toEqual(['Federated'])
    expect((await save({ RequireMtlsForSecretDelivery: false })).SecretDeliveryKinds).toEqual([])
    expect((await save({ RequireMtlsForSecretDelivery: true })).SecretDeliveryKinds).toEqual(['Certificate'])
  })

  it('refuses an update that contradicts itself or names an unknown box', async () => {
    const refusal = { status: 400, errorCode: 'InvalidSecretDelivery' }
    await expect(
      save({ SecretDeliveryKinds: ['Federated'], RequireMtlsForSecretDelivery: false }),
    ).rejects.toMatchObject(refusal)
    await expect(save({ SecretDeliveryKinds: [], RequireMtlsForSecretDelivery: true })).rejects.toMatchObject(refusal)
    await expect(save({ SecretDeliveryKinds: ['Passkey' as never] })).rejects.toMatchObject(refusal)
    await expect(save({ SecretDeliveryKinds: ['' as never] })).rejects.toMatchObject(refusal)
    await expect(enable('' as never)).rejects.toMatchObject({ status: 400 })
    expect((await getKeyValuePolicy(org, project)).SecretDeliveryKinds).toEqual(['Federated'])
  })

  it('refuses a new box without a credential kind, and always lets one be unticked', async () => {
    await expect(save({ SecretDeliveryKinds: ['Certificate', 'Federated'] })).rejects.toMatchObject({
      status: 409,
      errorCode: 'SecretDeliveryKindNotAvailable',
      message:
        "The secrets can't be limited to machines with a certificate: the project enables no machine credential kind for them.",
    })
    turnOff('Certificate', 'CertificateAndApiKey')
    await expect(save({ SecretDeliveryKinds: ['Certificate'] })).rejects.toMatchObject({
      message:
        "The secrets can't be limited to machines with a certificate: this deployment offers no machine credential kind for them.",
    })

    // the last kind of the ticked box goes: it stays, can be saved again, and can be unticked
    await enable('ApiKey')
    expect(await getKeyValuePolicy(org, project)).toMatchObject({ SecretDeliveryKinds: ['Federated'] })
    expect((await save({ SecretDeliveryKinds: ['Federated'] })).SecretDeliveryKinds).toEqual(['Federated'])
    expect((await save({ SecretDeliveryKinds: [] })).SecretDeliveryKinds).toEqual([])
  })

  it('reads a policy that a tab stored before the setting by its old member', async () => {
    await getKeyValuePolicy(org, project)
    change((db) => {
      const policy = db.keyValuePolicies![key]!
      delete policy.SecretDeliveryKinds
      policy.RequireMtlsForSecretDelivery = true
    })
    expect((await getKeyValuePolicy(org, project)).SecretDeliveryKinds).toEqual(['Certificate'])
  })
})

describe('the credential kinds that the deployment turns off', () => {
  it('fall back to no kind that the project never asked for', async () => {
    turnOff('ApiKey', 'Federated')
    expect(await getMachineAuthentication(key)).toMatchObject({ EnabledCredentialKinds: [], CredentialKind: null })
    await expect(createMachineAccess(org, project, { Scopes: ['ConfigurationRead'] })).rejects.toMatchObject({
      status: 400,
      errorCode: 'MachineAccessNotSupported',
      message: 'The project acme.billing enables no machine credential kind that this deployment offers.',
    })
  })

  it('leave the other enabled kinds, with a default among them', async () => {
    turnOff('ApiKey')
    expect(await getMachineAuthentication(key)).toMatchObject({
      EnabledCredentialKinds: ['Federated'],
      CredentialKind: 'Federated',
    })
    await expect(enable('ApiKey', 'Federated')).rejects.toMatchObject({
      status: 400,
      message: 'The machine credential kind ApiKey is turned off in this deployment.',
    })
  })

  it('leave the deployment default to a project that asked for no kind', async () => {
    change((db) => delete db.accessPoints[key]!.MachineAuthentication)
    expect(await getMachineAuthentication(key)).toMatchObject({
      EnabledCredentialKinds: ['ApiKey'],
      CredentialKind: 'ApiKey',
    })
  })
})

describe('a machine that asks for a secret', () => {
  const url = 'http://api.test/api/v1/acme/billing/default/key-values/db.password'

  function addMachine(kind: MachineCredentialKind | undefined, ...scopes: MachineScope[]) {
    change((db) => db.machines![key]!.push({ Id: 'mach-caller', CredentialKind: kind, Scopes: scopes }))
  }

  const setDelivery = (kinds: ('Certificate' | 'Federated')[]) =>
    change((db) => {
      const policy = db.keyValuePolicies![key]!
      policy.SecretDeliveryKinds = kinds
      policy.RequireMtlsForSecretDelivery = kinds.length > 0
    })

  const headers = { Authorization: 'ApiKey mach-caller', 'Content-Type': 'application/json' }
  const read = async () => {
    const response = await fetch(`${url}?reveal=true`, { headers })
    return { status: response.status, body: (await response.json()) as { ErrorCode?: string; Message?: string } }
  }
  const write = async () => {
    const response = await fetch(url, {
      method: 'PUT',
      headers,
      body: JSON.stringify({ Protection: 'Standard', Value: 'new' }),
    })
    return { status: response.status, body: (await response.json()) as { ErrorCode?: string; Message?: string } }
  }

  it.each<['Certificate' | 'Federated' | 'both', MachineCredentialKind, string | undefined, string | undefined]>([
    ['Federated', 'Federated', undefined, undefined],
    [
      'Federated',
      'ApiKey',
      'FederationRequired',
      'This project gives its secrets only to federated machines.',
    ],
    [
      'Certificate',
      'Federated',
      'MtlsRequired',
      'This project gives its secrets only to machines that present a certificate (mTLS).',
    ],
    ['Certificate', 'CertificateAndApiKey', undefined, undefined],
    [
      'both',
      'ApiKey',
      'MtlsRequired',
      'This project gives its secrets only to machines that present a certificate (mTLS) and to federated machines.',
    ],
  ])('with %s ticked, a machine of the kind %s gets %s for reads and writes', async (box, kind, code, message) => {
    await getKeyValuePolicy(org, project)
    setDelivery(box === 'both' ? ['Certificate', 'Federated'] : [box])
    addMachine(kind, 'ConfigurationRead', 'ConfigurationWrite', 'SecretsRead', 'SecretsWrite')

    for (const answer of [await read(), await write()]) {
      expect(answer.status).toBe(code ? 403 : 200)
      expect(answer.body.ErrorCode).toBe(code)
      expect(answer.body.Message).toBe(message)
    }
  })

  it('needs its Secrets scope too, and never affects a person', async () => {
    await getKeyValuePolicy(org, project)
    setDelivery([])
    addMachine('ApiKey', 'ConfigurationRead', 'SecretsRead')
    expect((await read()).status).toBe(200)
    expect((await write()).body.ErrorCode).toBe('AccessDenied')

    setDelivery(['Certificate'])
    expect((await fetch(`${url}?reveal=true`)).status).toBe(200)
  })
})
