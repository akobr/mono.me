import { readFileSync } from 'node:fs'
import path from 'node:path'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { QueryClient } from '@tanstack/vue-query'
import { setBootState, offersWriteConsents } from '@/boot/state'
import type { AuthService } from '@/boot/auth'
import { invalidateAiApps } from '@/queries/invalidation'
import {
  approvalTexts,
  codeError,
  consentDurations,
  consentEnd,
  defaultConsentHours,
  dropConsentChoice,
  hasEndedSince,
  keepConsentChoice,
  normalizeConsentCode,
  projectKeyOf,
  takeConsentChoice,
  waitingText,
} from '@/utils/ai-apps'

// The helpers of the approval page and the AI apps card (424-335).
describe('the code of a request', () => {
  it.each(['482-915-037', '482915037', ' 482 915 037 ', '48-29-15-037', '482\t915\n037'])('reads %j', (typed) => {
    expect(normalizeConsentCode(typed)).toBe('482-915-037')
  })

  it.each(['', '482-915', '482-915-0371', 'BCDF-GHJK', '482-915-O37', '٤٨٢٩١٥٠٣٧', undefined, null, 482915037])(
    'takes %j for none',
    (typed) => {
      expect(normalizeConsentCode(typed)).toBeUndefined()
    },
  )

  it('tells a code of a device from a wrong one', () => {
    expect(codeError('482-915')).toBe('The code has nine digits, such as 482-915-037.')
    expect(codeError('BCDF-GHJK')).toContain('signs in a device, which gives full access')
  })
})

it('offers one hour to seven days, a day first', () => {
  expect(consentDurations.map(({ value }) => value)).toEqual([1, 8, 24, 168])
  expect(consentDurations.find(({ value }) => value === defaultConsentHours)?.label).toBe('1 day')
  expect(consentEnd(8, new Date('2026-12-28T20:00:00Z')).toISOString()).toBe('2026-12-29T04:00:00.000Z')
})

it('says how long a request waits', () => {
  const now = new Date('2026-12-28T10:00:00Z')
  expect(waitingText('2026-12-28T10:14:30Z', now)).toBe('The request ends in 14 minutes.')
  expect(waitingText('2026-12-28T10:00:40Z', now)).toBe('The request ends within a minute.')
  expect(waitingText('2026-12-28T10:00:00Z', now)).toBe('')
})

it('takes for ended only what ended since the API answered it', () => {
  const loaded = Date.parse('2026-12-28T10:00:00Z')
  const later = new Date('2026-12-28T10:10:00Z')
  expect(hasEndedSince('2026-12-28T10:15:00Z', loaded, later)).toBe(false)
  expect(hasEndedSince('2026-12-28T10:10:00Z', loaded, later)).toBe(true)
  // Ended before it was answered: the browser's clock runs ahead.
  expect(hasEndedSince('2026-12-28T09:50:00Z', loaded, later)).toBe(false)
})

it('says of every operation the API lets an app call that it may, and of no other', () => {
  const operations: Record<(typeof approvalTexts.may)[number], string[]> = {
    'Create, change, delete and restore annotations': [
      'SetAnnotation',
      'PatchAnnotation',
      'SetAnnotations',
      'SetAnnotationsSimple',
      'DeleteAnnotation',
      'RestoreAnnotations',
    ],
    'Create, change and delete configurations': [
      'SetConfiguration',
      'PatchConfiguration',
      'DeleteConfiguration',
      'RestoreConfigurationVersion',
    ],
    'Create and change schemas and templates': [
      'SetConfigurationSchema',
      'SetAnnotationSchema',
      'SetDescendantTypeSchema',
      'RestoreSchemaVersion',
      'RestoreAnnotationSchemaVersion',
      'RestoreDescendantTypeSchemaVersion',
      'SetTemplate',
      'PatchTemplate',
      'RestoreTemplateVersion',
    ],
    'Create, change and delete public key/values': ['SetKeyValue', 'DeleteKeyValue'],
  }
  const file = path.resolve('../../Storyteller/Api.Functions/src/Security/WriteConsentOperations.cs')
  const list = /FrozenSet<string> All = [^;]*;/.exec(readFileSync(file, 'utf8'))![0]
  const allowed = [...list.matchAll(/nameof\(\w+\.(\w+)\)/g)].map(([, name]) => name)

  // A new operation of the API needs a line on the approval page, or a place in one.
  expect(Object.keys(operations)).toEqual(approvalTexts.may)
  expect(Object.values(operations).flat().toSorted()).toEqual(allowed.toSorted())
})

it('names the project by its key', () => {
  expect(projectKeyOf({ Organization: 'acme', Project: 'billing' })).toBe('acme.billing')
})

describe('the choice that waits for a new sign-in', () => {
  const key = '2s-admin:ai-app-choice'
  beforeEach(() => sessionStorage.clear())

  it('comes back once, for its code only', () => {
    keepConsentChoice('482-915-037', 168)
    expect(takeConsentChoice('482-915-037')).toBe(168)
    expect(takeConsentChoice('482-915-037')).toBeUndefined()

    keepConsentChoice('482-915-037', 168)
    expect(takeConsentChoice('111-222-333')).toBeUndefined()
    expect(sessionStorage.getItem(key)).toBeNull()
  })

  it.each(['{"code":"482-915-037","hours":9999}', '{"code":"482-915-037"}', 'null', '5', 'no JSON'])(
    'is none for %s',
    (stored) => {
      sessionStorage.setItem(key, stored)
      expect(takeConsentChoice('482-915-037')).toBeUndefined()
      expect(sessionStorage.getItem(key)).toBeNull()
    },
  )

  it('is dropped', () => {
    keepConsentChoice('482-915-037', 168)
    dropConsentChoice()
    expect(sessionStorage.getItem(key)).toBeNull()
  })

  it('survives a storage that refuses it', () => {
    const throws = () => {
      throw new Error('QuotaExceededError')
    }
    const refuse = [
      vi.spyOn(Storage.prototype, 'setItem').mockImplementation(throws),
      vi.spyOn(Storage.prototype, 'removeItem').mockImplementation(throws),
    ]
    expect(() => keepConsentChoice('482-915-037', 8)).not.toThrow()
    expect(() => dropConsentChoice()).not.toThrow()
    refuse.forEach((spy) => spy.mockRestore())
  })
})

it('offers write consents only when the token exchange is on and has them', () => {
  const auth = {} as AuthService
  const offers = (TokenExchange?: { Enabled?: boolean; WriteConsents?: boolean }) => {
    setBootState({ status: 'ready', auth, authConfiguration: { Provider: 'AuthKit', TokenExchange } })
    return offersWriteConsents()
  }
  expect(offers({ Enabled: true, WriteConsents: true })).toBe(true)
  expect(offers({ Enabled: true, WriteConsents: false })).toBe(false)
  expect(offers({ Enabled: true })).toBe(false)
  expect(offers({ Enabled: false, WriteConsents: true })).toBe(false)
  expect(offers()).toBe(false)
  setBootState({ status: 'error', message: 'No API.' })
  expect(offersWriteConsents()).toBe(false)
})

it('reads the consents and the audit of the organization again after a change', async () => {
  const client = new QueryClient()
  const consents = ['v1', 'access', 'account', 'write-consents']
  const audit = ['v1', 'access', 'points', 'acme', 'audit']
  const otherAudit = ['v1', 'access', 'points', 'northwind', 'audit']
  const account = ['v1', 'access', 'account']
  for (const queryKey of [consents, audit, otherAudit, account]) {
    client.setQueryData(queryKey, {})
  }

  await invalidateAiApps(client, 'acme.billing')

  const invalidated = [consents, audit, otherAudit, account].map((key) => client.getQueryState(key)?.isInvalidated)
  expect(invalidated).toEqual([true, true, false, false])
})
