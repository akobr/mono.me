import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import type { SetupContext } from 'vue'
import { RouterView } from 'vue-router'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { routes } from 'vue-router/auto-routes'
import type { MachineAccessCreate, MachineCredentialKind, MachineScope } from '@42for.net/2splatform.sdk'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, saveDb, type MockDb } from '@/mock/db'
import { policyOf } from '@/mock/key-values'
import { mountScreen, settle } from '../../helpers'

// A machine with a Secrets scope that the project gives no secrets to (424-480): the detail and New machine say so,
// with the reason of its own credential kind, and stay quiet when they can't know.

// the navbar needs the dashboard shell; the stand-in shows what the page puts on its right
vi.mock('@/components/shell/AppNavbar.vue', async () => {
  const vue = await import('vue')
  return {
    default: {
      name: 'AppNavbar',
      setup:
        (_: object, { slots }: SetupContext) =>
        () =>
          vue.h('header', {}, slots.right?.()),
    },
  }
})

const server = setupServer(...mockHandlers)
const mounted: { host: { unmount: () => void } }[] = []
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  server.resetHandlers()
  document.body.innerHTML = ''
})
afterAll(() => server.close())

const key = 'acme.billing'

function change(edit: (db: MockDb) => void) {
  const db = loadDb()
  edit(db)
  saveDb(db)
}

function arrange(kind: MachineCredentialKind, scopes: MachineScope[], ticked: ('Certificate' | 'Federated')[]) {
  change((db) => {
    db.machines![key]!.push({ Id: 'mach-app', CredentialKind: kind, Scopes: scopes })
    policyOf(db, key).SecretDeliveryKinds = ticked
  })
}

async function mountPage(path: string, role = 'Owner') {
  const view = await mountScreen(
    RouterView,
    {},
    { path, scope: { org: 'acme', project: 'billing', view: 'default' }, accessMap: { [key]: role }, routes },
  )
  mounted.push(view)
  await settle(10)
  return view
}

const hint = () =>
  document.querySelector('[data-testid="secret-delivery-hint"]')?.textContent?.replaceAll(/\s+/g, ' ').trim()
const button = (label: string) =>
  [...document.querySelectorAll('button')].find((entry) => entry.textContent?.trim() === label)
const checkbox = (label: string) =>
  document.getElementById(
    [...document.querySelectorAll('label')].find((entry) => entry.textContent?.trim() === label)!.htmlFor,
  )!

describe('the hint on the machine detail', () => {
  it.each<[MachineCredentialKind, ('Certificate' | 'Federated')[], string]>([
    [
      'ApiKey',
      ['Federated'],
      'the project gives its secrets only to federated machines, and this is a machine with an API key.',
    ],
    [
      'Federated',
      ['Certificate'],
      'the project gives its secrets only to machines with a certificate, and this is a federated machine.',
    ],
    [
      'ClientCredentials',
      ['Certificate', 'Federated'],
      'the project gives its secrets only to machines with a certificate and federated machines, and this is a machine with client credentials.',
    ],
  ])('explains why a machine of the kind %s gets none with %j', async (kind, ticked, reason) => {
    arrange(kind, ['ConfigurationRead', 'SecretsRead'], ticked)
    await mountPage('/acme/billing/machines/mach-app')

    expect(hint()).toContain('This machine gets no secrets')
    expect(hint()).toContain(reason)
    expect(hint()).toContain('An Administrator can change that in Settings, under "Only these machines get secrets".')
    expect(document.querySelector('a[href="/acme/billing/settings#secrets"]')?.textContent).toContain(
      'Open the setting',
    )
  })

  it.each<[string, MachineCredentialKind, MachineScope[], ('Certificate' | 'Federated')[]]>([
    ['its kind gets them', 'Federated', ['SecretsRead'], ['Federated']],
    ['it has no Secrets scope', 'ApiKey', ['ConfigurationRead'], ['Federated']],
    ['every machine gets them', 'ApiKey', ['SecretsRead'], []],
  ])('is not there when %s', async (_, kind, scopes, ticked) => {
    arrange(kind, scopes, ticked)
    await mountPage('/acme/billing/machines/mach-app')

    expect(document.body.textContent).toContain('Runtime scopes')
    expect(hint()).toBeUndefined()
  })

  it('has no link for someone who can not change the setting', async () => {
    arrange('ApiKey', ['SecretsRead'], ['Federated'])
    await mountPage('/acme/billing/machines/mach-app', 'Contributor')

    expect(hint()).toContain('This machine gets no secrets')
    expect(document.querySelector('a[href="/acme/billing/settings#secrets"]')).toBeNull()
  })

  it('says nothing when the policy can not be read', async () => {
    arrange('ApiKey', ['SecretsRead'], ['Federated'])
    server.use(http.get('*/key-values/policy', () => HttpResponse.json({ Message: 'No.' }, { status: 403 })))
    await mountPage('/acme/billing/machines/mach-app')

    expect(document.body.textContent).toContain('Runtime scopes')
    expect(hint()).toBeUndefined()
  })
})

describe('New machine', () => {
  async function openDialog(role = 'Owner') {
    await mountPage('/acme/billing/machines', role)
    button('New machine')!.click()
    await settle(8)
  }

  it('shows the hint once a Secrets scope is picked for a kind that gets none', async () => {
    await openDialog()
    // billing gives its secrets to federated machines, and API keys are its default
    expect(hint()).toBeUndefined()
    // a screen reader announces only what appears in a region that is there already
    const region = document.querySelector('[role="dialog"] [role="status"]')
    expect(region?.textContent).toBe('')

    checkbox('Secrets.Read').click()
    await settle(4)
    expect(hint()).toContain('this is a machine with an API key.')
    expect(region?.textContent).toContain('This machine gets no secrets')
    // the link would drop what is typed
    expect(document.querySelector('a[href="/acme/billing/settings#secrets"]')).toBeNull()

    checkbox('Secrets.Read').click()
    await settle(4)
    expect(hint()).toBeUndefined()
  })

  it.each([
    ['Owner', 'Enable a kind in Settings, under Machine authentication.'],
    ['Contributor', 'Ask an Administrator of the project to enable one.'],
  ])('creates nothing for a project without an enabled kind, and tells a %s what helps', async (role, advice) => {
    const bodies: MachineAccessCreate[] = []
    server.use(
      http.post('*/access/machines', async ({ request }) => {
        bodies.push((await request.json()) as MachineAccessCreate)
        return HttpResponse.json({ Id: 'm1' }, { status: 201 })
      }),
    )
    change((db) => (db.turnedOffCredentialKinds = ['ApiKey', 'Federated']))
    await openDialog(role)

    const text = document.querySelector('[role="dialog"]')?.textContent
    expect(text).toContain('No credential kind is enabled')
    expect(text).toContain(advice)
    expect(button('Create')!.disabled).toBe(true)
    button('Create')!.click()
    await settle(4)
    expect(bodies).toEqual([])
  })
})
