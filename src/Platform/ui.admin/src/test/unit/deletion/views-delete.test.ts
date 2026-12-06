/* eslint-disable vue/one-component-per-file -- the tests define small pages and stubs */
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp } from 'vue'
import { RouterView, type RouteRecordRaw } from 'vue-router'
import { setupServer } from 'msw/node'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb } from '@/mock/db'
import { setStaleSignIn } from '@/mock/step-up'
import ViewsPage from '@/pages/[org]/[project]/views.vue'
import { useContextStore } from '@/stores/context'
import { usePreferencesStore } from '@/stores/preferences'
import { mountScreen, settle } from '../../helpers'

// Delete view, Show deleted, Restore and Delete now on Views (424-390, spec section 19), against the mock API's default
// dataset: acme.billing (Ada its Owner) has the views default and staging; Ada is a Reader of northwind.portal.

vi.mock('@/components/shell/AppNavbar.vue', () => ({
  default: {
    name: 'AppNavbar',
    render(this: { $slots: { right?: () => unknown } }) {
      return this.$slots.right?.()
    },
  },
}))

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
const labelled = (label: string) => document.body.querySelector<HTMLButtonElement>(`button[aria-label="${label}"]`)
const dialog = () => document.body.querySelector<HTMLElement>('[role="dialog"]')
const writes = () => requests.filter((request) => !request.startsWith('GET'))
/** The rows of the views list (the toasts are list items too). */
const rows = () => [...document.body.querySelectorAll('ul.divide-y > li')].map(text)

const routes: RouteRecordRaw[] = [
  { path: '/:org/:project/views', component: ViewsPage },
  { path: '/:pathMatch(.*)*', component: { render: () => null } },
]

async function mountViews(org: string, project: string) {
  const view = await mountScreen(
    RouterView,
    {},
    { path: `/${org}/${project}/views`, scope: { org, project, view: 'default' }, account: loadDb().account, routes },
  )
  mounted.push(view)
  useContextStore().set({ org, project })
  await settle(6)
  return view
}

async function typeConfirmation(value: string) {
  const field = dialog()!.querySelector<HTMLInputElement>('input')!
  field.value = value
  field.dispatchEvent(new Event('input'))
  await settle()
}

async function deleteStaging() {
  await eventually(() => expect(labelled('Delete view staging')).toBeTruthy())
  labelled('Delete view staging')!.click()
  await eventually(() => expect(text(dialog())).toContain('Delete staging?'))
  await eventually(() => expect(text(dialog())).toContain('annotations'))
  await typeConfirmation('staging')
  button('Delete view', dialog()!)!.click()
  await eventually(() => expect(body()).toContain('View staging deleted'))
}

describe('deleting views on Views', () => {
  it('offers Delete for every view but the default one, to Administrators only', async () => {
    await mountViews('acme', 'billing')
    await eventually(() => expect(labelled('Delete view staging')).toBeTruthy())
    expect(labelled('Delete view default')).toBeNull()
    expect(document.body.querySelector('[role="switch"]')).toBeTruthy()

    mounted.splice(0).forEach((view) => view.host.unmount())
    await mountViews('northwind', 'portal')
    await eventually(() => expect(rows().some((row) => row.includes('default'))).toBe(true))
    expect(buttons().some((candidate) => text(candidate) === 'Delete')).toBe(false)
    expect(document.body.querySelector('[role="switch"]')).toBeNull()
  })

  it('deletes a view with its typed name, leaves it out of the list and of the remembered context, with Undo', async () => {
    usePreferencesStore().rememberContext({ org: 'acme', project: 'billing', view: 'staging' })
    await mountViews('acme', 'billing')

    await deleteStaging()

    expect(writes()).toEqual(['DELETE /acme/billing/views/staging?confirm=staging'])
    await eventually(() => expect(rows().some((row) => row.includes('staging'))).toBe(false))
    expect(usePreferencesStore().state.lastContext).toEqual({ org: 'acme', project: 'billing', view: 'default' })
    expect(body()).toContain('Restorable on Views (Show deleted) until')

    button('Undo')!.click()
    await eventually(() => expect(body()).toContain('View staging restored'))
    expect(writes()).toContain('POST /acme/billing/views/staging/restore?confirm=staging')
    await eventually(() => expect(rows().some((row) => row.includes('staging'))).toBe(true))
  })

  it('shows the deleted views with Show deleted, in a list of their own, with Restore and Delete now', async () => {
    await mountViews('acme', 'billing')
    await deleteStaging()
    createApp({}).runWithContext(() => useToast().clear())

    document.body.querySelector<HTMLButtonElement>('[role="switch"]')!.click()
    await eventually(() => expect(requests).toContain('GET /acme/billing/views?discover=true&includeDeleted=true'))
    await eventually(() => expect(rows().find((row) => row.includes('staging'))).toContain('deleted'))
    expect(rows().find((row) => row.includes('staging'))).toMatch(/Restorable until \d{4}-\d{2}-\d{2}/)

    labelled('Restore view staging')!.click()
    await eventually(() => expect(body()).toContain('View staging restored'))
    await eventually(() => expect(rows().find((row) => row.includes('staging'))).not.toContain('deleted'))

    await deleteStaging()
    await eventually(() => expect(rows().find((row) => row.includes('staging'))).toContain('deleted'))
    button('Delete now', document.body.querySelector('ul.divide-y')!)!.click()
    await eventually(() => expect(text(dialog())).toContain('Delete staging now?'))
    await typeConfirmation('staging')
    button('Delete now', dialog()!)!.click()

    await eventually(() => expect(body()).toContain('The purge of view staging starts'))
    expect(writes()).toContain('POST /acme/billing/views/staging/purge?confirm=staging')
    await eventually(() => expect(rows().some((row) => row.includes('staging'))).toBe(false))
  })

  // The tombstone of a view stays on the list until its purge ends (the mock purges at once, so the states are set
  // here): the row reads the view's deletion and offers only what the API allows.
  it.each([
    {
      state: 'a purge that has started',
      job: { Status: 'Purging' },
      text: 'Its purge has started; it can no longer be restored.',
      restore: false,
      purge: false,
    },
    {
      state: 'a purge that failed',
      job: { Status: 'Failed' },
      text: 'Its purge has started and will be tried again; it can no longer be restored.',
      restore: false,
      purge: true,
    },
    {
      state: 'a purge that was asked for',
      job: { PurgeRequestedAt: new Date().toISOString() },
      text: 'Its purge starts within a minute.',
      restore: true,
      purge: true,
    },
  ])('shows a deleted view with $state as the deletion has it', async ({ job, text: expected, restore, purge }) => {
    await mountViews('acme', 'billing')
    await deleteStaging()
    createApp({}).runWithContext(() => useToast().clear())
    const db = loadDb()
    const deletion = db.viewDeletions!.find((candidate) => candidate.View === 'staging')!
    Object.assign(deletion, job)
    saveDb(db)

    document.body.querySelector<HTMLButtonElement>('[role="switch"]')!.click()
    await eventually(() =>
      expect(requests).toContain(`GET /acme/billing/views/staging/deletion?id=${deletion.DeletionId}`),
    )
    await eventually(() => expect(rows().find((row) => row.includes('staging'))).toContain(expected))
    expect(rows().find((row) => row.includes('staging'))).not.toContain('Restorable until')
    expect(!!labelled('Restore view staging')).toBe(restore)
    expect(!!button('Delete now', document.body.querySelector('ul.divide-y')!)).toBe(purge)
  })
})
