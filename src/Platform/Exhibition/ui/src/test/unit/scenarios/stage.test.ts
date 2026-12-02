import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { VueWrapper } from '@vue/test-utils'
import { http, HttpResponse } from 'msw'
import ScenarioStage from '@/components/scenarios/ScenarioStage.vue'
import { callText } from '@/components/scenarios/player'
import { startMockRun } from '@/mock/stage'
import { setMockState } from '@/mock/state'
import { useActivityStore } from '@/stores/activity'
import { useAnnouncerStore } from '@/stores/announcer'
import { useAppFeedStore } from '@/stores/app-feeds'
import { useScenariosStore } from '@/stores/scenarios'
import { useSessionStore } from '@/stores/session'
import { useStageStore } from '@/stores/stage'
import { catalog, runOf, scenarioOf, stageOf, tenantsOf } from '../../answers'
import { mountInApp, settle } from '../../helpers'
import { bootMockSession, mockConfig, mockHooks, useMockBackends } from '../../mock-backends'

// The scenario player (spec 5.6) on the mock backends: the script, the effect, Start and Put it back, every state of
// the stage and every refusal of the Director. The clock of the test is moved by hand, and the stage and the
// applications are asked right after, so a minute of hold takes no time here.
//
// The clock still runs between two moves, so every moment below is a little after the start of the span it wants to
// see (a step that is sent for 600 ms is looked at after 100), and the rest of the span is the margin.

const server = useMockBackends('member')

// A moment at which the mock applications read the platform: they do so every three seconds while the stage is live.
const t0 = Date.parse('2026-12-01T10:00:00Z')
// The moment that `at` counts from: the start of the test, or of the run that the test started.
let base = t0

const rocketSkates = 'exe.acme.crm.rocket-skates'
const director = mockConfig.directorUrl

beforeEach(() => {
  // Only the clock is the test's: the timers stay real, which msw needs.
  vi.useFakeTimers({ toFake: ['Date'], now: t0 })
  base = t0
})

afterEach(() => {
  vi.useRealTimers()
})

/**
 * Moves the clock to `offset` after the base, and asks the stage and the applications until each of them answered at
 * that time: a poll that was on its way before the clock moved brings an older answer.
 */
async function at(offset: number): Promise<void> {
  const moment = base + offset
  vi.setSystemTime(moment)

  const stage = useStageStore()
  await vi.waitFor(async () => {
    await stage.refresh()
    expect(Date.parse(stage.stage!.now)).toBeGreaterThanOrEqual(moment)
  })
  for (const feed of useAppFeedStore().all()) {
    await vi.waitFor(async () => {
      await feed.refresh()
      expect(Date.parse(feed.answer.value!.now)).toBeGreaterThanOrEqual(moment)
    })
  }
  await settle()
}

const player = (host: VueWrapper) => host.find('[data-test="scenario-stage"]')
const phase = (host: VueWrapper) => player(host).attributes('data-phase')
const status = (host: VueWrapper) => host.find('[data-test="stage-status"]')
const start = (host: VueWrapper) => host.find('[data-test="start"]')
const putBack = (host: VueWrapper) => host.find('[data-test="put-back"]')
const hint = (host: VueWrapper) => host.find('[data-test="start-hint"]')
const problem = (host: VueWrapper) => host.find('[data-test="player-problem"]')
const step = (host: VueWrapper, id: string) => host.find(`[data-test="scenario-step"][data-step="${id}"]`)
const cards = (host: VueWrapper) => host.findAll('[data-test="tenant-effect"]')
const card = (host: VueWrapper, tenant: string) => host.find(`[data-test="tenant-effect"][data-tenant="${tenant}"]`)
const closed = (host: VueWrapper) => start(host).attributes('aria-disabled') === 'true'
const spoken = () => useAnnouncerStore().messages.map((message) => message.text)

/** The marks of the cards by the Department of their tenant. */
const marks = (host: VueWrapper) =>
  Object.fromEntries(
    cards(host).map((entry) => [entry.attributes('data-tenant')!.split('.').at(-1), entry.attributes('data-mark')]),
  )

/** The player once the stage and the applications answered: of a scenario's page, or the wizard's without one. */
async function openPlayer(scenarioId: string | undefined, path: string) {
  const mounted = await mountInApp(ScenarioStage, { props: { scenarioId }, path })
  await vi.waitFor(() => expect(status(mounted.host).exists()).toBe(true))
  await vi.waitFor(() => {
    expect(phase(mounted.host)).not.toBe('asking')
    expect(mounted.host.find('[data-test="effect-absent"]').exists()).toBe(false)
  })
  await settle()
  return mounted
}

const open = (scenarioId = 'kaboom') => openPlayer(scenarioId, `/scenarios/${scenarioId}`)
const openWizard = () => openPlayer(undefined, '/?step=scenarios')

/** The player of a member who may start: the visitor of the mock is signed in to the SPA. */
async function openAsMember(scenarioId = 'kaboom') {
  await bootMockSession()
  const mounted = await open(scenarioId)
  await vi.waitFor(() => expect(closed(mounted.host)).toBe(false))
  return mounted
}

async function press(host: VueWrapper, selector: string): Promise<void> {
  await host.find(selector).trigger('click')
  await settle()
}

/**
 * Presses Start at the moment t0, at which the mock applications have just read the platform, and waits for the
 * run. The moments of `at` count from the start of that run.
 */
async function pressStart(host: VueWrapper): Promise<void> {
  vi.setSystemTime(t0)
  await press(host, '[data-test="start"]')
  await vi.waitFor(() => expect(useStageStore().run).toBeDefined())
  base = Date.parse(useStageStore().run!.startedAt)
}

describe('the player before a start', () => {
  it('tells the scenario: its level with what a level is, its title, teaser and summary', async () => {
    const { host } = await openAsMember()

    expect(player(host).attributes('data-scenario')).toBe('kaboom')
    const header = host.find('[data-test="scenario-header"]')
    expect(header.find('[data-test="scenario-level"]').text()).toBe('Application')
    expect(header.find('[data-test="level-explain"]').text()).toBe(
      'One Solution as one Company runs it, such as BoomDesk, the CRM of Acme Corp.',
    )
    expect(header.find('h2').text()).toBe('Rename the tickets')
    expect(header.text()).toContain('BOOM is fine. KABOOM is better.')
    expect(header.text()).toContain('One value on the Application; both Departments inherit it.')
    expect(header.text()).toContain('Holds for 60 seconds, then goes back by itself.')
  })

  it('shows the script: the story, the step with its explanation and the exact call', async () => {
    const { host } = await openAsMember()
    const scenario = scenarioOf('kaboom')
    const script = host.find('[data-test="scenario-script"]')

    expect(host.find('[data-pane="script"] h2').text()).toBe('The script')
    expect(script.find('[data-test="scenario-story"]').text()).toBe(scenario.story)

    const prefix = step(host, 'prefix')
    expect(prefix.find('h3').text()).toBe('Step 1: Change the prefix on the Application')
    expect(prefix.text()).toContain(scenario.steps[0]!.explain)
    // No run is followed: the step has no state yet.
    expect(prefix.attributes('data-mark')).toBe('none')
    expect(prefix.find('[data-test="step-mark"]').exists()).toBe(false)
    expect(prefix.find('[data-test="step-outcome"]').exists()).toBe(false)

    const call = prefix.find('[data-test="scenario-call"]')
    expect(call.find('[data-test="call-method"]').text()).toBe('PATCH')
    expect(call.find('[data-test="call-path"]').text()).toBe(
      '/v1/fourth-wall/toons-and-tyrants/stage/configuration/usg.acme.crm',
    )
    expect(call.find('[data-test="call-content-type"]').text()).toBe('application/json-patch+json')
    expect(JSON.parse(call.find('[data-test="call-body"]').text())).toEqual([
      { op: 'replace', path: '/crm/tickets/prefix', value: 'KABOOM' },
    ])
    // Pretty printed: one member per line.
    expect(call.find('[data-test="call-body"]').text()).toContain('\n    "value": "KABOOM"\n')
  })

  it('folds the call that puts the step back below it', async () => {
    const { host } = await openAsMember()

    const restore = step(host, 'prefix').find('details[data-test="step-restore"]')
    expect(restore.attributes('open')).toBeUndefined()
    expect(restore.find('summary').text()).toBe('The call that puts it back')
    expect(restore.find('[data-test="call-method"]').text()).toBe('PATCH')
    expect(JSON.parse(restore.find('[data-test="call-body"]').text())).toEqual([
      { op: 'replace', path: '/crm/tickets/prefix', value: 'BOOM' },
    ])
  })

  it('copies the whole call as text', async () => {
    const { host } = await openAsMember()
    const copied = vi.spyOn(navigator.clipboard, 'writeText').mockResolvedValue()

    const button = step(host, 'prefix').find('[data-test="call-copy"]')
    expect(button.text()).toBe('Copy: Change the prefix on the Application')
    await button.trigger('click')
    await settle()

    expect(copied).toHaveBeenCalledExactlyOnceWith(callText(scenarioOf('kaboom').steps[0]!.apply))
    expect(button.text()).toBe('Copied: Change the prefix on the Application')
    expect(spoken()).toEqual(['The call is on the clipboard.'])
  })

  it('says so when the browser does not let it copy', async () => {
    const { host } = await openAsMember()
    vi.spyOn(navigator.clipboard, 'writeText').mockRejectedValue(new DOMException('Denied', 'NotAllowedError'))

    const button = step(host, 'prefix').find('[data-test="call-copy"]')
    await button.trigger('click')
    await settle()

    expect(button.text()).toBe('Not copied: Change the prefix on the Application')
    expect(spoken()).toEqual([])
  })

  it('shows the effect: the tenants of the application in their cards, the untouched one among them', async () => {
    const { host } = await openAsMember()

    expect(host.find('[data-pane="effect"] h2').text()).toBe('The effect')
    expect(host.find('[data-test="effect-note"]').text()).toBe(scenarioOf('kaboom').steps[0]!.effects[0]!.note)
    expect(marks(host)).toEqual({
      'rocket-skates': 'idle',
      'tunnel-painting': 'idle',
      'talent-acquisition': 'untouched',
    })
    expect(card(host, rocketSkates).find('h3').text()).toBe('BoomDesk for Rocket Skates')
    expect(card(host, rocketSkates).find('[data-test="effect-mark"]').text()).toBe('At the baseline')
    expect(card(host, rocketSkates).find('[data-path="tickets.prefix"] [data-test="value"]').text()).toBe('BOOM')
    // Nothing shows a change, so nothing is counted.
    expect(host.find('[data-test="changed-count"]').exists()).toBe(false)
  })

  it('leads into the application at the first tenant of the effect, to try it while the change is applied', async () => {
    const { host } = await openAsMember()

    const link = host.find('[data-test="try-it"]')
    expect(link.text()).toBe('Try it in BoomDesk')
    expect(link.attributes('href')).toBe(`/apps/crm?tenant=${rocketSkates}`)
  })

  it('gives every application of a scenario one way in', async () => {
    const { host } = await openAsMember('rebrand-acme')

    expect(host.findAll('[data-test="effect-group"]').map((group) => group.attributes('data-app'))).toEqual([
      'cad',
      'crm',
      'hr',
    ])
    expect(host.findAll('[data-test="try-it"]').map((link) => [link.text(), link.attributes('href')])).toEqual([
      ['Try it in LooneyCAD', '/apps/cad?tenant=exe.acme.cad.anvil-logistics'],
      ['Try it in BoomDesk', '/apps/crm?tenant=exe.acme.crm.rocket-skates'],
      ['Try it in ToonDayHR', '/apps/hr?tenant=exe.acme.hr.anvil-logistics'],
    ])
    // One of CAD, three of CRM and four of HR: six that change, two of Globex that stay.
    expect(cards(host)).toHaveLength(8)
  })

  it('gives one way into an application that has several effects', async () => {
    const { host } = await openAsMember('more-leave')

    expect(host.findAll('[data-test="effect-group"]')).toHaveLength(4)
    expect(host.findAll('[data-test="try-it"]').map((link) => link.attributes('href'))).toEqual([
      '/apps/hr?tenant=exe.acme.hr.anvil-logistics',
    ])
  })

  it('links the pages of the admin UI in the stage, in a new tab, with the note about the sign-in', async () => {
    const { host } = await openAsMember()

    const admin = host.find('[data-test="scenario-admin"]')
    expect(admin.find('h3').text()).toBe('In the admin UI')
    expect(admin.findAll('a').map((link) => [link.text(), link.attributes('href'), link.attributes('target')])).toEqual(
      [
        [
          'Compare the stage with default (opens in a new tab)',
          'http://admin.test/fourth-wall/toons-and-tyrants/stage/modeling/compare?key=usg.acme.crm&to=default',
          '_blank',
        ],
        [
          'How the configuration of BoomDesk is composed (opens in a new tab)',
          'http://admin.test/fourth-wall/toons-and-tyrants/stage/configurations/usg.acme.crm/effective?show=composition',
          '_blank',
        ],
      ],
    )
    expect(admin.text()).toContain('The admin UI asks for one more click to sign in.')
  })

  it('leads to the next scenario and back to the wizard', async () => {
    const { host } = await openAsMember()

    const nav = host.find('[data-test="scenario-nav"]')
    expect(nav.find('[data-test="next-scenario"]').text()).toBe('Next scenario: Slow down the skates')
    expect(nav.find('[data-test="next-scenario"]').attributes('href')).toBe('/scenarios/slow-skates')
    expect(nav.find('[data-test="to-wizard"]').attributes('href')).toBe('/?step=scenarios')
  })

  it('goes on from the last scenario to the first', async () => {
    const { host } = await openAsMember('rebrand-acme')

    expect(host.find('[data-test="next-scenario"]').attributes('href')).toBe('/scenarios/kaboom')
  })

  it('opens Start for a member once every application of the scenario answered', async () => {
    await bootMockSession()
    // The application sleeps: its tenants do not come.
    server.use(http.get(`${mockConfig.apps.crm}/api/tenants`, () => new Promise<never>(() => {})))
    const mounted = await mountInApp(ScenarioStage, { props: { scenarioId: 'kaboom' }, path: '/scenarios/kaboom' })
    const { host } = mounted
    await vi.waitFor(() => expect(phase(host)).toBe('free'))

    expect(closed(host)).toBe(true)
    expect(status(host).text()).toContain('Waking BoomDesk and LairForce CRM. Start opens once it has answered.')
    expect(card(host, rocketSkates).find('[data-test="effect-absent"]').text()).toBe(
      'BoomDesk and LairForce CRM has not answered yet.',
    )

    // A press on the closed button starts nothing.
    await press(host, '[data-test="start"]')
    expect(useStageStore().run).toBeUndefined()
  })

  it('keeps Start closed while an application that answered an earlier page wakes up again', async () => {
    await bootMockSession()
    // The visitor looked at the application a while ago: its answer is still in the tab.
    const feed = useAppFeedStore().feed('crm')
    const leave = feed.watch()
    await vi.waitFor(() => expect(feed.ready.value).toBe(true))
    leave()
    await settle()

    // Nobody asked since, so it went to sleep: its door takes its time.
    let wake!: () => void
    const awake = new Promise<void>((resolve) => {
      wake = resolve
    })
    server.use(
      http.get(`${mockConfig.apps.crm}/`, async () => {
        await awake
        return HttpResponse.json({ app: 'crm', solution: 'rst.crm', version: '0.0.0-mock' })
      }),
    )
    const { host } = await mountInApp(ScenarioStage, { props: { scenarioId: 'kaboom' }, path: '/scenarios/kaboom' })
    await vi.waitFor(() => expect(phase(host)).toBe('free'))
    await settle()

    // The cards show what the application last said. A run that started now would play to a sleeping application.
    expect(card(host, rocketSkates).find('[data-test="effect-absent"]').exists()).toBe(false)
    expect(closed(host)).toBe(true)
    expect(status(host).text()).toContain('Waking BoomDesk and LairForce CRM. Start opens once it has answered.')
    await press(host, '[data-test="start"]')
    expect(useStageStore().run).toBeUndefined()

    wake()
    await vi.waitFor(() => expect(closed(host)).toBe(false))
    expect(status(host).text()).toContain('Start sends the script to the platform.')
  })

  it('offers another try when an application of the scenario does not come up', async () => {
    await bootMockSession()
    mockHooks().appDown('crm')
    const { host } = await mountInApp(ScenarioStage, { props: { scenarioId: 'kaboom' }, path: '/scenarios/kaboom' })
    await vi.waitFor(() => expect(host.find('[data-test="apps-retry"]').exists()).toBe(true))

    expect(closed(host)).toBe(true)
    expect(status(host).text()).toContain(
      'BoomDesk and LairForce CRM does not answer, so the effect could not be shown.',
    )

    mockHooks().appDown('crm', false)
    await press(host, '[data-test="apps-retry"]')
    await vi.waitFor(() => expect(closed(host)).toBe(false))
    expect(host.find('[data-test="apps-retry"]').exists()).toBe(false)
    expect(cards(host)).toHaveLength(3)
  })

  it('keeps Start closed while the sign-in still boots, and sends nobody to the wizard meanwhile', async () => {
    // Nothing booted the session: it is still loading.
    const { host, router } = await open()

    expect(useSessionStore().status).toBe('loading')
    expect(closed(host)).toBe(true)
    expect(hint(host).text()).toBe('Checking your sign-in…')

    await press(host, '[data-test="start"]')
    expect(router.currentRoute.value.fullPath).toBe('/scenarios/kaboom')

    await bootMockSession()
    await vi.waitFor(() => expect(closed(host)).toBe(false))
    expect(hint(host).exists()).toBe(false)
  })

  it('says that the stage is free, and what Start does', async () => {
    const { host } = await openAsMember()

    expect(phase(host)).toBe('free')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('The stage is free')
    expect(status(host).text()).toContain('Start sends the script to the platform.')
    expect(start(host).text()).toBe('Start')
    expect(hint(host).exists()).toBe(false)
    expect(putBack(host).exists()).toBe(false)
  })
})

describe('a visitor without an account', () => {
  it('is sent to the account step of the wizard by Start, with the scenario as the way back', async () => {
    setMockState('signed-out')
    await bootMockSession()
    const { host, router } = await open()

    expect(closed(host)).toBe(false)
    expect(hint(host).text()).toBe(
      'Starting needs an account. Start takes you to step 2 of the wizard, and back here once you are in.',
    )
    expect(start(host).attributes('aria-describedby')).toBe(hint(host).attributes('id'))

    await press(host, '[data-test="start"]')

    expect(router.currentRoute.value.fullPath).toBe('/?step=account&then=/scenarios/kaboom')
    expect(useStageStore().run).toBeUndefined()
  })

  it('needs the membership too while the exhibition is offered, and is sent to the join, not to the sign-in', async () => {
    setMockState('signed-in')
    await bootMockSession()
    const { host, router } = await open()

    // Somebody who is signed in is not told that they need an account: what is missing is the join of step 3.
    expect(useSessionStore().isSignedIn).toBe(true)
    expect(closed(host)).toBe(false)
    expect(hint(host).text()).toBe(
      'Starting needs you in the exhibition. Start takes you to step 3 of the wizard, and back here once you are in.',
    )
    expect(start(host).attributes('aria-describedby')).toBe(hint(host).attributes('id'))

    await press(host, '[data-test="start"]')

    expect(router.currentRoute.value.fullPath).toBe('/?step=exhibition&then=/scenarios/kaboom')
    expect(useStageStore().run).toBeUndefined()
  })

  it('sees the script and the effect all the same', async () => {
    setMockState('signed-out')
    await bootMockSession()
    const { host } = await open()

    expect(step(host, 'prefix').find('[data-test="call-method"]').text()).toBe('PATCH')
    expect(cards(host)).toHaveLength(3)
  })

  it('may start without the membership when the exhibition is closed', async () => {
    setMockState('closed')
    await bootMockSession()
    const { host } = await open()
    await vi.waitFor(() => expect(closed(host)).toBe(false))

    expect(hint(host).exists()).toBe(false)
    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(phase(host)).toBe('applying'))
  })
})

describe('a run from Start to the restore', () => {
  it('sends the script, shows the applications notice, and puts it back', async () => {
    const { host } = await openAsMember()

    await pressStart(host)
    await vi.waitFor(() => expect(phase(host)).toBe('applying'))

    // The run is this visitor's: no second one starts beside it, and there is nothing to put back yet.
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('Applying')
    expect(status(host).text()).toContain('The write is on its way to the platform.')
    expect(closed(host)).toBe(true)
    expect(putBack(host).attributes('aria-disabled')).toBe('true')

    await at(100)
    expect(step(host, 'prefix').attributes('data-mark')).toBe('sending')
    expect(step(host, 'prefix').find('[data-test="step-mark"]').text()).toBe('Sending')
    expect(step(host, 'prefix').find('[data-test="step-waiting"]').text()).toBe('On its way…')

    // The platform took the write. The applications have not read it yet.
    await at(700)
    expect(phase(host)).toBe('applied')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('Applied')
    expect(status(host).text()).toContain('The platform has the change.')
    expect(host.find('[data-test="hold-countdown"]').text()).toMatch(/^It goes back in (1 min 00|59|60) s\.$/)
    expect(host.find('[data-test="hold-bar"]').exists()).toBe(true)
    expect(step(host, 'prefix').find('[data-test="step-mark"]').text()).toBe('Done')
    expect(
      step(host, 'prefix')
        .findAll('[data-test="step-answer"] li')
        .map((fact) => fact.text()),
    ).toEqual(['Status 200', '180 ms', '1 attempt', 'New version 2'])
    expect(marks(host)).toEqual({
      'rocket-skates': 'waiting',
      'tunnel-painting': 'waiting',
      'talent-acquisition': 'untouched',
    })
    expect(card(host, rocketSkates).find('[data-test="effect-mark"]').text()).toBe('Waiting for BoomDesk to notice')
    expect(putBack(host).attributes('aria-disabled')).toBeUndefined()

    // Their next read brings it: applied, with the baseline as the old value and the time it took.
    await at(3400)
    expect(marks(host)).toEqual({
      'rocket-skates': 'noticed',
      'tunnel-painting': 'noticed',
      'talent-acquisition': 'untouched',
    })
    expect(card(host, rocketSkates).find('[data-test="effect-mark"]').text()).toBe('Noticed after 3 s')
    const prefix = card(host, rocketSkates).find('[data-path="tickets.prefix"]')
    expect(prefix.find('[data-test="value"]').text()).toBe('KABOOM')
    expect(prefix.find('[data-test="was"]').text()).toBe('changed, was BOOM')
    expect(host.find('[data-test="changed-count"]').text()).toBe('4 values changed')
    expect(host.find('[data-test="hold-countdown"]').text()).toMatch(/^It goes back in 5[78] s\.$/)

    // Put it back: the restore goes out, and the applications follow with their next read.
    await press(host, '[data-test="put-back"]')
    await vi.waitFor(() => expect(phase(host)).toBe('restoring'))
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('Putting it back')
    expect(marks(host)['rocket-skates']).toBe('restoring')
    expect(card(host, rocketSkates).find('[data-test="effect-mark"]').text()).toBe('Going back to the baseline')
    expect(putBack(host).attributes('aria-disabled')).toBe('true')

    // The platform has the old value again. The applications still show the change until they read.
    await at(4500)
    expect(phase(host)).toBe('restored')
    expect(marks(host)['rocket-skates']).toBe('restoring')
    expect(step(host, 'prefix').find('[data-test="step-restored"]').text()).toBe('Put back')
    expect(
      step(host, 'prefix')
        .findAll('[data-test="step-restore-answer"] li')
        .map((fact) => fact.text()),
    ).toEqual(['Status 200', '180 ms', '1 attempt', 'New version 3'])

    await at(6100)
    expect(marks(host)).toEqual({
      'rocket-skates': 'restored',
      'tunnel-painting': 'restored',
      'talent-acquisition': 'untouched',
    })
    expect(card(host, rocketSkates).find('[data-test="effect-mark"]').text()).toBe('Back at the baseline')
    expect(card(host, rocketSkates).find('[data-path="tickets.prefix"] [data-test="value"]').text()).toBe('BOOM')
    expect(host.find('[data-test="changed-count"]').exists()).toBe(false)

    // The closing line, and what comes next.
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('Back at the baseline')
    expect(status(host).text()).toContain('Nothing was deployed and nothing restarted.')
    expect(start(host).text()).toBe('Start again')
    expect(closed(host)).toBe(false)
    expect(putBack(host).exists()).toBe(false)
    expect(host.find('[data-test="next-after"]').attributes('href')).toBe('/scenarios/slow-skates')
  })

  it('shows every step as pending right after the start', async () => {
    const { host } = await openAsMember('nine-lives')
    // The Director answers the start and then falls silent: the page has only what the start said.
    server.use(http.get(`${director}/api/stage`, () => new Promise<never>(() => {})))

    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(phase(host)).toBe('applying'))

    expect(status(host).text()).toContain('Step 1 of 2 is on its way to the platform.')
    for (const id of ['ten-lives', 'three-lives']) {
      expect(step(host, id).attributes('data-mark')).toBe('pending')
      expect(step(host, id).find('[data-test="step-mark"]').text()).toBe('Pending')
      expect(step(host, id).find('[data-test="step-waiting"]').text()).toBe('Not sent yet.')
    }
    // The badge of the plan gave way to the state of the run.
    expect(step(host, 'ten-lives').find('[data-test="step-planned"]').exists()).toBe(false)
  })

  it('goes back by itself when the hold is over', async () => {
    mockHooks().setHold(5)
    const { host } = await openAsMember()

    await pressStart(host)
    await at(3400)
    expect(phase(host)).toBe('applied')
    expect(host.find('[data-test="hold-countdown"]').text()).toMatch(/^It goes back in [23] s\.$/)

    await at(9100)
    expect(phase(host)).toBe('restored')
    expect(marks(host)['rocket-skates']).toBe('restored')
  })

  it('tells a screen reader every change of the run once, and what the applications changed', async () => {
    const { host } = await openAsMember()
    expect(spoken()).toEqual([])

    await pressStart(host)
    await vi.waitFor(() => expect(phase(host)).toBe('applying'))
    await at(700)
    await at(3400)
    await press(host, '[data-test="put-back"]')
    await vi.waitFor(() => expect(phase(host)).toBe('restoring'))
    await at(4500)
    await at(6100)

    expect(spoken()).toEqual([
      'Rename the tickets: the run started.',
      expect.stringMatching(/^Rename the tickets: applied\. It goes back in (59|60) seconds\.$/),
      '4 values changed in BoomDesk.',
      'Rename the tickets: being put back.',
      'Rename the tickets: everything is back at the baseline.',
      '4 values changed in BoomDesk.',
    ])
    // The countdown ticks, so it is in no live region.
    expect(host.find('[data-test="scenario-controls"] [aria-live]').exists()).toBe(false)
  })

  it('keeps the focus on Start through the run, and moves it there when Put it back leaves', async () => {
    const { host } = await openAsMember()
    const startButton = start(host).element as HTMLElement

    startButton.focus()
    await pressStart(host)
    await at(700)
    expect(start(host).element).toBe(startButton)
    expect(document.activeElement).toBe(startButton)

    ;(putBack(host).element as HTMLElement).focus()
    await press(host, '[data-test="put-back"]')
    await vi.waitFor(() => expect(phase(host)).toBe('restoring'))
    expect(document.activeElement).toBe(putBack(host).element)
    await at(2500)

    expect(putBack(host).exists()).toBe(false)
    expect(document.activeElement).toBe(start(host).element)
  })

  it('gives no time to a change that happened while the tab did not look', async () => {
    let hidden = false
    Object.defineProperty(document, 'visibilityState', {
      configurable: true,
      get: () => (hidden ? 'hidden' : 'visible'),
    })
    try {
      const { host } = await openAsMember()
      await pressStart(host)
      await at(700)
      expect(marks(host)['rocket-skates']).toBe('waiting')

      // The visitor opens the admin UI, which is another tab: this one is hidden and asks nothing.
      hidden = true
      document.dispatchEvent(new Event('visibilitychange'))
      await settle()
      expect(useActivityStore().active).toBe(false)

      // Half a minute later they are back. The applications had the value long before that.
      vi.setSystemTime(base + 36_000)
      hidden = false
      document.dispatchEvent(new Event('visibilitychange'))
      await at(36_000)

      expect(marks(host)).toMatchObject({ 'rocket-skates': 'noticed', 'tunnel-painting': 'noticed' })
      // Not "Noticed after 36 s": nobody saw when it happened.
      expect(card(host, rocketSkates).find('[data-test="effect-mark"]').text()).toBe('Noticed')
    } finally {
      Reflect.deleteProperty(document, 'visibilityState')
    }
  })

  it('gives no time to a change that happened while the updates were paused', async () => {
    const { host } = await openAsMember('nine-lives')
    await pressStart(host)
    await at(100)

    // Paused before the applications read the change of the second step.
    useActivityStore().pause()
    await settle()
    vi.setSystemTime(base + 20_000)
    useActivityStore().resume()
    await at(20_000)

    const noticed = cards(host).filter((entry) => entry.attributes('data-mark') === 'noticed')
    expect(noticed.length).toBeGreaterThan(0)
    for (const entry of noticed) {
      expect(entry.find('[data-test="effect-mark"]').text()).toBe('Noticed')
    }
  })

  it('takes the time when the application shows the change, not when the stage says that the step is done', async () => {
    const { host } = await openAsMember()
    // The Director answers the start and then takes its time with the stage: the page still reads "Applying".
    let release!: () => void
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    server.use(
      http.get(`${director}/api/stage`, async () => {
        await held
      }),
    )
    await pressStart(host)

    // Meanwhile the application read the change and shows it.
    vi.setSystemTime(base + 3400)
    for (const feed of useAppFeedStore().all()) {
      await vi.waitFor(async () => {
        await feed.refresh()
        expect(Date.parse(feed.answer.value!.now)).toBeGreaterThanOrEqual(base + 3400)
      })
    }
    await settle()
    expect(card(host, rocketSkates).find('[data-path="tickets.prefix"] [data-test="value"]').text()).toBe('KABOOM')

    // The stage answers three seconds later, and the applications are asked once more.
    release()
    server.resetHandlers()
    await at(6400)

    expect(marks(host)['rocket-skates']).toBe('noticed')
    // The moment is the one at which the application showed the change. Counted from the later poll it would read
    // "Noticed after 6 s". (The stage's clock stood while the stage was held, so here it is the start of the run.)
    expect(card(host, rocketSkates).find('[data-test="effect-mark"]').text()).toMatch(/^Noticed after [0-3] s$/)
  })

  it('says that an application has not noticed yet after thirty seconds, with how it last read the platform', async () => {
    const { host } = await openAsMember()
    // The application keeps answering what it knew: its reads of the platform bring nothing new.
    server.use(http.get(`${mockConfig.apps.crm}/api/tenants`, () => HttpResponse.json(tenantsOf('crm'))))

    await pressStart(host)
    await at(29_000)
    expect(marks(host)['rocket-skates']).toBe('waiting')

    await at(31_000)
    expect(marks(host)).toEqual({
      'rocket-skates': 'late',
      'tunnel-painting': 'late',
      'talent-acquisition': 'untouched',
    })
    expect(card(host, rocketSkates).find('[data-test="effect-mark"]').text()).toBe('BoomDesk has not noticed yet')
    expect(card(host, rocketSkates).find('[data-test="effect-read"]').text()).toBe(
      'It last read the platform just now.',
    )
    expect(card(host, rocketSkates).find('[data-path="tickets.prefix"]').text()).toContain('will be KABOOM')
  })
})

describe('a run that somebody else sees', () => {
  it('shows the same marks to a visitor who arrives during the hold of another visitor’s run', async () => {
    expect(startMockRun('kaboom', 'other', t0 - 10_000).ok).toBe(true)
    await bootMockSession()
    const { host } = await open()

    expect(phase(host)).toBe('applied')
    expect(status(host).text()).toContain('Another visitor started this scenario. You see what they see.')
    expect(host.find('[data-test="hold-countdown"]').text()).toMatch(/^It goes back in 5[01] s\.$/)
    expect(marks(host)).toEqual({
      'rocket-skates': 'noticed',
      'tunnel-painting': 'noticed',
      'talent-acquisition': 'untouched',
    })
    // Nobody here saw it happen, so the mark has no time.
    expect(card(host, rocketSkates).find('[data-test="effect-mark"]').text()).toBe('Noticed')
    expect(card(host, rocketSkates).find('[data-test="was"]').text()).toBe('changed, was BOOM')
    expect(step(host, 'prefix').find('[data-test="step-mark"]').text()).toBe('Done')
    // It is not this visitor's run to put back, and no second one starts beside it.
    expect(putBack(host).exists()).toBe(false)
    expect(closed(host)).toBe(true)

    // It ends for the watcher as for its owner.
    await at(54_100)
    expect(phase(host)).toBe('restored')
    expect(marks(host)['rocket-skates']).toBe('restored')
    expect(start(host).text()).toBe('Start again')
    expect(closed(host)).toBe(false)
  })

  it('offers Put it back after a reload during the hold of the visitor’s own run', async () => {
    const started = startMockRun('kaboom', 'me', t0 - 10_000)
    expect(started.ok).toBe(true)
    // What the tab kept of its own start.
    sessionStorage.setItem('2s-exhibition:own-run', started.ok ? started.run.id : '')
    await bootMockSession()
    const { host } = await open()

    expect(phase(host)).toBe('applied')
    expect(status(host).text()).toContain('The platform has the change.')
    expect(marks(host)['rocket-skates']).toBe('noticed')
    expect(putBack(host).attributes('aria-disabled')).toBeUndefined()

    await press(host, '[data-test="put-back"]')
    await vi.waitFor(() => expect(phase(host)).toBe('restoring'))
  })

  it('still shows the end of a run to a visitor who reloads right after it', async () => {
    expect(startMockRun('kaboom', 'other', t0 - 70_000).ok).toBe(true)
    await bootMockSession()
    const { host } = await open()

    expect(phase(host)).toBe('restored')
    expect(marks(host)['rocket-skates']).toBe('restored')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('Back at the baseline')
  })

  it('starts fresh for a visitor who comes long after the last run', async () => {
    expect(startMockRun('kaboom', 'other', t0 - 10 * 60_000).ok).toBe(true)
    await bootMockSession()
    const { host } = await open()

    expect(phase(host)).toBe('free')
    expect(marks(host)['rocket-skates']).toBe('idle')
    expect(step(host, 'prefix').attributes('data-mark')).toBe('none')
  })
})

describe('a stage that another page left behind', () => {
  it('is not taken up: its run may have ended long ago', async () => {
    expect(startMockRun('kaboom', 'other', t0 - 10_000).ok).toBe(true)
    await bootMockSession()
    // The catalog page read the scenarios and watched the stage while kaboom played; then the visitor went elsewhere.
    await useScenariosStore().load()
    const stage = useStageStore()
    const leave = stage.attach()
    await vi.waitFor(() => expect(stage.run?.scenario).toBe('kaboom'))
    leave()

    // Ten minutes later the visitor opens the scenario. The store still holds the stage of back then.
    vi.setSystemTime(t0 + 10 * 60_000)
    expect(stage.run?.state).toBe('Applied')
    const { host } = await open()

    await vi.waitFor(() => expect(Date.parse(stage.stage!.now)).toBeGreaterThan(t0 + 9 * 60_000))
    await settle()
    expect(phase(host)).toBe('free')
    expect(marks(host)['rocket-skates']).toBe('idle')
    expect(step(host, 'prefix').attributes('data-mark')).toBe('none')
    expect(start(host).text()).toBe('Start')
  })
})

describe('a busy stage', () => {
  it('says which scenario plays and when it ends, leads to its effect, and opens Start afterwards', async () => {
    expect(startMockRun('gravity-on', 'other', t0 - 5000).ok).toBe(true)
    await bootMockSession()
    const { host } = await open()

    expect(phase(host)).toBe('busy')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('On stage now: Turn gravity on')
    expect(status(host).find('[data-test="stage-text"]').text()).toMatch(
      /^Another visitor's run\. It goes back in 5[56] s\.$/,
    )
    expect(closed(host)).toBe(true)
    expect(hint(host).text()).toBe('Start opens when the stage is free.')
    expect(host.find('[data-test="watch-other"]').text()).toBe('Watch its effect')
    expect(host.find('[data-test="watch-other"]').attributes('href')).toBe('/scenarios/gravity-on')
    // This scenario is not the one on stage: its script and its tenants are as before a start.
    expect(step(host, 'prefix').attributes('data-mark')).toBe('none')
    expect(marks(host)['rocket-skates']).toBe('idle')
    expect(putBack(host).exists()).toBe(false)

    await press(host, '[data-test="start"]')
    expect(useStageStore().run?.scenario).toBe('gravity-on')

    // The other run is over: Start again.
    await at(57_000)
    expect(phase(host)).toBe('free')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('The stage is free')
    expect(closed(host)).toBe(false)
    expect(host.find('[data-test="watch-other"]').exists()).toBe(false)
    expect(spoken()).toContain('The stage is free.')

    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(phase(host)).toBe('applying'))
  })

  it('tells how a run of another scenario stands before and after its hold', async () => {
    // It starts in five seconds: its two steps take 1.2 s, its hold a minute, its one restore 0.4 s.
    expect(startMockRun('nine-lives', 'other', t0 + 5000).ok).toBe(true)
    await bootMockSession()
    const { host } = await open()
    expect(phase(host)).toBe('free')

    await at(5050)
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('On stage now: Cut the nine lives')
    expect(status(host).find('[data-test="stage-text"]').text()).toBe("Another visitor's run. It is being applied.")
    expect(spoken()).toEqual(['Another scenario is on stage: Cut the nine lives.'])

    await at(66_250)
    expect(status(host).find('[data-test="stage-text"]').text()).toBe("Another visitor's run. It is being put back.")
  })

  it('shows the Director’s own words when a start lost the race for the stage', async () => {
    const { host } = await openAsMember()
    // Another visitor was quicker, and this tab has not asked the stage since.
    expect(startMockRun('gravity-on', 'other', t0).ok).toBe(true)

    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(problem(host).exists()).toBe(true))

    expect(problem(host).attributes('data-code')).toBe('StageBusy')
    expect(problem(host).text()).toContain('The stage is taken')
    expect(problem(host).text()).toContain('Another scenario is on stage. One anvil at a time.')
    // The refusal brought the stage with it.
    expect(phase(host)).toBe('busy')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('On stage now: Turn gravity on')
  })

  it('says that the stage is being set', async () => {
    mockHooks().stagePreparing(true)
    await bootMockSession()
    const { host } = await open()

    expect(phase(host)).toBe('preparing')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('The stage is being set')
    expect(status(host).text()).toContain('The Director puts every value back to its baseline first.')
    expect(closed(host)).toBe(true)

    mockHooks().stagePreparing(false)
    await at(1000)
    expect(phase(host)).toBe('free')
    await vi.waitFor(() => expect(closed(host)).toBe(false))
  })
})

describe('a step that the platform refuses on purpose', () => {
  it('is marked as meant to be refused before a run, and has nothing to put back', async () => {
    const { host } = await openAsMember('nine-lives')

    const ten = step(host, 'ten-lives')
    expect(ten.find('[data-test="step-planned"]').text()).toBe('Meant to be refused')
    expect(ten.find('[data-test="step-restore"]').exists()).toBe(false)
    expect(ten.find('[data-test="step-no-restore"]').text()).toBe(
      'Nothing to put back: the platform stores nothing of a write it refuses.',
    )
    expect(step(host, 'three-lives').find('[data-test="step-planned"]').exists()).toBe(false)
    expect(step(host, 'three-lives').find('[data-test="step-restore"]').exists()).toBe(true)
  })

  it('shows the answer of the platform as the outcome: refused, as planned', async () => {
    const { host } = await openAsMember('nine-lives')

    await pressStart(host)
    await at(700)

    // The first step is done, by being refused. The second is on its way.
    const ten = step(host, 'ten-lives')
    expect(ten.attributes('data-mark')).toBe('refused')
    expect(ten.find('[data-test="step-mark"]').text()).toBe('Refused, as planned')
    const refusal = ten.find('[data-test="step-refusal"]')
    expect(refusal.text()).toContain('The platform answered 409')
    expect(refusal.text()).toContain(
      'One or more existing configurations are not compliant with the provided schema. #/hr.survivalTracking.livesPerEmployee: NumberTooBig',
    )
    expect(refusal.text()).toContain('That is the point of this step: the schema said no, and nothing was stored.')
    expect(refusal.findAll('[data-test="step-answer"] li').map((fact) => fact.text())).toEqual([
      'Status 409',
      '180 ms',
      '1 attempt',
    ])
    expect(phase(host)).toBe('applying')
    expect(status(host).text()).toContain('Step 2 of 2 is on its way to the platform.')
    expect(step(host, 'three-lives').find('[data-test="step-mark"]').text()).toBe('Sending')

    await at(3400)
    expect(phase(host)).toBe('applied')
    expect(ten.find('[data-test="step-mark"]').text()).toBe('Refused, as planned')
    expect(step(host, 'three-lives').find('[data-test="step-mark"]').text()).toBe('Done')
    // No failure anywhere: the run goes on, and the three Departments get their three lives.
    expect(problem(host).exists()).toBe(false)
    expect(host.find('[data-test="scenario-step"][data-mark="failed"]').exists()).toBe(false)
    expect(marks(host)).toEqual({
      'anvil-logistics': 'noticed',
      'rocket-skates': 'noticed',
      'tunnel-painting': 'noticed',
      'talent-acquisition': 'untouched',
    })
    expect(host.find('[data-test="changed-count"]').text()).toBe('3 values changed')
  })

  it('says which step an effect belongs to, where the script has more than one', async () => {
    const two = await openAsMember('nine-lives')
    expect(two.host.findAll('[data-test="effect-step"]').map((line) => line.text())).toEqual([
      'After step 2: Settle for three',
    ])
    two.host.unmount()

    const one = await open('kaboom')
    expect(one.host.find('[data-test="effect-step"]').exists()).toBe(false)
  })
})

describe('what the Director refuses', () => {
  const limit = (code: string, detail: string, retryAfterSeconds: number) =>
    http.post(`${director}/api/runs`, () =>
      HttpResponse.json(
        { type: 'about:blank', title: 'Too Many Requests', status: 429, code, detail, retryAfterSeconds },
        {
          status: 429,
          headers: { 'Content-Type': 'application/problem+json', 'Retry-After': String(retryAfterSeconds) },
        },
      ),
    )

  it('says that a start came too soon, and counts the wait down beside Start', async () => {
    mockHooks().failNextStart('TooSoon')
    const { host } = await openAsMember()

    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(problem(host).exists()).toBe(true))

    expect(problem(host).attributes('data-code')).toBe('TooSoon')
    expect(problem(host).attributes('role')).toBe('alert')
    expect(problem(host).text()).toContain('Too soon')
    expect(problem(host).text()).toContain(
      'The stage needs a breath between two runs. The Director asks for 20 seconds.',
    )
    expect(phase(host)).toBe('free')
    expect(closed(host)).toBe(true)
    await vi.waitFor(() => expect(hint(host).text()).toMatch(/^Start opens again in (19|20) seconds\.$/))
    // The wait ticks, so it stands outside the alert.
    expect(problem(host).find('[data-test="start-hint"]').exists()).toBe(false)
  })

  it.each([
    [
      'VisitorLimit',
      'That is enough drama from you for this hour.',
      1500,
      'Your runs of this hour are used up',
      '25 minutes',
    ],
    [
      'ScenarioLimit',
      'This scenario has had its share of today. The others are still fresh.',
      5 * 3600,
      'This scenario is done for today',
      '5 hours',
    ],
    [
      'DailyLimit',
      'The stage is closed for today. Even anvils need rest.',
      2 * 3600,
      'The stage is closed for today',
      '2 hours',
    ],
  ])('has its own sentence and wait for the limit %s', async (code, detail, seconds, title, wait) => {
    server.use(limit(code, detail, seconds))
    const { host } = await openAsMember()

    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(problem(host).exists()).toBe(true))

    expect(problem(host).attributes('data-code')).toBe(code)
    expect(problem(host).text()).toContain(title)
    expect(problem(host).text()).toContain(`${detail} The Director asks for ${wait}.`)
    expect(closed(host)).toBe(true)
    await vi.waitFor(() => expect(hint(host).text()).toBe(`Start opens again in ${wait}.`))
  })

  it('closes Start only for the scenario that had its share of the day: the others are still fresh', async () => {
    server.use(
      limit('ScenarioLimit', 'This scenario has had its share of today. The others are still fresh.', 9 * 3600),
    )
    const first = await openAsMember()
    await press(first.host, '[data-test="start"]')
    await vi.waitFor(() => expect(hint(first.host).text()).toBe('Start opens again in 9 hours.'))
    first.host.unmount()
    server.resetHandlers()

    // The Director's own sentence sends the visitor to the other scenarios, and there Start is open.
    const other = await open('slow-skates')
    await vi.waitFor(() => expect(closed(other.host)).toBe(false))
    expect(hint(other.host).exists()).toBe(false)
    expect(status(other.host).find('[data-test="stage-title"]').text()).toBe('The stage is free')
    other.host.unmount()

    // The scenario itself stays closed for the rest of its day.
    const again = await open('kaboom')
    await vi.waitFor(() => expect(closed(again.host)).toBe(true))
    expect(hint(again.host).text()).toBe('Start opens again in 9 hours.')
  })

  it('closes every Start for a limit of the visitor or of the stage', async () => {
    server.use(limit('VisitorLimit', 'That is enough drama from you for this hour.', 1500))
    const first = await openAsMember()
    await press(first.host, '[data-test="start"]')
    await vi.waitFor(() => expect(closed(first.host)).toBe(true))
    first.host.unmount()
    server.resetHandlers()

    const other = await open('slow-skates')
    await vi.waitFor(() => expect(hint(other.host).exists()).toBe(true))
    expect(closed(other.host)).toBe(true)
    expect(hint(other.host).text()).toBe('Start opens again in 25 minutes.')
  })

  it('says in the Director’s words that the platform is not there', async () => {
    mockHooks().failNextStart('PlatformUnavailable')
    const { host } = await openAsMember()

    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(problem(host).exists()).toBe(true))

    expect(problem(host).attributes('data-code')).toBe('PlatformUnavailable')
    expect(problem(host).text()).toContain('The Director cannot play right now')
    expect(problem(host).text()).toContain('The Director has no key to the platform, so nothing can be played.')
    // Nobody was signed out, and Start can be pressed again.
    expect(useSessionStore().isSignedIn).toBe(true)
    expect(closed(host)).toBe(false)
  })

  it('says that the scenario rests', async () => {
    mockHooks().failNextStart('ScenarioUnavailable')
    const { host } = await openAsMember()

    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(problem(host).exists()).toBe(true))

    expect(problem(host).attributes('data-code')).toBe('ScenarioUnavailable')
    expect(problem(host).text()).toContain('This scenario rests')
    expect(problem(host).text()).toContain(
      'The platform turned a write of this scenario down. It rests until the Director starts again.',
    )
  })

  it('says that the sign-in is gone, and Start then leads to the wizard', async () => {
    const { host, router } = await openAsMember()
    // The session ended behind the page: the mock no longer knows the visitor.
    setMockState('signed-out')

    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(problem(host).exists()).toBe(true))

    expect(problem(host).attributes('data-code')).toBe('Unauthorized')
    expect(problem(host).text()).toContain('The Director wants to see a sign-in')
    expect(problem(host).text()).toContain('Sign in first. The stage door has a list.')
    expect(useSessionStore().status).toBe('signedOut')
    expect(useSessionStore().notice).toBe('sessionEnded')

    await vi.waitFor(() => expect(hint(host).text()).toContain('Starting needs an account.'))
    await press(host, '[data-test="start"]')
    expect(router.currentRoute.value.fullPath).toBe('/?step=account&then=/scenarios/kaboom')
  })

  it('says so when the Director does not answer a start', async () => {
    server.use(http.post(`${director}/api/runs`, () => HttpResponse.error()))
    const { host } = await openAsMember()

    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(problem(host).exists()).toBe(true))

    expect(problem(host).attributes('data-code')).toBe('Unreachable')
    expect(problem(host).text()).toContain('The Director does not answer')
    expect(phase(host)).toBe('free')
  })

  it('lets the visitor close the notice, and drops it with the next start', async () => {
    mockHooks().failNextStart('PlatformUnavailable')
    const { host } = await openAsMember()

    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(problem(host).exists()).toBe(true))
    await problem(host).find('button').trigger('click')
    await settle()
    expect(problem(host).exists()).toBe(false)

    mockHooks().failNextStart('PlatformUnavailable')
    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(problem(host).exists()).toBe(true))
    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(phase(host)).toBe('applying'))
    expect(problem(host).exists()).toBe(false)
  })

  it('shows the Director’s words when it will not put a run back', async () => {
    const { host } = await openAsMember()
    await pressStart(host)
    await at(700)

    server.use(
      http.post(`${director}/api/runs/:id/restore`, () =>
        HttpResponse.json(
          {
            type: 'about:blank',
            title: 'Forbidden',
            status: 403,
            code: 'NotYours',
            detail: `That run is somebody else's. Only they can put it back early.`,
          },
          { status: 403, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    await press(host, '[data-test="put-back"]')
    await vi.waitFor(() => expect(problem(host).exists()).toBe(true))

    expect(problem(host).attributes('data-code')).toBe('NotYours')
    expect(problem(host).text()).toContain('Not your run')
    expect(problem(host).text()).toContain(`That run is somebody else's. Only they can put it back early.`)
    expect(phase(host)).toBe('applied')
  })
})

describe('a run that fails', () => {
  it('shows the step that the platform turned down, and that everything is put back', async () => {
    mockHooks().failNextRun()
    const { host } = await openAsMember()

    await pressStart(host)
    await at(650)

    // The restore of the failed step is still on its way.
    expect(phase(host)).toBe('restoring')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('The run failed')
    expect(status(host).text()).toContain('The platform turned this write down, so the run stopped.')
    expect(status(host).text()).toContain('The Director puts back what was written.')
    expect(step(host, 'prefix').attributes('data-mark')).toBe('failed')
    expect(step(host, 'prefix').find('[data-test="step-mark"]').text()).toBe('Failed')
    expect(
      step(host, 'prefix')
        .findAll('[data-test="step-answer"] li')
        .map((fact) => fact.text()),
    ).toEqual(['Status 422 UnprocessableEntity', '180 ms', '1 attempt'])
    expect(putBack(host).attributes('aria-disabled')).toBe('true')

    await at(1500)
    expect(phase(host)).toBe('failed')
    expect(status(host).text()).toContain('Everything that was written is put back.')
    expect(marks(host)['rocket-skates']).toBe('idle')
    expect(start(host).text()).toBe('Start again')
    expect(closed(host)).toBe(false)
    // Said once, although the run was seen failed twice: while it was put back, and after.
    expect(spoken().filter((sentence) => sentence.includes('the run failed'))).toEqual([
      'Rename the tickets: the run failed. The platform turned this write down, so the run stopped.',
    ])
  })
})

describe('a run that could not be put back', () => {
  it('says so, and that the Director tries again', async () => {
    const { host } = await openAsMember()
    await pressStart(host)
    const id = useStageStore().run!.id

    // The mock never fails a restore, so the Director's answer is written by hand: the run ended as Failed, and
    // nothing says when it was put back.
    server.use(
      http.get(`${director}/api/stage`, () =>
        HttpResponse.json(
          stageOf((stage) => {
            stage.live = true
            stage.recent = [
              runOf({
                id,
                state: 'Failed',
                restoring: false,
                restoredAt: null,
                error: { step: null, code: 'RestoreRejected', message: 'The platform turned the restore down.' },
              }),
            ]
          }),
        ),
      ),
    )
    await useStageStore().refresh()
    await settle()

    expect(phase(host)).toBe('failed')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('The run failed')
    expect(status(host).find('[data-test="stage-text"]').text()).toBe(
      'The platform turned the restore down. Not everything could be put back. The Director tries again when it starts next.',
    )
    expect(start(host).text()).toBe('Start again')
  })
})

describe('a run that failed before its first write', () => {
  it('says that no step was sent, not that the stage was left changed', async () => {
    const { host } = await openAsMember()
    await pressStart(host)
    const id = useStageStore().run!.id

    // As the Director answers when the platform did not answer its check of the stage: the run failed, no step was
    // sent, and nothing was put back because nothing was written.
    server.use(
      http.get(`${director}/api/stage`, () =>
        HttpResponse.json(
          stageOf((stage) => {
            stage.recent = [
              runOf({
                id,
                state: 'Failed',
                restoring: false,
                appliedAt: null,
                restoresAt: null,
                restoredAt: null,
                steps: [{ id: 'prefix', outcome: 'Accepted', state: 'Pending', apply: null, restore: null }],
                error: {
                  step: null,
                  code: 'PlatformUnavailable',
                  message: 'The platform did not answer in time, so the run stopped.',
                },
              }),
            ]
          }),
        ),
      ),
    )
    await useStageStore().refresh()
    await settle()

    expect(phase(host)).toBe('failed')
    expect(step(host, 'prefix').attributes('data-mark')).toBe('pending')
    expect(status(host).find('[data-test="stage-text"]').text()).toBe(
      'The platform did not answer in time, so the run stopped. No step was sent, so this run changed nothing.',
    )
    expect(status(host).text()).not.toContain('could be put back')
  })
})

describe('a scenario that cannot be played', () => {
  /** The catalog as the Director answers it when it rests some of its scenarios, or all of them. */
  const resting = (reason: string, rests: (id: string) => boolean) =>
    http.get(`${director}/api/scenarios`, () =>
      HttpResponse.json({
        stage: { organization: 'fourth-wall', project: 'toons-and-tyrants', view: 'stage' },
        scenarios: catalog().map((scenario) =>
          rests(scenario.id) ? { ...scenario, available: false, unavailable: reason } : scenario,
        ),
        now: new Date().toISOString(),
      }),
    )

  it('says once how long it rests, and that the others still play', async () => {
    const reason = 'The platform turned a write of this scenario down. It rests until the Director starts again.'
    server.use(resting(reason, (id) => id === 'kaboom'))
    await bootMockSession()
    const { host } = await open()

    // The Director says how long. The page adds only what the Director does not: where to go meanwhile.
    expect(status(host).find('[data-test="stage-text"]').text()).toBe(`${reason} The other scenarios still play.`)
  })

  it('does not send the visitor to the other scenarios when none of them plays', async () => {
    const reason = 'The platform no longer lets the Director write, so nothing can be played.'
    server.use(resting(reason, () => true))
    await bootMockSession()
    const { host } = await open()

    expect(status(host).find('[data-test="stage-title"]').text()).toBe('This scenario rests')
    expect(status(host).find('[data-test="stage-text"]').text()).toBe(reason)
    expect(closed(host)).toBe(true)
  })

  it('opens again when the Director is back: every page that opens asks while a scenario rests', async () => {
    let reads = 0
    const reason = 'The platform no longer lets the Director write, so nothing can be played.'
    server.use(
      http.get(`${director}/api/scenarios`, () => {
        reads++
        return HttpResponse.json({
          stage: { organization: 'fourth-wall', project: 'toons-and-tyrants', view: 'stage' },
          // The operator fixed the key after the first read, and the Director started again.
          scenarios: catalog().map((scenario) =>
            reads === 1 ? { ...scenario, available: false, unavailable: reason } : scenario,
          ),
          now: new Date().toISOString(),
        })
      }),
    )
    await bootMockSession()
    const first = await open()
    expect(closed(first.host)).toBe(true)
    first.host.unmount()

    // The visitor moves on to another scenario. Nothing they could press would have asked the Director again.
    const next = await open('slow-skates')
    await vi.waitFor(() => expect(closed(next.host)).toBe(false))
    expect(status(next.host).find('[data-test="stage-title"]').text()).toBe('The stage is free')
    expect(reads).toBe(2)
    next.host.unmount()

    // With every scenario back, the catalog is kept again.
    await open('kaboom')
    expect(reads).toBe(2)
  })

  it('rests with the Director’s reason, and keeps Start closed', async () => {
    const reason = 'The platform turned a write of this scenario down. It rests until the Director starts again.'
    server.use(
      http.get(`${director}/api/scenarios`, () =>
        HttpResponse.json({
          stage: { organization: 'fourth-wall', project: 'toons-and-tyrants', view: 'stage' },
          scenarios: catalog().map((scenario) =>
            scenario.id === 'kaboom' ? { ...scenario, available: false, unavailable: reason } : scenario,
          ),
          now: new Date().toISOString(),
        }),
      ),
    )
    await bootMockSession()
    const { host } = await open()

    expect(status(host).find('[data-test="stage-title"]').text()).toBe('This scenario rests')
    expect(status(host).text()).toContain(reason)
    expect(closed(host)).toBe(true)

    await press(host, '[data-test="start"]')
    expect(useStageStore().run).toBeUndefined()
  })

  it('says that the catalog has no such scenario', async () => {
    const mounted = await mountInApp(ScenarioStage, {
      props: { scenarioId: 'anvil-rain' },
      path: '/scenarios/anvil-rain',
    })
    const { host } = mounted
    await vi.waitFor(() => expect(host.find('[data-test="scenario-missing"]').exists()).toBe(true))

    expect(host.find('[data-test="scenario-missing"] h2').text()).toBe('No such scenario')
    expect(host.text()).toContain('The catalog is short, and "anvil-rain" is not in it.')
    expect(host.find('[data-test="scenario-missing"] a').attributes('href')).toBe('/scenarios')
    expect(player(host).attributes('data-scenario')).toBe('anvil-rain')
    expect(start(host).exists()).toBe(false)
  })

  it('renders an id of the address as text', async () => {
    const id = '<img src=x onerror=alert(1)>'
    const { host } = await mountInApp(ScenarioStage, { props: { scenarioId: id }, path: '/scenarios/x' })
    await vi.waitFor(() => expect(host.find('[data-test="scenario-missing"]').exists()).toBe(true))

    expect(host.text()).toContain(`"${id}" is not in it.`)
    expect(host.find('img').exists()).toBe(false)
  })

  it('offers another try when the catalog did not come', async () => {
    server.use(http.get(`${director}/api/scenarios`, () => HttpResponse.error()))
    const { host } = await mountInApp(ScenarioStage, { props: { scenarioId: 'kaboom' }, path: '/scenarios/kaboom' })
    await vi.waitFor(() => expect(host.find('[role="alert"]').exists()).toBe(true))

    expect(host.find('[role="alert"]').text()).toContain('The catalog did not come')
    expect(start(host).exists()).toBe(false)

    server.resetHandlers()
    const retry = host.findAll('button').find((button) => button.text() === 'Retry')!
    await retry.trigger('click')
    await vi.waitFor(() => expect(start(host).exists()).toBe(true))
    expect(host.find('[data-test="scenario-title"]').text()).toBe('Rename the tickets')
  })
})

describe('a Director that does not answer', () => {
  it('says so in place of the stage, and asks again on demand', async () => {
    server.use(http.get(`${director}/api/stage`, () => HttpResponse.error()))
    await bootMockSession()
    const { host } = await mountInApp(ScenarioStage, { props: { scenarioId: 'kaboom' }, path: '/scenarios/kaboom' })
    await vi.waitFor(() => expect(host.find('[data-test="stage-retry"]').exists()).toBe(true))

    expect(phase(host)).toBe('asking')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe(
      'The Director does not answer, so nothing can be started.',
    )
    expect(closed(host)).toBe(true)

    server.resetHandlers()
    await press(host, '[data-test="stage-retry"]')
    await vi.waitFor(() => expect(phase(host)).toBe('free'))
    expect(host.find('[data-test="stage-retry"]').exists()).toBe(false)
  })

  it('says that the Director is waking up when the stage takes its time', async () => {
    let answer: (() => void) | undefined
    server.use(
      http.get(`${director}/api/stage`, async () => {
        await new Promise<void>((resolve) => {
          answer = resolve
        })
        return HttpResponse.json(stageOf())
      }),
    )
    const { host } = await mountInApp(ScenarioStage, { props: { scenarioId: 'kaboom' }, path: '/scenarios/kaboom' })
    await vi.waitFor(() => expect(status(host).exists()).toBe(true))
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('Asking the Director about the stage…')

    // Two seconds without an answer: a Director that scaled to zero takes ten to thirty.
    await vi.waitFor(
      () =>
        expect(status(host).find('[data-test="stage-title"]').text()).toBe(
          'The Director is waking up. Give it half a minute.',
        ),
      { timeout: 4000 },
    )

    answer!()
    await vi.waitFor(() => expect(phase(host)).toBe('free'))
  })

  it('keeps the last stage and says that it is old when a later poll fails', async () => {
    const { host } = await openAsMember()

    server.use(http.get(`${director}/api/stage`, () => HttpResponse.error()))
    await useStageStore().refresh()
    await settle()

    expect(phase(host)).toBe('free')
    expect(host.find('[data-test="stage-stale"]').text()).toBe(
      'The Director did not answer the last time. This is the stage as it last was.',
    )
  })
})

describe('while the updates are paused', () => {
  it('pauses and resumes from the effect, as on the page of an application', async () => {
    const { host } = await openAsMember()
    const pause = () => host.find('[data-test="pause-updates"]')

    expect(pause().text()).toBe('Pause updates')
    expect(useStageStore().polling).toBe(true)

    await press(host, '[data-test="pause-updates"]')
    expect(useActivityStore().paused).toBe(true)
    expect(useStageStore().polling).toBe(false)
    expect(pause().text()).toBe('Resume updates')
    expect(host.find('[data-test="stage-paused"]').exists()).toBe(true)

    await press(host, '[data-test="pause-updates"]')
    expect(useStageStore().polling).toBe(true)
    expect(host.find('[data-test="stage-paused"]').exists()).toBe(false)
  })

  it('says that the stage may have moved on, and goes on with Start', async () => {
    const { host } = await openAsMember()

    useActivityStore().pause()
    await settle()
    expect(host.find('[data-test="stage-paused"]').text()).toBe('Updates are paused, so the stage may have moved on.')

    // Start is the visitor being there: the pause ends with it.
    await press(host, '[data-test="start"]')
    await vi.waitFor(() => expect(phase(host)).toBe('applying'))
    expect(useActivityStore().paused).toBe(false)
    expect(host.find('[data-test="stage-paused"]').exists()).toBe(false)
  })
})

describe('a pause before the stage ever answered', () => {
  it('says that the stage is not asked, in place of a spinner that would never end', async () => {
    useActivityStore().pause()
    const { host } = await mountInApp(ScenarioStage, { props: { scenarioId: 'kaboom' }, path: '/scenarios/kaboom' })
    await vi.waitFor(() => expect(status(host).exists()).toBe(true))

    expect(phase(host)).toBe('asking')
    expect(status(host).find('[data-test="stage-title"]').text()).toBe('Updates are paused, so the stage is not asked.')

    useActivityStore().resume()
    await vi.waitFor(() => expect(phase(host)).toBe('free'))
  })
})

describe('the player of the wizard', () => {
  it('plays the first scenario of the catalog in place, under the heading of the step', async () => {
    await bootMockSession()
    const { host } = await openWizard()

    expect(player(host).attributes('data-scenario')).toBe('kaboom')
    // The step of the wizard has the h2: the player and its parts follow below it.
    expect(host.find('h2').exists()).toBe(false)
    expect(host.find('[data-test="scenario-header"] h3').text()).toBe('Rename the tickets')
    expect(host.find('[data-pane="script"] h3').text()).toBe('The script')
    expect(host.find('[data-pane="effect"] h3').text()).toBe('The effect')
    expect(step(host, 'prefix').find('h4').exists()).toBe(true)
    expect(card(host, rocketSkates).find('h4').text()).toBe('BoomDesk for Rocket Skates')
  })

  it('shows the catalog above the player, with the scenario that plays below marked', async () => {
    await bootMockSession()
    const { host } = await openWizard()

    const compact = host.find('[data-test="scenario-catalog"]')
    expect(compact.attributes('data-compact')).toBe('true')
    const entries = compact.findAll('[data-test="scenario-card"]')
    expect(entries.map((entry) => entry.attributes('data-scenario'))).toEqual(catalog().map((scenario) => scenario.id))
    expect(entries[0]!.attributes('aria-current')).toBe('true')
    expect(entries[0]!.find('[data-test="plays-here"]').text()).toBe('In the player below')
    expect(entries[1]!.attributes('aria-current')).toBeUndefined()
    expect(entries[1]!.find('a').attributes('href')).toBe('/scenarios/slow-skates')
  })

  it('leads on to the next scenario, and has no way back to itself', async () => {
    await bootMockSession()
    const { host } = await openWizard()

    expect(host.find('[data-test="next-scenario"]').attributes('href')).toBe('/scenarios/slow-skates')
    expect(host.find('[data-test="to-wizard"]').exists()).toBe(false)
  })

  it('sends a visitor without an account to step 2 and back to the last step', async () => {
    setMockState('signed-out')
    await bootMockSession()
    const { host, router } = await openWizard()

    await press(host, '[data-test="start"]')

    // The way back is the last step itself.
    expect(router.currentRoute.value.fullPath).toBe('/?step=account&then=/%3Fstep%3Dscenarios')
    expect(router.currentRoute.value.query['then']).toBe('/?step=scenarios')
  })

  it('plays the scenario where it stands', async () => {
    await bootMockSession()
    const { host, router } = await openWizard()
    await vi.waitFor(() => expect(closed(host)).toBe(false))

    await pressStart(host)
    await at(3400)

    expect(phase(host)).toBe('applied')
    expect(marks(host)['rocket-skates']).toBe('noticed')
    expect(router.currentRoute.value.fullPath).toBe('/?step=scenarios')
    // The catalog above says what is on stage.
    expect(host.find('[data-test="scenario-card"][data-scenario="kaboom"] [data-test="on-stage"]').text()).toBe(
      'On stage',
    )
  })
})

describe('the player on a phone', () => {
  beforeEach(() => {
    // Narrower than Tailwind's lg: the two parts are tabs.
    vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener: () => {}, removeEventListener: () => {} }))
  })

  const tabs = (host: VueWrapper) => host.findAll('[role="tab"]')
  const selected = (host: VueWrapper) =>
    tabs(host)
      .find((tab) => tab.attributes('aria-selected') === 'true')!
      .text()

  it('shows the script and the effect as two tabs, the script first', async () => {
    const { host } = await openAsMember()

    expect(host.find('[data-test="scenario-panes"]').attributes('data-layout')).toBe('tabs')
    expect(host.find('[role="tablist"]').exists()).toBe(true)
    expect(tabs(host).map((tab) => tab.text())).toEqual(['The script', 'The effect'])
    expect(selected(host)).toBe('The script')
    expect(host.find('[data-test="scenario-script"]').exists()).toBe(true)
    expect(host.find('[data-test="scenario-effect"]').exists()).toBe(false)
    // The parts keep their headings for a screen reader.
    expect(host.find('[data-pane="script"] h2').text()).toBe('The script')
  })

  it('opens the effect with Start, and counts the changed values on its tab', async () => {
    const { host } = await openAsMember()

    await pressStart(host)
    await vi.waitFor(() => expect(selected(host)).toContain('The effect'))
    expect(host.find('[data-test="scenario-effect"]').exists()).toBe(true)
    expect(host.find('[data-test="changed-count"]').exists()).toBe(false)

    await at(3400)
    expect(marks(host)['rocket-skates']).toBe('noticed')
    expect(host.find('[data-test="changed-count"]').text()).toBe('4')
    expect(tabs(host)[1]!.text()).toBe('The effect4values changed')

    // The script is one tab away, with what came back.
    await tabs(host)[0]!.trigger('mousedown')
    await tabs(host)[0]!.trigger('click')
    await settle()
    expect(selected(host)).toBe('The script')
    expect(step(host, 'prefix').find('[data-test="step-mark"]').text()).toBe('Done')
  })

  it('opens the effect for a visitor who arrives while the scenario plays', async () => {
    expect(startMockRun('kaboom', 'other', t0 - 10_000).ok).toBe(true)
    await bootMockSession()
    const { host } = await open()

    expect(selected(host)).toContain('The effect')
    expect(marks(host)['rocket-skates']).toBe('noticed')
    expect(host.find('[data-test="changed-count"]').text()).toBe('4')
  })

  it('stays on the script while another scenario plays', async () => {
    expect(startMockRun('gravity-on', 'other', t0 - 10_000).ok).toBe(true)
    await bootMockSession()
    const { host } = await open()

    expect(phase(host)).toBe('busy')
    expect(selected(host)).toBe('The script')
  })

  it('turns into two columns when the screen gets wide', async () => {
    let widen: ((event: { matches: boolean }) => void) | undefined
    vi.stubGlobal('matchMedia', () => ({
      matches: false,
      addEventListener: (_type: string, listener: (event: { matches: boolean }) => void) => {
        widen = listener
      },
      removeEventListener: () => {},
    }))
    const { host } = await openAsMember()
    expect(host.find('[data-test="scenario-panes"]').attributes('data-layout')).toBe('tabs')

    // The phone is turned, or the window is made wider.
    widen!({ matches: true })
    await settle()

    expect(host.find('[data-test="scenario-panes"]').attributes('data-layout')).toBe('columns')
    expect(host.find('[role="tablist"]').exists()).toBe(false)
    expect(host.find('[data-test="scenario-script"]').exists()).toBe(true)
    expect(host.find('[data-test="scenario-effect"]').exists()).toBe(true)
  })

  it('stays on the script when Start only leads to the wizard', async () => {
    setMockState('signed-out')
    await bootMockSession()
    const { host } = await open()

    await press(host, '[data-test="start"]')

    expect(selected(host)).toBe('The script')
  })
})
