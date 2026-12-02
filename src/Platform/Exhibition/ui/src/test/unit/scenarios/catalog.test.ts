import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { VueWrapper } from '@vue/test-utils'
import { http, HttpResponse } from 'msw'
import ScenarioCatalog from '@/components/scenarios/ScenarioCatalog.vue'
import { startMockRun } from '@/mock/stage'
import { useActivityStore } from '@/stores/activity'
import { useStageStore } from '@/stores/stage'
import { catalog } from '../../answers'
import { mountInApp, settle } from '../../helpers'
import { mockConfig, mockHooks, useMockBackends } from '../../mock-backends'

// The catalog of scenarios (spec 5.2 and 5.4) on the mock backends: the ten scenarios of the Director as cards, what
// is on stage right now, and the compact form of the wizard's last step.

const server = useMockBackends()

const t0 = Date.parse('2026-12-01T10:00:00Z')
const director = mockConfig.directorUrl
const ownRunKey = '2s-exhibition:own-run'

beforeEach(() => {
  // Only the clock is the test's: the timers stay real, which msw needs.
  vi.useFakeTimers({ toFake: ['Date'], now: t0 })
})

afterEach(() => {
  vi.useRealTimers()
})

const cards = (host: VueWrapper) => host.findAll('[data-test="scenario-card"]')
const card = (host: VueWrapper, id: string) => host.find(`[data-test="scenario-card"][data-scenario="${id}"]`)
const stageNow = (host: VueWrapper) => host.find('[data-test="stage-now"]')

/** The catalog once the Director sent its scenarios and its stage. */
async function open(props: Record<string, unknown> = {}) {
  const mounted = await mountInApp(ScenarioCatalog, { props, path: '/scenarios' })
  await vi.waitFor(() => expect(cards(mounted.host).length).toBeGreaterThan(0))
  await vi.waitFor(() => expect(useStageStore().stage).toBeDefined())
  await settle()
  return mounted
}

/** Moves the clock and asks the stage until it answered at that time. */
async function at(offset: number): Promise<void> {
  vi.setSystemTime(t0 + offset)
  const stage = useStageStore()
  await vi.waitFor(async () => {
    await stage.refresh()
    expect(Date.parse(stage.stage!.now)).toBeGreaterThanOrEqual(t0 + offset)
  })
  await settle()
}

describe('the catalog', () => {
  it('shows the ten scenarios as cards in the order of the Director', async () => {
    const { host } = await open()

    expect(host.find('[data-test="scenario-catalog"]').attributes('data-status')).toBe('ready')
    expect(host.find('ul[aria-label="Scenarios"]').exists()).toBe(true)
    expect(cards(host).map((entry) => entry.attributes('data-scenario'))).toEqual([
      'kaboom',
      'slow-skates',
      'contract-over',
      'hang-time',
      'gravity-on',
      'nine-lives',
      'more-leave',
      'west-coast',
      'gif-freeze',
      'rebrand-acme',
    ])
    expect(cards(host).map((entry) => entry.find('h2').text())).toEqual(catalog().map((scenario) => scenario.title))
  })

  it('tells each scenario: its title, its teaser, what it changes, and leads to its page', async () => {
    const { host } = await open()

    const kaboom = card(host, 'kaboom')
    expect(kaboom.find('h2').text()).toBe('Rename the tickets')
    expect(kaboom.text()).toContain('BOOM is fine. KABOOM is better.')
    expect(kaboom.text()).toContain('One value on the Application; both Departments inherit it.')
    // One link per card, and it is the title: a keyboard meets every scenario once.
    expect(kaboom.findAll('a')).toHaveLength(1)
    expect(kaboom.find('h2 a').attributes('href')).toBe('/scenarios/kaboom')
    expect(cards(host).map((entry) => entry.find('a').attributes('href'))).toEqual(
      catalog().map((scenario) => `/scenarios/${scenario.id}`),
    )
  })

  it('shows the level of each scenario as a badge, in the type names of the project', async () => {
    const { host } = await open()

    expect(cards(host).map((entry) => entry.find('[data-test="scenario-level"]').text())).toEqual([
      'Application',
      'Department',
      'AppUsage',
      'Department',
      'Application',
      'Application',
      'Solution',
      'Key/value pair',
      'AppUsage',
      'Company',
    ])
  })

  it('names the applications that each scenario touches', async () => {
    const { host } = await open()
    const touched = (id: string) =>
      card(host, id)
        .findAll('[data-test="touches"] [data-app]')
        .map((entry) => [entry.attributes('data-app'), entry.text()])

    expect(card(host, 'kaboom').find('[data-test="touches"]').text()).toContain('Touches')
    expect(touched('kaboom')).toEqual([['crm', 'BoomDesk and LairForce CRM']])
    expect(touched('hang-time')).toEqual([['cad', 'LooneyCAD']])
    expect(touched('west-coast')).toEqual([['social', 'ScorpioSlack']])
    expect(touched('rebrand-acme')).toEqual([
      ['cad', 'LooneyCAD'],
      ['crm', 'BoomDesk and LairForce CRM'],
      ['hr', 'ToonDayHR and HammockHR'],
    ])
  })

  it('says below the cards what each level is, from the widest to the narrowest', async () => {
    const { host } = await open()

    const legend = host.find('[data-test="scenario-levels"]')
    expect(legend.find('h2').text()).toBe('The levels')
    expect(legend.findAll('dl > div').map((entry) => entry.attributes('data-level'))).toEqual([
      'Solution',
      'Company',
      'Application',
      'Department',
      'AppUsage',
      'KeyValue',
    ])
    expect(legend.find('div[data-level="AppUsage"] dd').text()).toBe(
      'One Application in one Department. An application calls it a tenant.',
    )
    expect(legend.find('div[data-level="KeyValue"] dt').text()).toBe('Key/value pair')
  })

  it('leads from above the cards to the levels, and takes the focus along', async () => {
    const { host } = await open()

    expect(host.find('[data-test="levels-intro"]').text()).toContain(
      'Every scenario changes one thing at one level of the exhibition.',
    )
    const jump = host.find('[data-test="to-levels"]')
    expect(jump.text()).toBe('What the levels mean')
    await jump.trigger('click')

    expect(document.activeElement).toBe(host.find('[data-test="scenario-levels"] h2').element)
  })

  it('marks a scenario that rests, with the reason of the Director', async () => {
    const reason = 'The platform turned a write of this scenario down. It rests until the Director starts again.'
    server.use(
      http.get(`${director}/api/scenarios`, () =>
        HttpResponse.json({
          stage: { organization: 'fourth-wall', project: 'toons-and-tyrants', view: 'stage' },
          scenarios: catalog().map((scenario) =>
            scenario.id === 'gravity-on' ? { ...scenario, available: false, unavailable: reason } : scenario,
          ),
          now: new Date().toISOString(),
        }),
      ),
    )
    const { host } = await open()

    const resting = card(host, 'gravity-on')
    expect(resting.attributes('data-available')).toBe('false')
    expect(resting.find('[data-test="resting"]').text()).toBe('Resting')
    expect(resting.find('[data-test="unavailable"]').text()).toBe(reason)
    // It still has its page, where the script can be read.
    expect(resting.find('a').attributes('href')).toBe('/scenarios/gravity-on')

    expect(card(host, 'kaboom').attributes('data-available')).toBe('true')
    expect(card(host, 'kaboom').find('[data-test="resting"]').exists()).toBe(false)
    expect(card(host, 'kaboom').find('[data-test="unavailable"]').exists()).toBe(false)
  })

  it('says that the Director is asked while the catalog has not come, and offers another try when it failed', async () => {
    server.use(http.get(`${director}/api/scenarios`, () => HttpResponse.error()))
    const { host } = await mountInApp(ScenarioCatalog, { path: '/scenarios' })
    await vi.waitFor(() => expect(host.find('[role="alert"]').exists()).toBe(true))

    expect(host.find('[data-test="scenario-catalog"]').attributes('data-status')).toBe('failed')
    expect(host.find('[role="alert"]').text()).toContain('The catalog did not come')
    expect(cards(host)).toHaveLength(0)
    expect(host.find('[data-test="scenario-levels"]').exists()).toBe(false)

    server.resetHandlers()
    await host
      .findAll('button')
      .find((button) => button.text() === 'Retry')!
      .trigger('click')
    await vi.waitFor(() => expect(cards(host)).toHaveLength(10))
  })

  it('waits for a Director that takes its time', async () => {
    server.use(http.get(`${director}/api/scenarios`, () => new Promise<never>(() => {})))
    const { host } = await mountInApp(ScenarioCatalog, { path: '/scenarios' })

    expect(host.find('[data-test="scenario-catalog"]').attributes('data-status')).toBe('loading')
    expect(host.find('[role="status"]').text()).toBe('Asking the Director for the catalog…')
  })

  it('says that the catalog is empty when the Director has no scenario', async () => {
    server.use(
      http.get(`${director}/api/scenarios`, () =>
        HttpResponse.json({
          stage: { organization: 'fourth-wall', project: 'toons-and-tyrants', view: 'stage' },
          scenarios: [],
          now: new Date().toISOString(),
        }),
      ),
    )
    const { host } = await mountInApp(ScenarioCatalog, { path: '/scenarios' })
    await vi.waitFor(() => expect(host.text()).toContain('The catalog is empty'))

    expect(cards(host)).toHaveLength(0)
  })
})

describe('what is on stage', () => {
  it('says that the stage is free', async () => {
    const { host } = await open()

    expect(stageNow(host).attributes('data-state')).toBe('Free')
    expect(stageNow(host).find('h2').text()).toBe('The stage is free')
    expect(stageNow(host).text()).toContain('Pick a scenario and start it.')
    expect(host.find('[data-test="on-stage"]').exists()).toBe(false)
    expect(host.find('[data-test="watch-stage"]').exists()).toBe(false)
  })

  it('says that nothing can be played while every scenario rests, in place of the invitation to pick one', async () => {
    // The Director lost its key to the platform: it rests every scenario, each with the same reason.
    const reason = 'The platform no longer lets the Director write, so nothing can be played.'
    const resting = (rests: (id: string) => boolean) =>
      http.get(`${director}/api/scenarios`, () =>
        HttpResponse.json({
          stage: { organization: 'fourth-wall', project: 'toons-and-tyrants', view: 'stage' },
          scenarios: catalog().map((scenario) =>
            rests(scenario.id) ? { ...scenario, available: false, unavailable: reason } : scenario,
          ),
          now: new Date().toISOString(),
        }),
      )
    server.use(resting(() => true))
    const all = await open()

    expect(stageNow(all.host).attributes('data-state')).toBe('Free')
    expect(stageNow(all.host).find('h2').text()).toBe('Nothing can be played right now')
    expect(stageNow(all.host).find('[data-test="stage-text"]').text()).toBe('Every scenario rests. Each card says why.')
    expect(all.host.findAll('[data-test="resting"]')).toHaveLength(10)
    expect(card(all.host, 'kaboom').find('[data-test="unavailable"]').text()).toBe(reason)
    all.host.unmount()

    // One scenario that rests leaves nine to pick from.
    server.use(resting((id) => id === 'kaboom'))
    const one = await open()
    await vi.waitFor(() => expect(one.host.findAll('[data-test="resting"]')).toHaveLength(1))
    expect(stageNow(one.host).find('h2').text()).toBe('The stage is free')
    expect(stageNow(one.host).text()).toContain('Pick a scenario and start it.')
  })

  it('says that the stage is being set', async () => {
    mockHooks().stagePreparing(true)
    const { host } = await open()

    expect(stageNow(host).attributes('data-state')).toBe('Preparing')
    expect(stageNow(host).find('h2').text()).toBe('The stage is being set')
    expect(stageNow(host).text()).toContain('The Director puts every value back to its baseline before a run.')
  })

  it('names the scenario that plays, whose run it is, when it goes back, and where to watch it', async () => {
    expect(startMockRun('rebrand-acme', 'other', t0 - 5000).ok).toBe(true)
    const { host } = await open()

    expect(stageNow(host).attributes('data-state')).toBe('Busy')
    expect(stageNow(host).attributes('data-own')).toBe('false')
    expect(stageNow(host).find('h2').text()).toBe('On stage now: Rebrand Acme Corp')
    expect(stageNow(host).find('[data-test="stage-text"]').text()).toMatch(
      /^Another visitor's run\. It goes back in 5[56] s\. One scenario plays at a time, for everyone\.$/,
    )
    expect(host.find('[data-test="watch-stage"]').text()).toBe('Watch it')
    expect(host.find('[data-test="watch-stage"]').attributes('href')).toBe('/scenarios/rebrand-acme')

    // Its card says so too, and no other does.
    expect(card(host, 'rebrand-acme').attributes('data-on-stage')).toBe('true')
    expect(card(host, 'rebrand-acme').find('[data-test="on-stage"]').text()).toBe('On stage')
    expect(host.findAll('[data-test="on-stage"]')).toHaveLength(1)
  })

  it('knows the run that this tab started as the visitor’s own', async () => {
    const started = startMockRun('kaboom', 'me', t0 - 5000)
    sessionStorage.setItem(ownRunKey, started.ok ? started.run.id : '')
    const { host } = await open()

    expect(stageNow(host).attributes('data-own')).toBe('true')
    expect(stageNow(host).find('h2').text()).toBe('On stage now: Rename the tickets')
    expect(stageNow(host).find('[data-test="stage-text"]').text()).toMatch(/^Your run\. It goes back in 5[56] s\./)
  })

  it('follows the run on stage to its end, and is free again', async () => {
    // The run starts in five seconds: one step of 0.6 s, a hold of a minute, one restore of 0.4 s.
    expect(startMockRun('kaboom', 'other', t0 + 5000).ok).toBe(true)
    const { host } = await open()
    expect(stageNow(host).attributes('data-state')).toBe('Free')

    await at(5050)
    expect(stageNow(host).find('[data-test="stage-text"]').text()).toContain('It is being applied.')

    await at(65_650)
    expect(stageNow(host).find('[data-test="stage-text"]').text()).toContain('It is being put back.')
    expect(card(host, 'kaboom').find('[data-test="on-stage"]').exists()).toBe(true)

    await at(70_000)
    expect(stageNow(host).attributes('data-state')).toBe('Free')
    expect(host.find('[data-test="on-stage"]').exists()).toBe(false)
  })

  it('says that the Director does not answer, and asks again on demand', async () => {
    server.use(http.get(`${director}/api/stage`, () => HttpResponse.error()))
    const { host } = await mountInApp(ScenarioCatalog, { path: '/scenarios' })
    await vi.waitFor(() => expect(stageNow(host).attributes('data-state')).toBe('silent'))

    expect(stageNow(host).find('h2').text()).toBe('The Director does not answer')
    // The catalog is there all the same.
    await vi.waitFor(() => expect(cards(host)).toHaveLength(10))

    server.resetHandlers()
    await stageNow(host).find('button').trigger('click')
    await vi.waitFor(() => expect(stageNow(host).attributes('data-state')).toBe('Free'))
  })

  it('watches the stage only while it shows, and not while the updates are paused', async () => {
    const stage = useStageStore()
    const { host } = await open()
    expect(stage.polling).toBe(true)

    useActivityStore().pause()
    await settle()
    expect(stage.polling).toBe(false)
    expect(stageNow(host).text()).toContain('Updates are paused, so this may be old news.')

    useActivityStore().resume()
    host.unmount()
    expect(stage.watchers).toBe(0)
    expect(stage.polling).toBe(false)
  })
})

describe('the compact catalog of the wizard', () => {
  it('shows the ten scenarios small, with the level and the title of each, one level of heading lower', async () => {
    const { host } = await open({ compact: true })

    expect(host.find('[data-test="scenario-catalog"]').attributes('data-compact')).toBe('true')
    expect(host.find('h3').text()).toBe('The catalog')
    expect(cards(host).map((entry) => entry.find('h4').text())).toEqual(catalog().map((scenario) => scenario.title))
    expect(cards(host).map((entry) => entry.find('a').attributes('href'))).toEqual(
      catalog().map((scenario) => `/scenarios/${scenario.id}`),
    )
    expect(card(host, 'west-coast').find('[data-test="scenario-level"]').text()).toBe('Key/value pair')
    // The player below says the rest: no teaser, no stage, no legend.
    expect(card(host, 'kaboom').text()).not.toContain('BOOM is fine.')
    expect(stageNow(host).exists()).toBe(false)
    expect(host.find('[data-test="scenario-levels"]').exists()).toBe(false)
    expect(host.find('h2').exists()).toBe(false)
  })

  it('marks the scenario that the player below plays', async () => {
    const { host } = await open({ compact: true, current: 'kaboom' })

    expect(card(host, 'kaboom').attributes('aria-current')).toBe('true')
    expect(card(host, 'kaboom').find('[data-test="plays-here"]').text()).toBe('In the player below')
    expect(host.findAll('[aria-current]')).toHaveLength(1)
  })

  it('marks the scenario that is on stage', async () => {
    expect(startMockRun('gif-freeze', 'other', t0 - 5000).ok).toBe(true)
    const { host } = await open({ compact: true, current: 'kaboom' })

    expect(card(host, 'gif-freeze').find('[data-test="on-stage"]').text()).toBe('On stage')
    expect(card(host, 'kaboom').find('[data-test="on-stage"]').exists()).toBe(false)
  })
})
