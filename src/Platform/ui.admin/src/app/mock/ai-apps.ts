import type { AccessAuditTarget, WriteConsent, WriteConsentRequest } from '@42for.net/2splatform.sdk'
import type { MockDb } from './db'

// The write consents of the mock API (424-335, docs/Platform/Storyteller/access.md#write-consents): what a client app of
// the signed-in user asked for, and what the user allowed. Nothing in the mock acts as such an app, so the only request
// is the seeded one.

/** The code of the request that waits in every dataset whose user has projects: /account/ai-apps?code=482-915-037. */
export const mockConsentCode = '482-915-037'

/** How long a request waits (WriteConsentRules.RequestLifetime), counted from the read: the mock's never ends. */
const requestLifetimeMs = 15 * 60_000

/** A request as the mock keeps it, without its end. */
export type MockConsentRequest = Omit<WriteConsentRequest, 'ExpiresAt'>

export interface MockAiApps {
  requests: MockConsentRequest[]
  consents: WriteConsent[]
}

const hour = 3_600_000

/** An id as the API's: 64 hexadecimal digits (there the hash of who, which app and which project). */
const newConsentId = () => `${crypto.randomUUID()}${crypto.randomUUID()}`.replaceAll('-', '')

function consent(key: string, clientId: string, hoursAgo: number, hoursLeft: number): WriteConsent {
  const [Organization, Project] = key.split('.') as [string, string]
  const now = Date.now()
  return {
    Id: newConsentId(),
    Organization,
    Project,
    ActorId: 'mcp',
    ClientId: clientId,
    GivenAt: new Date(now - hoursAgo * hour).toISOString(),
    ExpiresAt: new Date(now + hoursLeft * hour).toISOString(),
  }
}

/** Client ids of both kinds: the address of an app's metadata document, and one the sign-in provider made up. */
const metadataClient = 'https://assistant.example.com/.well-known/oauth-client/workspace-connector.json'
const registeredClient = 'client_01K7Q2M8ZC4T9XH3VWB6RNEY5D'

function seedAiApps(db: MockDb): MockAiApps {
  switch (db.scenario) {
    case 'default':
    case 'large':
      return {
        requests: [requestFor('acme.billing', metadataClient)],
        consents: [consent('acme.shipping', registeredClient, 5, 19)],
      }
    case 'showcase':
      return {
        requests: [requestFor('fabrikam.invoicing-suite', metadataClient)],
        consents: [
          consent('gatherly.conferences', registeredClient, 5, 19),
          consent('ledgerline.erp', metadataClient, 30, 138),
        ],
      }
    default:
      return { requests: [], consents: [] }
  }
}

function requestFor(key: string, clientId: string): MockConsentRequest {
  const [Organization, Project] = key.split('.') as [string, string]
  return { Code: mockConsentCode, Organization, Project, ActorId: 'mcp', ClientId: clientId }
}

/** The requests and the consents of the signed-in user, seeded on first use. */
export const aiAppsOf = (db: MockDb): MockAiApps => (db.aiApps ??= seedAiApps(db))

/** The request behind a code, as the API reads one: nine digits, with or without hyphens and spaces. */
export function findConsentRequest(db: MockDb, code: string | null | undefined): MockConsentRequest | undefined {
  const digits = (code ?? '').replaceAll(/[-\s]/g, '')
  return aiAppsOf(db).requests.find((request) => request.Code.replaceAll('-', '') === digits)
}

export const waitingRequest = (request: MockConsentRequest): WriteConsentRequest => ({
  ...request,
  ExpiresAt: new Date(Date.now() + requestLifetimeMs).toISOString(),
})

/** The consents that still hold, newest first. */
export const heldConsents = (db: MockDb): WriteConsent[] =>
  aiAppsOf(db)
    .consents.filter((entry) => Date.parse(entry.ExpiresAt) > Date.now())
    .toSorted((a, b) => b.GivenAt.localeCompare(a.GivenAt))

/** Uses up the request; the consent takes the place, and the id, of an earlier one for the same app and project. */
export function giveConsent(
  db: MockDb,
  request: MockConsentRequest,
  hours: number,
): { given: WriteConsent; earlier?: WriteConsent } {
  const apps = aiAppsOf(db)
  const isSame = (entry: WriteConsent) =>
    entry.Organization === request.Organization &&
    entry.Project === request.Project &&
    entry.ActorId === request.ActorId &&
    entry.ClientId === request.ClientId
  const earlier = apps.consents.find(isSame)
  const given: WriteConsent = {
    Id: earlier?.Id ?? newConsentId(),
    Organization: request.Organization,
    Project: request.Project,
    ActorId: request.ActorId,
    ClientId: request.ClientId,
    GivenAt: new Date().toISOString(),
    ExpiresAt: new Date(Date.now() + hours * hour).toISOString(),
  }
  apps.requests = apps.requests.filter((entry) => entry !== request)
  apps.consents = [...apps.consents.filter((entry) => !isSame(entry)), given]
  return { given, earlier: earlier && Date.parse(earlier.ExpiresAt) > Date.now() ? earlier : undefined }
}

// --- the audit record, as AccessAuditValues of the API writes it ---

export const clientAppTarget = (clientId: string): AccessAuditTarget => ({ Kind: 'ClientApp', Id: clientId })

export const consentValue = (entry: WriteConsent) =>
  JSON.stringify({ Actor: entry.ActorId, ExpiresAt: entry.ExpiresAt })
