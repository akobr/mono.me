import { describe, expect, it } from 'vitest'
import type { RouteRecordRaw } from 'vue-router'
import CadApp from '@/components/apps/cad/CadApp.vue'
import CrmApp from '@/components/apps/crm/CrmApp.vue'
import HrApp from '@/components/apps/hr/HrApp.vue'
import SocialApp from '@/components/apps/social/SocialApp.vue'
import ScenarioCatalog from '@/components/scenarios/ScenarioCatalog.vue'
import ScenarioStage from '@/components/scenarios/ScenarioStage.vue'
import AppPage from '@/pages/apps/[app].vue'
import AppsPage from '@/pages/apps/index.vue'
import NotFoundPage from '@/pages/[...path].vue'
import ScenarioPage from '@/pages/scenarios/[id].vue'
import ScenariosPage from '@/pages/scenarios/index.vue'
import { byText, mountInApp, settle } from '../../helpers'

// The pages of spec 5.2 below the wizard: the frame of each. The applications, the catalog and the player have tests
// of their own and call their backends, so here they are stubs: a page only has to render the right one.
const stubs = { CadApp: true, CrmApp: true, HrApp: true, SocialApp: true, ScenarioCatalog: true, ScenarioStage: true }
const apps = { cad: CadApp, crm: CrmApp, hr: HrApp, social: SocialApp }

const stub = { render: () => null }
// The names are those of the file-based routes, which the pages ask for.
const routes: RouteRecordRaw[] = [
  { path: '/', component: stub },
  { path: '/apps', component: stub },
  { path: '/apps/:app', name: '/apps/[app]', component: stub },
  { path: '/scenarios', component: stub },
  { path: '/scenarios/:id', name: '/scenarios/[id]', component: stub },
  { path: '/:path(.*)*', component: stub },
]

describe('/apps', () => {
  it('shows the four applications, each with what it is, who uses it, one thing to try and its page', async () => {
    const { host } = await mountInApp(AppsPage, { path: '/apps', routes })

    expect(host.find('h1').text()).toBe('The applications')
    const cards = host.findAll('[data-app]')
    expect(cards.map((card) => card.find('h2').text())).toEqual([
      'LooneyCAD',
      'BoomDesk and LairForce CRM',
      'ToonDayHR and HammockHR',
      'ScorpioSlack',
    ])
    expect(cards.map((card) => card.find('a').attributes('href'))).toEqual([
      '/apps/cad',
      '/apps/crm',
      '/apps/hr',
      '/apps/social',
    ])
    expect(cards.map((card) => card.find('a').text())).toEqual([
      'Open LooneyCAD',
      'Open BoomDesk and LairForce CRM',
      'Open ToonDayHR and HammockHR',
      'Open ScorpioSlack',
    ])
    expect(cards[0]!.text()).toContain('Acme Corp, in Anvil Logistics.')
    expect(cards[3]!.text()).toContain('Globex, in Doomsday Device UX and Talent Acquisition.')
    expect(host.text()).toContain('A tenant is an AppUsage: one Application in one Department.')
  })
})

describe('/apps/[app]', () => {
  it.each([
    ['cad', 'LooneyCAD'],
    ['crm', 'BoomDesk and LairForce CRM'],
    ['hr', 'ToonDayHR and HammockHR'],
    ['social', 'ScorpioSlack'],
  ] as const)('renders the component of %s under its name', async (name, title) => {
    const { host } = await mountInApp(AppPage, {
      path: `/apps/${name}?tenant=exe.acme.${name}.anvil-logistics`,
      routes,
      stubs,
    })

    expect(host.find('h1').text()).toBe(title)
    expect(host.find(`[data-app="${name}"]`).exists()).toBe(true)
    for (const [app, component] of Object.entries(apps)) {
      expect(host.findComponent(component).exists(), app).toBe(app === name)
    }
    expect(byText(host, 'a', 'All applications')!.attributes('href')).toBe('/apps')
  })

  it.each(['director', 'CRM', 'constructor', '__proto__', '<b>x</b>'])(
    'says that %s is no application, and renders none',
    async (name) => {
      const { host } = await mountInApp(AppPage, { path: `/apps/${encodeURIComponent(name)}`, routes, stubs })

      expect(host.find('h1').text()).toBe('No such application')
      expect(host.text()).toContain(`The exhibition has no application named "${name}". It has four others.`)
      for (const component of Object.values(apps)) {
        expect(host.findComponent(component).exists()).toBe(false)
      }
      expect(host.find('b').exists()).toBe(false)
      expect(byText(host, 'a', 'All applications')!.attributes('href')).toBe('/apps')
    },
  )
})

describe('/scenarios and /scenarios/[id]', () => {
  it('shows the catalog', async () => {
    const { host } = await mountInApp(ScenariosPage, { path: '/scenarios', routes, stubs })

    expect(host.find('h1').text()).toBe('The scenarios')
    expect(host.findComponent(ScenarioCatalog).exists()).toBe(true)
  })

  it('gives the scenario of the address to the player', async () => {
    const { host, router } = await mountInApp(ScenarioPage, { path: '/scenarios/kaboom', routes, stubs })

    expect(host.find('h1').text()).toBe('Scenario kaboom')
    expect(host.findComponent(ScenarioStage).props('scenarioId')).toBe('kaboom')
    expect(byText(host, 'a', 'All scenarios')!.attributes('href')).toBe('/scenarios')

    await router.push('/scenarios/gravity-on')
    await settle()
    expect(host.findComponent(ScenarioStage).props('scenarioId')).toBe('gravity-on')
  })
})

describe('an address that is no page', () => {
  it('says so, with the path as text, and leads to the wizard', async () => {
    const { host } = await mountInApp(NotFoundPage, { path: '/mock/admin/fourth-wall/%3Cb%3E', routes })

    expect(host.find('h1').text()).toBe('Page not found')
    expect(host.text()).toContain('Nothing lives at /mock/admin/fourth-wall/')
    expect(host.find('b').exists()).toBe(false)
    expect(byText(host, 'a', 'To the wizard')!.attributes('href')).toBe('/')
  })
})
