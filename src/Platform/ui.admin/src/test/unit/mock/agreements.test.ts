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
// account that exists (POST /access/account/agreements), and the versions that creating an account needs (POST
// /access/account, and the join of the exhibition that creates one).

const server = setupServer(...mockHandlers)
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

const agreed = { CustomerLicenseVersion: '0.1', DataProcessingVersion: '0.1' }
const stored = () => sessionStorage.getItem(storageKey)
const recorded = (path: string) => ({ ...agreed, AcceptedAt: expect.any(String), Path: path })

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
  it('are version 0.1 of both, at the published addresses, without dates', () => {
    expect(createSeed(scenario).agreements).toEqual({
      CustomerLicense: { Version: '0.1', Url: 'https://42for.software/legal/customer-license-agreement' },
      DataProcessing: { Version: '0.1', Url: 'https://42for.software/legal/data-processing-agreement' },
    })
  })

  it('were accepted by its account when it created its first organization, so nobody is asked', () => {
    const { account } = createSeed(scenario)

    expect(account === null ? null : account.Agreements).toEqual(
      scenario === 'new-user' || scenario === 'invited' ? null : [recorded('Organization')],
    )
  })
})

describe('the mock database', () => {
  it('is stored under the key of the shape with the agreements', () => {
    expect(storageKey).toBe('2s-admin:mock-db:4')
  })
})

describe('GET /access/agreements', () => {
  it('answers the current agreements', async () => {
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
  it('records the acceptance of the current versions once, as SignIn', async () => {
    start('default', (db) => {
      db.agreements!.CustomerLicense.Version = '0.2'
    })
    const next = { ...agreed, CustomerLicenseVersion: '0.2' }

    const account = await acceptAgreements(next)

    expect(account.Agreements).toEqual([
      recorded('Organization'),
      { ...next, AcceptedAt: expect.any(String), Path: 'SignIn' },
    ])
    expect((await getAccount()).Agreements).toEqual(account.Agreements)

    // The same versions again change nothing.
    const before = stored()
    expect(await acceptAgreements(next)).toEqual(account)
    expect(stored()).toBe(before)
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

  it('refuses a request without the versions, or with a body that is not them', async () => {
    start('default')
    const before = stored()

    expect(await post('access/account/agreements')).toMatchObject({ status: 400 })
    expect(JSON.parse((await post('access/account/agreements', 'null')).body!)).toMatchObject({
      Message: 'The versions of the agreements are missing.',
    })
    expect(await post('access/account/agreements', '["0.1"]')).toMatchObject({ status: 400 })
    expect(await post('access/account/agreements', '{"CustomerLicenseVersion":1}')).toMatchObject({ status: 400 })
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
  it('records the acceptance of the versions with the new account, as Organization', async () => {
    start('new-user')

    const account = await createAccount({ Organization: 'globex', Project: 'portal', ...agreed })

    expect(account.Agreements).toEqual([recorded('Organization')])
    expect(loadDb().account?.Agreements).toEqual([recorded('Organization')])
  })

  it.each([
    ['without versions', {}],
    ['with an older version', { ...agreed, CustomerLicenseVersion: '0.0' }],
  ])('refuses an account %s and creates nothing', async (_what, versions) => {
    start('new-user')

    await expectRefused(
      createAccount({ Organization: 'globex', Project: 'portal', ...versions }),
      409,
      'AgreementVersionsOutdated',
    )
    expect(loadDb().account).toBeNull()
    expect(loadDb().accessPoints.globex).toBeUndefined()
  })

  it('needs no versions, and records none, when the deployment asks for none', async () => {
    start('new-user', noAgreements)

    expect((await createAccount({ Organization: 'globex', Project: 'portal' })).Agreements).toEqual([])
  })
})

describe('POST /access/exhibition/join', () => {
  it('records the acceptance of the versions with the account it creates, as Exhibition', async () => {
    start('new-user')

    expect((await joinExhibition(agreed)).Agreements).toEqual([recorded('Exhibition')])
  })

  it.each([
    ['without a body', undefined],
    ['with an older version', { ...agreed, DataProcessingVersion: '0.0' }],
  ])('refuses to create an account %s and writes nothing', async (_what, versions) => {
    start('new-user')

    await expectRefused(joinExhibition(versions), 409, 'AgreementVersionsOutdated')
    expect(loadDb().account).toBeNull()
  })

  it('refuses a body that is not the versions, also of an account that exists', async () => {
    start('default')
    const before = stored()

    expect(await post('access/exhibition/join', '"0.1"')).toMatchObject({ status: 400 })
    expect(stored()).toBe(before)
  })

  it('joins an account that exists whatever the versions, and records nothing for them', async () => {
    start('default', (db) => {
      db.account!.Agreements = []
    })

    const account = await joinExhibition({ ...agreed, CustomerLicenseVersion: '0.0' })

    expect(account.AccessMap).toHaveProperty(['exhibition.exhibition'], 'Reader')
    expect(account.Agreements).toEqual([])
  })

  it('needs no versions, and records none, when the deployment asks for none', async () => {
    start('new-user', noAgreements)

    expect((await joinExhibition()).Agreements).toEqual([])
  })
})

describe('an accepted invitation', () => {
  it('creates an account without an acceptance: the admin UI asks it once', async () => {
    start('invited')

    const account = await acceptInvitation('inv_01MOCKBILLING')

    expect(account.Agreements).toEqual([])
    // The question accepts them.
    expect((await acceptAgreements(agreed)).Agreements).toEqual([recorded('SignIn')])
  })
})
