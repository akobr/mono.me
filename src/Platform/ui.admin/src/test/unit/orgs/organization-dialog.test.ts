/* eslint-disable vue/one-component-per-file -- a host of the dialog, and the app of the toasts */
import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { createApp, defineComponent, h, ref } from 'vue'
import { setupServer } from 'msw/node'
import { useToast } from '@nuxt/ui/composables'
import type { AccessPointCreate } from '@42for.net/2splatform.sdk'
import OrganizationCreateDialog from '@/components/orgs/OrganizationCreateDialog.vue'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb, type MockDb } from '@/mock/db'
import { mountScreen, settle } from '../../helpers'

// The type in "New organization" (424-458), against the mock API: everybody chooses, a private person gets a personal
// organization and reads what a commercial one needs, and the refusals of the API show as they are.

const server = setupServer(...mockHandlers)
const bodies: AccessPointCreate[] = []
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'bypass' })
  server.events.on('request:start', async ({ request }) => {
    if (request.method === 'POST') {
      bodies.push((await request.clone().json()) as AccessPointCreate)
    }
  })
})
let unmount: (() => void) | undefined
afterEach(() => {
  unmount?.()
  unmount = undefined
  bodies.length = 0
  document.body.innerHTML = ''
  createApp({}).runWithContext(() => useToast().clear())
  server.resetHandlers()
})
afterAll(() => server.close())

async function openDialog(change?: (db: MockDb) => void) {
  const db = resetDb('default')
  change?.(db)
  saveDb(db)
  const open = ref(true)
  const Harness = defineComponent({
    setup: () => () =>
      h(OrganizationCreateDialog, { open: open.value, 'onUpdate:open': (value: boolean) => (open.value = value) }),
  })
  const screen = await mountScreen(Harness, {}, { path: '/orgs', account: loadDb().account })
  unmount = () => screen.host.unmount()
  await settle(6)
  return { open, path: () => screen.router.currentRoute.value.path }
}

const privatePerson = (db: MockDb) => (db.account!.SignedUpAs = 'Consumer')
const text = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
const dialog = () => document.body.querySelector<HTMLElement>('[role="dialog"]')!
const group = () => dialog().querySelector<HTMLElement>('[role="radiogroup"]')!
const radio = (label: string) =>
  [...dialog().querySelectorAll<HTMLButtonElement>('[role="radio"]')].find((entry) =>
    text(dialog().querySelector(`label[for="${entry.id}"]`)).startsWith(label),
  )!
const checked = () =>
  ['Personal', 'Commercial'].filter((label) => radio(label).getAttribute('aria-checked') === 'true')
const byIds = (ids: string | null) =>
  (ids ?? '')
    .split(' ')
    .map((id) => text(document.getElementById(id)))
    .join(' ')

async function create(organization: string) {
  const [name, project] = dialog().querySelectorAll<HTMLInputElement>('input[name="organization"], input[name="project"]')
  for (const [field, value] of [
    [name!, organization],
    [project!, 'garden'],
  ] as const) {
    field.value = value
    field.dispatchEvent(new Event('input'))
  }
  await settle()
  ;[...dialog().querySelectorAll('button')].find((button) => text(button) === 'Create organization')!.click()
}

describe('the type of a new organization', () => {
  it('starts with commercial, and says what each type is for', async () => {
    const { open } = await openDialog()
    expect(byIds(group().getAttribute('aria-labelledby'))).toBe('Type')
    expect(checked()).toEqual(['Commercial'])
    expect(text(group())).toContain('For yourself, outside any business. You can have one.')
    expect(text(group())).toContain('For a company, a sole trader, or your employer.')
    expect(radio('Commercial').disabled).toBe(false)
    expect(group().getAttribute('aria-describedby')).toBeNull()

    await create('globex')
    await vi.waitFor(() => expect(open.value).toBe(false))
    expect(bodies).toMatchObject([{ Organization: 'globex', OrganizationType: 'Commercial', Project: 'garden' }])
  })

  it('is personal when the user chooses it', async () => {
    const { open } = await openDialog()
    radio('Personal').click()
    await settle()
    await create('ada-home')
    await vi.waitFor(() => expect(open.value).toBe(false))
    expect(bodies).toMatchObject([{ Organization: 'ada-home', OrganizationType: 'Personal' }])
    expect(loadDb().accessPoints['ada-home']!.Type).toBe('Personal')
  })

  it('is personal for a private person, with the reason and the way to a commercial one', async () => {
    const { open, path } = await openDialog(privatePerson)
    expect(checked()).toEqual(['Personal'])
    expect(radio('Commercial').disabled).toBe(true)
    expect(byIds(group().getAttribute('aria-describedby'))).toBe(
      'You signed up as a private person. For a commercial organization, switch your account to business.',
    )

    dialog().querySelector<HTMLAnchorElement>('a[href="/account"]')!.click()
    await vi.waitFor(() => expect(open.value).toBe(false))
    await vi.waitFor(() => expect(path()).toBe('/account'))
  })

  it('starts again with its default when the dialog opens again', async () => {
    const { open } = await openDialog()
    radio('Personal').click()
    await settle()
    expect(checked()).toEqual(['Personal'])
    open.value = false
    await settle(6)
    open.value = true
    await settle(6)
    expect(checked()).toEqual(['Commercial'])
  })

  it('shows the message of the API when the account has a personal organization already', async () => {
    const { open } = await openDialog((db) => {
      db.accessPoints.acme!.Type = 'Personal'
      db.personalOrganization = 'acme'
    })
    radio('Personal').click()
    await settle()
    await create('ada-home')
    // announced: no field is at fault, and the focus stays on the button
    await vi.waitFor(() =>
      expect(text(dialog().querySelector('[role="alert"]'))).toContain(
        "has a personal organization already, 'acme'. An account has one: switch it to a commercial one first.",
      ),
    )
    expect(text(dialog())).not.toContain('This organization already exists')
    expect(open.value).toBe(true)
  })
})
