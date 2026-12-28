import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { setupServer } from 'msw/node'
import {
  approveWriteConsent,
  findWriteConsentRequest,
  getAccessAudit,
  getAuthConfiguration,
  getWriteConsents,
  isStepUpRequired,
  requestWriteConsent,
  revokeWriteConsent,
  StorytellerError,
} from '@42for.net/2splatform.sdk'
import { aiAppsOf, mockConsentCode } from '@/mock/ai-apps'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb, scenarios, type MockDb, type MockScenario } from '@/mock/db'
import { setStaleSignIn } from '@/mock/step-up'

// The write consents of the mock API (424-335), with the rules of the API and the order of its checks.

const server = setupServer(...mockHandlers)
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  setStaleSignIn(false)
})
afterAll(() => server.close())

const minute = 60_000
const hour = 60 * minute

/** Starts the scenario with changed data. */
function start(scenario: MockScenario = 'default', change: (db: MockDb) => void = () => {}) {
  const db = resetDb(scenario)
  change(db)
  saveDb(db)
}

/** The refusal of the API. */
async function refusal(action: Promise<unknown>) {
  const error = await action.then(
    () => undefined,
    (reason: unknown) => reason,
  )
  expect(error).toBeInstanceOf(StorytellerError)
  const { status, errorCode, message } = error as StorytellerError
  return { status, errorCode, message }
}

async function post(path: string, body?: string) {
  const response = await fetch(`http://api.test/api/v1/access/write-consents/${path}`, { method: 'POST', body })
  return { status: response.status, body: (await response.json()) as { Message?: string; ErrorCode?: string } }
}

const consentAudit = async () =>
  ((await getAccessAudit('acme')).Items ?? []).filter(({ Action }) => Action?.startsWith('WriteConsent'))

it('offers write consents in the discovery', async () => {
  expect((await getAuthConfiguration()).TokenExchange).toEqual({ Enabled: true, WriteConsents: true })
})

describe('the seeds', () => {
  it.each(['default', 'large', 'showcase'] as const)(
    'of %s have a request that never ends, in a project the user may write in, and an app that may write',
    async (scenario) => {
      start(scenario)
      const { AccessMap } = loadDb().account!

      const request = await findWriteConsentRequest({ Code: mockConsentCode })
      expect(AccessMap![`${request.Organization}.${request.Project}`]).toMatch(/Owner|Contributor/)
      const left = Date.parse(request.ExpiresAt) - Date.now()
      expect(left).toBeGreaterThan(14 * minute)
      expect(left).toBeLessThanOrEqual(15 * minute)

      const consents = await getWriteConsents()
      expect(consents.length).toBeGreaterThan(0)
      for (const consent of consents) {
        expect(consent.Id).toMatch(/^[0-9a-f]{64}$/)
        expect(consent.ActorId).toBe('mcp')
        expect(AccessMap![`${consent.Organization}.${consent.Project}`]).toBeDefined()
        expect(Date.parse(consent.ExpiresAt)).toBeGreaterThan(Date.now())
      }
    },
  )

  it.each(['new-user', 'invited'] as const)('of %s have none', async (scenario) => {
    start(scenario)
    expect(await getWriteConsents()).toEqual([])
    expect(await refusal(findWriteConsentRequest({ Code: mockConsentCode }))).toMatchObject({ status: 404 })
  })

  it('leave the audit of acme as it was', async () => {
    expect(scenarios).toHaveLength(5)
    start()
    expect(await consentAudit()).toEqual([])
  })
})

describe('the lookup', () => {
  it.each(['482-915-037', '482915037', ' 482 915 037 '])(
    'finds the request by %j and changes nothing',
    async (Code) => {
      start()
      const request = await findWriteConsentRequest({ Code })
      expect(request).toMatchObject({ Code: '482-915-037', Organization: 'acme', Project: 'billing', ActorId: 'mcp' })
      expect(aiAppsOf(loadDb()).requests).toHaveLength(1)
    },
  )

  it.each(['111-222-333', '482-915', ''])('answers 404 for %j', async (Code) => {
    start()
    expect(await refusal(findWriteConsentRequest({ Code }))).toMatchObject({
      status: 404,
      errorCode: 'WriteConsentRequestNotFound',
    })
  })

  it('answers 400 for a body that is no code and for none, and 404 for one without a code', async () => {
    start()
    expect(await post('lookup', '{"Code":5}')).toEqual({
      status: 400,
      body: { Message: 'The request body is not a code.' },
    })
    expect(await post('lookup', 'nonsense')).toMatchObject({ status: 400 })
    expect(await post('lookup')).toEqual({ status: 400, body: { Message: 'The code is missing.' } })
    expect(await post('lookup', '{}')).toMatchObject({
      status: 404,
      body: { ErrorCode: 'WriteConsentRequestNotFound' },
    })
  })
})

describe('the approval', () => {
  it('gives the consent for the hours, uses up the code and records it', async () => {
    start()
    const before = await getWriteConsents()
    const given = await approveWriteConsent({ Code: '482 915 037', ExpiresInHours: 8 })

    expect(given).toMatchObject({ Organization: 'acme', Project: 'billing', ActorId: 'mcp' })
    expect(Date.parse(given.ExpiresAt) - Date.parse(given.GivenAt)).toBeCloseTo(8 * hour, -3)
    // The newest first.
    expect(await getWriteConsents()).toEqual([given, ...before])
    expect(await refusal(approveWriteConsent({ Code: mockConsentCode }))).toMatchObject({
      status: 404,
      errorCode: 'WriteConsentRequestNotFound',
    })

    const [record, ...more] = await consentAudit()
    expect(more).toEqual([])
    expect(record).toMatchObject({
      Action: 'WriteConsentGiven',
      AccessPointKey: 'acme.billing',
      Target: { Kind: 'ClientApp', Id: given.ClientId },
      NewValue: JSON.stringify({ Actor: 'mcp', ExpiresAt: given.ExpiresAt }),
    })
    expect(record!.OldValue).toBeUndefined()
  })

  it('takes a day when the hours are left out', async () => {
    start()
    const given = await approveWriteConsent({ Code: mockConsentCode })
    expect(Date.parse(given.ExpiresAt) - Date.parse(given.GivenAt)).toBeCloseTo(24 * hour, -3)
  })

  it('takes the place of the earlier consent of the same app and project', async () => {
    start()
    const first = await approveWriteConsent({ Code: mockConsentCode, ExpiresInHours: 1 })
    const db = loadDb()
    const { ClientId, ActorId, Organization, Project } = first
    db.aiApps!.requests.push({ Code: '111-222-333', ClientId, ActorId, Organization, Project })
    saveDb(db)

    const second = await approveWriteConsent({ Code: '111-222-333', ExpiresInHours: 168 })
    expect(second.Id).toBe(first.Id)
    expect((await getWriteConsents()).filter((consent) => consent.Id === first.Id)).toEqual([second])
    expect((await consentAudit())[0]).toMatchObject({
      Action: 'WriteConsentGiven',
      OldValue: JSON.stringify({ Actor: 'mcp', ExpiresAt: first.ExpiresAt }),
    })
  })

  it.each([0, 169, -1])('refuses %d hours before it looks at the code', async (ExpiresInHours) => {
    start()
    expect(await refusal(approveWriteConsent({ Code: '111-222-333', ExpiresInHours }))).toMatchObject({
      status: 400,
      message: 'ExpiresInHours must be 1 to 168.',
    })
  })

  it('refuses a body that is no approval, and none, as the lookup does', async () => {
    start()
    for (const body of [`{"Code":"${mockConsentCode}","ExpiresInHours":1.5}`, '[]']) {
      expect(await post('approve', body)).toEqual({
        status: 400,
        body: { Message: 'The request body is not an approval of a write consent.' },
      })
    }
    expect(await post('approve')).toEqual({ status: 400, body: { Message: 'The code is missing.' } })
    expect(aiAppsOf(loadDb()).requests).toHaveLength(1)
  })

  it('checks the code, the role, a deleted project and the sign-in, in this order', async () => {
    const asReader = (db: MockDb) => {
      db.accessPoints['acme.billing']!.AccessMap![db.user.id] = 'Reader'
    }
    const deleted = (db: MockDb) => {
      db.accessPoints['acme.billing']!.Deletion = {
        Kind: 'Project',
        Organization: 'acme',
        Project: 'billing',
        DeletionId: 'del_1',
        DeletedAt: '2026-12-20T10:00:00Z',
        PurgeAfter: '2027-01-03T10:00:00Z',
      }
    }
    setStaleSignIn(true)
    start('default', (db) => {
      asReader(db)
      deleted(db)
    })
    expect(await refusal(approveWriteConsent({ Code: '111-222-333' }))).toMatchObject({ status: 404 })
    expect(await refusal(approveWriteConsent({ Code: mockConsentCode }))).toMatchObject({
      status: 403,
      errorCode: 'AccessDenied',
    })
    start('default', deleted)
    expect(await refusal(approveWriteConsent({ Code: mockConsentCode }))).toMatchObject({
      status: 404,
      errorCode: 'ProjectDeleted',
    })
    start()
    const error = await approveWriteConsent({ Code: mockConsentCode }).catch((reason: unknown) => reason)
    expect(isStepUpRequired(error)).toBe(true)
    expect(await consentAudit()).toEqual([])

    // The code still works after the new sign-in.
    setStaleSignIn(false)
    expect(await approveWriteConsent({ Code: mockConsentCode })).toMatchObject({ Project: 'billing' })
  })
})

describe('the revocation', () => {
  it('ends the consent without a recent sign-in, and records it once', async () => {
    start()
    setStaleSignIn(true)
    const [consent] = await getWriteConsents()
    await revokeWriteConsent(consent!.Id)

    expect(await getWriteConsents()).toEqual([])
    expect(await refusal(revokeWriteConsent(consent!.Id))).toMatchObject({ status: 404, errorCode: 'NotFound' })
    const records = await consentAudit()
    expect(records).toHaveLength(1)
    expect(records[0]).toMatchObject({
      Action: 'WriteConsentRevoked',
      AccessPointKey: 'acme.shipping',
      Target: { Kind: 'ClientApp', Id: consent!.ClientId },
      OldValue: JSON.stringify({ Actor: 'mcp', ExpiresAt: consent!.ExpiresAt }),
    })
  })

  it('answers 404 for a consent that ended', async () => {
    start('default', (db) => {
      aiAppsOf(db).consents[0]!.ExpiresAt = new Date(Date.now() - minute).toISOString()
    })
    const { Id } = loadDb().aiApps!.consents[0]!
    expect(await getWriteConsents()).toEqual([])
    expect(await refusal(revokeWriteConsent(Id))).toMatchObject({ status: 404 })
  })
})

it('has nothing to ask for: the admin UI calls the API itself', async () => {
  start()
  expect(await refusal(requestWriteConsent({ Organization: 'acme', Project: 'billing' }))).toMatchObject({
    status: 409,
    errorCode: 'Conflict',
  })
})
