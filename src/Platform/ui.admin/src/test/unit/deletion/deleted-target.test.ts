/* eslint-disable vue/one-component-per-file -- the tests define small pages and stubs */
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, defineComponent, h } from 'vue'
import { type RouteRecordRaw } from 'vue-router'
import { useQuery } from '@tanstack/vue-query'
import { setupServer } from 'msw/node'
import { deleteAccessPoint, deleteView, getAnnotations, StorytellerError } from '@42for.net/2splatform.sdk'
import { createQueryClient } from '@/boot/query'
import DefaultLayout from '@/layouts/DefaultLayout.vue'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb } from '@/mock/db'
import { setStaleSignIn } from '@/mock/step-up'
import { contextGuard } from '@/router/guards/context'
import { useContextStore } from '@/stores/context'
import { usePreferencesStore } from '@/stores/preferences'
import { useSessionStore } from '@/stores/session'
import { mountScreen, settle } from '../../helpers'

// The page of a deleted organization, project or view (424-390, spec section 19): the context guard finds a deleted
// target the account leaves out, and a read into one (404 …Deleted) turns the page into it; the layout shows who deleted
// it and until when it is restorable, with Restore and Delete now for those who may. Against the mock API's default
// dataset (Ada: Owner of acme and acme.billing, Contributor of acme.shipping, Reader of northwind.portal).

vi.mock('@/components/shell/AppNavbar.vue', () => ({ default: { name: 'AppNavbar', render: () => null } }))

const server = setupServer(...mockHandlers)
const mounted: { host: { unmount: () => void } }[] = []
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
beforeEach(() => {
  resetDb('default')
})
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  document.body.innerHTML = ''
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
const link = (name: string) => [...document.body.querySelectorAll('a')].find((candidate) => text(candidate) === name)

const page = { render: () => h('p', 'The page') }
const routes: RouteRecordRaw[] = [
  { path: '/orgs', component: page },
  { path: '/:org/:project/:view/annotations', component: page },
  { path: '/:pathMatch(.*)*', component: page },
]

const nothing = { render: () => null }
const shellStubs = { AppSidebar: nothing, CommandPalette: nothing, TransferToaster: nothing }

/** The dashboard layout around the route's page; the shell's sidebar, palette and transfers stay out. */
const Shell = defineComponent({
  setup: () => () => h(DefaultLayout, null, { default: () => h(page) }),
})

/** The layout at a path, with the context guard deciding as in the app (the account of the mock's database). */
async function mountAt(path: string) {
  const view = await mountScreen(
    Shell,
    {},
    {
      path,
      account: loadDb().account,
      routes,
      guards: [contextGuard],
      stubs: shellStubs,
    },
  )
  mounted.push(view)
  // mountScreen sets its own context after the first navigation: the guard decides once more, with the account.
  const location = view.router.resolve(path)
  await view.router.replace({ path: location.path, query: location.query, hash: location.hash, force: true })
  await settle(6)
  return { ...view, route: () => view.router.currentRoute.value }
}

describe('a deep link into a deleted project', () => {
  it('shows when and by whom it was deleted, until when it is restorable, and restores it', async () => {
    await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })
    const view = await mountAt('/acme/billing/default/annotations?key=rst.billing#history')

    await eventually(() => expect(body()).toContain('The project acme.billing was deleted'))
    expect(body()).toMatch(/Deleted on \d{4}-\d{2}-\d{2} by Ada Lovelace, restorable until \d{4}-\d{2}-\d{2}\./)
    expect(body()).not.toContain('The page')
    expect(body()).not.toContain('You have no access here')
    expect(button('Delete now')).toBeTruthy()

    button('Restore')!.click()

    await eventually(() => expect(body()).toContain('Project acme.billing restored'))
    await eventually(() => expect(useContextStore().access).toBe('ok'))
    expect(body()).toContain('The page')
    // the same page again, with its query and hash
    expect(view.route().fullPath).toBe('/acme/billing/default/annotations?key=rst.billing#history')
    expect(useSessionStore().accessMap).toHaveProperty(['acme.billing'], 'Owner')
  })

  it('deletes it at once with Delete now and leaves for the organization', async () => {
    await deleteAccessPoint('acme.billing', { confirm: 'acme.billing' })
    const view = await mountAt('/acme/billing/default/annotations')
    await eventually(() => expect(button('Delete now')).toBeTruthy())

    button('Delete now')!.click()
    await eventually(() => expect(text(dialog())).toContain('Delete acme.billing now?'))
    const field = dialog()!.querySelector<HTMLInputElement>('input')!
    field.value = 'acme.billing'
    field.dispatchEvent(new Event('input'))
    await settle()
    button('Delete now', dialog()!)!.click()

    await eventually(() => expect(view.route().path).toBe('/acme'))
    expect(body()).toContain('The purge of project acme.billing starts')
    expect(loadDb().accessPoints['acme.billing']).toBeUndefined()
  })

  it('offers a member who may not manage it neither Restore nor Delete now, and says who may', async () => {
    const db = loadDb()
    db.accessPoints['acme.shipping']!.AccessMap!['user_01MOCKGRACE'] = 'Owner'
    saveDb(db)
    await deleteAccessPoint('acme.shipping', { confirm: 'acme.shipping' })
    const later = loadDb()
    later.accessPoints.acme!.AccessMap![later.user.id] = 'Reader'
    saveDb(later)

    await mountAt('/acme/shipping/default/annotations')

    await eventually(() => expect(body()).toContain('The project acme.shipping was deleted'))
    expect(body()).toContain('An Owner of the project or of its organization can restore it.')
    expect(button('Restore')).toBeUndefined()
    expect(button('Delete now')).toBeUndefined()
    expect(link('Your organizations')?.getAttribute('href')).toBe('/orgs')
  })

  it('shows the deleted organization for a project of it, and "No access" to a stranger', async () => {
    await deleteAccessPoint('acme', { confirm: 'acme' })
    await mountAt('/acme/shipping/default/annotations')
    await eventually(() => expect(body()).toContain('The organization acme was deleted'))
    expect(button('Restore')).toBeTruthy()

    mounted.splice(0).forEach((view) => view.host.unmount())
    await mountAt('/exhibition/exhibition/default/annotations')
    await eventually(() => expect(body()).toContain('You have no access here'))
  })
})

describe('a read into a deleted view', () => {
  /** A page that reads the annotations of its view through the app's query client, as the pages do. */
  const ViewPage = defineComponent({
    setup() {
      const context = useContextStore()
      const query = useQuery({
        queryKey: ['v1', 'acme', 'billing', 'staging', 'annotations'],
        queryFn: () => getAnnotations(context.org!, context.project!, context.view!),
        meta: { silent: true },
        retry: false,
      })
      return () => h('p', query.isSuccess.value ? 'The page' : 'Loading')
    },
  })

  it('turns the page into the deleted view with Restore, read in full, and falls back from it on "/"', async () => {
    await deleteView('acme', 'billing', 'staging', { confirm: 'staging' })
    usePreferencesStore().rememberContext({ org: 'acme', project: 'billing', view: 'staging' })
    // the app's query client, whose cache reacts to a 404 …Deleted
    const reread = await mountScreen(
      defineComponent({ setup: () => () => h(DefaultLayout, null, { default: () => h(ViewPage) }) }),
      {},
      {
        path: '/acme/billing/staging/annotations',
        scope: { org: 'acme', project: 'billing', view: 'staging' },
        account: loadDb().account,
        routes,
        stubs: shellStubs,
        guards: [contextGuard],
        queryClient: createQueryClient(),
      },
    )
    mounted.push(reread)

    await eventually(() => expect(body()).toContain('The view staging of acme.billing was deleted'))
    expect(usePreferencesStore().state.lastContext).toEqual({ org: 'acme', project: 'billing', view: 'default' })
    // the notice says nothing of what Ada may do; the deletion read in full does
    await eventually(() => expect(button('Restore')).toBeTruthy())
    expect(link('Views of the project')?.getAttribute('href')).toBe('/acme/billing/views')

    button('Restore')!.click()
    await eventually(() => expect(body()).toContain('View staging restored'))
    await eventually(() => expect(body()).toContain('The page'))
  })

  it('leaves the page alone for a deleted view it only compares with', async () => {
    const client = createQueryClient()
    const context = useContextStore()
    context.set({ org: 'acme', project: 'billing', view: 'default' })
    const error = new StorytellerError({
      status: 404,
      errorCode: 'ViewDeleted',
      message: 'The view was deleted.',
      body: {
        ErrorCode: 'ViewDeleted',
        Details: { Kind: 'View', Organization: 'acme', Project: 'billing', View: 'staging', DeletionId: 'x' },
      },
    })

    await client
      .fetchQuery({ queryKey: ['compare'], queryFn: () => Promise.reject(error), retry: false })
      .catch(() => {})
    expect(context.access).toBe('ok')

    context.set({ org: 'acme', project: 'billing', view: 'staging' })
    await client.fetchQuery({ queryKey: ['read'], queryFn: () => Promise.reject(error), retry: false }).catch(() => {})
    expect(context.access).toBe('deleted')
    expect(context.deletion).toMatchObject({ target: { kind: 'View', view: 'staging' }, detailed: false })
  })
})
