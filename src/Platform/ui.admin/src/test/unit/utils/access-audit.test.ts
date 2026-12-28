import { describe, expect, it } from 'vitest'
import { AccessAuditEntryAction, AccessAuditTargetKind } from '@42for.net/2splatform.sdk'
import {
  accessAuditActionLabel,
  accessAuditActions,
  accessAuditEntryLabel,
  accessAuditProject,
  accessAuditTargetIcon,
  accessAuditTargetKind,
  isLongAuditValue,
  isRoleValue,
  readableAuditValue,
  writeConsentAuditText,
} from '@/utils/access-audit'
import { formatDateTime } from '@/utils/dates'

// The labels and values of the organization's access audit (424-263).
describe('access audit labels', () => {
  it('names every action of the API in words, in the order of its enum', () => {
    expect(accessAuditActions).toEqual(Object.values(AccessAuditEntryAction))
    const labels = accessAuditActions.map(accessAuditActionLabel)
    expect(labels.every((label, index) => label !== accessAuditActions[index])).toBe(true)
    expect(new Set(labels).size).toBe(labels.length)
  })

  it('names the deletes, restores and purges of organizations, projects and views (424-390)', () => {
    expect(
      [
        'AccessPointDeleted',
        'AccessPointRestored',
        'AccessPointPurged',
        'ViewDeleted',
        'ViewRestored',
        'ViewPurged',
      ].map(accessAuditActionLabel),
    ).toEqual([
      'Organization or project deleted',
      'Organization or project restored',
      'Organization or project purged',
      'View deleted',
      'View restored',
      'View purged',
    ])
    expect(accessAuditTargetKind('View')).toBe('View')
    expect(accessAuditTargetIcon('View')).toBe('i-lucide-eye')
    expect(accessAuditTargetIcon('Unknown')).toBe('i-lucide-circle-dot')
  })

  it('names the write consents and the client apps they are for (424-335)', () => {
    expect(accessAuditActionLabel('WriteConsentGiven')).toBe('Write consent given')
    expect(accessAuditActionLabel('WriteConsentRevoked')).toBe('Write consent revoked')
    expect(accessAuditTargetKind('ClientApp')).toBe('Client app')
    expect(accessAuditTargetIcon('ClientApp')).toBe('i-lucide-bot')
  })

  it('has an icon for every kind of target', () => {
    const icons = Object.values(AccessAuditTargetKind).map(accessAuditTargetIcon)
    expect(new Set(icons).size).toBe(icons.length)
    expect(icons).not.toContain('i-lucide-circle-dot')
  })

  it('keeps the name of an action it does not know', () => {
    expect(accessAuditActionLabel('MemberSuspended')).toBe('MemberSuspended')
  })

  it('names the renewal that a machine makes itself', () => {
    expect(accessAuditActionLabel('MachineCertificateRenewed')).toBe('Machine certificate renewed')
  })

  it('names the change of an organization to a commercial one', () => {
    expect(accessAuditActionLabel('OrganizationTypeChanged')).toBe('Organization type changed')
  })

  it('names what a created access point is', () => {
    expect(accessAuditEntryLabel({ Action: 'AccessPointCreated', AccessPointKey: 'acme' })).toBe('Organization created')
    expect(accessAuditEntryLabel({ Action: 'AccessPointCreated', AccessPointKey: 'acme.billing' })).toBe(
      'Project created',
    )
    expect(accessAuditEntryLabel({ Action: 'MemberJoined', AccessPointKey: 'acme' })).toBe('Member joined')
  })

  it('reads the project of an access point key', () => {
    expect(accessAuditProject('acme.billing')).toBe('billing')
    expect(accessAuditProject('acme')).toBeUndefined()
    expect(accessAuditProject(undefined)).toBeUndefined()
  })
})

describe('access audit values', () => {
  it('says until when a client app may write, and nothing for other records', () => {
    const value = '{"Actor":"mcp","ExpiresAt":"2026-12-29T14:04:00Z"}'
    const until = `until ${formatDateTime(new Date('2026-12-29T14:04:00Z'))}`
    expect(writeConsentAuditText({ Action: 'WriteConsentGiven' }, value)).toBe(until)
    expect(writeConsentAuditText({ Action: 'WriteConsentRevoked' }, value)).toBe(until)
    expect(writeConsentAuditText({ Action: 'WriteConsentGiven' }, undefined)).toBeUndefined()
    expect(writeConsentAuditText({ Action: 'WriteConsentGiven' }, '{"ExpiresAt":"soon"}')).toBeUndefined()
    expect(writeConsentAuditText({ Action: 'MachineCreated' }, value)).toBeUndefined()
  })

  it('tells a role from any other value', () => {
    expect(isRoleValue('ContributorWithSecrets')).toBe(true)
    expect(isRoleValue('ApiKey')).toBe(false)
    expect(isRoleValue(undefined)).toBe(false)
  })

  it('indents JSON and leaves other values and a cut JSON value as they are', () => {
    expect(readableAuditValue('{"Scopes":["AnnotationRead"]}')).toBe('{\n  "Scopes": [\n    "AnnotationRead"\n  ]\n}')
    expect(readableAuditValue('Billing.')).toBe('Billing.')
    const cut = '{"Rules":[{"Issuer":"github"… (truncated, sha256 0123456789abcdef)'
    expect(readableAuditValue(cut)).toBe(cut)
  })

  it('opens a long value or JSON in full, not a role or a short text', () => {
    expect(isLongAuditValue('Owner')).toBe(false)
    expect(isLongAuditValue('ApiKey')).toBe(false)
    expect(isLongAuditValue('[]')).toBe(false)
    expect(isLongAuditValue('{"CredentialKind":"ApiKey"}')).toBe(true)
    expect(isLongAuditValue('A description that is longer than one short line of the table.')).toBe(true)
  })
})
