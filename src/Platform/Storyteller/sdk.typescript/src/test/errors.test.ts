import { afterEach, describe, expect, it, vi } from 'vitest'
import * as sdk from '../index'
import {
  configureStoryteller,
  createView,
  getViews,
  hasErrorCode,
  isDeletedTarget,
  isNotFound,
  isTransientError,
  organizationDeletedCode,
  projectDeletedCode,
  StorytellerError,
  viewDeletedCode,
  type DeletionNotice,
} from '../index'

const json = (body: unknown, status: number) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json; charset=utf-8' } })

// The Details of a 404 ProjectDeleted, as the API writes them for a user.
const projectDeletion = {
  Kind: 'Project',
  Organization: 'acme',
  Project: 'web',
  DeletionId: '0193a1b2c3d4e5f60718293a4b5c6d7e',
  DeletedAt: '2026-12-01T10:00:00+00:00',
  DeletedBy: { Kind: 'Account', Id: 'user_01', Name: 'Ada' },
  PurgeAfter: '2026-12-15T10:00:00+00:00',
} satisfies DeletionNotice

const deleted = (status: number, errorCode: string) =>
  new StorytellerError({ status, message: 'The project \'acme.web\' was deleted.', errorCode })

afterEach(() => {
  configureStoryteller({ baseUrl: 'http://unused' })
})

describe('deleted targets', () => {
  it('names the three codes of the API', () => {
    expect(organizationDeletedCode).toBe('OrganizationDeleted')
    expect(projectDeletedCode).toBe('ProjectDeleted')
    expect(viewDeletedCode).toBe('ViewDeleted')
  })

  it('is a deleted target for a 404 or a 409 with one of the three codes', () => {
    for (const code of [organizationDeletedCode, projectDeletedCode, viewDeletedCode]) {
      expect(isDeletedTarget(deleted(404, code))).toBe(true)
      expect(isDeletedTarget(deleted(409, code))).toBe(true)
    }
  })

  it('is no deleted target for another status, another code, no code or no StorytellerError', () => {
    expect(isDeletedTarget(deleted(403, projectDeletedCode))).toBe(false)
    expect(isDeletedTarget(deleted(401, organizationDeletedCode))).toBe(false)
    expect(isDeletedTarget(deleted(400, viewDeletedCode))).toBe(false)
    expect(isDeletedTarget(deleted(404, 'AnnotationDeleted'))).toBe(false)
    expect(isDeletedTarget(deleted(404, 'NotFound'))).toBe(false)
    expect(isDeletedTarget(deleted(409, 'ViewExists'))).toBe(false)
    expect(isDeletedTarget(new StorytellerError({ status: 404, message: 'Not found.' }))).toBe(false)
    expect(isDeletedTarget(deleted(404, 'projectdeleted'))).toBe(false)
    expect(isDeletedTarget(new Error('ProjectDeleted'))).toBe(false)
    expect(isDeletedTarget({ status: 404, errorCode: projectDeletedCode })).toBe(false)
    expect(isDeletedTarget(undefined)).toBe(false)
  })

  it('reads a 404 ProjectDeleted of a generated request, definitive and with the deletion in its body', async () => {
    const fetch = vi.fn(async () =>
      json({ Message: 'The project \'acme.web\' was deleted on 2026-12-01 10:00:00Z; it is restorable until 2026-12-15 10:00:00Z.', ErrorCode: 'ProjectDeleted', Details: projectDeletion }, 404))
    configureStoryteller({ baseUrl: 'https://api.example.com/api', fetch: fetch as unknown as typeof globalThis.fetch })

    const error = await getViews('acme', 'web').catch((caught: unknown) => caught)

    expect(isDeletedTarget(error)).toBe(true)
    expect(hasErrorCode(error, projectDeletedCode)).toBe(true)
    expect(isNotFound(error)).toBe(true)
    expect(isTransientError(error)).toBe(false)
    expect(error).toMatchObject({ status: 404, message: expect.stringContaining('restorable until'), body: { Details: projectDeletion } })
  })

  it('reads a 409 ViewDeleted of a write that would register a deleted view again', async () => {
    const fetch = vi.fn(async () => json({ Message: 'The view \'preview\' of the project \'acme.web\' was deleted.', ErrorCode: 'ViewDeleted' }, 409))
    configureStoryteller({ baseUrl: 'https://api.example.com/api', fetch: fetch as unknown as typeof globalThis.fetch })

    const error = await createView('acme', 'web', { Name: 'preview' }).catch((caught: unknown) => caught)

    expect(isDeletedTarget(error)).toBe(true)
    expect(hasErrorCode(error, viewDeletedCode)).toBe(true)
    expect(isTransientError(error)).toBe(false)
  })

  it('exports the codes and the helper from the package root', () => {
    expect(sdk.organizationDeletedCode).toBe('OrganizationDeleted')
    expect(sdk.projectDeletedCode).toBe('ProjectDeleted')
    expect(sdk.viewDeletedCode).toBe('ViewDeleted')
    expect(sdk.isDeletedTarget).toBeTypeOf('function')
    expect(sdk).not.toHaveProperty('deletedTargetCodes')
  })
})
