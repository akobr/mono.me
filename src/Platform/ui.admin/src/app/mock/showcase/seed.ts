import type {
  AccessPoint,
  AccessPointDeletion,
  AccountRole,
  AnnotationAuditEntry,
  AnnotationDeletion,
  Invitation,
  MachineCredentialKind,
  View,
  ViewDeletion,
} from '@42for.net/2splatform.sdk'
import { toApi } from '@/utils/project-settings'
import { mockAgreements, seededAgreements } from '../agreements'
import type { AnnotationOverrides, MockDb, MockUser } from '../db'
import { newDeletionId, noticeOf, purgeAfterOf, viewNoticeOf } from '../deletion'
import type { MockPlan } from '../features'
import { personActor } from './history'
import { people, type PersonaId } from './people'
import { showcaseOrganizations, showcaseProjects, showcaseScope } from './index'
import type { Members, ShowcaseProject } from './types'

// The MockDb of the showcase dataset: access points with the settings of each project (424-266) and the account from
// one table of roles, the registered views, the deletions the default views start with, and two pending invitations.
// Machines, issuers, certificates and the values store start empty, as in a new project. Two organizations of the user
// have a plan (424-458).

const day = 86_400_000
/** Days a deleted annotation stays restorable (retentionDays of audit.ts, which this module must not import). */
const retentionDays = 90
const viewAges: Record<string, number> = {
  default: 300,
  development: 200,
  staging: 150,
  'release-candidate': 30,
  'feature-delivery1': 21,
}

const ago = (days: number, now: number) => new Date(now - days * day).toISOString()

function accessPoint(key: string, members: Members, kinds: MachineCredentialKind[]): AccessPoint {
  return {
    Key: key,
    AccessMap: Object.fromEntries(
      Object.entries(members).map(([persona, role]) => [people[persona as PersonaId].id, role as AccountRole]),
    ),
    MachineAuthentication: { EnabledCredentialKinds: kinds, CredentialKind: 'ApiKey', CertificateLifetimeDays: 90 },
  }
}

const firstOwner = (project: ShowcaseProject) =>
  (Object.entries(project.members).find(([, role]) => role === 'Owner')?.[0] ?? 'ada') as PersonaId

function viewsOf(project: ShowcaseProject, now: number): View[] {
  const by = personActor(firstOwner(project))
  return project.views.map((view) => ({
    Name: view.name,
    Description: view.description,
    IsDefault: view.name === 'default',
    IsRegistered: true,
    Created: { At: ago(viewAges[view.name] ?? 45, now), By: by },
  }))
}

/** The deletions of the project's default view, in the shapes softDelete writes. */
function seededDeletions(project: ShowcaseProject): AnnotationOverrides | undefined {
  const trash = showcaseScope(project.org, project.project, 'default')?.trash ?? []
  if (trash.length === 0) {
    return undefined
  }

  const overrides: Required<AnnotationOverrides> = { upserts: {}, deleted: [], trash: {}, audit: {} }
  trash.forEach((tree, index) => {
    const deletedAt = Date.parse(tree.deletedAt)
    const descendants = tree.annotations.length - 1
    const deletion: AnnotationDeletion = {
      DeletionId: `del_seed_${project.org}_${project.project}_${index + 1}`,
      RootKey: tree.rootKey,
      DeletedAt: tree.deletedAt,
      DeletedBy: personActor(tree.by),
      IsRoot: false,
      DescendantCount: null,
      PurgeAt: new Date(deletedAt + retentionDays * day).toISOString(),
    }

    for (const annotation of tree.annotations) {
      const key = annotation.AnnotationKey
      const isRoot = key === tree.rootKey
      overrides.trash[key] = {
        ...annotation,
        Deletion: { ...deletion, IsRoot: isRoot, DescendantCount: isRoot ? descendants : null },
      }
      overrides.deleted.push(key)
      const entries: AnnotationAuditEntry[] = [
        { Id: `adt_seed_created_${key}`, At: annotation.Created?.At, Action: 'Created', Actor: annotation.Created?.By },
        {
          Id: `adt_seed_deleted_${key}`,
          At: tree.deletedAt,
          Action: 'Deleted',
          Actor: personActor(tree.by),
          DeletionId: deletion.DeletionId,
          Cause: isRoot ? undefined : { Kind: 'Cascade', Key: tree.rootKey },
          DescendantCount: isRoot ? descendants : undefined,
        },
      ]
      overrides.audit[key] = entries
    }
  })
  return overrides
}

function invitation(
  id: string,
  accessPointKey: string,
  email: string,
  role: AccountRole,
  by: PersonaId,
  daysAgo: number,
  now: number,
): Invitation {
  return {
    Id: id,
    AccessPointKey: accessPointKey,
    Email: email,
    Role: role,
    Status: 'Pending',
    InvitedById: people[by].id,
    InvitedByName: people[by].name,
    CreatedAt: ago(daysAgo, now),
    ExpiresAt: ago(daysAgo - 7, now),
    IsEmailSent: true,
  }
}

/**
 * The deletions the showcase starts with (424-390): a project of ledgerline that Ada deleted three days ago, which she
 * restores or deletes at once in the organization's settings, and a view of the conferences project that Donald deleted
 * yesterday, on Views with Show deleted. Neither is a showcase project, nor in fabrikam/invoicing-suite/default (the
 * data set of DbCreator), so the fourteen projects and their views stay as they were.
 */
function seededTargetDeletions(now: number) {
  const projectKey = 'ledgerline.ledger-classic'
  const projectDeletedAt = ago(3, now)
  const project: AccessPointDeletion = {
    DeletionId: newDeletionId(Date.parse(projectDeletedAt)),
    Key: projectKey,
    Kind: 'Project',
    DeletedAt: projectDeletedAt,
    DeletedBy: personActor('ada'),
    PurgeAfter: purgeAfterOf(projectDeletedAt),
    Status: 'Pending',
  }
  const point: AccessPoint = {
    ...accessPoint(projectKey, { ada: 'Owner', barbara: 'Administrator' }, ['ApiKey']),
    Description: 'The general ledger before the move to the ERP. Kept read-only until the year-end audit closed.',
    Deletion: noticeOf(project),
  }

  const viewDeletedAt = ago(1, now)
  const view: ViewDeletion = {
    DeletionId: newDeletionId(Date.parse(viewDeletedAt)),
    Organization: 'gatherly',
    Project: 'conferences',
    View: 'spring-summit-2026',
    WasRegistered: true,
    DeletedAt: viewDeletedAt,
    DeletedBy: personActor('donald'),
    PurgeAfter: purgeAfterOf(viewDeletedAt),
    Status: 'Pending',
  }
  const deletedView: View = {
    Name: view.View,
    Description: 'The spring summit of 2026, over',
    IsDefault: false,
    IsRegistered: true,
    Created: { At: ago(120, now), By: personActor('donald') },
    Deletion: viewNoticeOf(view),
  }

  return {
    point,
    deletions: [project],
    viewDeletions: [view],
    deletedViews: { 'gatherly.conferences': { [view.View!]: deletedView } },
  }
}

/** Gatherly has a small plan with HSM as an add-on, Ledgerline a big one with an end; no plan limits the others. */
const seededPlans = (now: number): Record<string, MockPlan> => ({
  gatherly: {
    Plan: 'CommercialStarter',
    AddOns: { Hsm: { ExpiresAt: ago(-120, now) } },
    IntroducedAt: ago(20, now),
  },
  ledgerline: { Plan: 'CommercialBusiness', ExpiresAt: ago(-240, now), IntroducedAt: ago(20, now) },
})

export function createShowcaseSeed(user: MockUser): MockDb {
  const now = Date.now()
  const accessPoints: Record<string, AccessPoint> = {}
  for (const organization of showcaseOrganizations) {
    accessPoints[organization.org] = accessPoint(organization.org, organization.members, ['ApiKey', 'Federated'])
  }
  for (const project of showcaseProjects) {
    const key = `${project.org}.${project.project}`
    const kinds: MachineCredentialKind[] = ['fitness-cloud', 'streaming-platform'].includes(project.project)
      ? ['ApiKey', 'Certificate', 'Federated']
      : ['ApiKey', 'Federated']
    // Only a project has a description and settings; the first owner set them when the default view was created.
    accessPoints[key] = {
      ...accessPoint(key, project.members, kinds),
      Description: project.description,
      Settings: {
        ...toApi(project.settings),
        Version: 1,
        Modified: { At: ago(viewAges.default!, now), By: personActor(firstOwner(project)) },
      },
    }
  }

  const deleted = seededTargetDeletions(now)
  accessPoints[deleted.point.Key!] = deleted.point

  // The account's map is derived from the active access points, as syncAccount keeps it (access-handlers.ts).
  const accessMap = Object.fromEntries(
    Object.entries(accessPoints).flatMap(([key, point]) => {
      const role = point.Deletion ? undefined : point.AccessMap?.[user.id]
      return role ? [[key, role]] : []
    }),
  )

  const annotations: Record<string, AnnotationOverrides> = {}
  for (const project of showcaseProjects) {
    const overrides = seededDeletions(project)
    if (overrides) {
      annotations[`${project.org}/${project.project}/default`] = overrides
    }
  }

  return {
    scenario: 'showcase',
    user,
    account: {
      Id: user.id,
      UserName: user.email,
      Name: user.name,
      AccessMap: accessMap,
      Agreements: seededAgreements(ago(viewAges.default!, now)),
      SignedUpAs: 'Business',
    },
    // The agreements of the deployment (424-279), which the account accepted with its first organization, as a
    // business (424-357).
    agreements: mockAgreements(),
    accessPoints,
    plans: seededPlans(now),
    views: Object.fromEntries(
      showcaseProjects.map((project) => [`${project.org}.${project.project}`, viewsOf(project, now)]),
    ),
    annotations,
    deletions: deleted.deletions,
    viewDeletions: deleted.viewDeletions,
    deletedViews: deleted.deletedViews,
    invitations: [
      invitation(
        'inv_01SHOWFITNESS',
        'fabrikam.fitness-cloud',
        'support@fitfactory.example',
        'Reader',
        'margaret',
        2,
        now,
      ),
      invitation(
        'inv_01SHOWHOTELS',
        'seabreeze-hotels.guest-platform',
        'revenue@seabreeze.example',
        'Contributor',
        'grace',
        4,
        now,
      ),
    ],
  }
}
