import { describe, expect, it } from 'vitest'
import { StorytellerError, type Account } from '@42for.net/2splatform.sdk'
import { confirmationSchema } from '@/forms/deletion.schema'
import { toTypedSchema } from '@/forms/typed-schema'
import {
  confirmationNameOf,
  deletedFromAccessPoint,
  deletedFromNotice,
  deletedSummary,
  deletedTitle,
  deletionErrorMessage,
  deletionNoticeOf,
  type DeletionTarget,
} from '@/utils/deletion'
import { withoutOrganization } from '@/utils/memberships'

// The typed confirmation, the texts and the refusals of the deletion of organizations, projects and views (424-390).

const project: DeletionTarget = { kind: 'Project', org: 'acme', project: 'billing' }
const organization: DeletionTarget = { kind: 'Organization', org: 'acme' }
const view: DeletionTarget = { kind: 'View', org: 'acme', project: 'billing', view: 'staging' }

const error = (status: number, errorCode?: string, body: Record<string, unknown> = {}) =>
  new StorytellerError({
    status,
    errorCode,
    message: `The API answered ${status}.`,
    body: { ErrorCode: errorCode, ...body },
  })

describe('the typed confirmation', () => {
  it('asks for the key of an access point and the name of a view', () => {
    expect(confirmationNameOf(project)).toBe('acme.billing')
    expect(confirmationNameOf(organization)).toBe('acme')
    expect(confirmationNameOf(view)).toBe('staging')
  })

  it('accepts the exact name, spaces around it aside, and nothing else', () => {
    const schema = confirmationSchema('acme.billing')

    expect(schema.safeParse({ confirm: 'acme.billing' }).success).toBe(true)
    expect(schema.safeParse({ confirm: '  acme.billing ' }).data).toEqual({ confirm: 'acme.billing' })
    expect(schema.safeParse({ confirm: 'ACME.billing' }).success).toBe(false)
    expect(schema.safeParse({ confirm: 'acme' }).error?.issues[0]?.message).toBe(
      'Type acme.billing exactly as it is written.',
    )
    expect(schema.safeParse({ confirm: '' }).error?.issues[0]?.message).toBe('Type acme.billing to confirm.')
  })

  it('gives VeeValidate the error on the confirm field', async () => {
    const result = await toTypedSchema(confirmationSchema('staging')).parse({ confirm: 'stage' })

    expect(result.errors).toEqual([{ path: 'confirm', errors: ['Type staging exactly as it is written.'] }])
  })
})

describe('the refusals of a delete, restore or purge', () => {
  it.each([
    [error(400, 'ConfirmationRequired'), project, 'Type acme.billing exactly to confirm.'],
    [
      error(409, 'ExhibitionInUse'),
      project,
      'The exhibition of this deployment uses this project, so it cannot be deleted or purged.',
    ],
    [error(409, 'DefaultViewProtected'), view, 'The default view always exists; it cannot be deleted.'],
    [
      error(409, 'DeletionInProgress'),
      organization,
      'The purge of this organization has started; it can no longer be restored.',
    ],
    [error(409, 'TargetNotDeleted'), view, 'This view is not deleted.'],
    [
      error(403, 'AccessDenied'),
      project,
      'Only an Owner of the project or of its organization can delete, restore or purge it.',
    ],
    [error(403, 'ActorRestricted'), organization, 'Only an Owner of the organization can delete, restore or purge it.'],
    [error(403, 'AccessDenied'), view, 'Only an Administrator of the project can delete, restore or purge its views.'],
  ] as const)('words %o', (refusal, target, text) => {
    expect(deletionErrorMessage(refusal, target)).toBe(text)
  })

  it('says a recent sign-in is needed, and keeps the words of the API for anything else', () => {
    expect(deletionErrorMessage(error(401, 'StepUpRequired', { Details: { MaxAge: 600 } }), project)).toBe(
      'For your security, this needs a recent sign-in. Sign in again, then repeat it. A sign-in counts for 10 minutes.',
    )
    expect(deletionErrorMessage(error(500), project)).toBe('The API answered 500.')
  })
})

describe('a deleted target', () => {
  const notice = {
    Kind: 'View',
    Organization: 'acme',
    Project: 'billing',
    View: 'staging',
    DeletionId: 'abc',
    DeletedAt: '2026-12-01T10:00:00Z',
    DeletedBy: { Kind: 'Account', Id: 'user_1', Name: 'Ada Lovelace' },
    PurgeAfter: '2026-12-15T10:00:00Z',
  } as const

  it('reads the notice of a 404 …Deleted, and nothing of another error', () => {
    expect(deletionNoticeOf(error(404, 'ViewDeleted', { Details: notice }))).toEqual(notice)
    expect(deletionNoticeOf(error(404, 'NotFound', { Details: notice }))).toBeUndefined()
    expect(deletionNoticeOf(error(404, 'ViewDeleted'))).toBeUndefined()
    expect(deletedFromNotice(notice)).toMatchObject({
      target: view,
      canRestore: false,
      canPurge: false,
      detailed: false,
    })
  })

  it('says when, by whom and until when, or that its purge has started or ended', () => {
    const deleted = deletedFromNotice(notice)
    expect(deletedTitle(deleted.target)).toBe('The view staging of acme.billing was deleted')
    expect(deletedSummary(deleted)).toBe('Deleted on 2026-12-01 by Ada Lovelace, restorable until 2026-12-15.')
    expect(deletedSummary({ ...deleted, status: 'Purging' })).toBe(
      'Deleted on 2026-12-01 by Ada Lovelace. Its purge has started; it can no longer be restored.',
    )
    expect(deletedSummary({ ...deleted, status: 'Purged', completedAt: '2026-12-02T08:00:00Z' })).toBe(
      'Deleted on 2026-12-01 by Ada Lovelace, purged on 2026-12-02.',
    )
  })

  it('offers Delete now to those the API gives the details, while the purge can still be asked for', () => {
    const base = { Key: 'acme', Kind: 'Organization', Status: 'Pending', CanRestore: true } as const
    expect(deletedFromAccessPoint({ ...base, Projects: ['acme.billing'], Progress: { Attempts: 0 } })).toMatchObject({
      target: organization,
      canRestore: true,
      canPurge: true,
      projects: ['acme.billing'],
    })
    expect(deletedFromAccessPoint({ ...base, CanRestore: false })).toMatchObject({ canRestore: false, canPurge: false })
    expect(deletedFromAccessPoint({ ...base, Status: 'Purging', Progress: {} })).toMatchObject({ canPurge: false })
  })
})

describe('the account without a deleted organization', () => {
  it('drops the organization and every project of it, and nothing else', () => {
    const account: Account = {
      Id: 'user_1',
      AccessMap: { acme: 'Owner', 'acme.billing': 'Owner', 'acme-labs.web': 'Reader', 'northwind.portal': 'Reader' },
    }

    expect(withoutOrganization(account, 'acme').AccessMap).toEqual({
      'acme-labs.web': 'Reader',
      'northwind.portal': 'Reader',
    })
    expect(account.AccessMap).toHaveProperty(['acme'])
  })
})
