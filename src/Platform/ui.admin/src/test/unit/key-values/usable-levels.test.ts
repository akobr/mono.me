import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import type { Component } from 'vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import type { KeyValueProtection, KeyValueWrite } from '@42for.net/2splatform.sdk'
import KeyValueBulkBar from '@/components/key-values/KeyValueBulkBar.vue'
import KeyValueCreateDialog from '@/components/key-values/KeyValueCreateDialog.vue'
import KeyValueDetail from '@/components/key-values/KeyValueDetail.vue'
import KeyValueImportDialog from '@/components/key-values/KeyValueImportDialog.vue'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, resetDb, saveDb, type MockDb } from '@/mock/db'
import type { MockPlan } from '@/mock/features'
import { policyOf } from '@/mock/key-values'
import { levelMeta } from '@/utils/key-values'
import { mountScreen, settle } from '../../helpers'

// The levels a value of the Values store can have (424-458): one that the deployment doesn't offer can't be picked, and
// one outside the plan of the organization only where the secret has it already, or may have it (an import). The reasons
// are in the lists, and in a text that describes the control: a screen reader gets none from a list.

const server = setupServer(...mockHandlers)
const mounted: { host: { unmount: () => void } }[] = []
/** The writes of a test: the key and the body. */
const writes: { key: string; body: KeyValueWrite }[] = []
server.events.on('request:start', async ({ request }) => {
  const key = /\/key-values\/([^/]+)$/.exec(new URL(request.url).pathname)?.[1]
  if (request.method === 'PUT' && key && key !== 'policy') {
    writes.push({ key, body: (await request.clone().json()) as KeyValueWrite })
  }
})
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  server.resetHandlers()
  writes.length = 0
  document.body.innerHTML = ''
})
afterAll(() => server.close())

const project = 'acme.billing'
const notIncluded = "The plan of the organization doesn't include it."
const notOffered = "This deployment doesn't offer it."
const free = (): MockPlan => ({ IntroducedAt: new Date().toISOString() })

/** billing allows Public, Standard, HSM and HYOK; api.token is an HSM secret, db.password a Standard one. */
function arrange(edit: (db: MockDb) => void) {
  const db = resetDb('default')
  edit(db)
  saveDb(db)
}

async function mountPart(component: Component, props: Record<string, unknown>) {
  const view = await mountScreen(component, props, {
    path: '/acme/billing/default/key-values',
    accessMap: { [project]: 'Owner' },
  })
  mounted.push(view)
  await settle(8)
  return view
}
type View = Awaited<ReturnType<typeof mountPart>>

interface Item {
  label: string
  value?: string
  disabled?: boolean
  description?: string
}

const selectOf = (view: View, label: string) =>
  view.host.findAllComponents({ name: 'Select' }).find((entry) => entry.vm.$attrs['aria-label'] === label)!
/** Each level of a select or a menu with why it can't be picked, or true. */
const choices = (items: Item[]) =>
  Object.fromEntries(items.map((item) => [item.label, item.disabled ? item.description : true]))
const levelsOf = (view: View, label: string) => choices(selectOf(view, label).props('items') as Item[])
const menuOf = (view: View) =>
  choices(view.host.findComponent({ name: 'DropdownMenu' }).props('items') as Item[])
async function pick(view: View, label: string, value: string) {
  selectOf(view, label).vm.$emit('update:modelValue', value)
  await settle(4)
}

const clean = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
/** The text that describes a control to a screen reader, with a space between two paragraphs. */
const describes = (element: Element | null | undefined) =>
  (element?.getAttribute('aria-describedby') ?? '')
    .split(' ')
    .map((id) => (document.getElementById(id)?.innerHTML ?? '').replaceAll('</p>', ' ').replaceAll(/<[^>]*>/g, ''))
    .join(' ')
    .replaceAll(/\s+/g, ' ')
    .trim()
const combobox = (label: string) => document.querySelector(`[role="combobox"][aria-label="${label}"]`)
const text = () => (document.body.textContent ?? '').replaceAll(/\s+/g, ' ')
const button = (label: string) =>
  [...document.querySelectorAll('button')].find((entry) => entry.textContent?.trim() === label)
async function click(element: HTMLElement | undefined) {
  element!.click()
  await settle(8)
}
async function type(element: Element | null, value: string) {
  ;(element as HTMLInputElement).value = value
  element!.dispatchEvent(new Event('input', { bubbles: true }))
  await settle(2)
}

describe('New key', () => {
  async function openDialog() {
    const view = await mountPart(KeyValueCreateDialog, { open: false })
    await view.setProps({ open: true })
    await settle(8)
    return view
  }
  const secretSwitch = () => document.querySelector<HTMLButtonElement>('[role="dialog"] [role="switch"]')!

  it('offers no level outside the plan or the deployment, and says why', async () => {
    arrange((db) => {
      db.plans = { acme: free() }
      db.turnedOffProtections = ['Hyok']
    })
    const view = await openDialog()

    expect(levelsOf(view, 'Protection level')).toEqual({
      Public: true,
      Standard: true,
      HSM: notIncluded,
      HYOK: notOffered,
    })
    expect(describes(combobox('Protection level'))).toBe(
      `${levelMeta.Public.description} HSM: ${notIncluded} HYOK: ${notOffered}`,
    )
  })

  it('picks a secret level that can be used when the default of the project can not', async () => {
    arrange((db) => {
      db.plans = { acme: free() }
      policyOf(db, project).DefaultSecretProtection = 'Hsm'
    })
    const view = await openDialog()
    await click(secretSwitch())

    expect(selectOf(view, 'Protection level').props('modelValue')).toBe('Standard')
  })

  it('never turns a secret into a public value when no secret level can be used', async () => {
    arrange((db) => {
      db.plans = { acme: free() }
      const policy = policyOf(db, project)
      policy.AllowedProtections = ['Public', 'Hsm']
      policy.DefaultSecretProtection = 'Hsm'
    })
    await openDialog()

    expect(secretSwitch().disabled).toBe(true)
    expect(text()).toContain('No secret level of the project can be used now. The levels below say why.')
  })

  it('shows the refusal of the API next to the level when the plan changed meanwhile', async () => {
    arrange(() => {})
    const view = await openDialog()
    await pick(view, 'Protection level', 'Hsm')
    await type(document.querySelector('input[placeholder="db.password"]'), 'new.token')
    await type(document.querySelector('[role="dialog"] textarea'), 'secret')
    const db = loadDb()
    db.plans = { acme: free() }
    saveDb(db)
    await click(button('Create'))

    await vi.waitFor(() => expect(text()).toContain("doesn't include the protection level 'Hsm'"))
    expect(text()).toContain('New key')
  })

  it.each([404, 500])('offers every allowed level when the features answer %i', async (status) => {
    arrange((db) => (db.plans = { acme: free() }))
    server.use(http.get('*/features', () => HttpResponse.json({ Message: 'No.' }, { status })))
    const view = await openDialog()

    expect(levelsOf(view, 'Protection level')).toEqual({ Public: true, Standard: true, HSM: true, HYOK: true })
    expect(describes(combobox('Protection level'))).not.toContain('HSM')
    expect(secretSwitch().disabled).toBe(false)
  })
})

describe('a secret', () => {
  it('keeps a level that left the plan, and stays editable', async () => {
    arrange((db) => (db.plans = { acme: free() }))
    const view = await mountPart(KeyValueDetail, { keyName: 'api.token' })
    await click(button('Set new value'))
    expect(levelsOf(view, 'New protection level')).toEqual({
      Public: true,
      Standard: true,
      HSM: true,
      HYOK: notIncluded,
    })
    expect(describes(combobox('New protection level'))).toBe(`HYOK: ${notIncluded}`)
    await type(document.querySelector('textarea'), 'tok_live_new')
    await click(button('Save'))

    await vi.waitFor(() => expect(text()).toContain('Saved as version 2'))
    expect(writes).toEqual([{ key: 'api.token', body: expect.objectContaining({ Value: 'tok_live_new' }) }])
    expect(writes[0]!.body.Protection).toBeUndefined()
  })

  it('can not move to a level outside the plan', async () => {
    arrange((db) => (db.plans = { acme: free() }))
    const view = await mountPart(KeyValueDetail, { keyName: 'db.password' })

    expect(menuOf(view)).toEqual({ 'Move to HSM': notIncluded })
    expect(describes(button('Change protection'))).toBe(`HSM: ${notIncluded}`)
    await click(button('Set new value'))
    expect(levelsOf(view, 'New protection level')).toMatchObject({ Standard: true, HSM: notIncluded })
    // the text of another level doesn't take the place of the reason
    await pick(view, 'New protection level', 'Public')
    expect(describes(combobox('New protection level'))).toContain('The secret becomes public for every reader.')
    expect(describes(combobox('New protection level'))).toContain(`HSM: ${notIncluded} HYOK: ${notIncluded}`)
  })

  it('of a level that is not offered can not be read, but gets a new value with another level', async () => {
    arrange((db) => (db.turnedOffProtections = ['Hsm']))
    const view = await mountPart(KeyValueDetail, { keyName: 'api.token' })

    expect(text()).toContain("This deployment doesn't offer HSM now")
    expect(text()).toContain("The value is kept, but it can't be read until the level is offered again.")
    expect(button('Reveal')!.disabled).toBe(true)
    expect(button('Change protection')).toBeUndefined()

    await click(button('Set new value'))
    await type(document.querySelector('textarea'), 'tok_live_new')
    expect(levelsOf(view, 'New protection level')).toMatchObject({ HSM: notOffered })
    expect(button('Save')!.disabled).toBe(true)

    await pick(view, 'New protection level', 'Standard')
    expect(button('Save')!.disabled).toBe(false)
    await click(button('Save'))
    await vi.waitFor(() => expect(text()).toContain('Saved as version 2'))
    expect(writes[0]!.body).toMatchObject({ Protection: 'Standard', Value: 'tok_live_new' })
    await vi.waitFor(() => expect(text()).not.toContain("This deployment doesn't offer HSM now"))
  })

  it('says nothing while nothing limits its level', async () => {
    arrange(() => {})
    const view = await mountPart(KeyValueDetail, { keyName: 'api.token' })

    expect(text()).not.toContain("doesn't offer")
    expect(button('Reveal')!.disabled).toBe(false)
    expect(menuOf(view)).toEqual({ 'Move to Standard': true })
    expect(button('Change protection')!.hasAttribute('aria-describedby')).toBe(false)
  })
})

describe('the selected secrets', () => {
  it('can not move to a level outside the plan', async () => {
    arrange((db) => (db.plans = { acme: free() }))
    const allowedLevels: KeyValueProtection[] = ['Public', 'Standard', 'Hsm', 'Hyok']
    const view = await mountPart(KeyValueBulkBar, { keys: ['db.password'], state: 'Active', allowedLevels })

    expect(menuOf(view)).toEqual({ Standard: true, HSM: notIncluded })
    expect(describes(button('Change protection'))).toBe(`HSM: ${notIncluded}`)
  })
})

describe('Import', () => {
  async function review(document_: string) {
    const view = await mountPart(KeyValueImportDialog, { open: false })
    await view.setProps({ open: true })
    await settle(8)
    await type(document.querySelector('[role="dialog"] textarea'), document_)
    await click(button('Next'))
    return view
  }
  const item = (Key: string, Protection: KeyValueProtection, Value: string) => ({ Key, Protection, Value })
  const documentOf = (...items: ReturnType<typeof item>[]) => JSON.stringify({ Format: '2s.key-values.v1', Items: items })
  /** Each level of a select that is disabled or has a reason. */
  const limits = (view: View, label: string) =>
    (selectOf(view, label).props('items') as Item[])
      .filter((entry) => entry.disabled || entry.description)
      .map((entry) => [entry.label, !!entry.disabled, entry.description])
  const markAs = (view: View) =>
    view.host
      .findAllComponents({ name: 'Select' })
      .find((entry) => (entry.props('items') as Item[]).every((level) => level.label !== 'Public'))!
  const mayHaveIt = 'A secret that already has a level outside the plan can still get a new value. Check names the keys that are refused.'
  const refusal = "The plan of the organization 'acme' doesn't include the protection level 'Hsm' (Hsm)."
  const refusedKeys = () => [...document.querySelectorAll('[aria-label="Refused keys"] li')].map(clean)
  const alert = () => clean(document.querySelector('[role="dialog"] [role="alert"]'))

  it('renews a secret whose level left the plan, also from a .env file, which names no level', async () => {
    arrange((db) => (db.plans = { acme: free() }))
    const view = await review('API__TOKEN=tok_live_new')

    const outsidePlan = [
      ['HSM', false, notIncluded],
      ['HYOK', false, notIncluded],
    ]
    expect(limits(view, 'Level of api.token')).toEqual(outsidePlan)
    expect((markAs(view).props('items') as Item[]).map((entry) => !!entry.disabled)).toEqual([false, false, false])
    const reasons = `HSM: ${notIncluded} HYOK: ${notIncluded} ${mayHaveIt}`
    expect(describes(combobox('Level of api.token'))).toBe(reasons)
    expect(describes(markAs(view).find('[role="combobox"]').element)).toBe(reasons)

    await type(document.querySelector('[role="dialog"] input[placeholder="*password*"]'), '*token*')
    markAs(view).vm.$emit('update:modelValue', 'Hsm')
    await settle(4)
    expect(button('Mark')!.disabled).toBe(false)
    await click(button('Mark'))
    expect(selectOf(view, 'Level of api.token').props('modelValue')).toBe('Hsm')

    await click(button('Check'))
    await vi.waitFor(() => expect(text()).toContain('Plan: 1 update'))
    await click(button('Import'))
    await vi.waitFor(() => expect(text()).toContain('Imported'))
    expect(text()).not.toContain('Imported with failures')
    expect(alert()).toBe('')
  })

  it('says only of a level outside the plan that a secret with it can get a new value', async () => {
    arrange((db) => {
      db.plans = { acme: free() }
      db.turnedOffProtections = ['Hsm']
    })
    const view = await review('API__TOKEN=tok_live_new')

    expect(limits(view, 'Level of api.token')).toEqual([
      ['HSM', true, notOffered],
      ['HYOK', false, notIncluded],
    ])
    expect(describes(combobox('Level of api.token'))).toBe(`HSM: ${notOffered} HYOK: ${notIncluded} ${mayHaveIt}`)
  })

  it('names each key that Check refuses, with the reason', async () => {
    arrange((db) => (db.plans = { acme: free() }))
    const view = await review(
      documentOf(item('api.token', 'Hsm', 'tok_live_new'), item('new.token', 'Hsm', 'x'), item('db.password', 'Hsm', 'x')),
    )
    await click(button('Check'))

    await vi.waitFor(() => expect(alert()).toContain('2 item(s)'))
    expect(refusedKeys()).toEqual([`new.token: ${refusal}`, `db.password: ${refusal}`])
    expect(button('Import')!.disabled).toBe(true)

    // the list goes with the next Check
    await pick(view, 'Level of new.token', 'Standard')
    await pick(view, 'Level of db.password', 'Standard')
    await click(button('Check'))
    await vi.waitFor(() => expect(text()).toContain('Plan: 2 update, 1 create'))
    expect(alert()).toBe('')
    expect(refusedKeys()).toEqual([])
  })

  it('names each key that the Import refuses after a Check, and forgets them with a new document', async () => {
    arrange(() => {})
    await review(documentOf(item('new.token', 'Hsm', 'x')))
    await click(button('Check'))
    await vi.waitFor(() => expect(text()).toContain('Plan: 1 create'))
    const db = loadDb()
    db.plans = { acme: free() }
    saveDb(db)
    await click(button('Import'))

    await vi.waitFor(() => expect(refusedKeys()).toEqual([`new.token: ${refusal}`]))
    // a second Check doesn't leave the plan of the first one
    await click(button('Check'))
    await vi.waitFor(() => expect(refusedKeys()).toHaveLength(1))
    expect(text()).not.toContain('Plan: 1 create')
    expect(button('Import')!.disabled).toBe(true)

    await click(button('Back'))
    expect(alert()).toBe('')
    await click(button('Next'))
    expect(alert()).toBe('')
    expect(refusedKeys()).toEqual([])
  })

  it('offers no row a level that the deployment turned off', async () => {
    arrange((db) => (db.turnedOffProtections = ['Hsm']))
    const view = await review(documentOf(item('api.token', 'Hsm', 'tok_live_new')))

    expect(limits(view, 'Level of api.token')).toEqual([['HSM', true, notOffered]])
    expect(describes(combobox('Level of api.token'))).toBe(`HSM: ${notOffered}`)
  })

  it('marks keys with a level that can be used', async () => {
    arrange((db) => {
      db.plans = { acme: free() }
      policyOf(db, project).DefaultSecretProtection = 'Hsm'
    })
    const view = await review('DB__HOST=sql\nDB__PASSWORD=secret')
    expect(markAs(view).props('modelValue')).toBe('Standard')
    await click(button('Mark'))

    expect(selectOf(view, 'Level of db.password').props('modelValue')).toBe('Standard')
  })
})
