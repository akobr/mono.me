import type {
  AccessAuditEntry,
  AccessPoint,
  AccessPointDeletion,
  Account,
  AccountRole,
  Annotation,
  AnnotationAuditEntry,
  CurrentAgreements,
  FederatedIssuer,
  Invitation,
  KeyValueAuditEvent,
  KeyValuePolicy,
  KeyValueProtection,
  MachineAccess,
  MachineCredentialKind,
  SharedCertificate,
  View,
  ViewDeletion,
} from '@42for.net/2splatform.sdk'
import type { KeyValueScopeStore } from './key-values'
import { mockAgreements, seededAgreements } from './agreements'
import type { MockAiApps } from './ai-apps'
import { generateAnnotations, type ScopeSeed } from './annotations'
import type { MockPlan } from './features'
import { showcaseScope } from './showcase'
import { peopleDirectory } from './showcase/people'
import { createShowcaseSeed } from './showcase/seed'

// In-memory data of the mock API (vite --mode e2e). It is kept in sessionStorage, so it survives the full-page
// navigations of the mock sign-in, and it is reset by closing the tab or by calling window.storytellerMock.reset().
// Annotations are generated from seeds per scope, or built from the showcase projects (showcase/); only their changes
// (overrides) are stored.

export interface MockUser {
  id: string
  name: string
  email: string
}

export interface AnnotationOverrides {
  upserts: Record<string, Annotation>
  /** Keys missing from the catalog: deleted (soft, then in `trash`) or deleted permanently. */
  deleted: string[]
  /** Soft-deleted annotations, with their Deletion, until a restore, a re-create or a permanent delete. */
  trash?: Record<string, Annotation>
  /** The change history per key, oldest first; a key without one gets a synthetic Created entry. */
  audit?: Record<string, AnnotationAuditEntry[]>
}

/** The exhibition of a deployment: the demo project that a newcomer may join as a Reader (424-267). */
export interface MockExhibition {
  Organization: string
  Project: string
}

export interface MockDb {
  scenario: MockScenario
  user: MockUser
  /** null: the user has no Storyteller account yet (onboarding). */
  account: Account | null
  accessPoints: Record<string, AccessPoint>
  /** The exhibition of the deployment; the showcase has none, and null turns it off. */
  exhibition?: MockExhibition | null
  /** The agreements the deployment asks every account to accept (424-279); null asks for none. */
  agreements?: CurrentAgreements | null
  /** Registered views per project key ("org.project"). */
  views: Record<string, View[]>
  /** Changed annotations per scope ("org/project/view"). */
  annotations: Record<string, AnnotationOverrides>
  /**
   * Changed versioned documents (configurations, templates, schemas) per scope; a deleted one keeps its versions with
   * `deleted`, and null marks a deletion stored before that.
   */
  documents?: Record<string, Record<string, { versions: unknown[]; deleted?: boolean } | null>>
  invitations?: Invitation[]
  /** Machines per project key. */
  machines?: Record<string, MachineAccess[]>
  /** The credential kinds the deployment turns off (MachineAuth:DisabledCredentialKinds); none in the datasets. */
  turnedOffCredentialKinds?: MachineCredentialKind[]
  /** The secret levels the deployment turns off (KeyValues:DisabledProtections); none in the datasets. */
  turnedOffProtections?: KeyValueProtection[]
  /**
   * Whether the admin UI shows what the deployment doesn't offer (Clients:AdminUi:ShowNotOffered, 424-607); the deployment
   * says nothing in the datasets, so it does.
   */
  showNotOffered?: boolean
  /** The plan per organization (424-458, features.ts); no plan limits an organization without one. */
  plans?: Record<string, MockPlan>
  /** The personal organization of the signed-in user, which counts while it is personal (424-458). */
  personalOrganization?: string
  /** Shared certificates per project key. */
  certificates?: Record<string, SharedCertificate[]>
  /** Trusted issuers of Federated machines per project key (424-46). */
  issuers?: Record<string, FederatedIssuer[]>
  /** Key/value pairs per scope ("org/project/view"), with their versions and the deleted state. */
  keyValues?: Record<string, KeyValueScopeStore>
  /** Key/value policies per project key. */
  keyValuePolicies?: Record<string, KeyValuePolicy>
  /** The secret audit trail per project key, newest last. */
  keyValueAudit?: Record<string, KeyValueAuditEvent[]>
  /** The client apps that may write for the user, or asked to (424-335, ai-apps.ts). */
  aiApps?: MockAiApps
  /** The access audit trail per organization, newest last (424-263, access-audit.ts). */
  accessAudit?: Record<string, AccessAuditEntry[]>
  /**
   * The deletion jobs of organizations and projects, oldest first (424-390, deletion.ts); the deleted access point keeps
   * its Deletion until a restore or the purge.
   */
  deletions?: AccessPointDeletion[]
  /** The deletion jobs of views, oldest first. */
  viewDeletions?: ViewDeletion[]
  /** The deleted views per project key, by name: the view as it was, with its Deletion, until a restore or the purge. */
  deletedViews?: Record<string, Record<string, View>>
}

export type MockScenario = 'default' | 'new-user' | 'invited' | 'large' | 'showcase'

/** The datasets; build/mock-dataset.ts repeats the list for `npm run dev:mock` (a unit test keeps them equal). */
export const scenarios: MockScenario[] = ['default', 'new-user', 'invited', 'large', 'showcase']
// Versioned with the shape of the data, so a tab opened before a change starts from the new seed (2: the Scopes of
// machines, 424-79; 3: the exhibition, 424-267; 4: the agreements and the account's acceptance of them, 424-279, without
// which the stored account would be asked to accept them; 5: how the account signed up and the privacy policy, 424-357,
// without which the stored acceptance would have no capacity and the account no SignedUpAs; 6: deleted organizations,
// projects and views, 424-390; 7: the types and the plans of organizations, 424-458, which a stored showcase would not
// have).
export const storageKey = '2s-admin:mock-db:7'
const scenarioKey = '2s-admin:mock-scenario'
/** The dataset the build was started with when the session last started (VITE_MOCK_DATASET). */
const launchKey = '2s-admin:mock-launch'

const isScenario = (value: string): value is MockScenario => (scenarios as string[]).includes(value)

export const mockUser: MockUser = { id: 'user_01MOCKADA', name: 'Ada Lovelace', email: 'ada@example.com' }

/** Accounts of the mock data, for member names: Ada, Grace and Alan, and the people of the showcase. */
export const mockDirectory: Record<string, { name: string; email: string }> = peopleDirectory

const now = () => new Date().toISOString()

/** An access point; only a project has a description. */
function accessPoint(
  key: string,
  members: Record<string, AccountRole>,
  kinds: MachineCredentialKind[] = ['ApiKey'],
  description?: string,
): AccessPoint {
  return {
    Key: key,
    AccessMap: members,
    MachineAuthentication: {
      EnabledCredentialKinds: kinds,
      CredentialKind: 'ApiKey',
      CertificateLifetimeDays: 90,
    },
    ...(description ? { Description: description } : {}),
  }
}

/** The trusted issuer of the GitHub organization acme (id 65), as the docs set it up. */
const githubIssuer = (): FederatedIssuer => ({
  Name: 'github',
  Issuer: 'https://token.actions.githubusercontent.com',
  KeySource: 'Discovery',
  RequiredClaims: { repository_owner_id: ['65'] },
  Description: 'GitHub Actions of the acme organization',
})

/** The token endpoint of a project on the origin the mock API serves (the API base URL of the e2e build is /api). */
const mockTokenEndpoint = (org: string, project: string) =>
  `${typeof location === 'undefined' ? 'https://api.example.com' : location.origin}/api/v1/${org}/${project}/access/token`

/** Seeds of the generated annotation catalogs per scope. */
export function scopeSeed(scenario: MockScenario, org: string, project: string, view: string): ScopeSeed | undefined {
  const seeds: Record<string, number> = {
    'acme/billing/default': scenario === 'large' ? 500 : 10,
    'acme/billing/staging': 4,
    'acme/shipping/default': 6,
    'northwind/portal/default': 3,
    'exhibition/exhibition/default': 3,
  }
  const subjects = seeds[`${org}/${project}/${view}`]
  return subjects ? { project, view, subjects } : undefined
}

export function createSeed(scenario: MockScenario): MockDb {
  if (scenario === 'showcase') {
    return createShowcaseSeed(mockUser)
  }
  if (scenario === 'new-user' || scenario === 'invited') {
    const seed = createSeed('default')
    // The same organizations exist, but the user is a member of none of them.
    const accessPoints = Object.fromEntries(
      Object.entries(seed.accessPoints).map(([key, point]) => {
        const { [mockUser.id]: _removed, ...members } = point.AccessMap ?? {}
        return [key, { ...point, AccessMap: members }]
      }),
    )
    return {
      ...seed,
      scenario,
      account: null,
      accessPoints,
      invitations:
        scenario === 'invited'
          ? [
              {
                Id: 'inv_01MOCKBILLING',
                AccessPointKey: 'acme.billing',
                Email: mockUser.email,
                Role: 'Contributor',
                Status: 'Pending',
                InvitedById: 'user_01MOCKGRACE',
                InvitedByName: 'Grace Hopper',
                CreatedAt: now(),
                ExpiresAt: new Date(Date.now() + 7 * 86_400_000).toISOString(),
                IsEmailSent: true,
              },
            ]
          : [],
    }
  }

  const id = mockUser.id
  const accessMap: Record<string, AccountRole> = {
    acme: 'Owner',
    'acme.billing': 'Owner',
    'acme.shipping': 'Contributor',
    'northwind.portal': 'Reader',
  }

  return {
    scenario,
    user: mockUser,
    account: {
      Id: id,
      UserName: mockUser.email,
      Name: mockUser.name,
      AccessMap: accessMap,
      Agreements: seededAgreements(new Date(Date.now() - 40 * 86_400_000).toISOString()),
      SignedUpAs: 'Business',
    },
    agreements: mockAgreements(),
    accessPoints: {
      acme: accessPoint('acme', { [id]: 'Owner', user_01MOCKGRACE: 'Administrator' }),
      // Both acme projects let machines federate with GitHub Actions (424-46); the user administers billing and
      // contributes to shipping. The generator gives every project the billing responsibilities (annotations.ts), so
      // only billing's description names them.
      'acme.billing': accessPoint(
        'acme.billing',
        { [id]: 'Owner', user_01MOCKGRACE: 'Contributor', user_01MOCKALAN: 'Reader' },
        ['ApiKey', 'Federated'],
        "Billing of Acme's B2B customers. Invoicing, payments, reporting, notifications, archiving and dunning are set up per customer and context.",
      ),
      'acme.shipping': accessPoint(
        'acme.shipping',
        { [id]: 'Contributor', user_01MOCKGRACE: 'Owner' },
        ['ApiKey', 'Federated'],
        "Shipping of Acme's orders. A small catalog of customers and their responsibilities per context.",
      ),
      northwind: accessPoint('northwind', { user_01MOCKALAN: 'Owner' }),
      'northwind.portal': accessPoint(
        'northwind.portal',
        { [id]: 'Reader', user_01MOCKALAN: 'Owner' },
        ['ApiKey'],
        "Northwind's customer portal. A small catalog of customers and their responsibilities per context.",
      ),
      // The exhibition (424-267), under the names production will use. The user is no member of it in any scenario:
      // they join it as a Reader, in onboarding or on Organizations (424-271).
      exhibition: accessPoint('exhibition', { user_01MOCKGRACE: 'Owner' }),
      'exhibition.exhibition': accessPoint(
        'exhibition.exhibition',
        { user_01MOCKGRACE: 'Owner' },
        ['ApiKey'],
        'The exhibition of the 2S Platform. A small catalog of customers and their responsibilities per context.',
      ),
    },
    exhibition: { Organization: 'exhibition', Project: 'exhibition' },
    views: {
      'acme.billing': [
        {
          Name: 'default',
          Description: 'Production catalog',
          IsDefault: true,
          IsRegistered: true,
          Created: { At: now(), By: { Kind: 'Account', Id: id, Name: mockUser.name } },
        },
        {
          Name: 'staging',
          Description: 'Pre-release changes',
          IsDefault: false,
          IsRegistered: true,
          Created: { At: now(), By: { Kind: 'Account', Id: id, Name: mockUser.name } },
        },
      ],
    },
    annotations: {},
    invitations: [
      {
        Id: 'inv_01MOCKKATHERINE',
        AccessPointKey: 'acme.billing',
        Email: 'katherine@example.com',
        Role: 'Reader',
        Status: 'Pending',
        InvitedById: id,
        InvitedByName: mockUser.name,
        CreatedAt: now(),
        ExpiresAt: new Date(Date.now() + 5 * 86_400_000).toISOString(),
        IsEmailSent: true,
      },
    ],
    machines: {
      'acme.billing': [
        {
          Id: 'mach-invoicing-worker',
          ObjectId: 'obj_01',
          Scopes: ['AnnotationRead', 'ConfigurationRead'],
          CredentialKind: 'ApiKey',
          LastRenewalAt: new Date(Date.now() - 20 * 86_400_000).toISOString(),
        },
        {
          Id: 'mach-billing-sync',
          ObjectId: 'obj_02',
          // It reads db.password over mTLS in the secret audit trail (key-values.ts).
          Scopes: ['ConfigurationRead', 'ConfigurationWrite', 'SecretsRead'],
          AnnotationKey: 'exe.northwind.invoicing.prod',
          CredentialKind: 'Certificate',
          CertificateThumbprint: 'A1B2C3D4E5F60718293A4B5C6D7E8F9012345678',
          CertificateLifetimeDays: 90,
          CertificateNotAfter: new Date(Date.now() + 20 * 86_400_000).toISOString(),
          LastRenewalAt: new Date(Date.now() - 70 * 86_400_000).toISOString(),
        },
        {
          Id: 'mach-release-pipeline',
          ObjectId: 'mach-release-pipeline',
          AccessKey: '',
          Scopes: ['AnnotationRead', 'AnnotationWrite'],
          CredentialKind: 'Federated',
          FederationRules: [
            {
              Issuer: 'github',
              Audience: mockTokenEndpoint('acme', 'billing'),
              Subject: 'repo:acme@65/billing@74:environment:production',
              Claims: { repository_id: ['74'] },
            },
          ],
        },
      ],
    },
    issuers: {
      'acme.billing': [githubIssuer()],
      'acme.shipping': [githubIssuer()],
    },
    certificates: {
      'acme.billing': [
        {
          Thumbprint: '9F8E7D6C5B4A39281706F5E4D3C2B1A098765432',
          Label: 'ci-pipeline',
          NotBefore: new Date(Date.now() - 340 * 86_400_000).toISOString(),
          NotAfter: new Date(Date.now() + 25 * 86_400_000).toISOString(),
          IsRevoked: false,
        },
      ],
    },
  }
}

/** The dataset of the build: VITE_MOCK_DATASET, which `npm run dev:mock` sets; the showcase without one. */
export function launchScenario(value: string | undefined): MockScenario {
  if (!value) {
    return 'showcase'
  }
  if (isScenario(value)) {
    return value
  }
  console.warn(`Unknown mock dataset '${value}'; the showcase starts instead.`)
  return 'showcase'
}

/**
 * Picks the dataset of the page load and resets its data when it changes: a valid `?mock-scenario=` first, then the
 * dataset of the build when it differs from the one the session last started with (a restart with another option,
 * or a new tab), else the session's own dataset with its edits. A parameter naming the session's dataset keeps the
 * edits, so a reload with it still in the URL does not wipe them; it runs once at start-up, not per request, so a
 * redirect (for example to /login) before the first request does not lose it. Returns whether the dataset starts fresh (nothing stored yet).
 */
export function applyStartScenario(launch: MockScenario): boolean {
  const fromUrl = new URLSearchParams(location.search).get('mock-scenario')
  const picked =
    fromUrl && isScenario(fromUrl)
      ? fromUrl === sessionStorage.getItem(scenarioKey)
        ? undefined
        : fromUrl
      : sessionStorage.getItem(launchKey) === launch
        ? undefined
        : launch

  if (picked) {
    sessionStorage.setItem(scenarioKey, picked)
    sessionStorage.removeItem(storageKey)
  }
  sessionStorage.setItem(launchKey, launch)
  return sessionStorage.getItem(storageKey) === null
}

export function currentScenario(): MockScenario {
  return (sessionStorage.getItem(scenarioKey) as MockScenario | null) ?? 'default'
}

export function loadDb(): MockDb {
  const scenario = currentScenario()
  const stored = sessionStorage.getItem(storageKey)
  return stored
    ? ({ scenario, annotations: {}, ...(JSON.parse(stored) as Partial<MockDb>) } as MockDb)
    : createSeed(scenario)
}

export function saveDb(db: MockDb): void {
  sessionStorage.setItem(storageKey, JSON.stringify(db))
}

export function resetDb(scenario: MockScenario = currentScenario()): MockDb {
  sessionStorage.setItem(scenarioKey, scenario)
  const db = createSeed(scenario)
  saveDb(db)
  return db
}

const generated = new Map<string, Annotation[]>()
// The last result per scope: the large scenario asks for 16,000 annotations on every request.
const merged = new Map<string, { signature: string; result: ReadonlyMap<string, Annotation> }>()

/**
 * The annotations of a scope: the generated base with the stored overrides applied. The same map is returned
 * while nothing changed, so callers can cache derived data on it; it must not be mutated.
 */
export function annotationsOf(db: MockDb, org: string, project: string, view: string): ReadonlyMap<string, Annotation> {
  const id = `${org}/${project}/${view}`
  const cacheKey = `${db.scenario}:${id}`

  if (!generated.has(cacheKey)) {
    const seed = db.scenario === 'showcase' ? undefined : scopeSeed(db.scenario, org, project, view)
    const base =
      db.scenario === 'showcase' ? showcaseScope(org, project, view)?.annotations : seed && generateAnnotations(seed)
    if (base) {
      generated.set(cacheKey, base)
    }
  }

  const overrides = db.annotations[id]
  const signature = `${cacheKey}:${JSON.stringify(overrides ?? null)}`
  const cached = merged.get(id)
  if (cached?.signature === signature) {
    return cached.result
  }

  const result = new Map((generated.get(cacheKey) ?? []).map((annotation) => [annotation.AnnotationKey, annotation]))

  for (const key of overrides?.deleted ?? []) {
    result.delete(key)
  }
  for (const [key, annotation] of Object.entries(overrides?.upserts ?? {})) {
    result.set(key, annotation)
  }

  merged.set(id, { signature, result })
  return result
}

export function overridesOf(db: MockDb, org: string, project: string, view: string): AnnotationOverrides {
  return (db.annotations[`${org}/${project}/${view}`] ??= { upserts: {}, deleted: [] })
}
