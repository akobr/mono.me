import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp } from 'vue'
import { RouterView, type RouteRecordRaw } from 'vue-router'
import { setupServer } from 'msw/node'
import { deleteAccessPoint } from '@42for.net/2splatform.sdk'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb } from '@/mock/db'
import { setStaleSignIn } from '@/mock/step-up'
import OrganizationSettingsPage from '@/pages/[org]/settings.vue'
import OrganizationsPage from '@/pages/orgs/index.vue'
import { useContextStore } from '@/stores/context'
import { useSessionStore } from '@/stores/session'
import { mountScreen, settle } from '../../helpers'

// Organization settings (424-390, spec section 19): Recently deleted with Restore and Delete now, and Delete organization;
// and the organizations to restore on Organizations. Against the mock API's default dataset, where Ada is the Owner of
// acme (with the projects billing, her own, and shipping, Grace's) and a Reader of northwind.portal.

vi.mock('@/components/shell/AppNavbar.vue', () => ({ default: { name: 'AppNavbar', render: () => null } }))

const server = setupServer(...mockHandlers)
const mounted: { host: { unmount: () => void } }[] = []
let requests: string[] = []
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
beforeEach(() => {
  resetDb('default')
  requests = []
  server.events.on('request:start', ({ request }) => {
    const url = new URL(request.url)
    requests.push(`${request.method} ${url.pathname.replace(/^\/api\/v1/, '')}${url.search}`)
  })
})
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  document.body.innerHTML = ''
  server.events.removeAllListeners()
  server.resetHandlers()
  setStaleSignIn(false)
  createApp({}).runWithContext(() => useToast().clear())
})
afterAll(() => server.close())

const eventually = (assertion: () => void) => vi.waitFor(assertion, { timeout: 5_000 })
const text = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
const body = () => text(document.body)
const buttons = (root: ParentNode = document.body) => [...root.querySelectorAll<HTMLButtonElement>('button')]
const button = (name: string, root?: ParentNode) => buttons(root).find((candidate) => text(candidate) === name)
const dialog = () => document.body.querySelector<HTMLElement>('[role="dialog"]')
const writes = () => requests.filter((request) => !request.startsWith('GET'))

const routes: RouteRecordRaw[] = [
  { path: '/orgs', component: OrganizationsPage },
  { path: '/:org/settings', component: OrganizationSettingsPage },
  { path: '/:pathMatch(.*)*', component: { render: () => null } },
]

async function mountAt(path: string, org?: string) {
  const view = await mountScreen(
    RouterView,
    {},
    { path, scope: { org: org ?? 'acme', project: '', view: '' }, account: loadDb().account, routes },
  )
  mounted.push(view)
  useContextStore().set(org ? { org } : {})
  await settle(6)
  return { ...view, route: () => view.router.currentRoute.value }
}

async function typeConfirmation(value: string) {
  const field = dialog()!.querySelector<HTMLInputElement>('input')!
  field.value = value
  field.dispatchEvent(new Event('input'))
  await settle()
}

describe('Organization settings', () => {
  it('shows below Owner why, and asks for nothing', async () => {
    await mountAt('/northwind/settings', 'northwind')

    expect(body()).toContain('Owners only')
    expect(body()).toContain('The settings of the organization are for its Owners.')
    expect(requests.filter((request) => request.includes('deletion'))).toEqual([])
  })

  it('lists the projects deleted in the window, and restores one', async () => {
    await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })
    requests = []
    await mountAt('/acme/settings', 'acme')

    await eventually(() => expect(body()).toContain('acme.billing'))
    expect(body()).toMatch(/Deleted .* by Ada Lovelace\. The purge starts on \d{4}-\d{2}-\d{2}\./)
    expect(useSessionStore().accessMap).not.toHaveProperty(['acme.billing'])

    button('Restore')!.click()

    await eventually(() => expect(body()).toContain('Project acme.billing restored'))
    expect(writes()).toEqual(['POST /access/points/acme.billing/restore?confirm=acme.billing'])
    await eventually(() => expect(body()).toContain('Nothing of this organization was deleted recently.'))
    expect(useSessionStore().accessMap).toHaveProperty(['acme.billing'], 'Owner')
  })

  it('deletes a deleted project at once with Delete now and the typed key', async () => {
    await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })
    requests = []
    await mountAt('/acme/settings', 'acme')
    await eventually(() => expect(button('Delete now')).toBeTruthy())

    button('Delete now')!.click()
    await eventually(() => expect(text(dialog())).toContain('Delete acme.billing now?'))
    expect(text(dialog())).toContain('cannot be undone')
    expect(button('Delete now', dialog()!)!.disabled).toBe(true)
    await typeConfirmation('acme.billing')
    button('Delete now', dialog()!)!.click()

    await eventually(() => expect(body()).toContain('The purge of project acme.billing starts'))
    expect(writes()).toEqual(['POST /access/points/acme.billing/purge?confirm=acme.billing'])
    await eventually(() => expect(body()).toContain('Nothing of this organization was deleted recently.'))
    expect(loadDb().accessPoints['acme.billing']).toBeUndefined()
  })

  it('deletes the organization with every project listed, ends on Organizations and restores it from there', async () => {
    const view = await mountAt('/acme/settings', 'acme')
    await eventually(() => expect(button('Delete organization')).toBeTruthy())

    button('Delete organization')!.click()
    await eventually(() => expect(text(dialog())).toContain('Every project of the organization goes with it (2)'))
    expect(text(dialog())).toContain('Delete acme?')
    expect(text(dialog())).toContain('acme.billing')
    expect(text(dialog())).toContain('acme.shipping')
    await typeConfirmation('acme')
    button('Delete organization', dialog()!)!.click()

    await eventually(() => expect(view.route().path).toBe('/orgs'))
    expect(writes()).toEqual(['DELETE /access/points/acme?confirm=acme'])
    expect(Object.keys(useSessionStore().accessMap)).toEqual(['northwind.portal'])
    expect(view.queryClient.getQueryCache().findAll({ queryKey: ['v1', 'access', 'points', 'acme'] })).toEqual([])
    await eventually(() => expect(body()).toContain('Organization acme deleted'))
    expect(body()).toContain('Restorable on Organizations until')

    // Organizations lists it to restore.
    await eventually(() => expect(body()).toContain('Recently deleted organizations'))
    expect(body()).toContain('with 2 projects')
    button('Restore')!.click()
    await eventually(() => expect(body()).toContain('Organization acme restored'))
    expect(useSessionStore().accessMap).toMatchObject({ acme: 'Owner', 'acme.billing': 'Owner' })
    await eventually(() => expect(body()).not.toContain('Recently deleted organizations'))
  })

  it('lists on Organizations the deleted projects of an Owner of the project only, and restores one', async () => {
    // Ada owns acme.billing but is only a Contributor of acme, whose settings are for its Owners.
    const db = loadDb()
    db.accessPoints.acme!.AccessMap![db.user.id] = 'Contributor'
    db.account!.AccessMap = { ...db.account!.AccessMap, acme: 'Contributor' }
    saveDb(db)
    await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })
    requests = []
    await mountAt('/orgs')

    await eventually(() => expect(body()).toContain('Recently deleted projects'))
    expect(body()).toMatch(/acme\.billing Deleted .* by Ada Lovelace\. Restorable until \d{4}-\d{2}-\d{2}\./)
    expect(body()).not.toContain('Recently deleted organizations')

    document.body.querySelector<HTMLButtonElement>('button[aria-label="Restore acme.billing"]')!.click()

    await eventually(() => expect(body()).toContain('Project acme.billing restored'))
    expect(writes()).toEqual(['POST /access/points/acme.billing/restore?confirm=acme.billing'])
    expect(useSessionStore().accessMap).toHaveProperty(['acme.billing'], 'Owner')
    await eventually(() => expect(body()).not.toContain('Recently deleted projects'))
  })

  it('leaves out of Organizations the deleted projects that the settings of an owned organization list', async () => {
    await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })
    await mountAt('/orgs')

    await eventually(() => expect(requests).toContain('GET /access/deletions'))
    await settle(4)
    expect(body()).not.toContain('Recently deleted projects')
  })
})
