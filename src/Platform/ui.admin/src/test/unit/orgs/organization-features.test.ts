import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { defineComponent, ref } from 'vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { useOrganizationFeatures } from '@/composables/useOrganizationFeatures'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb, type MockDb } from '@/mock/db'
import { mountScreen, settle } from '../../helpers'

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
})
afterAll(() => server.close())

const mounted: { host: { unmount: () => void } }[] = []

async function mountFeatures(key: string | undefined, change?: (db: MockDb) => void) {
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
  const view = await mountScreen(Page, {}, { path: '/acme', account: loadDb().account })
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
