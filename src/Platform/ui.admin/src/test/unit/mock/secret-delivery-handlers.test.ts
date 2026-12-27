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
      TurnedOffCredentialKinds: ['ApiKey'],
    })
    // the project has the kind already, so it is saved again; one it doesn't have is refused (424-458)
    expect(await enable('ApiKey', 'Federated')).toMatchObject({ EnabledCredentialKinds: ['Federated'] })
    turnOff('ApiKey', 'Certificate')
    await expect(enable('Certificate', 'Federated')).rejects.toMatchObject({
      status: 409,
      errorCode: 'FeatureNotOffered',
      message: "This deployment doesn't offer machines with a certificate (Certificate).",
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
  const view = 'http://api.test/api/v1/acme/billing/default/key-values'

  // what the API asks for besides the Secrets scopes; the mock checks only those
  const readScopes: MachineScope[] = ['ConfigurationRead', 'ConfigurationTransfer']
  const allScopes: MachineScope[] = [...readScopes, 'ConfigurationWrite', 'KeyValueManage', 'SecretsRead', 'SecretsWrite']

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
  interface Answer {
    ErrorCode?: string
    Message?: string
    Items?: { Key: string; Outcome?: string; ErrorCode?: string; Value?: string }[]
  }
  const call = async (path: string, method?: string, body?: object) => {
    const response = await fetch(`${view}/${path}`, { method, headers, body: body && JSON.stringify(body) })
    const text = await response.text()
    return { status: response.status, body: (text ? JSON.parse(text) : {}) as Answer }
  }
  const document = (...items: object[]) => ({ Format: '2s.key-values.v1', Items: items })

  // every explicit request for a secret that a machine can make; the delete comes last, as it takes the key away
  const secretReads: [string, string, object?][] = [
    ['db.password?reveal=true', 'GET'],
    ['db.password/versions/1?reveal=true', 'GET'],
    ['db.password/versions/2/diff', 'GET'],
    ['db.password/versions/2/diff/1', 'GET'],
    ['export', 'POST', { IncludeSecrets: true }],
  ]
  const secretWrites: [string, string, object?][] = [
    ['db.password', 'PUT', { Protection: 'Standard', Value: 'new' }],
    ['import', 'POST', document({ Key: 'db.password', Protection: 'Standard', Value: 'newer' })],
    ['import?dryRun=true', 'POST', document({ Key: 'db.password', Protection: 'Public', Value: 'open' })],
    ['import?dryRun=true&mode=Replace&keyPrefix=db.password', 'POST', document()],
    ['protect', 'POST', { Keys: ['db.password'], Protection: 'Standard' }],
    ['db.password', 'DELETE'],
  ]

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
  ])('with %s ticked, a machine of the kind %s gets %s for every read and write', async (box, kind, code, message) => {
    await getKeyValuePolicy(org, project)
    setDelivery(box === 'both' ? ['Certificate', 'Federated'] : [box])
    addMachine(kind, ...allScopes)

    for (const [path, method, body] of [...secretReads, ...secretWrites]) {
      const answer = await call(path, method, body)
      const done = method === 'DELETE' ? 204 : 200
      expect(answer.status, `${method} ${path}`).toBe(code ? 403 : done)
      expect(answer.body.ErrorCode, `${method} ${path}`).toBe(code)
      expect(answer.body.Message, `${method} ${path}`).toBe(message)
    }
  })

  it('refuses a machine that is left out the reveal of a public pair too, and nothing else without a secret', async () => {
    await getKeyValuePolicy(org, project)
    setDelivery(['Federated'])
    addMachine('ApiKey', ...allScopes)
    // before the key is looked up, so also of a key or a version that does not exist
    for (const path of ['db.host', 'db.host/versions/1', 'db.missing', 'db.host/versions/9']) {
      const answer = await call(`${path}?reveal=true`)
      expect(answer, path).toMatchObject({ status: 403, body: { ErrorCode: 'FederationRequired' } })
    }

    for (const path of ['db.host', 'db.host/versions/2/diff', 'db.password', 'db.password/versions/1']) {
      expect((await call(path)).status, path).toBe(200)
    }
    // a value that nobody can compare on the server is no refusal
    expect((await call('worker.key/versions/1/diff')).body.ErrorCode).toBe('NotSupportedForProtection')
    // a secret without a value stays as it is, so nothing is written
    const items = [
      { Key: 'db.host', Protection: 'Public', Value: 'new' },
      { Key: 'db.password', Protection: 'Standard' },
    ]
    expect((await call('import', 'POST', document(...items))).status).toBe(200)
    const exported = await call('export', 'POST', {})
    expect(exported.status).toBe(200)
    expect(exported.body.Items?.find((item) => item.Key === 'db.password')).not.toHaveProperty('Value')
    expect((await call('db.host', 'DELETE')).status).toBe(204)
  })

  it('refuses a public value over a secret, also over a deleted one, and the restore of it per key', async () => {
    await getKeyValuePolicy(org, project)
    addMachine('ApiKey', ...allScopes)
    const open = { Protection: 'Public', Value: 'open' }
    const refused = { status: 403, body: { ErrorCode: 'FederationRequired' } }
    const replace = async () => [
      await call('db.password', 'PUT', open),
      await call('import', 'POST', document({ Key: 'db.password', ...open })),
    ]
    setDelivery(['Federated'])
    expect(await replace()).toMatchObject([refused, refused])

    setDelivery([])
    expect((await call('db.password', 'DELETE')).status).toBe(204)
    setDelivery(['Federated'])
    expect(await replace()).toMatchObject([refused, refused])

    // the restore answers per key, and does not name the setting
    const restore = () => call('restore', 'POST', { Keys: ['db.password'] })
    expect(await restore()).toMatchObject({
      status: 200,
      body: { Items: [{ Key: 'db.password', Outcome: 'Forbidden', ErrorCode: 'AccessDenied' }] },
    })
    setDelivery([])
    expect((await restore()).body.Items).toMatchObject([{ Key: 'db.password', Outcome: 'Done' }])
  })

  it('needs its Secrets scope too, and never affects a person', async () => {
    await getKeyValuePolicy(org, project)
    setDelivery([])
    addMachine('ApiKey', ...allScopes.filter((scope) => scope !== 'SecretsWrite'))
    expect((await call('db.password?reveal=true')).status).toBe(200)
    for (const [path, method, body] of secretWrites) {
      expect((await call(path, method, body)).body.ErrorCode, `${method} ${path}`).toBe('AccessDenied')
    }

    setDelivery(['Certificate'])
    expect((await fetch(`${view}/db.password?reveal=true`)).status).toBe(200)
  })

  it('without the scope to read secrets is refused for the scope, and still reveals a public pair', async () => {
    await getKeyValuePolicy(org, project)
    setDelivery(['Federated'])
    addMachine('ApiKey', ...readScopes)
    for (const [path, method, body] of secretReads) {
      expect((await call(path, method, body)).body.ErrorCode, `${method} ${path}`).toBe('AccessDenied')
    }
    expect((await call('db.host?reveal=true')).status).toBe(200)
    expect((await call('db.missing?reveal=true')).status).toBe(404)
  })
})
