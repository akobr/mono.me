import { afterEach, beforeEach, describe, expect, it } from 'vitest'
import { createMemoryHistory, createRouter, type Router, type RouteRecordRaw } from 'vue-router'
import { appTitle, followPages, pageTitle } from '@/router/page-title'
import { settle } from '../../helpers'

// A single-page app tells nobody that the page changed. The router gives every page its own title, and moves the
// focus to the page when the visitor goes from one to another (WCAG 2.4.2 and 2.4.3). Axe only checks that a title
// exists, so both are pinned here.

const stub = { render: () => null }
// The names are those of the file-based routes (app/typed-router.d.ts).
const routes: RouteRecordRaw[] = [
  { path: '/', name: '/', component: stub },
  { path: '/apps', name: '/apps/', component: stub },
  { path: '/apps/:app', name: '/apps/[app]', component: stub },
  { path: '/scenarios', name: '/scenarios/', component: stub },
  { path: '/scenarios/:id', name: '/scenarios/[id]', component: stub },
  { path: '/callback', name: '/callback', component: stub },
  { path: '/:path(.*)', name: '/[...path]', component: stub },
]

let router: Router
let main: HTMLElement
let link: HTMLButtonElement

beforeEach(() => {
  document.title = appTitle
  // The layout's <main>, and something in the header that a keyboard stands on.
  main = document.createElement('main')
  main.id = 'main'
  main.tabIndex = -1
  link = document.createElement('button')
  document.body.append(link, main)

  router = createRouter({ history: createMemoryHistory(), routes })
  followPages(router)
})

afterEach(() => {
  document.body.replaceChildren()
})

const titleAt = (path: string) => pageTitle(router.resolve(path))

describe('the title of a page', () => {
  it.each([
    ['/', 'Wizard: Welcome · 2S Exhibition'],
    ['/?step=account', 'Wizard: Account · 2S Exhibition'],
    ['/?step=exhibition&then=/scenarios/kaboom', 'Wizard: Exhibition · 2S Exhibition'],
    ['/?step=apps', 'Wizard: Applications · 2S Exhibition'],
    ['/?step=scenarios', 'Wizard: Scenarios · 2S Exhibition'],
    ['/apps', 'Applications · 2S Exhibition'],
    ['/apps/cad', 'LooneyCAD · 2S Exhibition'],
    ['/apps/crm?tenant=exe.acme.crm.rocket-skates', 'BoomDesk and LairForce CRM · 2S Exhibition'],
    ['/apps/hr', 'ToonDayHR and HammockHR · 2S Exhibition'],
    ['/apps/social', 'ScorpioSlack · 2S Exhibition'],
    ['/scenarios', 'Scenarios · 2S Exhibition'],
    ['/scenarios/kaboom', 'Scenario kaboom · 2S Exhibition'],
    ['/scenarios/rebrand-acme', 'Scenario rebrand-acme · 2S Exhibition'],
    ['/callback?code=abc', 'Signing in · 2S Exhibition'],
    ['/nowhere/at/all', 'Page not found · 2S Exhibition'],
  ])('of %s is "%s"', (path, title) => {
    expect(titleAt(path)).toBe(title)
  })

  it('is its own for every page, and for every step of the wizard', () => {
    const paths = [
      '/',
      '/?step=account',
      '/?step=exhibition',
      '/?step=apps',
      '/?step=scenarios',
      '/apps',
      '/apps/cad',
      '/apps/crm',
      '/apps/hr',
      '/apps/social',
      '/scenarios',
      '/scenarios/kaboom',
      '/scenarios/slow-skates',
    ]
    const titles = paths.map(titleAt)

    expect(new Set(titles).size).toBe(paths.length)
    for (const title of titles) {
      expect(title.endsWith(` · ${appTitle}`)).toBe(true)
    }
  })

  it('takes nothing of the address that the app does not know', () => {
    // The names of an address are typed by anyone, and a title shows in a tab, the history and a bookmark.
    expect(titleAt('/apps/director')).toBe('No such application · 2S Exhibition')
    expect(titleAt('/apps/Your%20bank')).toBe('No such application · 2S Exhibition')
    expect(titleAt('/scenarios/Sign%20in%20at%20evil.example')).toBe('Scenario · 2S Exhibition')
    expect(titleAt('/scenarios/%3Cimg%20src%3Dx%3E')).toBe('Scenario · 2S Exhibition')
    expect(titleAt('/?step=Your%20bank')).toBe('Wizard: Welcome · 2S Exhibition')
  })

  it('is the bare name of the app for a route without a name', () => {
    expect(pageTitle({ name: undefined, params: {}, query: {} })).toBe('2S Exhibition')
  })
})

describe('going from one page to another', () => {
  it('sets the title of the document with every navigation, also between two steps of the wizard', async () => {
    await router.push('/')
    expect(document.title).toBe('Wizard: Welcome · 2S Exhibition')

    await router.push('/?step=account')
    expect(document.title).toBe('Wizard: Account · 2S Exhibition')

    await router.push('/apps/cad')
    expect(document.title).toBe('LooneyCAD · 2S Exhibition')

    await router.push('/scenarios/kaboom')
    expect(document.title).toBe('Scenario kaboom · 2S Exhibition')

    router.back()
    await settle()
    expect(document.title).toBe('LooneyCAD · 2S Exhibition')
  })

  it('moves the focus to the page, away from the link that led there', async () => {
    await router.push('/?step=apps')
    link.focus()

    await router.push('/apps/cad')
    await settle()

    expect(document.activeElement).toBe(main)
  })

  it('moves no focus on the first page: the browser reads it as it loads', async () => {
    link.focus()

    await router.push('/apps/cad')
    await settle()

    expect(document.activeElement).toBe(link)
    expect(document.title).toBe('LooneyCAD · 2S Exhibition')
  })

  it('leaves the focus to the page when only the query changes: a step of the wizard, a tenant', async () => {
    await router.push('/')
    link.focus()

    await router.push('/?step=account')
    await settle()
    expect(document.activeElement).toBe(link)

    await router.push('/apps/crm')
    await settle()
    link.focus()
    await router.push('/apps/crm?tenant=exe.acme.crm.tunnel-painting')
    await settle()
    expect(document.activeElement).toBe(link)
  })

  it('changes nothing for a navigation that did not happen', async () => {
    await router.push('/apps')
    link.focus()
    const remove = router.beforeEach(() => false)

    await router.push('/scenarios')
    await settle()
    remove()

    expect(document.title).toBe('Applications · 2S Exhibition')
    expect(document.activeElement).toBe(link)
  })
})
