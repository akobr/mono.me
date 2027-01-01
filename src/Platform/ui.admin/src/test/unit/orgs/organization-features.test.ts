import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { defineComponent, ref } from 'vue'
import type { QueryClient } from '@tanstack/vue-query'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { useOrganizationFeatures } from '@/composables/useOrganizationFeatures'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb, type MockDb } from '@/mock/db'
import { mountScreen, setShowNotOffered, settle } from '../../helpers'

// The features of an organization for a page (424-458): they explain what the API decides, so without an answer nothing
// is restricted and nobody sees an error.

const url = '*/api/v1/access/points/:key/features'
const server = setupServer(...mockHandlers)
const asked: string[] = []
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  server.events.on('request:start', ({ request }) => {
    asked.push(new URL(request.url).pathname.replace(/^\/api\/v1\/access\/points/, ''))
  })
})
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  asked.length = 0
  server.resetHandlers()
  setShowNotOffered(undefined)
})
afterAll(() => server.close())

const mounted: { host: { unmount: () => void } }[] = []

async function mountFeatures(key: string | undefined, change?: (db: MockDb) => void, queryClient?: QueryClient) {
  const db = resetDb('default')
  change?.(db)
  saveDb(db)
  const current = ref(key)
  let result!: ReturnType<typeof useOrganizationFeatures>
  const Page = defineComponent({
    setup() {
      result = useOrganizationFeatures(current)
      return () => null
    },
  })
  const view = await mountScreen(Page, {}, { path: '/acme', account: loadDb().account, queryClient })
  mounted.push(view)
  return { ...result, current, queryClient: view.queryClient }
}

const starter = (db: MockDb) =>
  (db.plans = { acme: { Plan: 'CommercialStarter', IntroducedAt: new Date().toISOString() } })

describe('useOrganizationFeatures', () => {
  it('gives the state of a kind and of a level by name, for a key of a project too', async () => {
    const result = await mountFeatures('acme.billing', (db) => {
      starter(db)
      db.turnedOffProtections = ['Hyok']
    })
    // nothing is known while it loads
    expect(result.features.value).toBeUndefined()
    expect(result.kindState('Certificate')).toBeUndefined()

    await vi.waitFor(() => expect(result.features.value).toBeDefined())
    expect(asked).toEqual(['/acme.billing/features'])
    expect(result.type.value).toBe('Commercial')
    expect(result.plan.value).toMatchObject({ State: 'Current', Title: 'Starter' })
    expect(result.kindState('Federated')).toMatchObject({ State: 'Available' })
    expect(result.kindState('CertificateAndApiKey')).toMatchObject({ State: 'NotInPlan' })
    expect(result.levelState('Standard')).toMatchObject({ State: 'Available' })
    expect(result.levelState('Byok')).toMatchObject({ State: 'NotInPlan' })
    expect(result.levelState('Hyok')).toMatchObject({ State: 'NotOffered' })
    // no secret, and none chosen yet
    expect(result.levelState('Public')).toBeUndefined()
    expect(result.kindState(undefined)).toBeUndefined()
  })

  it('asks for nothing without a key, and follows it', async () => {
    const result = await mountFeatures(undefined)
    await settle()
    expect(asked).toEqual([])

    result.current.value = 'northwind.portal'
    await vi.waitFor(() => expect(result.features.value?.Organization).toBe('northwind'))
    result.current.value = 'acme'
    await settle(1)
    // never the features of the organization before
    expect(result.features.value?.Organization).not.toBe('northwind')
    await vi.waitFor(() => expect(result.features.value?.Organization).toBe('acme'))
  })

  it.each([404, 500])('restricts nothing after a %i, and shows no error', async (status) => {
    server.use(http.get(url, () => HttpResponse.json({ Message: 'No.' }, { status })))
    const result = await mountFeatures('acme')
    await vi.waitFor(() => expect(asked).toHaveLength(1))
    await settle()

    expect(result.features.value).toBeUndefined()
    expect(result.type.value).toBeUndefined()
    expect(result.plan.value).toBeUndefined()
    expect(result.kindState('Federated')).toBeUndefined()
    // the global handler of the query cache shows no toast for a silent query (boot/query.ts)
    expect(result.queryClient.getQueryCache().getAll().map((query) => query.meta)).toEqual([{ silent: true }])
  })

  it('forgets an answer that a refresh could not confirm', async () => {
    const result = await mountFeatures('acme', starter)
    await vi.waitFor(() => expect(result.kindState('Certificate')?.State).toBe('NotInPlan'))

    server.use(http.get(url, () => HttpResponse.json({ Message: 'No.' }, { status: 500 })))
    await result.queryClient.invalidateQueries()
    await settle()
    expect(result.kindState('Certificate')).toBeUndefined()
  })
})

describe('what a deployment leaves out (424-607)', () => {
  const offers = (db: MockDb) => {
    starter(db)
    db.turnedOffCredentialKinds = ['ClientCredentials']
  }

  it('is only what it does not offer, and only once that is known', async () => {
    setShowNotOffered(false)
    const result = await mountFeatures('acme', offers)
    expect(result.isAwaited.value).toBe(true)
    expect(result.hidesNotOffered.value).toBe(false)

    await vi.waitFor(() => expect(result.features.value).toBeDefined())
    expect(result.isAwaited.value).toBe(false)
    expect(result.hidesNotOffered.value).toBe(true)
    expect(result.isHidden(result.kindState('ClientCredentials'))).toBe(true)
    expect(result.isHidden(result.kindState('ApiKey'))).toBe(false)
    // not in the plan: the organization could have it
    expect(result.kindState('Certificate')?.State).toBe('NotInPlan')
    expect(result.isHidden(result.kindState('Certificate'))).toBe(false)
    expect(result.isHidden(undefined)).toBe(false)
  })

  it.each([true, undefined])('is nothing when the setting is %s, and no page waits', async (show) => {
    setShowNotOffered(show)
    const result = await mountFeatures('acme', offers)
    expect(result.isAwaited.value).toBe(false)

    await vi.waitFor(() => expect(result.features.value).toBeDefined())
    expect(result.hidesNotOffered.value).toBe(false)
    expect(result.isHidden(result.kindState('ClientCredentials'))).toBe(false)
  })

  it.each([404, 500])('is nothing after a %i, and no page waits any longer', async (status) => {
    setShowNotOffered(false)
    server.use(http.get(url, () => HttpResponse.json({ Message: 'No.' }, { status })))
    const result = await mountFeatures('acme', offers)

    await vi.waitFor(() => expect(result.isAwaited.value).toBe(false))
    expect(result.hidesNotOffered.value).toBe(false)
    expect(result.isHidden({ Name: 'ClientCredentials', State: 'NotOffered' })).toBe(false)
  })

  it('is awaited again by a page that opens after another one failed to read it', async () => {
    setShowNotOffered(false)
    let down = true
    server.use(http.get(url, () => (down ? HttpResponse.json({ Message: 'Down.' }, { status: 500 }) : undefined)))
    const before = await mountFeatures('acme', offers)
    await vi.waitFor(() => expect(before.isAwaited.value).toBe(false))

    down = false
    const result = await mountFeatures('acme', offers, before.queryClient)
    expect(result.features.value).toBeUndefined()
    expect(result.isAwaited.value).toBe(true)
    await vi.waitFor(() => expect(result.isAwaited.value).toBe(false))
    expect(result.hidesNotOffered.value).toBe(true)
  })

  it('is not awaited by a page that opens with an answer', async () => {
    setShowNotOffered(false)
    const before = await mountFeatures('acme', offers)
    await vi.waitFor(() => expect(before.features.value).toBeDefined())

    const result = await mountFeatures('acme', offers, before.queryClient)
    expect(result.isAwaited.value).toBe(false)
    expect(result.hidesNotOffered.value).toBe(true)
  })

  it('is nothing to wait for without a key', async () => {
    setShowNotOffered(false)
    const result = await mountFeatures(undefined)
    expect(result.isAwaited.value).toBe(false)
  })
})
