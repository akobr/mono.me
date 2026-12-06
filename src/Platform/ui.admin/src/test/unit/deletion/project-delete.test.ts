import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp } from 'vue'
import { RouterView, type RouteRecordRaw } from 'vue-router'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb, type MockDb } from '@/mock/db'
import { setStaleSignIn } from '@/mock/step-up'
import SettingsPage from '@/pages/[org]/[project]/settings.vue'
import { useContextStore } from '@/stores/context'
import { useProjectSettingsStore } from '@/stores/project-settings'
import { useSessionStore } from '@/stores/session'
import { legacyProjectSettingsKey } from '@/utils/legacy-project-settings'
import { mountScreen, settle } from '../../helpers'

// Delete project in the Danger zone of Settings (424-390, spec section 19), against the mock API of the e2e mode: in the
// default dataset Ada is the Owner of acme and acme.billing, a Contributor of acme.shipping (whose Owner is Grace) and a
// Reader of northwind.portal.

// the navbar needs the dashboard shell; the page is tested without it
vi.mock('@/components/shell/AppNavbar.vue', () => ({ default: { name: 'AppNavbar', render: () => null } }))

const server = setupServer(...mockHandlers)
const mounted: { host: { unmount: () => void } }[] = []
let requests: string[] = []
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
beforeEach(() => {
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
const dangerZone = () => document.getElementById('danger-zone')
const writes = () => requests.filter((request) => !request.startsWith('GET'))

const routes: RouteRecordRaw[] = [
  { path: '/:org/:project/settings', component: SettingsPage },
  { path: '/:pathMatch(.*)*', component: { render: () => null } },
]

async function mountSettings(org: string, project: string, change?: (db: MockDb) => void) {
  const db = resetDb('default')
  change?.(db)
  saveDb(db)
  const view = await mountScreen(
    RouterView,
    {},
    {
      path: `/${org}/${project}/settings`,
      scope: { org, project, view: 'default' },
      account: loadDb().account,
      routes,
    },
  )
  mounted.push(view)
  useContextStore().set({ org, project })
  await settle(6)
  return { ...view, route: () => view.router.currentRoute.value }
}

/** Opens the dialog of Delete project and waits for its preview. */
async function openDelete() {
  await eventually(() => expect(button('Delete project', dangerZone()!)).toBeTruthy())
  button('Delete project', dangerZone()!)!.click()
  await eventually(() => expect(dialog()).toBeTruthy())
  await eventually(() => expect(text(dialog())).toContain('It deletes'))
}

async function typeConfirmation(value: string) {
  const field = dialog()!.querySelector<HTMLInputElement>('input')!
  field.value = value
  field.dispatchEvent(new Event('input'))
  await settle()
}

describe('Delete project in Settings', () => {
  it('is offered to an Owner of the project or of its organization, last on the page', async () => {
    await mountSettings('acme', 'billing')
    await eventually(() => expect(dangerZone()).toBeTruthy())
    expect(text(dangerZone())).toContain('Danger zone')
    expect(document.querySelectorAll('section').item(document.querySelectorAll('section').length - 1)).toBe(
      dangerZone(),
    )
  })

  it('is offered to the Owner of the organization in a project where they are a Contributor', async () => {
    await mountSettings('acme', 'shipping')
    await eventually(() => expect(button('Delete project', dangerZone()!)).toBeTruthy())
  })

  it('is hidden from an Administrator and a Reader', async () => {
    await mountSettings('acme', 'billing', (db) => {
      db.account!.AccessMap = { ...db.account!.AccessMap, acme: 'Administrator', 'acme.billing': 'Administrator' }
    })
    await settle()
    expect(dangerZone()).toBeNull()

    mounted.splice(0).forEach((view) => view.host.unmount())
    await mountSettings('northwind', 'portal')
    await settle()
    expect(dangerZone()).toBeNull()
  })

  it('shows what goes, waits for the typed key, and Cancel sends nothing', async () => {
    await mountSettings('acme', 'billing')
    await openDelete()

    expect(text(dialog())).toContain('Delete acme.billing?')
    expect(text(dialog())).toContain('2 views')
    expect(text(dialog())).toContain('3 machines')
    expect(text(dialog())).toContain('Type acme.billing to confirm')
    expect(dialog()!.querySelector('input')!.placeholder).toBe('acme.billing')
    expect(button('Delete project', dialog()!)!.disabled).toBe(true)

    await typeConfirmation('acme.shipping')
    expect(button('Delete project', dialog()!)!.disabled).toBe(true)
    await typeConfirmation('acme.billing ')
    expect(button('Delete project', dialog()!)!.disabled).toBe(false)

    button('Cancel', dialog()!)!.click()
    await eventually(() => expect(dialog()).toBeNull())
    expect(writes()).toEqual([])
  })

  it('deletes, reads the account, forgets the project in this browser and ends on the overview with Undo', async () => {
    localStorage.setItem(legacyProjectSettingsKey, JSON.stringify({ 'acme.billing': { dateFormat: 'dd.mm.yyyy' } }))
    const view = await mountSettings('acme', 'billing')
    // as the query of the current project's settings (App.vue) keeps them
    useProjectSettingsStore().receive('acme.billing', { Version: 2, DateFormat: 'dd.mm.yyyy' })
    expect(useProjectSettingsStore().loaded('acme.billing')).toBe(true)
    await openDelete()

    await typeConfirmation('acme.billing')
    button('Delete project', dialog()!)!.click()

    await eventually(() => expect(view.route().path).toBe('/acme'))
    expect(writes()).toEqual(['DELETE /access/points/acme.billing?confirm=acme.billing'])
    const deletion = requests.indexOf(writes()[0]!)
    expect(requests.slice(deletion)).toContain('GET /access/account')
    expect(useSessionStore().accessMap).not.toHaveProperty(['acme.billing'])
    expect(useSessionStore().accessMap).toMatchObject({ acme: 'Owner', 'acme.shipping': 'Contributor' })
    expect(useProjectSettingsStore().loaded('acme.billing')).toBe(false)
    expect(localStorage.getItem(legacyProjectSettingsKey)).toBeNull()
    expect(view.queryClient.getQueryCache().findAll({ queryKey: ['v1', 'acme', 'billing'] })).toEqual([])
    await eventually(() => expect(body()).toContain('Project acme.billing deleted'))
    expect(body()).toContain("Restorable in the organization's settings until")

    button('Undo')!.click()
    await eventually(() => expect(body()).toContain('Project acme.billing restored'))
    expect(writes()).toContain('POST /access/points/acme.billing/restore?confirm=acme.billing')
    expect(useSessionStore().accessMap).toHaveProperty(['acme.billing'], 'Owner')
  })

  it('tells an Owner of the project only to restore it on Organizations, where it is listed', async () => {
    const view = await mountSettings('acme', 'billing', (db) => {
      db.accessPoints.acme!.AccessMap![db.user.id] = 'Contributor'
      db.account!.AccessMap = { ...db.account!.AccessMap, acme: 'Contributor' }
    })
    await eventually(() => expect(text(dangerZone())).toContain('It can be restored from Organizations until'))
    await openDelete()
    await typeConfirmation('acme.billing')
    button('Delete project', dialog()!)!.click()

    await eventually(() => expect(view.route().path).toBe('/acme'))
    await eventually(() => expect(body()).toContain('Project acme.billing deleted'))
    expect(body()).toContain('Restorable on Organizations until')
    expect(body()).not.toContain("Restorable in the organization's settings")
  })

  it('goes to Organizations when nothing of the organization is left in the account', async () => {
    const view = await mountSettings('acme', 'billing', (db) => {
      delete db.accessPoints.acme!.AccessMap![db.user.id]
      delete db.accessPoints['acme.shipping']!.AccessMap![db.user.id]
      db.account!.AccessMap = { 'acme.billing': 'Owner', 'northwind.portal': 'Reader' }
    })
    await openDelete()
    await typeConfirmation('acme.billing')
    button('Delete project', dialog()!)!.click()

    await eventually(() => expect(view.route().path).toBe('/orgs'))
  })

  it('keeps the dialog open and says why when the API refuses', async () => {
    const view = await mountSettings('acme', 'billing')
    server.use(
      http.delete('*/api/v1/access/points/:key', () =>
        HttpResponse.json(
          { Message: 'The exhibition uses this target.', ErrorCode: 'ExhibitionInUse' },
          { status: 409 },
        ),
      ),
    )
    await openDelete()
    await typeConfirmation('acme.billing')
    button('Delete project', dialog()!)!.click()

    await eventually(() =>
      expect(text(dialog())).toContain(
        'The exhibition of this deployment uses this project, so it cannot be deleted or purged.',
      ),
    )
    expect(view.route().path).toBe('/acme/billing/settings')
    expect(useSessionStore().accessMap).toHaveProperty(['acme.billing'], 'Owner')
  })

  it('shows the step-up refusal of a stale sign-in in the dialog, and deletes nothing', async () => {
    await mountSettings('acme', 'billing')
    setStaleSignIn(true)
    await openDelete()
    await typeConfirmation('acme.billing')
    button('Delete project', dialog()!)!.click()

    await eventually(() => expect(text(dialog())).toContain('For your security, this needs a recent sign-in.'))
    expect(loadDb().accessPoints['acme.billing']?.Deletion).toBeUndefined()
  })
})
