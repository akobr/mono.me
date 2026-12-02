import { describe, expect, it, vi } from 'vitest'
import { computed, defineComponent, h, ref, shallowRef } from 'vue'
import type { VueWrapper } from '@vue/test-utils'
import { http, HttpResponse } from 'msw'
import { z } from 'zod'
import { commonSettingsShape, sessionStateShape } from '@/api/app-schemas'
import { BackendError } from '@/api/errors'
import ActNotice from '@/components/apps/ActNotice.vue'
import AppShell from '@/components/apps/AppShell.vue'
import AppShellState from '@/components/apps/shell/AppShellState.vue'
import TenantSettings from '@/components/apps/shell/TenantSettings.vue'
import TenantUpdates from '@/components/apps/shell/TenantUpdates.vue'
import { useAppPage, type ActResult, type AppPage } from '@/composables/useAppPage'
import { defineMockActions, mockTenantsAt } from '@/mock/apps'
import { startMockRun } from '@/mock/stage'
import { useActivityStore } from '@/stores/activity'
import { useAnnouncerStore } from '@/stores/announcer'
import type { AppFeed, AppFeedPhase } from '@/stores/app-feeds'
import type { AppName } from '@/utils/apps'
import { tenantOf } from '../../answers'
import { byText, mountInApp, settle } from '../../helpers'
import { mockConfig, mockHooks, useMockBackends } from '../../mock-backends'

// The shell of an application's page (spec 5.5) and the composable behind it, on the mock backends: what the four
// applications share, and what a page gets to build its own part.

const server = useMockBackends()

const rocketSkates = 'exe.acme.crm.rocket-skates'
const tunnelPainting = 'exe.acme.crm.tunnel-painting'
const lairForce = 'exe.globex.crm.talent-acquisition'

// The schemas of a page: the common shape and what the page itself reads.
const settingsSchema = z.object({
  ...commonSettingsShape,
  tickets: z.looseObject({ prefix: z.string(), categories: z.array(z.string()) }),
  seats: z.number().optional(),
})
const stateSchema = z.looseObject({ ...sessionStateShape, pings: z.array(z.string()).optional() })
const resultSchema = z.object({ ping: z.string() })

type Settings = z.infer<typeof settingsSchema>
type State = z.infer<typeof stateSchema>

// The actions of this test, under names that no application has.
defineMockActions<Settings, State>('crm', {
  'shell-ping': ({ settings, state, body, done, invalid }) =>
    typeof body.word === 'string'
      ? done(
          { ping: `${settings.tickets.prefix}:${body.word}` },
          { ...state, pings: [...(state.pings ?? []), body.word] },
        )
      : invalid('A ping takes a word.'),
  'shell-refusal': ({ refused }) => refused('The quota of pings is reached.'),
  'shell-number': ({ done }) => done({ ping: 7 }),
})

/** A page of an application as its engineer writes it: the composable, the shell around it, its own part inside. */
async function openPage<TSettings = Settings, TState = State>(
  path = '/apps/crm',
  app: AppName = 'crm',
  schemas: Parameters<typeof useAppPage<TSettings, TState>>[1] = {
    settings: settingsSchema,
    state: stateSchema,
  } as never,
) {
  let page!: AppPage<TSettings, TState>

  const Page = defineComponent({
    setup() {
      page = useAppPage<TSettings, TState>(app, schemas)
      return () =>
        h(AppShell<TSettings, TState, Record<string, unknown>>, { page } as never, {
          default: (slot: { tenant: { key: string }; active: boolean; state: TState }) =>
            h(
              'div',
              { 'data-test': 'own', 'data-active': String(slot.active) },
              `the application for ${slot.tenant.key}`,
            ),
          aside: () => h('div', { 'data-test': 'own-aside' }, 'more'),
        })
    },
  })

  const mounted = await mountInApp(Page, { path })
  await vi.waitFor(() => expect(mounted.host.find('[data-test="app-state"]').exists()).toBe(false))
  await settle()
  return { ...mounted, page }
}

const band = (host: VueWrapper) => host.find('[data-test="tenant-band"]')
const switcher = (host: VueWrapper) => host.find('[data-test="tenant-switcher"]')

describe('the shell of an application', () => {
  it('shows the tenants as links, the first one open, with the band of its Company', async () => {
    const { host, page } = await openPage()

    const links = switcher(host).findAll('a')
    expect(switcher(host).attributes('aria-label')).toBe('Tenants')
    expect(links.map((link) => link.attributes('data-tenant'))).toEqual([rocketSkates, tunnelPainting, lairForce])
    expect(links.map((link) => link.attributes('href'))).toEqual([
      `/apps/crm?tenant=${rocketSkates}`,
      `/apps/crm?tenant=${tunnelPainting}`,
      `/apps/crm?tenant=${lairForce}`,
    ])
    expect(links.map((link) => link.attributes('aria-current'))).toEqual(['true', undefined, undefined])
    expect(links[1]!.text()).toContain('Tunnel Painting R&D')
    expect(links[2]!.text()).toContain('Globex · LairForce CRM')
    expect(page.tenantKey.value).toBe(rocketSkates)

    // The band: the tenant's title, the Company, the Department, the Application with its version, the status.
    expect(band(host).find('h2').text()).toBe('BoomDesk for Rocket Skates')
    expect(band(host).text()).toContain('Acme Corp · Rocket Skates')
    expect(band(host).text()).toContain('BoomDesk, version 3.14.0')
    expect(band(host).text()).toContain('Quality products. Questionable outcomes.')
    expect(band(host).find('[data-test="tenant-status"]').text()).toBe('Active')
  })

  it('fills the band with the brand color, and writes on it in black or white', async () => {
    const { host, router } = await openPage()

    expect(band(host).attributes('data-brand')).toBe('#e8412c')
    expect(band(host).attributes('style')).toContain('background-color: #e8412c')
    expect(band(host).attributes('style')).toContain('color: #000000')

    await router.push(`/apps/crm?tenant=${lairForce}`)
    await settle()
    expect(band(host).attributes('data-brand')).toBe('#7a2bd1')
    expect(band(host).attributes('style')).toContain('color: #ffffff')
    // The chip of the status turns the two around.
    expect(band(host).find('[data-test="tenant-status"]').attributes('style')).toContain('background-color: #ffffff')
  })

  it('opens the tenant of ?tenant=, and follows the address', async () => {
    const { host, router, page } = await openPage(`/apps/crm?tenant=${lairForce}`)

    expect(band(host).find('h2').text()).toBe('LairForce CRM for Talent Acquisition')
    expect(switcher(host).find('[aria-current="true"]').attributes('data-tenant')).toBe(lairForce)
    expect(host.find('[data-test="own"]').text()).toBe(`the application for ${lairForce}`)

    await switcher(host).find(`[data-tenant="${tunnelPainting}"]`).trigger('click')
    await settle()

    expect(router.currentRoute.value.query).toEqual({ tenant: tunnelPainting })
    expect(page.tenantKey.value).toBe(tunnelPainting)
    expect(band(host).find('h2').text()).toBe('BoomDesk for Tunnel Painting R&D')
  })

  it('falls back to the first tenant for a key that is none, and says so', async () => {
    const { host, router, page } = await openPage('/apps/crm?tenant=exe.acme.crm.%3Cb%3Enowhere&other=1')

    const notice = host.find('[data-test="unknown-tenant"]')
    expect(notice.text()).toContain('No tenant "exe.acme.crm.<b>nowhere" here. Showing the first one.')
    expect(host.find('b').exists()).toBe(false)
    expect(page.unknownTenant.value).toBe('exe.acme.crm.<b>nowhere')
    expect(page.tenantKey.value).toBe(rocketSkates)
    expect(band(host).find('h2').text()).toBe('BoomDesk for Rocket Skates')

    // Dismiss takes the key out of the address and leaves the rest of it.
    await byText(notice, 'button', 'Dismiss')!.trigger('click')
    await settle()
    expect(router.currentRoute.value.query).toEqual({ other: '1' })
    expect(host.find('[data-test="unknown-tenant"]').exists()).toBe(false)
  })

  it('gives the page its own part, typed by its schemas, and a place beside it', async () => {
    const { host, page } = await openPage()

    expect(host.find('[data-test="own"]').text()).toBe(`the application for ${rocketSkates}`)
    expect(host.find('[data-test="own"]').attributes('data-active')).toBe('true')
    expect(host.find('[data-test="own-aside"]').exists()).toBe(true)

    expect(page.active.value).toBe(true)
    expect(page.settings.value!.tickets.prefix).toBe('BOOM')
    expect(page.settings.value!.branding.primaryColor).toBe('#E8412C')
    expect(page.state.value).toEqual({ startedAt: null, tickets: [] })
    expect(page.tenant.value!.title).toBe('BoomDesk for Rocket Skates')
    expect(page.mismatch.value).toBeUndefined()
    expect(page.card.title).toBe('BoomDesk and LairForce CRM')
  })

  it('says when the application last read the platform, outside every live region, with Pause updates', async () => {
    const { host } = await openPage()
    const updates = host.find('[data-test="tenant-updates"]')

    expect(updates.find('[data-test="read-ago"]').text()).toMatch(/^Read (just now|\d+ s ago)$/)
    expect(updates.text()).toContain('Reads the platform every 30 seconds')
    expect(updates.text()).toContain('renewal-due')
    // It ticks: a screen reader must not hear it.
    expect(updates.element.closest('[aria-live], [role="status"], [role="log"], [role="alert"]')).toBeNull()

    const activity = useActivityStore()
    await byText(updates, 'button', 'Pause updates')!.trigger('click')
    await settle()
    expect(activity.userPaused).toBe(true)
    expect(updates.find('[data-test="read-ago"]').text()).toContain('Paused')

    await byText(updates, 'button', 'Resume updates')!.trigger('click')
    await settle()
    expect(activity.paused).toBe(false)
  })

  it("lists what the platform says by path, the application's own settings first, a long list collapsed", async () => {
    const { host } = await openPage()
    const panel = host.find('[data-test="tenant-settings"]')

    expect(panel.find('h3').text()).toBe('What the platform says')
    expect(panel.text()).toContain("The settings BoomDesk made of this tenant's configuration.")

    const paths = () => panel.findAll('[data-path]').map((row) => row.attributes('data-path'))
    expect(paths().slice(0, 5)).toEqual([
      'status',
      'seats',
      'tickets.prefix',
      'tickets.numberFormat',
      'tickets.categories',
    ])
    expect(paths()).toHaveLength(10)
    expect(panel.find('[data-path="tickets.prefix"] [data-test="value"]').text()).toBe('BOOM')
    expect(panel.find('[data-path="tickets.prefix"] [data-test="path"]').text()).toBe('tickets.prefix')
    expect(panel.find('[data-path="tickets.categories"] [data-test="value"]').text()).toBe(
      'failed-to-stop, ignition-stuck, reached-orbit',
    )

    const toggle = panel.find('[data-test="settings-toggle"]')
    expect(toggle.text()).toBe('Show all 21 values')
    expect(toggle.attributes('aria-expanded')).toBe('false')

    await toggle.trigger('click')
    expect(paths()).toHaveLength(21)
    // The settings that every application has come last.
    expect(paths().slice(-4)).toEqual(['branding.tagline', 'support.tier', 'support.responseMinutes', 'features'])
    expect(panel.find('[data-test="settings-toggle"]').text()).toBe('Show fewer values')
    expect(panel.find('[data-test="settings-toggle"]').attributes('aria-expanded')).toBe('true')
  })

  it('reads the configuration only on demand, and shows it as text', async () => {
    const asked: string[] = []
    server.events.on('request:start', ({ request }) => void asked.push(new URL(request.url).pathname))
    const { host } = await openPage()
    const panel = host.find('[data-test="tenant-configuration"]')

    expect(panel.find('h3').text()).toBe('The configuration as read')
    expect(asked.filter((path) => path.endsWith('/configuration'))).toEqual([])
    expect(panel.find('[data-test="configuration-document"]').exists()).toBe(false)

    await panel.find('[data-test="configuration-toggle"]').trigger('click')
    await vi.waitFor(() => expect(panel.find('[data-test="configuration-document"]').exists()).toBe(true))

    expect(asked.filter((path) => path.endsWith('/configuration'))).toEqual([
      `/mock/crm/api/tenants/${rocketSkates}/configuration`,
    ])
    const document = panel.find('[data-test="configuration-document"]')
    expect(JSON.parse(document.text())).toMatchObject({ crm: { tickets: { prefix: 'BOOM' } } })
    // Pretty printed, in a region the keyboard reaches.
    expect(document.element.textContent).toContain('\n  "application": {')
    expect(document.attributes('tabindex')).toBe('0')
    expect(document.attributes('aria-label')).toBe('The resolved configuration, as JSON')
    expect(panel.text()).toContain('Version1')
    expect(panel.text()).toContain('ETagW/"0593f9ff7a8cb9f74e8e125e73f523fa"')
    expect(panel.text()).toMatch(/Read(just now|\d+ s ago)/)

    await panel.find('[data-test="configuration-toggle"]').trigger('click')
    expect(panel.find('[data-test="configuration-document"]').exists()).toBe(false)
    server.events.removeAllListeners()
  })

  it('says why the configuration did not come, and tries again', async () => {
    const { host } = await openPage()
    server.use(
      http.get(`${mockConfig.apps.crm}/api/tenants/:key/configuration`, () =>
        HttpResponse.json(
          { type: 'about:blank', status: 503, code: 'PlatformUnavailable', detail: 'The platform did not answer.' },
          { status: 503 },
        ),
      ),
    )
    const panel = host.find('[data-test="tenant-configuration"]')

    await panel.find('[data-test="configuration-toggle"]').trigger('click')
    await vi.waitFor(() => expect(panel.find('[role="alert"]').exists()).toBe(true))
    expect(panel.find('[role="alert"]').text()).toContain('The document did not come')
    expect(panel.find('[role="alert"]').text()).toContain('The platform did not answer.')

    server.resetHandlers()
    await byText(panel, 'button', 'Retry')!.trigger('click')
    await vi.waitFor(() => expect(panel.find('[data-test="configuration-document"]').exists()).toBe(true))
  })

  it('links to the tenant in the admin UI, in the view of the stage', async () => {
    const { host } = await openPage()
    const panel = host.find('[data-test="tenant-admin-links"]')
    const links = panel.findAll('a')

    expect(links.map((link) => [link.text(), link.attributes('href'), link.attributes('target')])).toEqual([
      [
        'Its annotation (opens in a new tab)',
        `http://admin.test/fourth-wall/toons-and-tyrants/stage/annotations/${rocketSkates}`,
        '_blank',
      ],
      [
        'Its configuration, with the composition (opens in a new tab)',
        `http://admin.test/fourth-wall/toons-and-tyrants/stage/configurations/${rocketSkates}/effective?show=composition`,
        '_blank',
      ],
    ])
    // The sentence of the wizard and the player: one wording for the three places that lead to the admin UI.
    expect(panel.text()).toContain(
      'The admin UI asks for one more click to sign in. Only members of the exhibition get in.',
    )
  })

  it('describes the Solution as the platform does, with its bold parts as elements', async () => {
    const { host } = await openPage()
    const about = host.find('[data-test="solution-about"]')

    expect(about.text()).toContain('CRM (rst.crm)')
    expect(about.find('strong').text()).toBe('Customer Relationship Management.')
    expect(about.text()).not.toContain('**')
    expect(about.text()).toContain('productOwner')
    expect(about.text()).toContain('Dale Closer')
  })

  it('shows the status of a tenant that is not Active in place of its actions', async () => {
    // Another visitor disabled the AppUsage ten seconds ago (the scenario contract-over).
    startMockRun('contract-over', 'other', Date.now() - 10_000)
    const { host, page } = await openPage()

    expect(band(host).find('[data-test="tenant-status"]').text()).toBe('Disabled')
    const notice = host.find('[data-test="tenant-inactive"]')
    expect(notice.text()).toContain('This tenant is disabled')
    expect(notice.text()).toContain(
      'This AppUsage is disabled on the platform, so BoomDesk takes no work for this Department. It still reads its configuration.',
    )
    // The page still draws what there is to see, and knows to leave its actions out.
    expect(page.active.value).toBe(false)
    expect(host.find('[data-test="own"]').attributes('data-active')).toBe('false')
    // The switcher says it without color.
    expect(switcher(host).find(`[data-tenant="${rocketSkates}"]`).text()).toContain('(Disabled)')
    expect(host.find('[data-test="tenant-settings"] [data-path="status"] [data-test="value"]').text()).toBe('Disabled')
  })

  it("says that the values are old when the platform did not answer the application's last read", async () => {
    server.use(
      http.get(`${mockConfig.apps.crm}/api/tenants`, () => {
        const answer = mockTenantsAt('crm', undefined, Date.now())
        answer.tenants[0]!.read = {
          ...answer.tenants[0]!.read,
          stale: true,
          error: { code: 'PlatformUnavailable', message: 'The platform did not answer. The application keeps asking.' },
        }
        return HttpResponse.json(answer)
      }),
    )
    const { host } = await openPage()

    const stale = host.find('[data-test="stale"]')
    expect(stale.text()).toContain('The platform did not answer the last read')
    expect(stale.text()).toContain('These are the values of the last read that worked.')
    expect(host.find('[data-test="own"]').exists()).toBe(true)
  })

  it('says that a tenant was never read, in place of the application', async () => {
    server.use(
      http.get(`${mockConfig.apps.crm}/api/tenants`, () => {
        const answer = mockTenantsAt('crm', undefined, Date.now())
        const unread = answer.tenants[0]! as { settings?: unknown; read: object }
        delete unread.settings
        unread.read = {
          version: null,
          etag: null,
          readAt: null,
          stale: false,
          error: { code: 'PlatformUnavailable', message: 'The platform did not answer. The application keeps asking.' },
        }
        return HttpResponse.json(answer)
      }),
    )
    const { host, page } = await openPage()

    expect(host.find('[data-test="unread"]').text()).toContain(
      'BoomDesk and LairForce CRM has not read this tenant yet',
    )
    expect(host.find('[data-test="unread"]').text()).toContain('The platform did not answer.')
    expect(host.find('[data-test="own"]').exists()).toBe(false)
    expect(host.find('[data-test="read-ago"]').text()).toBe('Not read yet')
    expect(host.find('[data-test="tenant-settings"]').text()).toContain('No settings yet.')
    expect(host.find('[data-test="tenant-configuration"]').exists()).toBe(false)
    expect(band(host).attributes('data-brand')).toBe('neutral')
    expect(page.settings.value).toBeUndefined()
    expect(page.state.value).toEqual({ startedAt: null, tickets: [] })
  })

  it('says that the page and the application disagree, and where, in place of the application', async () => {
    const strict = z.object({ ...commonSettingsShape, tickets: z.object({ prefix: z.number() }) })
    const { host, page } = await openPage('/apps/crm', 'crm', { settings: strict, state: stateSchema })

    expect(page.mismatch.value).toMatch(/^settings: tickets\.prefix: /)
    expect(page.tenant.value).toBeUndefined()
    expect(host.find('[data-test="mismatch"]').text()).toContain('This page and its application disagree')
    expect(host.find('[data-test="own"]').exists()).toBe(false)
    // What the shell itself draws does not depend on the page's schemas.
    expect(band(host).find('h2').text()).toBe('BoomDesk for Rocket Skates')
    expect(host.find('[data-test="tenant-settings"] [data-path="tickets.prefix"]').exists()).toBe(true)
  })

  it('keeps the last answer when a poll fails, and says how old it is', async () => {
    const { host, page } = await openPage()
    server.use(http.get(`${mockConfig.apps.crm}/api/tenants`, () => HttpResponse.error()))

    await page.feed.refresh()
    await settle()

    const outdated = host.find('[data-test="outdated"]')
    expect(outdated.text()).toContain('The last update failed')
    expect(outdated.text()).toContain('BoomDesk and LairForce CRM cannot be reached.')
    expect(outdated.text()).toMatch(/These are the values of the answer from (just now|\d+ s ago)\./)
    expect(band(host).find('h2').text()).toBe('BoomDesk for Rocket Skates')
  })

  it('says that the session started anew when the application lost it', async () => {
    const { host, page } = await openPage()
    expect((await page.act('shell-ping', { word: 'one' })).kind).toBe('done')
    await settle()
    expect(host.find('[data-test="session-restarted"]').exists()).toBe(false)

    // Twenty quiet minutes, or a restart of the application.
    mockHooks().forgetAppSessions()
    await page.feed.refresh()
    await settle()

    const notice = host.find('[data-test="session-restarted"]')
    expect(notice.text()).toContain('Your session started anew')
    expect(notice.text()).toContain('BoomDesk forgets a visitor after twenty quiet minutes, and when it restarts.')
    expect(page.state.value!.startedAt).toBeNull()

    await byText(notice, 'button', 'Dismiss')!.trigger('click')
    expect(host.find('[data-test="session-restarted"]').exists()).toBe(false)
  })

  it("gives the choices that an application publishes, by the page's schema", async () => {
    const choices = z.object({ messages: z.array(z.object({ id: z.string(), text: z.string(), rude: z.boolean() })) })
    const { page } = await openPage('/apps/social', 'social', { choices } as never)
    await vi.waitFor(() => expect(page.feed.info.value).toBeDefined())

    const typed = page.choices.value as z.infer<typeof choices>
    expect(typed.messages.map((message) => message.id)).toEqual([
      'cookies',
      'hammock',
      'cupholders',
      'submarine',
      'monologue',
    ])
    expect(typed.messages.find((message) => message.rude)!.id).toBe('submarine')

    const none = await openPage('/apps/cad', 'cad', {} as never)
    await vi.waitFor(() => expect(none.page.feed.info.value).toBeDefined())
    expect(none.page.choices.value).toBeUndefined()
  })
})

describe('an action of a page', () => {
  it('answers a done action with its typed result, and the page has the new state at once', async () => {
    const { page } = await openPage()

    const first = await page.act('shell-ping', { word: 'one' }, resultSchema)

    expect(first).toMatchObject({ kind: 'done', result: { ping: 'BOOM:one' }, state: { pings: ['one'] } })
    expect(page.state.value!.pings).toEqual(['one'])
    expect(page.state.value!.startedAt).not.toBeNull()
    expect(page.acting.value).toBeUndefined()

    await page.act('shell-ping', { word: 'two' }, resultSchema)
    expect(page.state.value!.pings).toEqual(['one', 'two'])
  })

  it('says which action is on its way', async () => {
    const { page } = await openPage()

    const acting = page.act('shell-ping', { word: 'one' })
    expect(page.acting.value).toBe('shell-ping')
    await acting
    expect(page.acting.value).toBeUndefined()
  })

  it('acts in the tenant that is shown', async () => {
    const { page } = await openPage(`/apps/crm?tenant=${lairForce}`)

    expect(await page.act('shell-ping', { word: 'x' }, resultSchema)).toMatchObject({
      kind: 'done',
      result: { ping: 'HIRE:x' },
    })
    expect(page.feed.tenant(rocketSkates)!.state.startedAt).toBeNull()
  })

  it("answers a refusal as no error, with the application's reason", async () => {
    const { page } = await openPage()

    expect(await page.act('shell-refusal')).toEqual({ kind: 'refused', message: 'The quota of pings is reached.' })
  })

  it("answers a wrong input with the application's sentence", async () => {
    const { page } = await openPage()

    expect(await page.act('shell-ping', { word: 7 })).toEqual({ kind: 'invalid', message: 'A ping takes a word.' })
  })

  it('answers an inactive tenant with its status, and asks for the tenants at once', async () => {
    const { host, page } = await openPage()
    // The AppUsage was disabled since the page's last poll.
    startMockRun('contract-over', 'other', Date.now() - 10_000)

    const result = await page.act('shell-ping', { word: 'x' })

    expect(result).toEqual({
      kind: 'inactive',
      message: 'This tenant is disabled, so the application takes no work for it.',
      tenantStatus: 'Disabled',
    })
    await vi.waitFor(() => expect(host.find('[data-test="tenant-inactive"]').exists()).toBe(true))
    expect(page.active.value).toBe(false)
  })

  it('answers a limit with the time to wait', async () => {
    const { page } = await openPage()
    server.use(
      http.post(`${mockConfig.apps.crm}/api/tenants/:key/:action`, () =>
        HttpResponse.json(
          {
            type: 'about:blank',
            status: 429,
            code: 'RateLimited',
            detail: 'That is a lot of requests.',
            retryAfterSeconds: 42,
          },
          { status: 429 },
        ),
      ),
    )

    expect(await page.act('shell-ping', { word: 'x' })).toEqual({
      kind: 'rateLimited',
      message: 'That is a lot of requests.',
      retryAfterSeconds: 42,
    })
  })

  it('answers every other failure as failed, and never throws', async () => {
    const { page } = await openPage()

    const unknown = await page.act('nothing')
    expect(unknown).toMatchObject({ kind: 'failed', message: 'Nothing lives at this address.', error: { status: 404 } })

    server.use(http.post(`${mockConfig.apps.crm}/api/tenants/:key/:action`, () => HttpResponse.error()))
    const unreachable = await page.act('shell-ping', { word: 'x' })
    expect(unreachable).toMatchObject({
      kind: 'failed',
      message: 'BoomDesk and LairForce CRM cannot be reached.',
      error: { code: 'Unreachable' },
    })
    server.resetHandlers()

    // A result of another shape than the page's schema is a failure too: nothing of it is shown.
    const odd = await page.act('shell-number', undefined, resultSchema)
    expect(odd).toMatchObject({ kind: 'failed', error: { code: 'InvalidAnswer' } })
    expect((odd as { message: string }).message).toMatch(/does not understand \(result: ping: /)
  })
})

// The answer of an action shows beside its control, in a block that comes into the page with its text. Such a
// block is no reliable live region, so the page says the answer in the region of the layout, which is always there.
describe('what a page says of an action', () => {
  const spoken = () => useAnnouncerStore().messages.map((message) => message.text)

  it('says an action that was not done as its notice shows it: the title, then the message', async () => {
    const { page } = await openPage()

    page.announce(await page.act('shell-refusal'))
    page.announce(await page.act('shell-ping', { word: 7 }))

    expect(spoken()).toEqual([
      'The configuration says no. The quota of pings is reached.',
      'Not an input this application takes. A ping takes a word.',
    ])
  })

  it('says a done action in the sentence of the page, and nothing without one', async () => {
    const { page } = await openPage()
    const done = await page.act('shell-ping', { word: 'one' }, resultSchema)

    // A page with a region of its own for its results gives no sentence.
    page.announce(done)
    expect(spoken()).toEqual([])

    page.announce(done, (result) => `Pinged ${result.ping}.`)
    expect(spoken()).toEqual(['Pinged BOOM:one.'])
  })

  it('says the same answer again when it comes again', async () => {
    const { page } = await openPage()

    page.announce(await page.act('shell-refusal'))
    page.announce(await page.act('shell-refusal'))

    expect(spoken()).toEqual([
      'The configuration says no. The quota of pings is reached.',
      'The configuration says no. The quota of pings is reached.',
    ])
  })
})

describe('the notice of an action', () => {
  const cases: [ActResult<unknown, unknown>, string, string][] = [
    [{ kind: 'refused', message: 'The quota is reached.' }, 'The configuration says no', 'refused'],
    [{ kind: 'inactive', message: 'This tenant is disabled.' }, 'This tenant takes no work', 'inactive'],
    [{ kind: 'invalid', message: 'A ping takes a word.' }, 'Not an input this application takes', 'invalid'],
    [{ kind: 'rateLimited', message: 'Slow down.', retryAfterSeconds: 5 }, 'Too many requests', 'rateLimited'],
    [
      {
        kind: 'failed',
        message: 'It cannot be reached.',
        error: new BackendError('crm', 0, 'Unreachable', 'It cannot be reached.'),
      },
      'That did not work',
      'failed',
    ],
  ]

  it.each(cases)('says what $kind came to', async (result, title, kind) => {
    const { host } = await mountInApp(ActNotice, { props: { result } })

    const notice = host.find('[data-test="act-notice"]')
    expect(notice.attributes('data-kind')).toBe(kind)
    expect(notice.text()).toContain(title)
    expect(notice.text()).toContain(result.kind === 'done' ? '' : result.message)
    // It comes into the page together with its text, so it is no live region: the page says the answer itself.
    expect(notice.attributes('role')).toBeUndefined()
    expect(notice.element.closest('[aria-live], [role="status"], [role="log"], [role="alert"]')).toBeNull()
  })

  it('shows nothing for a done action, and nothing before the first one', async () => {
    const done = await mountInApp(ActNotice, { props: { result: { kind: 'done', result: {}, state: {} } } })
    expect(done.host.find('[data-test="act-notice"]').exists()).toBe(false)

    const none = await mountInApp(ActNotice, { props: { result: undefined } })
    expect(none.host.find('[data-test="act-notice"]').exists()).toBe(false)
  })
})

describe('the time since the last read', () => {
  // A feed whose clock is the test's: the application's time, moved by hand.
  function feedAt(clock: { now: number }) {
    return {
      app: 'crm',
      serverNow: () => clock.now,
      info: shallowRef(undefined),
      live: computed(() => false),
    } as unknown as AppFeed
  }

  const readAt = Date.parse('2026-12-01T10:00:00Z')
  const tenant = tenantOf('crm', rocketSkates, (read) => {
    read.read.readAt = new Date(readAt).toISOString()
  })
  // As a browser shows it: the white space between its parts is one space.
  const readAgo = (host: VueWrapper) => host.find('[data-test="read-ago"]').text().replaceAll(/\s+/g, ' ')

  it('counts on every second, and stands while the updates are paused', async () => {
    vi.useFakeTimers()
    try {
      const clock = { now: readAt + 5000 }
      const { host } = await mountInApp(TenantUpdates, { props: { feed: feedAt(clock), tenant } })
      expect(readAgo(host)).toBe('Read 5 s ago')

      clock.now += 2000
      await vi.advanceTimersByTimeAsync(2000)
      expect(readAgo(host)).toBe('Read 7 s ago')

      // Pause updates stops what moves by itself on the page: this line too.
      const activity = useActivityStore()
      activity.pause()
      clock.now += 6000
      await vi.advanceTimersByTimeAsync(6000)
      expect(readAgo(host)).toBe('Read 7 s ago · Paused')

      // It goes on from the application's time, not from where it stood.
      activity.resume()
      await vi.advanceTimersByTimeAsync(0)
      expect(readAgo(host)).toBe('Read 13 s ago')
    } finally {
      vi.useRealTimers()
    }
  })
})

describe('the marks of what the platform says', () => {
  const tenant = tenantOf('crm', rocketSkates, (changed) => {
    changed.settings.tickets.prefix = 'KABOOM'
    changed.settings.features = [...changed.settings.features, 'kaboom']
  })
  const marks = {
    'tickets.prefix': { path: 'tickets.prefix', old: 'BOOM', new: 'KABOOM', until: 1 },
    // Far down the list: it shows although the list is collapsed.
    features: { path: 'features', old: ['accounts'], new: tenant.settings!.features, until: 1 },
  }

  it('mark a changed value with a word, an icon and the old value', async () => {
    const { host } = await mountInApp(TenantSettings, { props: { app: 'crm', tenant, marks } })

    const row = host.find('[data-path="tickets.prefix"]')
    expect(row.attributes('data-marked')).toBe('true')
    expect(row.find('[data-test="value"]').text()).toBe('KABOOM')
    expect(row.find('[data-test="mark"]').text()).toBe('changed, was BOOM')
    expect(row.find('[data-test="mark"] [aria-hidden="true"]').exists()).toBe(true)

    expect(host.find('[data-path="tickets.numberFormat"]').attributes('data-marked')).toBeUndefined()
    expect(host.find('[data-path="tickets.numberFormat"] [data-test="mark"]').exists()).toBe(false)
  })

  it('show a marked value wherever it is in a collapsed list', async () => {
    const { host } = await mountInApp(TenantSettings, { props: { app: 'crm', tenant, marks } })

    const paths = host.findAll('[data-path]').map((row) => row.attributes('data-path'))
    expect(paths).toHaveLength(11)
    expect(paths.at(-1)).toBe('features')
    expect(host.find('[data-path="features"] [data-test="mark"]').text()).toBe('changed, was accounts')
    // A long list shows its start while the panel is collapsed.
    expect(host.find('[data-path="features"]').text()).toMatch(/and \d+ more/)
  })

  it('show a short list whole, without a button', async () => {
    const short = tenantOf('crm', rocketSkates, (changed) => {
      changed.settings = { ...changed.settings, tickets: { prefix: 'BOOM' }, customers: undefined, features: [] }
      delete changed.settings.customers
    })
    const { host } = await mountInApp(TenantSettings, { props: { app: 'crm', tenant: short, marks: {} } })

    expect(host.find('[data-test="settings-toggle"]').exists()).toBe(false)
    expect(host.find('[data-path="features"] [data-test="value"]').text()).toBe('none')
  })
})

describe('an application that has nothing to show yet', () => {
  /** A feed in a phase, as far as the state needs one. */
  function feedIn(phase: AppFeedPhase, failure?: BackendError) {
    const retry = vi.fn()
    const feed = {
      app: 'crm',
      phase: computed(() => phase),
      failure: shallowRef(failure),
      slow: ref(phase === 'waking'),
      retry,
    } as unknown as AppFeed
    return { feed, retry }
  }

  const open = (feed: AppFeed) => mountInApp(AppShellState, { props: { feed, name: 'LooneyCAD' } })

  it('says that it is asking', async () => {
    const { host } = await open(feedIn('loading').feed)

    expect(host.find('[data-test="app-state"]').attributes('data-phase')).toBe('loading')
    expect(host.find('[role="status"]').text()).toBe('Asking LooneyCAD…')
  })

  it('says that the application is waking up', async () => {
    const { host } = await open(feedIn('waking').feed)

    expect(host.find('h2').text()).toBe('LooneyCAD is waking up')
    expect(host.text()).toContain('It was asleep, as nobody had asked for it in a while. Give it half a minute.')
    expect(host.find('[role="status"]').exists()).toBe(true)
  })

  it('says that it cannot be reached, with Retry', async () => {
    const { feed, retry } = feedIn('unreachable')
    const { host } = await open(feed)

    expect(host.find('h2').text()).toBe('LooneyCAD cannot be reached')
    expect(host.text()).toContain('It did not answer within a minute. It may be down, or still getting up.')
    await byText(host, 'button', 'Retry')!.trigger('click')
    expect(retry).toHaveBeenCalledOnce()
  })

  it('says why an awake application has no tenants to show, with Try now', async () => {
    const failure = new BackendError(
      'cad',
      503,
      'PlatformUnavailable',
      'The platform did not answer. The application keeps asking.',
    )
    const { feed, retry } = feedIn('failed', failure)
    const { host } = await open(feed)

    expect(host.find('h2').text()).toBe('LooneyCAD has nothing to show yet')
    expect(host.text()).toContain('The platform did not answer. The application keeps asking.')
    await byText(host, 'button', 'Try now')!.trigger('click')
    expect(retry).toHaveBeenCalledOnce()
  })

  it('says that the stage has no tenant of the Solution', async () => {
    const { host } = await open(feedIn('ready').feed)

    expect(host.find('h2').text()).toBe('LooneyCAD has no tenants')
    expect(host.text()).toContain('The stage holds no AppUsage of this Solution right now.')
  })

  it('says that the updates are paused, with Resume, when the visitor paused before the first answer', async () => {
    const activity = useActivityStore()
    activity.pause()
    const { host } = await open(feedIn('loading').feed)

    expect(host.find('h2').text()).toBe('Updates are paused')
    await byText(host, 'button', 'Resume')!.trigger('click')
    expect(activity.paused).toBe(false)
  })
})
