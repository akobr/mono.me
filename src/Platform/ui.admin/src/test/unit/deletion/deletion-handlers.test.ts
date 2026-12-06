import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { setupServer } from 'msw/node'
import {
  createAccessPoint,
  createView,
  deleteAccessPoint,
  deleteView,
  getAccessAudit,
  getAccessPointDeletion,
  getAccessPointDeletionPreview,
  getAccount,
  getAnnotations,
  getConfigurationViewDiff,
  getDeletions,
  getMembers,
  getProjects,
  getViewDeletionPreview,
  getViews,
  isDeletedTarget,
  purgeAccessPoint,
  purgeView,
  restoreAccessPoint,
  restoreView,
  StorytellerError,
  type AccountRole,
  type DeletionNotice,
} from '@42for.net/2splatform.sdk'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, mockUser, resetDb, saveDb } from '@/mock/db'
import { setStaleSignIn } from '@/mock/step-up'

// The deletion of organizations, projects and views in the mock API (424-390, spec sections 5, 13 and 14), as the admin
// UI's flows and the e2e suites meet it: the order of the refusals, the gate of deleted targets, the account and the
// lists that leave them out, restore and "Delete now". In the default dataset Ada is the Owner of acme and acme.billing,
// a Contributor of acme.shipping (whose Owner is Grace) and a Reader of northwind.portal.

const server = setupServer(...mockHandlers)
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
beforeEach(() => {
  resetDb('default')
})
afterEach(() => {
  server.resetHandlers()
  setStaleSignIn(false)
})
afterAll(() => server.close())

const ada = mockUser.id
const day = 86_400_000

/** The error of a call that must fail. */
async function failure(action: () => Promise<unknown>): Promise<StorytellerError> {
  const error: unknown = await action().then(
    () => undefined,
    (reason: unknown) => reason,
  )
  expect(error).toBeInstanceOf(StorytellerError)
  return error as StorytellerError
}

const details = (error: StorytellerError) => (error.body as { Details?: DeletionNotice }).Details

function giveRole(key: string, role: AccountRole) {
  const db = loadDb()
  db.accessPoints[key]!.AccessMap![ada] = role
  db.account!.AccessMap![key] = role
  saveDb(db)
}

describe('deleting an organization or a project in the mock API', () => {
  it('refuses in the order of the API: the role, the exhibition, the typed key, then a recent sign-in', async () => {
    expect(await failure(() => deleteAccessPoint('northwind.portal', { confirm: 'northwind.portal' }))).toMatchObject({
      status: 403,
      errorCode: 'AccessDenied',
    })

    giveRole('exhibition.exhibition', 'Owner')
    expect(
      await failure(() => deleteAccessPoint('exhibition.exhibition', { confirm: 'exhibition.exhibition' })),
    ).toMatchObject({ status: 409, errorCode: 'ExhibitionInUse' })

    expect(await failure(() => deleteAccessPoint('acme.billing', { confirm: '' }))).toMatchObject({
      status: 400,
      errorCode: 'ConfirmationRequired',
    })
    expect(await failure(() => deleteAccessPoint('acme.billing', { confirm: 'acme.shipping' }))).toMatchObject({
      status: 400,
      errorCode: 'ConfirmationRequired',
    })

    setStaleSignIn(true)
    expect(await failure(() => deleteAccessPoint('acme.billing', { confirm: 'acme.billing' }))).toMatchObject({
      status: 401,
      errorCode: 'StepUpRequired',
    })
    expect(loadDb().accessPoints['acme.billing']?.Deletion).toBeUndefined()
  })

  it('deletes a project of its Owner: Pending for 14 days, gone from the account and the lists, recorded', async () => {
    const before = Date.now()
    const deletion = await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })

    expect(deletion).toMatchObject({ Key: 'acme.billing', Kind: 'Project', Status: 'Pending', CanRestore: true })
    expect(deletion.DeletionId).toMatch(/^[0-9a-f]{32}$/)
    expect(Date.parse(deletion.PurgeAfter!) - Date.parse(deletion.DeletedAt!)).toBe(14 * day)
    expect(Date.parse(deletion.DeletedAt!)).toBeGreaterThanOrEqual(before - 1_000)
    expect(deletion.DeletedBy).toMatchObject({ Kind: 'Account', Id: ada })

    expect((await getAccount()).AccessMap).not.toHaveProperty(['acme.billing'])
    expect((await getAccount()).AccessMap).toMatchObject({ acme: 'Owner', 'acme.shipping': 'Contributor' })
    expect((await getProjects()).map((project) => project.Key)).not.toContain('acme.billing')
    expect((await getDeletions()).Items?.map((item) => item.Key)).toEqual(['acme.billing'])
    expect((await getAccessAudit('acme')).Items?.[0]).toMatchObject({
      Action: 'AccessPointDeleted',
      AccessPointKey: 'acme.billing',
    })

    // A repeated delete returns the deletion there is.
    expect((await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })).DeletionId).toBe(deletion.DeletionId)
  })

  it('lets the Owner of the organization delete a project where they are no Owner', async () => {
    await expect(deleteAccessPoint('acme.shipping', { confirm: 'acme.shipping' })).resolves.toMatchObject({
      Key: 'acme.shipping',
      CanRestore: true,
    })
  })

  it('answers its members 404 ProjectDeleted with the notice on the data routes, and others as before', async () => {
    const deletion = await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })

    for (const read of [
      () => getViews('acme', 'billing'),
      () => getAnnotations('acme', 'billing', 'default'),
      () => getMembers('acme.billing'),
    ]) {
      const error = await failure(read)
      expect(error).toMatchObject({ status: 404, errorCode: 'ProjectDeleted' })
      expect(isDeletedTarget(error)).toBe(true)
      expect(details(error)).toMatchObject({
        Kind: 'Project',
        Organization: 'acme',
        Project: 'billing',
        DeletionId: deletion.DeletionId,
        PurgeAfter: deletion.PurgeAfter,
      })
    }

    // A stranger of a deleted project learns nothing of the deletion.
    const db = loadDb()
    db.accessPoints['exhibition.exhibition']!.Deletion = details(await failure(() => getViews('acme', 'billing')))
    saveDb(db)
    expect(await failure(() => getViews('exhibition', 'exhibition'))).toMatchObject({
      status: 403,
      errorCode: 'AccessDenied',
    })
  })

  it('reads the deletion for its members, and leaves the details to those who may manage it', async () => {
    const db = loadDb()
    db.accessPoints['acme.shipping']!.AccessMap!['user_01MOCKGRACE'] = 'Owner'
    saveDb(db)
    await deleteAccessPoint('acme.shipping', { confirm: 'acme.shipping' })

    expect(await getAccessPointDeletion('acme.shipping')).toMatchObject({ CanRestore: true, Progress: { Attempts: 0 } })

    // Ada stays a Contributor of the project, but no Owner of acme any more: no details, no restore.
    const later = loadDb()
    later.accessPoints.acme!.AccessMap![ada] = 'Reader'
    saveDb(later)
    const read = await getAccessPointDeletion('acme.shipping')
    expect(read.CanRestore).toBe(false)
    expect(read.Progress).toBeUndefined()
    expect(await failure(() => getAccessPointDeletion('northwind.portal'))).toMatchObject({ status: 404 })
  })

  it('restores a Pending project with the typed key, and refuses one whose purge has started', async () => {
    await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })

    expect(await failure(() => restoreAccessPoint('acme.billing', { confirm: 'acme' }))).toMatchObject({
      status: 400,
      errorCode: 'ConfirmationRequired',
    })
    const point = await restoreAccessPoint('acme.billing', { confirm: 'acme.billing' })
    expect(point).toMatchObject({ Key: 'acme.billing' })
    expect(point.Deletion).toBeUndefined()
    expect((await getAccount()).AccessMap).toHaveProperty(['acme.billing'], 'Owner')
    expect(await getViews('acme', 'billing')).toHaveLength(2)
    expect((await getDeletions()).Items).toEqual([])
    expect((await getAccessAudit('acme')).Items?.[0]).toMatchObject({ Action: 'AccessPointRestored' })

    await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })
    const db = loadDb()
    db.deletions!.at(-1)!.Status = 'Purging'
    saveDb(db)
    expect(await failure(() => restoreAccessPoint('acme.billing', { confirm: 'acme.billing' }))).toMatchObject({
      status: 409,
      errorCode: 'DeletionInProgress',
    })
  })

  it('purges a deleted project at once on "Delete now", and refuses an active one', async () => {
    expect(await failure(() => purgeAccessPoint('acme.billing', { confirm: 'acme.billing' }))).toMatchObject({
      status: 409,
      errorCode: 'TargetNotDeleted',
    })
    await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })

    const purged = await purgeAccessPoint('acme.billing', { confirm: 'acme.billing' })

    expect(purged).toMatchObject({ Status: 'Purged', CanRestore: false })
    expect(purged.PurgeRequestedBy).toMatchObject({ Id: ada })
    const db = loadDb()
    expect(db.accessPoints['acme.billing']).toBeUndefined()
    expect(db.views['acme.billing']).toBeUndefined()
    expect(db.machines?.['acme.billing']).toBeUndefined()
    expect(db.invitations?.some((invitation) => invitation.AccessPointKey === 'acme.billing')).toBe(false)
    expect((await getDeletions()).Items).toEqual([])
    expect((await getAccessAudit('acme')).Items?.[0]).toMatchObject({ Action: 'AccessPointPurged' })
    // The deleter still reads the receipt of the purge.
    expect(await getAccessPointDeletion('acme.billing')).toMatchObject({ Status: 'Purged' })
  })

  it('counts what a project and an organization delete, with every project of the organization', async () => {
    const project = await getAccessPointDeletionPreview('acme.billing')
    expect(project).toMatchObject({ Kind: 'Project', Key: 'acme.billing', Views: 2, Machines: 3, Invitations: 1 })
    expect(project.Annotations).toBeGreaterThan(0)

    const organization = await getAccessPointDeletionPreview('acme')
    expect(organization).toMatchObject({ Kind: 'Organization', Projects: ['acme.billing', 'acme.shipping'] })
    expect(organization.Views).toBe(3)

    expect(await failure(() => getAccessPointDeletionPreview('northwind.portal'))).toMatchObject({ status: 403 })
  })

  it('deletes an organization with its projects, answers them with its deletion and restores them together', async () => {
    await deleteAccessPoint('acme.shipping', { confirm: 'acme.shipping' })
    const deletion = await deleteAccessPoint('acme', { confirm: 'acme' })

    expect(deletion).toMatchObject({ Kind: 'Organization', Projects: ['acme.billing', 'acme.shipping'] })
    expect(Object.keys((await getAccount()).AccessMap ?? {})).toEqual(['northwind.portal'])
    expect(await failure(() => getViews('acme', 'billing'))).toMatchObject({ errorCode: 'OrganizationDeleted' })
    expect(await getAccessPointDeletion('acme.billing')).toMatchObject({ Key: 'acme', Kind: 'Organization' })
    expect(await failure(() => restoreAccessPoint('acme.billing', { confirm: 'acme.billing' }))).toMatchObject({
      status: 404,
      errorCode: 'OrganizationDeleted',
    })
    // the project deleted on its own before cannot be restored while its organization is deleted
    // Sorted by key: two deletes in the same millisecond have the same DeletedAt, so the newest-first order may swap them.
    const items = [...((await getDeletions()).Items ?? [])].sort((a, b) => (a.Key ?? '').localeCompare(b.Key ?? ''))
    expect(items.map((item) => [item.Key, item.CanRestore])).toEqual([
      ['acme', true],
      ['acme.shipping', false],
    ])

    await restoreAccessPoint('acme', { confirm: 'acme' })

    // The project deleted on its own stays deleted, with its own window.
    expect((await getAccount()).AccessMap).toMatchObject({ acme: 'Owner', 'acme.billing': 'Owner' })
    expect((await getAccount()).AccessMap).not.toHaveProperty(['acme.shipping'])
    expect(await failure(() => getViews('acme', 'shipping'))).toMatchObject({ errorCode: 'ProjectDeleted' })
  })

  it('answers the Owner who creates a project of a deleted name with the deletion', async () => {
    await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })

    expect(await failure(() => createAccessPoint({ Organization: 'acme', Project: 'billing' }))).toMatchObject({
      status: 409,
      errorCode: 'ProjectDeleted',
    })
  })
})

describe('deleting a view in the mock API', () => {
  it('refuses the default view, a missing typed name and a Contributor', async () => {
    expect(await failure(() => deleteView('acme', 'billing', 'default', { confirm: 'default' }))).toMatchObject({
      status: 409,
      errorCode: 'DefaultViewProtected',
    })
    expect(await failure(() => deleteView('acme', 'billing', 'staging', { confirm: 'stage' }))).toMatchObject({
      status: 400,
      errorCode: 'ConfirmationRequired',
    })
    expect(await failure(() => deleteView('acme', 'shipping', 'default', { confirm: 'default' }))).toMatchObject({
      status: 403,
    })
    expect(await failure(() => getViews('acme', 'shipping', { includeDeleted: true }))).toMatchObject({ status: 403 })
  })

  it('leaves a deleted view out, shows it with includeDeleted, refuses into it and restores it', async () => {
    const preview = await getViewDeletionPreview('acme', 'billing', 'staging')
    expect(preview).toMatchObject({ Kind: 'View', Key: 'acme.billing.staging' })
    expect(preview.Annotations).toBeGreaterThan(0)

    const deletion = await deleteView('acme', 'billing', 'staging', { confirm: 'staging' })
    expect(deletion).toMatchObject({ View: 'staging', WasRegistered: true, Status: 'Pending', CanRestore: true })

    expect((await getViews('acme', 'billing')).map((view) => view.Name)).toEqual(['default'])
    const all = await getViews('acme', 'billing', { includeDeleted: true, discover: true })
    expect(all.find((view) => view.Name === 'staging')?.Deletion).toMatchObject({ Kind: 'View', View: 'staging' })

    const into = await failure(() => getAnnotations('acme', 'billing', 'staging'))
    expect(into).toMatchObject({ status: 404, errorCode: 'ViewDeleted' })
    expect(details(into)).toMatchObject({ View: 'staging', DeletionId: deletion.DeletionId })
    expect(
      await failure(() => getConfigurationViewDiff('acme', 'billing', 'default', 'rst.invoicing', 'staging')),
    ).toMatchObject({ errorCode: 'ViewDeleted' })
    expect(await failure(() => createView('acme', 'billing', { Name: 'staging' }))).toMatchObject({
      status: 409,
      errorCode: 'ViewDeleted',
    })
    expect((await getAccessAudit('acme')).Items?.[0]).toMatchObject({
      Action: 'ViewDeleted',
      Target: { Kind: 'View', Id: 'staging' },
    })

    const restored = await restoreView('acme', 'billing', 'staging', { confirm: 'staging' })
    expect(restored).toMatchObject({ Name: 'staging', IsRegistered: true })
    expect(restored.Deletion).toBeUndefined()
    expect((await getViews('acme', 'billing')).map((view) => view.Name)).toEqual(['default', 'staging'])
    await expect(getAnnotations('acme', 'billing', 'staging')).resolves.toBeTruthy()
  })

  it('purges a deleted view on "Delete now"', async () => {
    expect(await failure(() => purgeView('acme', 'billing', 'staging', { confirm: 'staging' }))).toMatchObject({
      status: 409,
      errorCode: 'TargetNotDeleted',
    })
    await deleteView('acme', 'billing', 'staging', { confirm: 'staging' })

    expect(await purgeView('acme', 'billing', 'staging', { confirm: 'staging' })).toMatchObject({ Status: 'Purged' })
    expect(await getViews('acme', 'billing', { includeDeleted: true })).toEqual([
      expect.objectContaining({ Name: 'default' }),
    ])
    expect(await failure(() => restoreView('acme', 'billing', 'staging', { confirm: 'staging' }))).toMatchObject({
      status: 404,
    })
  })

  it('asks for a recent sign-in after the other refusals', async () => {
    setStaleSignIn(true)
    expect(await failure(() => deleteView('acme', 'billing', 'staging', { confirm: 'staging' }))).toMatchObject({
      status: 401,
      errorCode: 'StepUpRequired',
    })
    expect(await failure(() => deleteView('acme', 'billing', 'default', { confirm: 'default' }))).toMatchObject({
      errorCode: 'DefaultViewProtected',
    })
  })
})
