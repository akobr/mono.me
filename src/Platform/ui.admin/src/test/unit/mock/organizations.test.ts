import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { setupServer } from 'msw/node'
import {
  createAccessPoint,
  createAccount,
  createMachineAccess,
  deleteAccessPoint,
  deleteKeyValue,
  exportKeyValues,
  getAccessAudit,
  getAccessPoint,
  getAccessPoints,
  getKeyValue,
  getKeyValuePolicy,
  getMachineAuthentication,
  getOrganizationFeatures,
  getSharedCertificates,
  importKeyValues,
  issueSharedCertificate,
  protectKeyValues,
  purgeAccessPoint,
  resetMachineAccess,
  setKeyValue,
  setKeyValuePolicy,
  setMachineAuthentication,
  setOrganizationType,
  StorytellerError,
  type AccountRole,
  type FeatureState,
  type KeyValueProtection,
  type MachineCredentialKind,
} from '@42for.net/2splatform.sdk'
import { mockAgreements } from '@/mock/agreements'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, mockUser, resetDb, saveDb, type MockDb } from '@/mock/db'
import type { MockPlan } from '@/mock/features'

// The type, the plan and the features of an organization in the mock API (424-458), through the SDK, with the rules and
// the codes of the API. The refusals of the other handlers follow the same state that GET …/features answers.

const server = setupServer(...mockHandlers)
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
beforeEach(() => {
  resetDb('default')
})
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

const [org, project, view] = ['acme', 'billing', 'default']
const key = 'acme.billing'
const day = 86_400_000
const inDays = (days: number) => new Date(Date.now() + days * day).toISOString()

function change(edit: (db: MockDb) => void) {
  const db = loadDb()
  edit(db)
  saveDb(db)
}

const setPlan = (plan: Partial<MockPlan>, organization = org) =>
  change((db) => ((db.plans ??= {})[organization] = { IntroducedAt: inDays(-10), ...plan }))
const setCapacity = (signedUpAs: 'Business' | 'Consumer') => change((db) => (db.account!.SignedUpAs = signedUpAs))
const setRole = (accessPoint: string, role: AccountRole) =>
  change((db) => {
    db.accessPoints[accessPoint]!.AccessMap![mockUser.id] = role
    db.account!.AccessMap![accessPoint] = role
  })
const makePersonal = (organization = org) =>
  change((db) => {
    db.accessPoints[organization]!.Type = 'Personal'
    db.personalOrganization = organization
  })
const turnOff = (...kinds: MachineCredentialKind[]) => change((db) => (db.turnedOffCredentialKinds = kinds))
const turnOffLevels = (...levels: KeyValueProtection[]) => change((db) => (db.turnedOffProtections = levels))
const allow = (...levels: KeyValueProtection[]) =>
  change((db) => {
    db.keyValuePolicies![key]!.AllowedProtections = ['Public', 'Standard', ...levels]
  })

/** The refusal of a call that must fail: its status, code and message. */
async function refusal(action: Promise<unknown>) {
  const error: unknown = await action.then(
    () => undefined,
    (reason: unknown) => reason,
  )
  expect(error).toBeInstanceOf(StorytellerError)
  const { status, errorCode, message } = error as StorytellerError
  return { status, errorCode, message }
}

const states = (list: FeatureState[] | undefined) => Object.fromEntries((list ?? []).map((entry) => [entry.Name, entry]))
const notOffered = (words: string) => ({
  status: 409,
  errorCode: 'FeatureNotOffered',
  message: `This deployment doesn't offer ${words}.`,
})
const notOfferedLevel = (level: string) => ({
  status: 409,
  errorCode: 'FeatureNotOffered',
  message: `This deployment doesn't offer the protection level '${level}' now. The stored values are kept, but none can be read or written.`,
})
const notInPlan = (words: string) => ({
  status: 409,
  errorCode: 'FeatureNotInPlan',
  message: `The plan of the organization 'acme' doesn't include ${words}.`,
})

describe('the type of an organization', () => {
  it('is commercial without a stored one, and a project has none', async () => {
    expect((await getAccessPoint('acme')).Type).toBe('Commercial')
    expect(await getAccessPoint(key)).not.toHaveProperty('Type')
    const types = Object.fromEntries((await getAccessPoints()).map((point) => [point.Key, point.Type]))
    expect(types).toEqual({ acme: 'Commercial', [key]: undefined })
  })

  it('follows the capacity of the account when nobody asks for one', async () => {
    await createAccessPoint({ Organization: 'globex', Project: 'portal' })
    expect((await getAccessPoint('globex')).Type).toBe('Commercial')

    setCapacity('Consumer')
    await createAccessPoint({ Organization: 'ada-home', Project: 'garden' })
    expect((await getAccessPoint('ada-home')).Type).toBe('Personal')
    expect(loadDb().personalOrganization).toBe('ada-home')
    // the record of a new organization names its type
    const { Items } = await getAccessAudit('ada-home', { action: 'AccessPointCreated' })
    expect(Items?.find((entry) => entry.AccessPointKey === 'ada-home')?.Detail).toBe('Type: Personal')
  })

  it('is asked for by its name, and only once personal', async () => {
    expect(await refusal(createAccessPoint({ Organization: 'globex', OrganizationType: 'Family', Project: 'portal' }))).toEqual({
      status: 400,
      errorCode: 'InvalidOrganizationType',
      message: "'Family' is no type of an organization: use Personal or Commercial.",
    })

    await createAccessPoint({ Organization: 'ada-home', OrganizationType: 'Personal', Project: 'garden' })
    expect(await refusal(createAccessPoint({ Organization: 'ada-car', OrganizationType: 'Personal', Project: 'trips' }))).toEqual({
      status: 409,
      errorCode: 'PersonalOrganizationExists',
      message: `The account '${mockUser.id}' has a personal organization already, 'ada-home'. An account has one: switch it to a commercial one first.`,
    })
    expect(loadDb().accessPoints).not.toHaveProperty('ada-car')

    // a commercial one doesn't count
    await setOrganizationType('ada-home', { Type: 'Commercial' })
    await createAccessPoint({ Organization: 'ada-car', OrganizationType: 'Personal', Project: 'trips' })
    expect((await getAccessPoint('ada-car')).Type).toBe('Personal')
  })

  // A restore would give the account a second one (424-390).
  it('counts while its organization is deleted, until the purge, which takes its plan along', async () => {
    await createAccessPoint({ Organization: 'ada-home', OrganizationType: 'Personal', Project: 'garden' })
    setPlan({ Plan: 'PersonalPlus' }, 'ada-home')
    const { PurgeAfter } = await deleteAccessPoint('ada-home', { confirm: 'ada-home' })
    const another = () => createAccessPoint({ Organization: 'ada-car', OrganizationType: 'Personal', Project: 'trips' })
    const until = PurgeAfter!.slice(0, 19).replace('T', ' ')
    expect(await refusal(another())).toEqual({
      status: 409,
      errorCode: 'PersonalOrganizationExists',
      message: `The account '${mockUser.id}' has a personal organization already, 'ada-home'. It is deleted, but counts until it is purged: after ${until}Z, or a few minutes after you delete it for good. You can also restore it and switch it to a commercial one.`,
    })

    await purgeAccessPoint('ada-home', { confirm: 'ada-home' })
    expect(loadDb().plans).not.toHaveProperty('ada-home')
    await another()
    expect((await getAccessPoint('ada-car')).Type).toBe('Personal')
  })

  it('is never commercial for a private person', async () => {
    setCapacity('Consumer')
    expect(await refusal(createAccessPoint({ Organization: 'globex', OrganizationType: 'Commercial', Project: 'portal' }))).toEqual({
      status: 409,
      errorCode: 'BusinessAccountRequired',
      message:
        'A commercial organization needs a business account, and this account signed up as a private person: accept the agreements as a business first.',
    })
  })

  it('of an existing organization has to match, when a project is added with one', async () => {
    await createAccessPoint({ Organization: 'acme', OrganizationType: 'Commercial', Project: 'returns' })
    expect(await refusal(createAccessPoint({ Organization: 'acme', OrganizationType: 'Personal', Project: 'claims' }))).toEqual({
      status: 400,
      errorCode: 'InvalidOrganizationType',
      message: "The organization 'acme' exists and is Commercial: its type is not changed by adding a project to it.",
    })
  })

  it.each([
    ['Business', 'Commercial'],
    ['Consumer', 'Personal'],
  ] as const)('of a new account that signed up as %s is %s', async (signedUpAs, type) => {
    resetDb('new-user')
    const current = mockAgreements()
    await createAccount({
      Organization: 'globex',
      Project: 'portal',
      SignedUpAs: signedUpAs,
      AgeConfirmed: true,
      CustomerLicenseVersion: current.CustomerLicense.Version,
      DataProcessingVersion: signedUpAs === 'Business' ? current.DataProcessing.Version : undefined,
    })
    expect((await getAccessPoint('globex')).Type).toBe(type)
  })
})

describe('the switch to commercial', () => {
  beforeEach(() => makePersonal())

  it('changes the type once, with a record of it', async () => {
    expect(await setOrganizationType('acme', { Type: 'Commercial' })).toMatchObject({ Key: 'acme', Type: 'Commercial' })
    // the same type again changes nothing
    expect(await setOrganizationType('acme', { Type: 'Commercial' })).toMatchObject({ Type: 'Commercial' })
    const { Items } = await getAccessAudit('acme', { action: 'OrganizationTypeChanged' })
    expect(Items).toHaveLength(1)
    expect(Items![0]).toMatchObject({ AccessPointKey: 'acme', OldValue: 'Personal', NewValue: 'Commercial' })
  })

  it('has no way back', async () => {
    await setOrganizationType('acme', { Type: 'Commercial' })
    expect(await refusal(setOrganizationType('acme', { Type: 'Personal' }))).toEqual({
      status: 409,
      errorCode: 'OrganizationTypeChangeRefused',
      message: "The organization 'acme' is commercial: only the operator of the platform makes it a personal one.",
    })
  })

  it('needs a business account, an Owner, a type and an organization', async () => {
    setCapacity('Consumer')
    expect((await refusal(setOrganizationType('acme', { Type: 'Commercial' }))).errorCode).toBe('BusinessAccountRequired')
    expect((await refusal(setOrganizationType('acme', { Type: 'Family' }))).errorCode).toBe('InvalidOrganizationType')
    expect((await refusal(setOrganizationType(key, { Type: 'Commercial' }))).status).toBe(400)

    setCapacity('Business')
    setRole('acme', 'Administrator')
    expect((await refusal(setOrganizationType('acme', { Type: 'Commercial' }))).status).toBe(403)
    expect(loadDb().accessPoints.acme!.Type).toBe('Personal')
  })

  it('ends the personal plan: what it included goes on for 60 days from now', async () => {
    setPlan({ Plan: 'PersonalPlus', IntroducedAt: inDays(-300) })
    expect(states((await getOrganizationFeatures('acme')).Features).Certificates!.State).toBe('Available')

    await setOrganizationType('acme', { Type: 'Commercial' })
    const answer = await getOrganizationFeatures('acme')
    expect(answer).toMatchObject({ Type: 'Commercial', Plan: { State: 'Current', Name: 'CommercialFree', Title: 'Free' } })
    const { Certificates, Hyok } = states(answer.Features)
    expect(Certificates!.State).toBe('NotInPlan')
    expect(Date.parse(Certificates!.WorksUntil!) - Date.now()).toBeGreaterThan(59 * day)
    // secrets go on without an end
    expect(Hyok).toEqual({ Name: 'Hyok', State: 'NotInPlan', IsAddOn: false })
  })
})

describe('the features of an organization', () => {
  it('are everything the deployment offers without a plan', async () => {
    const answer = await getOrganizationFeatures('acme')
    expect(answer).toMatchObject({ Organization: 'acme', Type: 'Commercial', Plan: { State: 'None' } })
    expect(answer.Features!.map((feature) => [feature.Name, feature.State])).toEqual([
      ['ApiKeys', 'Available'],
      ['ClientCredentials', 'Available'],
      ['FederatedMachines', 'Available'],
      ['Certificates', 'Available'],
      ['Hsm', 'Available'],
      ['Byok', 'Available'],
      ['Hyok', 'Available'],
      // no deployment offers these two yet
      ['ExternalStores', 'NotOffered'],
      ['Sso', 'NotOffered'],
    ])
    expect(answer.MachineCredentialKinds!.every((kind) => kind.State === 'Available')).toBe(true)
    expect(answer.SecretProtections!.map((level) => level.Name)).toEqual(['Standard', 'Hsm', 'Byok', 'Hyok'])
  })

  it('are read with any role on the organization or a project of it', async () => {
    expect((await getOrganizationFeatures('northwind.portal')).Organization).toBe('northwind')
    expect((await refusal(getOrganizationFeatures('northwind'))).status).toBe(403)
  })

  it('follow the plan, its add-ons and their ends', async () => {
    setPlan({ Plan: 'CommercialBusiness', ExpiresAt: inDays(100), AddOns: { Hsm: {} }, IntroducedAt: inDays(-1) })
    turnOffLevels('Hyok')
    const answer = await getOrganizationFeatures(key)
    expect(answer.Plan).toMatchObject({ State: 'Current', Title: 'Business' })
    const { Byok, Hsm, Hyok, ApiKeys } = states(answer.Features)
    expect(Byok).toMatchObject({ State: 'Available', IsAddOn: false, ExpiresAt: answer.Plan!.ExpiresAt })
    expect(Hsm).toEqual({ Name: 'Hsm', State: 'Available', IsAddOn: true })
    expect(Hyok).toEqual({ Name: 'Hyok', State: 'NotOffered', IsAddOn: false })
    expect(ApiKeys).toEqual({ Name: 'ApiKeys', State: 'Available', IsAddOn: false })
  })

  it('fall back to the free plan when the plan ended, and when it is one of the other type', async () => {
    setPlan({ Plan: 'CommercialBusiness', ExpiresAt: inDays(-5), IntroducedAt: inDays(-90) })
    const ended = await getOrganizationFeatures('acme')
    expect(ended.Plan).toEqual({ State: 'Current', Name: 'CommercialFree', Title: 'Free' })
    const { Certificates, Hsm } = states(ended.Features)
    // 60 days from the end of the plan, the latest reason
    expect(Math.round((Date.parse(Certificates!.WorksUntil!) - Date.now()) / day)).toBe(55)
    // the free plan has no add-ons
    expect(Hsm!.IsAddOn).toBe(false)

    setPlan({ Plan: 'PersonalPlus' })
    expect((await getOrganizationFeatures('acme')).Plan!.Name).toBe('CommercialFree')
  })

  it('are decided by no plan before the plans are introduced', async () => {
    setPlan({ Plan: 'CommercialFree', IntroducedAt: inDays(1) })
    const answer = await getOrganizationFeatures('acme')
    expect(answer.Plan).toEqual({ State: 'None' })
    expect(states(answer.Features).Certificates!.State).toBe('Available')
  })

  it('keep the ends of the last known plan, which never becomes the free one', async () => {
    makePersonal()
    setPlan({
      Plan: 'PersonalPlus',
      ExpiresAt: inDays(-5),
      AddOns: { Byok: { ExpiresAt: inDays(5) } },
      State: 'LastKnown',
      IntroducedAt: inDays(-90),
    })
    const ended = await getOrganizationFeatures('acme')
    expect(ended.Plan).toEqual({ State: 'LastKnown', Name: 'PersonalPlus', Title: 'Plus' })
    // the free plan of the type includes them
    const { FederatedMachines, Byok } = states(ended.Features)
    expect(FederatedMachines).toMatchObject({ State: 'NotInPlan', IsAddOn: false })
    expect(Math.round((Date.parse(FederatedMachines!.WorksUntil!) - Date.now()) / day)).toBe(55)
    // it was in the plan and added, so it ends with the later of the two
    expect(Byok).toMatchObject({ State: 'Available', ExpiresAt: loadDb().plans!.acme!.AddOns!.Byok!.ExpiresAt })

    // the type changed while no plan could be read
    change((db) => (db.accessPoints.acme!.Type = 'Commercial'))
    setPlan({ Plan: 'PersonalPlus', State: 'LastKnown' })
    const switched = await getOrganizationFeatures('acme')
    expect(switched.Plan!.Name).toBe('PersonalPlus')
    expect(states(switched.Features).Certificates!.State).toBe('Available')
  })

  it('say what a plan that can not be read leaves unknown', async () => {
    setPlan({ Plan: 'CommercialBusiness', ExpiresAt: inDays(100), State: 'LastKnown' })
    const lastKnown = await getOrganizationFeatures('acme')
    expect(lastKnown.Plan).toEqual({ State: 'LastKnown', Name: 'CommercialBusiness', Title: 'Business' })
    expect(states(lastKnown.Features).Hsm!.IsAddOn).toBe(false)

    setPlan({ State: 'Unknown' })
    const unknown = await getOrganizationFeatures('acme')
    expect(unknown.Plan).toEqual({ State: 'Unknown' })
    expect(states(unknown.Features).FederatedMachines).toEqual({ Name: 'FederatedMachines', State: 'NotInPlan', IsAddOn: false })
  })

  it('differ between the organizations of the showcase', async () => {
    resetDb('showcase')
    const gatherly = await getOrganizationFeatures('gatherly')
    expect(gatherly.Plan!.Title).toBe('Starter')
    expect(states(gatherly.Features)).toMatchObject({
      Hsm: { State: 'Available', IsAddOn: true },
      Certificates: { State: 'NotInPlan' },
    })
    const ledgerline = await getOrganizationFeatures('ledgerline')
    expect(ledgerline.Plan!.Title).toBe('Business')
    expect(states(ledgerline.Features).Hsm).toMatchObject({ State: 'NotInPlan', IsAddOn: true })
    expect((await getOrganizationFeatures('fabrikam')).Plan!.State).toBe('None')
  })
})

describe('the machines', () => {
  const enable = (...kinds: MachineCredentialKind[]) =>
    setMachineAuthentication(key, { EnabledCredentialKinds: kinds, CredentialKind: kinds[0] })
  const create = (kind?: MachineCredentialKind) =>
    createMachineAccess(org, project, { Scopes: ['ConfigurationRead'], CredentialKind: kind })

  it('of a kind that is turned off can not be enabled, created or reset', async () => {
    turnOff('Certificate', 'CertificateAndApiKey')
    expect(await refusal(enable('ApiKey', 'Certificate'))).toEqual(notOffered('machines with a certificate (Certificate)'))
    expect(await refusal(create('CertificateAndApiKey'))).toEqual(
      notOffered('machines with a certificate and an API key (CertificateAndApiKey)'),
    )
    expect((await refusal(resetMachineAccess(org, project, 'mach-billing-sync'))).errorCode).toBe('FeatureNotOffered')
    expect((await refusal(issueSharedCertificate(org, project, { Label: 'ci' }))).errorCode).toBe('FeatureNotOffered')
    // what is there is still listed
    expect(await getSharedCertificates(org, project)).toHaveLength(1)
  })

  it('of a kind outside the plan can not be enabled or created, and the ones of the project stay', async () => {
    setPlan({ Plan: 'CommercialFree' })
    expect(await refusal(enable('ApiKey', 'Federated', 'Certificate'))).toEqual(
      notInPlan('machines with a certificate (Certificates)'),
    )
    // billing has Federated already: it is saved again, but no new machine of it is created
    expect((await enable('ApiKey', 'Federated')).EnabledCredentialKinds).toEqual(['ApiKey', 'Federated'])
    expect(await refusal(create('Federated'))).toEqual(notInPlan('federated machines (FederatedMachines)'))
    expect((await create('ApiKey')).CredentialKind).toBe('ApiKey')
    expect((await resetMachineAccess(org, project, 'mach-invoicing-worker')).AccessKey).toBeTruthy()
    expect(await refusal(issueSharedCertificate(org, project, { Label: 'ci' }))).toEqual(
      notInPlan('machines with a certificate and an API key (Certificates)'),
    )
  })

  it('keep a kind of the project that is turned off, and name it apart', async () => {
    turnOff('Federated')
    expect(await getMachineAuthentication(key)).toMatchObject({
      EnabledCredentialKinds: ['ApiKey'],
      TurnedOffCredentialKinds: ['Federated'],
    })
    await enable('ApiKey')
    turnOff()
    const restored = await getMachineAuthentication(key)
    expect(restored.EnabledCredentialKinds).toEqual(['ApiKey', 'Federated'])
    expect(restored).not.toHaveProperty('TurnedOffCredentialKinds')

    // offered again since the client read it: kept when it is sent back, and never added
    const sentBack = { EnabledCredentialKinds: ['ApiKey' as const], TurnedOffCredentialKinds: ['Federated' as const] }
    expect((await setMachineAuthentication(key, sentBack)).EnabledCredentialKinds).toEqual(['ApiKey', 'Federated'])
    await enable('ApiKey')
    expect((await setMachineAuthentication(key, sentBack)).EnabledCredentialKinds).toEqual(['ApiKey'])
  })
})

describe('the secrets', () => {
  const secret = 'db.password'
  const write = (name: string, protection: KeyValueProtection) =>
    setKeyValue(org, project, view, name, { Protection: protection, Value: 'value' })
  const levelOf = async (name: string) => (await getKeyValue(org, project, view, name)).Protection

  beforeEach(async () => {
    // the policy and the pairs of billing are seeded on first use
    await getKeyValuePolicy(org, project)
    allow('Hsm')
    await write('hsm.secret', 'Hsm')
  })

  it('of a level that is turned off are neither read nor written, and stay', async () => {
    turnOffLevels('Hsm')
    const refused = notOfferedLevel('Hsm')
    expect(await refusal(getKeyValue(org, project, view, 'hsm.secret', { reveal: true }))).toEqual(refused)
    expect(await refusal(write('hsm.secret', 'Hsm'))).toEqual(refused)
    expect(await refusal(exportKeyValues(org, project, view, { IncludeSecrets: true, KeyPrefix: 'hsm.' }))).toEqual(refused)
    expect(await refusal(protectKeyValues(org, project, view, { Keys: [secret], Protection: 'Hsm' }))).toEqual(refused)
    // away from the level is a read of its value
    const { Items } = await protectKeyValues(org, project, view, { Keys: ['hsm.secret'], Protection: 'Standard' })
    expect(Items).toEqual([
      { Key: 'hsm.secret', Outcome: 'Failed', ErrorCode: 'FeatureNotOffered', Message: refused.message },
    ])
    expect(await levelOf('hsm.secret')).toBe('Hsm')

    turnOffLevels()
    expect((await getKeyValue(org, project, view, 'hsm.secret', { reveal: true })).Value).toBe('value')
  })

  it('of a level outside the plan go on, and no new one is made', async () => {
    setPlan({ Plan: 'CommercialStarter' })
    const refused = notInPlan("the protection level 'Hsm' (Hsm)")
    expect((await getKeyValue(org, project, view, 'hsm.secret', { reveal: true })).Value).toBe('value')
    expect((await write('hsm.secret', 'Hsm')).Version).toBe(2)
    expect(await refusal(write('hsm.other', 'Hsm'))).toEqual(refused)
    expect(await refusal(write(secret, 'Hsm'))).toEqual(refused)
    expect(await refusal(protectKeyValues(org, project, view, { Keys: [secret], Protection: 'Hsm' }))).toEqual(refused)
  })

  it('can not get a level in the project that is turned off or not in the plan', async () => {
    allow()
    const allowHsm = () => setKeyValuePolicy(org, project, { AllowedProtections: ['Public', 'Standard', 'Hsm'] })
    turnOffLevels('Hsm')
    expect(await refusal(allowHsm())).toEqual(notOfferedLevel('Hsm'))
    turnOffLevels()
    setPlan({ Plan: 'CommercialBusiness' })
    expect(await refusal(allowHsm())).toEqual(notInPlan("the protection level 'Hsm' (Hsm)"))
    setPlan({ Plan: 'CommercialBusiness', AddOns: { Hsm: {} } })
    expect((await allowHsm()).AllowedProtections).toContain('Hsm')
  })

  it('are refused for the deployment before the plan when one save allows several levels', async () => {
    allow()
    turnOffLevels('Byok')
    setPlan({ Plan: 'CommercialStarter' })
    const save = setKeyValuePolicy(org, project, { AllowedProtections: ['Public', 'Standard', 'Hsm', 'Byok'] })
    expect(await refusal(save)).toEqual(notOfferedLevel('Byok'))
  })

  const importOf = (...items: [key: string, protection: KeyValueProtection][]) =>
    importKeyValues(org, project, view, {
      Format: '2s.key-values.v1',
      Items: items.map(([Key, Protection]) => ({ Key, Protection, Value: 'new' })),
    })

  it('are refused per item in an import', async () => {
    await write('hsm.gone', 'Hsm')
    await deleteKeyValue(org, project, view, 'hsm.gone')
    setPlan({ Plan: 'CommercialStarter' })
    const error = await importOf(['hsm.secret', 'Hsm'], ['hsm.other', 'Hsm'], [secret, 'Hsm'], ['hsm.gone', 'Hsm']).catch(
      (reason: unknown) => reason,
    )
    expect(error).toMatchObject({ status: 400, errorCode: 'ImportInvalid' })
    const { message } = notInPlan("the protection level 'Hsm' (Hsm)")
    // the project allows the level, so only the plan refuses: a new secret, one that changes to it, and a deleted one
    expect(((error as StorytellerError).body as { Details: unknown }).Details).toEqual(
      [
        ['hsm.other', 'Create'],
        [secret, 'Update'],
        ['hsm.gone', 'Create'],
      ].map(([Key, Action]) => ({ Key, Protection: 'Hsm', Action, ErrorCode: 'FeatureNotInPlan', Message: message })),
    )
  })

  it('get a new value of their level in an import, also without the plan', async () => {
    setPlan({ Plan: 'CommercialStarter' })
    expect((await importOf(['hsm.secret', 'Hsm'])).Items).toMatchObject([{ Key: 'hsm.secret', Action: 'Update' }])
  })
})
