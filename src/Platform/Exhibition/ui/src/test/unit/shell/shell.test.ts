import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { defineComponent, h } from 'vue'
import type { RouteRecordRaw } from 'vue-router'
import type { VueWrapper } from '@vue/test-utils'
import { setupServer } from 'msw/node'
import App from '@/App.vue'
import { setAppConfig } from '@/boot/app-config'
import AppHeader from '@/components/shell/AppHeader.vue'
import GlobalBanner from '@/components/shell/GlobalBanner.vue'
import DefaultLayout from '@/layouts/DefaultLayout.vue'
import { useBannerStore } from '@/stores/banners'
import { accountOf, bootSession, byText, fakeAuth, handlers, mountInApp, settle } from '../../helpers'

// The frame of every page (spec 5.2): the header with its links and the person, the global banners, and the screen
// of a deployment without its addresses.

const server = setupServer()
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
})
afterAll(() => server.close())

const stub = { render: () => h('p', 'A page') }
const routes: RouteRecordRaw[] = [
  { path: '/', component: stub },
  { path: '/apps', component: stub },
  { path: '/scenarios', component: stub },
]

/** The links of the header's navigation, on a wide screen. */
const links = (host: VueWrapper) =>
  host
    .find('header nav')
    .findAll('a')
    .map((link) => [link.text(), link.attributes('href')])

describe('the header', () => {
  it('names the exhibition and links the wizard, the applications, the scenarios and the admin UI', async () => {
    await bootSession(fakeAuth(null))
    const { host } = await mountInApp(AppHeader, { routes })

    expect(host.find('header a[aria-label="2S Exhibition"]').attributes('href')).toBe('/')
    expect(host.find('header img').attributes('alt')).toBe('')
    expect(links(host)).toEqual([
      ['Wizard', '/'],
      ['Applications', '/apps'],
      ['Scenarios', '/scenarios'],
      ['Admin UI', 'http://admin.test'],
    ])
    expect(byText(host, 'header a', 'Admin UI')!.attributes('target')).toBe('_blank')
  })

  it('offers a visitor the way to the account step, and no sign-out', async () => {
    await bootSession(fakeAuth(null))
    const { host } = await mountInApp(AppHeader, { routes })

    expect(byText(host, 'header a', 'Sign in')!.attributes('href')).toBe('/?step=account')
    expect(byText(host, 'header button', 'Sign out')).toBeUndefined()
  })

  it('shows who is signed in, with Sign out, which returns to the wizard', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    const auth = fakeAuth()
    await bootSession(auth)
    const { host } = await mountInApp(AppHeader, { path: '/apps', routes })

    expect(host.find('[data-test="signed-in-name"]').text()).toBe('Wile E. Visitor')
    expect(byText(host, 'header a', 'Sign in')).toBeUndefined()

    await byText(host, 'header button', 'Sign out')!.trigger('click')
    await settle()

    expect(auth.signOut).toHaveBeenCalledExactlyOnceWith(`${location.origin}/`)
  })

  it('leads a member to the stage in the admin UI', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    await bootSession()
    const { host } = await mountInApp(AppHeader, { routes })

    expect(byText(host, 'header a', 'Admin UI')!.attributes('href')).toBe(
      'http://admin.test/fourth-wall/toons-and-tyrants/stage/annotations',
    )
  })

  it('has a button for the color mode and one for the menu of a phone', async () => {
    await bootSession(fakeAuth(null))
    const { host } = await mountInApp(AppHeader, { routes })

    const labels = host.findAll('header button').map((button) => button.attributes('aria-label'))
    expect(labels).toContain('Open menu')
    expect(labels.some((label) => label?.startsWith('Switch to'))).toBe(true)
  })
})

describe('the global banners', () => {
  it('shows a banner until its owner hides it, and replaces one of the same id in place', async () => {
    const banners = useBannerStore()
    const { host } = await mountInApp(GlobalBanner)
    const region = host.find('[data-test="global-banner"]')
    expect(region.attributes('aria-live')).toBe('polite')
    expect(region.text()).toBe('')

    banners.show({ id: 'paused', title: 'The exhibition paused', description: 'The applications sleep.' })
    banners.show({ id: 'wait', title: 'Slow down' })
    await settle()
    expect(region.findAll('p').map((line) => line.text())).toEqual([
      'The exhibition paused',
      'The applications sleep.',
      'Slow down',
    ])

    banners.show({ id: 'paused', title: 'Still paused' })
    await settle()
    expect(banners.banners.map((banner) => banner.title)).toEqual(['Still paused', 'Slow down'])
    expect(region.text()).not.toContain('The exhibition paused')

    banners.hide('paused')
    banners.hide('unknown')
    await settle()
    expect(banners.banners.map((banner) => banner.id)).toEqual(['wait'])
  })

  it('runs the action of a banner', async () => {
    const banners = useBannerStore()
    let resumed = 0
    banners.show({
      id: 'paused',
      title: 'The exhibition paused',
      actions: [{ label: 'Resume', onClick: () => resumed++ }],
    })
    const { host } = await mountInApp(GlobalBanner)

    await byText(host, 'button', 'Resume')!.trigger('click')

    expect(resumed).toBe(1)
  })
})

describe('the layout', () => {
  const Page = defineComponent({
    setup: () => () => h(DefaultLayout, null, { default: () => h('p', { id: 'page' }, 'A page') }),
  })

  it('frames a page with the header, the banners, the main region and the footer', async () => {
    await bootSession(fakeAuth(null))
    const { host } = await mountInApp(Page, { routes })

    expect(host.find('header').exists()).toBe(true)
    expect(host.find('main#main #page').text()).toBe('A page')
    expect(host.find('footer').text()).toContain('Fourth Wall Software, Acme Corp and Globex are fictional.')
    expect(byText(host, 'a', 'Skip to the content')!.attributes('href')).toBe('#main')
    expect(host.find('[data-test="global-banner"]').text()).toBe('')
  })

  it('tells a person whose session ended, with the way to the account step, and nothing redirects', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    const auth = fakeAuth()
    const session = await bootSession(auth)
    const { host, router } = await mountInApp(Page, { path: '/apps', routes })

    session.expire()
    await settle()

    const banner = host.find('[data-test="global-banner"]')
    expect(banner.text()).toContain('Your session ended')
    expect(banner.text()).toContain('The applications still work; sign in again to start a scenario.')
    expect(byText(banner, 'a', 'Sign in again')!.attributes('href')).toBe('/?step=account')
    expect(router.currentRoute.value.path).toBe('/apps')
    expect(auth.signIn).not.toHaveBeenCalled()

    await byText(banner, 'button', 'Dismiss')!.trigger('click')
    await settle()

    expect(session.notice).toBeUndefined()
    expect(banner.text()).toBe('')
  })
})

describe('the app', () => {
  it('shows what is missing instead of its pages when it has no configuration', async () => {
    setAppConfig({ error: 'Missing in /app-config.json: directorUrl (VITE_DIRECTOR_URL).' })
    const { host } = await mountInApp(App, { routes })

    expect(host.find('h1').text()).toBe('The exhibition is not set up')
    expect(host.find('[data-test="config-error"]').text()).toBe(
      'Missing in /app-config.json: directorUrl (VITE_DIRECTOR_URL).',
    )
    expect(host.find('header').exists()).toBe(false)
    expect(host.text()).not.toContain('A page')
  })

  it('shows its pages inside the layout with a configuration', async () => {
    await bootSession(fakeAuth(null))
    const { host } = await mountInApp(App, { routes })

    expect(host.find('header').exists()).toBe(true)
    expect(host.find('main#main').text()).toBe('A page')
    expect(host.find('[data-test="config-error"]').exists()).toBe(false)
  })
})
