import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import type { SetupContext } from 'vue'
import { http, getResponse, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { RouterView } from 'vue-router'
import { routes } from 'vue-router/auto-routes'
import { patchAnnotation, setConfiguration, setKeyValue } from '@42for.net/2splatform.sdk'
import { mockHandlers } from '@/mock/all-handlers'
import { resetDb } from '@/mock/db'
import { contextGuard } from '@/router/guards/context'
import { mountScreen, settle } from '../../helpers'

// A change that an app made for a person must not look like the person's own (424-335): every screen that names who
// changed something says "via mcp" after the name, once. The mock API answers as always, but each stamp of an account
// comes from an app here.

vi.mock('@/components/shell/AppNavbar.vue', async () => {
  const vue = await import('vue')
  return {
    default: {
      name: 'AppNavbar',
      props: ['title'],
      setup:
        (props: { title?: string }, { slots }: SetupContext) =>
        () =>
          vue.h('header', { 'data-navbar': props.title }, slots.right?.()),
    },
  }
})

let throughApp = true
/** Marks each account actor of an answer as an app's, or as the person's own as in the mock. */
const stamped = (text: string) =>
  JSON.stringify(
    JSON.parse(text, (_, value) =>
      throughApp && value?.Kind === 'Account' && value.Name && !value.Via
        ? { ...value, Via: 'mcp', ViaClient: 'client_1' }
        : value,
    ),
  )

const server = setupServer(
  http.get('*/api/v1/*', async ({ request }) => {
    const response = await getResponse(mockHandlers, request)
    const isJson = response?.headers.get('Content-Type')?.includes('json')
    return response && isJson
      ? new HttpResponse(stamped(await response.text()), { status: response.status, headers: response.headers })
      : response
  }),
  ...mockHandlers,
)
const key = 'sbt.northwind'
const mounted: { host: { unmount: () => void } }[] = []
beforeAll(() => server.listen({ onUnhandledRequest: 'bypass' }))
beforeEach(async () => {
  throughApp = true
  resetDb('default')
  await patchAnnotation('acme', 'billing', 'default', key, { Title: 'Changed' })
  await setConfiguration('acme', 'billing', 'default', key, { plan: 'pro' })
})
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  server.resetHandlers()
  document.body.innerHTML = ''
})
afterAll(() => server.close())

const text = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
const page = () => text(document.body)
const names = /Ada Lovelace|Grace Hopper|Alan Turing/g

async function open(path: string) {
  const view = await mountScreen(
    RouterView,
    {},
    { path: `/acme/billing/${path}`, accessMap: { acme: 'Owner', 'acme.billing': 'Owner' }, routes },
  )
  mounted.push(view)
  view.router.beforeEach(contextGuard)
  await vi.waitFor(
    async () => {
      await settle()
      expect(page()).toMatch(names)
      expect(page()).not.toContain('Loading…')
    },
    { timeout: 4000 },
  )
}

const screens: [string, string][] = [
  ['the detail of an annotation', `default/annotations/${key}`],
  ['the history of an annotation', `default/annotations/${key}/history`],
  ['the versions of a configuration', `default/configurations/${key}/versions`],
  ['the schemas', 'default/modeling/schemas'],
  ['the templates', 'default/modeling/templates'],
  ['a key/value', 'default/key-values/db.host'],
  ['the audit of the secrets', 'monitor?tab=audit'],
]

describe('a change that an app made for a person', () => {
  it.each(screens)('is named in %s', async (_, path) => {
    await open(path)

    const people = page().match(names)!.length
    const viaApp = page().match(/(Ada Lovelace|Grace Hopper|Alan Turing) via mcp(?! via)/g)?.length
    expect({ path, viaApp }).toEqual({ path, viaApp: people })
  })

  it.each(screens)('is not named in %s when the person made it', async (_, path) => {
    throughApp = false
    await open(path)
    expect(page()).not.toContain('via')
  })

  it('is named by the conflict of a key/value that the person edits meanwhile', async () => {
    await open('default/key-values/db.host')
    await setKeyValue('acme', 'billing', 'default', 'db.host', { Value: 'theirs' })

    const field = document.body.querySelector('textarea')!
    field.value = 'mine'
    field.dispatchEvent(new Event('input'))
    await settle()
    ;[...document.body.querySelectorAll('button')].find((button) => text(button) === 'Save')!.click()

    await vi.waitFor(() => expect(page()).toContain('Someone else changed this key'))
    expect(page()).toMatch(/It is at version \d+ now \(Ada Lovelace via mcp\)/)
  })
})
