import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { setupServer } from 'msw/node'
import {
  acceptAgreements,
  acceptInvitation,
  createAccount,
  getAccount,
  getAgreements,
  joinExhibition,
  StorytellerError,
} from '@42for.net/2splatform.sdk'
import { mockAgreements } from '@/mock/agreements'
import { mockHandlers } from '@/mock/all-handlers'
import { createSeed, loadDb, resetDb, saveDb, scenarios, storageKey, type MockDb, type MockScenario } from '@/mock/db'

// The agreements of the mock API (424-279), with the rules of the API: GET /access/agreements, the acceptance of an
// account that exists (POST /access/account/agreements), and what creating an account needs (POST /access/account, and
// the join of the exhibition that creates one): how the person signs up and the age, then the versions of that
// capacity (424-357).

const server = setupServer(...mockHandlers)
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

const agreed = { CustomerLicenseVersion: '0.1', DataProcessingVersion: '0.1' }
/** A sign-up as a business, and as a private person, who sends no DPA version. */
const business = { ...agreed, SignedUpAs: 'Business', AgeConfirmed: true }
const consumer = { CustomerLicenseVersion: '0.1', SignedUpAs: 'Consumer', AgeConfirmed: true }
const stored = () => sessionStorage.getItem(storageKey)
/** An acceptance as the API records it; a sign-up records the age. */
const recorded = (
  path: string,
  { signedUpAs = 'Business', age = path === 'Organization' || path === 'Exhibition' } = {},
) => ({
  CustomerLicenseVersion: '0.1',
  ...(signedUpAs === 'Business' ? { DataProcessingVersion: '0.1' } : {}),
  AcceptedAt: expect.any(String),
  Path: path,
  SignedUpAs: signedUpAs,
  ...(age ? { AgeConfirmed: true } : {}),
})

/** Starts the scenario with changed data. */
function start(scenario: MockScenario, change: (db: MockDb) => void = () => {}) {
  const db = resetDb(scenario)
  change(db)
  saveDb(db)
}

/** The deployment asks for no agreements. */
const noAgreements = (db: MockDb) => {
  db.agreements = null
}

/** The account of the default dataset signed up as a private person. */
const asConsumer = (db: MockDb) => {
  db.account!.Agreements = [
    {
      CustomerLicenseVersion: '0.1',
      AcceptedAt: '2026-11-01T10:00:00Z',
      Path: 'Organization',
      SignedUpAs: 'Consumer',
      AgeConfirmed: true,
    },
  ]
  db.account!.SignedUpAs = 'Consumer'
}

/** A POST of the API with a body the SDK does not send, or none. */
async function post(path: string, body?: string) {
  const response = await fetch(`http://api.test/api/v1/${path}`, {
    method: 'POST',
    headers: body === undefined ? undefined : { 'Content-Type': 'application/json' },
    body,
  })
  return { status: response.status, body: (await response.text()) || undefined }
}

/** The refusal of the API, and nothing was written. */
async function expectRefused(request: Promise<unknown>, status: number, errorCode?: string) {
  const before = stored()
  const error: unknown = await request.catch((reason: unknown) => reason)
  expect(error).toBeInstanceOf(StorytellerError)
  expect(error).toMatchObject({ status, ...(errorCode ? { errorCode } : {}) })
  expect(stored()).toBe(before)
  return error as StorytellerError
}

describe.each(scenarios)('the agreements of the %s dataset', (scenario) => {
  it('are version 0.1 of both, at the published addresses, without dates, with the privacy policy', () => {
    expect(createSeed(scenario).agreements).toEqual({
      CustomerLicense: { Version: '0.1', Url: 'https://42for.software/legal/customer-license-agreement' },
      DataProcessing: { Version: '0.1', Url: 'https://42for.software/legal/data-processing-agreement' },
      PrivacyPolicyUrl: 'https://42for.software/legal/privacy-policy',
    })
  })

  it('were accepted by its account as a business when it created its first organization, so nobody is asked', () => {
    const { account } = createSeed(scenario)

    if (scenario === 'new-user' || scenario === 'invited') {
      expect(account).toBeNull()
      return
    }
    expect(account?.Agreements).toEqual([recorded('Organization')])
    expect(account?.SignedUpAs).toBe('Business')
  })
})

describe('the mock database', () => {
  it('is stored under the key of the shape with deleted organizations, projects and views', () => {
    expect(storageKey).toBe('2s-admin:mock-db:6')
  })
})

describe('GET /access/agreements', () => {
  it('answers the current agreements and the privacy policy', async () => {
    start('new-user')

    expect(await getAgreements()).toEqual(mockAgreements())
  })

  it('answers 404 without a body when the deployment asks for none', async () => {
    start('default', noAgreements)

    const error = await expectRefused(getAgreements(), 404)
    expect(error.body).toBeUndefined()
  })
})

describe('POST /access/account/agreements', () => {
  it("records the acceptance of the current versions once, as SignIn in the account's capacity", async () => {
    start('default', (db) => {
      db.agreements!.CustomerLicense.Version = '0.2'
    })
    const next = { ...agreed, CustomerLicenseVersion: '0.2' }

    const account = await acceptAgreements(next)

    expect(account.Agreements).toEqual([
      recorded('Organization'),
      { ...next, AcceptedAt: expect.any(String), Path: 'SignIn', SignedUpAs: 'Business' },
    ])
    expect(account.SignedUpAs).toBe('Business')
    expect((await getAccount()).Agreements).toEqual(account.Agreements)

    // The same versions in the same capacity again change nothing, named or not.
    const before = stored()
    expect(await acceptAgreements(next)).toEqual(account)
    expect(await acceptAgreements({ ...next, SignedUpAs: 'Business' })).toEqual(account)
    expect(stored()).toBe(before)
  })

  it('takes the CLA alone of a private person, whose capacity is the account', async () => {
    start('default', (db) => {
      asConsumer(db)
      db.agreements!.CustomerLicense.Version = '0.2'
    })

    const account = await acceptAgreements({ CustomerLicenseVersion: '0.2' })

    expect(account.Agreements?.at(-1)).toEqual({
      CustomerLicenseVersion: '0.2',
      AcceptedAt: expect.any(String),
      Path: 'SignIn',
      SignedUpAs: 'Consumer',
    })
    expect(account.SignedUpAs).toBe('Consumer')
  })

  it('switches a private person to business with both versions, as SwitchToBusiness', async () => {
    start('default', asConsumer)

    const account = await acceptAgreements({ ...agreed, SignedUpAs: 'Business' })

    expect(account.Agreements).toEqual([
      expect.objectContaining({ SignedUpAs: 'Consumer', Path: 'Organization' }),
      recorded('SwitchToBusiness'),
    ])
    expect(account.SignedUpAs).toBe('Business')
    expect((await getAccount()).SignedUpAs).toBe('Business')
  })

  it('refuses a switch to business without the DPA, naming both current versions', async () => {
    start('default', asConsumer)

    const error = await expectRefused(
      acceptAgreements({ CustomerLicenseVersion: '0.1', SignedUpAs: 'Business' }),
      409,
      'AgreementVersionsOutdated',
    )
    expect(error.message).toContain('the Customer License Agreement 0.1 and the Data Processing Agreement 0.1')
  })

  it.each([
    ['a business account', (db: MockDb) => db],
    [
      'an account that accepted nothing',
      (db: MockDb) => {
        db.account!.Agreements = []
        delete db.account!.SignedUpAs
      },
    ],
  ])('refuses %s as a private person with 409 BusinessToConsumerRefused', async (_what, change) => {
    start('default', (db) => void change(db))

    const error = await expectRefused(
      acceptAgreements({ CustomerLicenseVersion: '0.1', SignedUpAs: 'Consumer' }),
      409,
      'BusinessToConsumerRefused',
    )
    expect(error.message).toBe(
      "A business account becomes a private person's only through the operator of the platform.",
    )
  })

  it('refuses a capacity it does not know with 400 SignUpIncomplete', async () => {
    start('default')

    await expectRefused(acceptAgreements({ ...agreed, SignedUpAs: 'Charity' }), 400, 'SignUpIncomplete')
  })

  it.each([
    ['an older version', { ...agreed, DataProcessingVersion: '0.0' }],
    ['a missing version', { CustomerLicenseVersion: '0.1' }],
    ['no versions', {}],
  ])('refuses %s with 409 AgreementVersionsOutdated, naming the current ones', async (_what, versions) => {
    start('default', (db) => {
      db.account!.Agreements = []
    })

    const error = await expectRefused(acceptAgreements(versions), 409, 'AgreementVersionsOutdated')
    expect(error.message).toContain('the Customer License Agreement 0.1 and the Data Processing Agreement 0.1')
  })

  it('refuses a request without the acceptance, or with a body that is not one', async () => {
    start('default')
    const before = stored()

    expect(await post('access/account/agreements')).toMatchObject({ status: 400 })
    expect(JSON.parse((await post('access/account/agreements', 'null')).body!)).toMatchObject({
      Message: 'The acceptance of the agreements is missing.',
    })
    expect(await post('access/account/agreements', '["0.1"]')).toMatchObject({ status: 400 })
    expect(await post('access/account/agreements', '{"CustomerLicenseVersion":1}')).toMatchObject({ status: 400 })
    expect(await post('access/account/agreements', '{"AgeConfirmed":"yes"}')).toMatchObject({ status: 400 })
    expect(stored()).toBe(before)
  })

  it('answers 404 without an account, and when the deployment asks for none', async () => {
    start('new-user')
    await expectRefused(acceptAgreements(agreed), 404, 'NotFound')

    start('default', noAgreements)
    await expectRefused(acceptAgreements(agreed), 404, 'NotFound')
  })
})

describe('POST /access/account', () => {
  it('records the acceptance of a business with the new account, as Organization, with the age', async () => {
    start('new-user')

    const account = await createAccount({ Organization: 'globex', Project: 'portal', ...business })

    expect(account.Agreements).toEqual([recorded('Organization')])
    expect(account.SignedUpAs).toBe('Business')
    expect(loadDb().account?.Agreements).toEqual([recorded('Organization')])
  })

  it('records the CLA alone of a private person, and no DPA version it sends', async () => {
    start('new-user')

    const account = await createAccount({
      Organization: 'globex',
      Project: 'portal',
      ...consumer,
      DataProcessingVersion: '0.0',
    })

    expect(account.Agreements).toEqual([recorded('Organization', { signedUpAs: 'Consumer' })])
    expect(account.SignedUpAs).toBe('Consumer')
  })

  it.each([
    ['without how the person signs up', { ...agreed, AgeConfirmed: true }],
    ['with a capacity it does not know', { ...agreed, SignedUpAs: 'Charity', AgeConfirmed: true }],
    ['without the age', { ...agreed, SignedUpAs: 'Business' }],
    ['with the age not confirmed', { ...agreed, SignedUpAs: 'Consumer', AgeConfirmed: false }],
    // Checked before the versions: an older client gets the reason it can act on.
    ['with versions only, even outdated ones', { CustomerLicenseVersion: '0.0' }],
  ])('refuses an account %s with 400 SignUpIncomplete and creates nothing', async (_what, request) => {
    start('new-user')

    const error = await expectRefused(
      createAccount({ Organization: 'globex', Project: 'portal', ...request }),
      400,
      'SignUpIncomplete',
    )
    expect(error.message).toBe(
      'Say whether the account signs up as a business or as a private person (SignedUpAs: Business or Consumer), and confirm that the person is at least 18 (AgeConfirmed: true).',
    )
    expect(loadDb().account).toBeNull()
    expect(loadDb().accessPoints.globex).toBeUndefined()
  })

  it.each([
    ['a business without versions', { SignedUpAs: 'Business', AgeConfirmed: true }],
    ['a business without the DPA', { CustomerLicenseVersion: '0.1', SignedUpAs: 'Business', AgeConfirmed: true }],
    ['a business with an older version', { ...business, CustomerLicenseVersion: '0.0' }],
    ['a private person with an older CLA', { ...consumer, CustomerLicenseVersion: '0.0' }],
  ])('refuses %s with 409 AgreementVersionsOutdated and creates nothing', async (_what, request) => {
    start('new-user')

    await expectRefused(
      createAccount({ Organization: 'globex', Project: 'portal', ...request }),
      409,
      'AgreementVersionsOutdated',
    )
    expect(loadDb().account).toBeNull()
    expect(loadDb().accessPoints.globex).toBeUndefined()
  })

  it('names only the CLA to a private person with outdated versions', async () => {
    start('new-user')

    const error = await expectRefused(
      createAccount({ Organization: 'globex', Project: 'portal', ...consumer, CustomerLicenseVersion: '0.0' }),
      409,
      'AgreementVersionsOutdated',
    )
    expect(error.message).toContain('The current one for a private person is the Customer License Agreement 0.1')
  })

  it('needs no answers and no versions, and records none, when the deployment asks for none', async () => {
    start('new-user', noAgreements)

    const account = await createAccount({ Organization: 'globex', Project: 'portal' })
    expect(account.Agreements).toEqual([])
    expect(account.SignedUpAs).toBeUndefined()
  })
})

describe('POST /access/exhibition/join', () => {
  it('records the acceptance with the account it creates, as Exhibition, in either capacity', async () => {
    start('new-user')
    expect((await joinExhibition(business)).Agreements).toEqual([recorded('Exhibition')])

    start('new-user')
    const account = await joinExhibition(consumer)
    expect(account.Agreements).toEqual([recorded('Exhibition', { signedUpAs: 'Consumer' })])
    expect(account.SignedUpAs).toBe('Consumer')
  })

  it.each([
    ['without a body', undefined, 400, 'SignUpIncomplete'],
    ['with versions only', agreed, 400, 'SignUpIncomplete'],
    ['without the age', { ...agreed, SignedUpAs: 'Business' }, 400, 'SignUpIncomplete'],
    ['with an older version', { ...business, DataProcessingVersion: '0.0' }, 409, 'AgreementVersionsOutdated'],
  ])('refuses to create an account %s and writes nothing', async (_what, request, status, code) => {
    start('new-user')

    await expectRefused(joinExhibition(request), status, code)
    expect(loadDb().account).toBeNull()
  })

  it('refuses a body that is not an acceptance, also of an account that exists', async () => {
    start('default')
    const before = stored()

    expect(await post('access/exhibition/join', '"0.1"')).toMatchObject({ status: 400 })
    expect(await post('access/exhibition/join', '{"SignedUpAs":true}')).toMatchObject({ status: 400 })
    expect(stored()).toBe(before)
  })

  it('joins an account that exists whatever the body says, and records nothing for it', async () => {
    start('default', (db) => {
      db.account!.Agreements = []
    })

    const account = await joinExhibition({ ...agreed, CustomerLicenseVersion: '0.0', SignedUpAs: 'Consumer' })

    expect(account.AccessMap).toHaveProperty(['exhibition.exhibition'], 'Reader')
    expect(account.Agreements).toEqual([])
  })

  it('needs no answers and no versions, and records none, when the deployment asks for none', async () => {
    start('new-user', noAgreements)

    expect((await joinExhibition()).Agreements).toEqual([])
  })
})

describe('an accepted invitation', () => {
  it('creates an account without an acceptance: the admin UI asks it once, as a business', async () => {
    start('invited')

    const account = await acceptInvitation('inv_01MOCKBILLING')

    expect(account.Agreements).toEqual([])
    expect(account.SignedUpAs).toBeUndefined()
    // The question accepts them in the account's capacity: a business.
    const accepted = await acceptAgreements({ ...agreed, SignedUpAs: 'Business' })
    expect(accepted.Agreements).toEqual([recorded('SignIn')])
    expect(accepted.SignedUpAs).toBe('Business')
  })
})
