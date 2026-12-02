import { afterEach, describe, expect, it, vi } from 'vitest'
import type { DOMWrapper, VueWrapper } from '@vue/test-utils'
import { http, HttpResponse } from 'msw'
import HrApp from '@/components/apps/hr/HrApp.vue'
import { startMockRun } from '@/mock/stage'
import { useAnnouncerStore } from '@/stores/announcer'
import { useAppFeedStore } from '@/stores/app-feeds'
import { tenantsOf } from '../../../answers'
import { mountInApp, settle } from '../../../helpers'
import { mockConfig, mockHooks, useMockBackends } from '../../../mock-backends'

// The page of ToonDayHR and HammockHR on the mock backends: what a visitor sees of a tenant's configuration, what the
// two actions come to, and that the page follows the platform from poll to poll without a reload.

const server = useMockBackends()

const anvilLogistics = 'exe.acme.hr.anvil-logistics'
const rocketSkates = 'exe.acme.hr.rocket-skates'
const tunnelPainting = 'exe.acme.hr.tunnel-painting'
const talentAcquisition = 'exe.globex.hr.talent-acquisition'

afterEach(() => {
  vi.useRealTimers()
})

type Host = VueWrapper

async function openHr(tenant?: string) {
  const mounted = await mountInApp(HrApp, { path: tenant ? `/apps/hr?tenant=${tenant}` : '/apps/hr' })
  await vi.waitFor(() => expect(mounted.host.find('[data-test="tenant-band"]').exists()).toBe(true))
  await settle()
  return mounted
}

/** What the page said in the live region of the layout, which is in the page before any answer. */
const spoken = () => useAnnouncerStore().messages.map((message) => message.text)
/** No live region around a block: one that comes into the page with its text is skipped by some screen readers. */
const liveRegionOf = (block: DOMWrapper<Element>) =>
  block.element.closest('[aria-live], [role="status"], [role="log"], [role="alert"]')

const roster = (host: Host) => host.find('[data-test="hr-roster"]')
const desk = (host: Host) => host.find('[data-test="hr-leave"]')
const card = (host: Host, employee: string) => host.find(`[data-test="employee"][data-employee="${employee}"]`)
const hearts = (host: Host, employee: string) => card(host, employee).find('[data-test="hearts"]')
const reportButton = (host: Host, employee: string) => card(host, employee).find('[data-test="report-incident"]')
/** A fact of the page by the path of its setting, inside a panel. */
const fact = (panel: DOMWrapper<Element>, path: string) => panel.find(`[data-setting="${path}"]`)
const factValue = (panel: DOMWrapper<Element>, path: string) =>
  fact(panel, path).find('[data-test="fact-value"]').text()
const meter = (host: Host) => host.find('[data-test="reconstitution-meter"]')
/** The methods of the tenant among the facts of the roster; the answer of an incident names one too. */
const methods = (host: Host) => host.find('[data-test="methods"]')

/** Reports an incident and waits for the application's answer in the employee's card. */
async function report(host: Host, employee: string): Promise<DOMWrapper<Element>> {
  // The click holds every button at once; the answer is there when they are free again.
  await reportButton(host, employee).trigger('click')
  await vi.waitFor(() => {
    expect(host.find('[data-test="report-incident"][disabled]').exists()).toBe(false)
    expect(card(host, employee).find('[data-test="incident-result"], [data-test="act-notice"]').exists()).toBe(true)
  })
  await settle()
  return card(host, employee)
}

/** Picks an employee and a number of days at the leave desk, asks, and waits for the answer. */
async function requestLeave(host: Host, employee: number, days: number): Promise<DOMWrapper<Element>> {
  const form = desk(host).find('[data-test="leave-form"]')
  await form.find('[data-test="leave-employee"]').findAll('[role="radio"]')[employee]!.trigger('click')
  await form.find('[data-test="leave-days"]').findAll('[role="radio"]')[days]!.trigger('click')
  await settle()
  await form.trigger('submit')
  await vi.waitFor(() => {
    expect(desk(host).find('[data-test="request-leave"]').attributes('disabled')).toBeUndefined()
    expect(desk(host).find('[data-test="leave-result"], [data-test="act-notice"]').exists()).toBe(true)
  })
  await settle()
  return desk(host)
}

/** Asks the application for its tenants now, as the next poll would. */
async function poll(): Promise<void> {
  await useAppFeedStore().feed('hr').refresh()
  await settle()
}

/** Another visitor starts a scenario, and the application reads the platform a moment later. */
async function play(scenario: string): Promise<void> {
  expect(startMockRun(scenario, 'other', Date.now()).ok).toBe(true)
  vi.setSystemTime(Date.now() + 6000)
  await poll()
}

describe('ToonDayHR', () => {
  it('shows the roster of the Department: four cards, each with a name, a role and nine hearts', async () => {
    const { host } = await openHr()

    expect(roster(host).find('h3').text()).toBe('The roster')
    expect(roster(host).text()).toContain('Four employees of Anvil Logistics. Every incident costs one of them a life.')

    const cards = roster(host).findAll('[data-test="employee"]')
    expect(cards.map((entry) => [entry.find('h4').text(), entry.find('h4 + p').text()])).toEqual([
      ['Ann Vill', 'Senior Anvil Rigger'],
      ['Luke Downe', 'Ledge Inspector'],
      ['Miles Below', 'Canyon Floor Surveyor'],
      ['Hugo First', 'Drop Zone Volunteer'],
    ])

    for (const entry of cards) {
      const row = entry.find('[data-test="hearts"]')
      expect(row.attributes('data-lives')).toBe('9')
      expect(row.attributes('data-left')).toBe('9')
      expect(row.findAll('[data-heart="whole"]')).toHaveLength(9)
      expect(row.findAll('[data-heart="lost"]')).toHaveLength(0)
      // The count stands in words beside the row, which is decoration.
      expect(row.find('[data-test="lives"]').text()).toBe('9 of 9 lives left')
      expect(row.find('[aria-hidden="true"]').findAll('svg')).toHaveLength(9)
      expect(entry.find('[data-test="report-incident"]').attributes('aria-label')).toBe(
        `Report an incident for ${entry.find('h4').text()}`,
      )
    }

    // The initials sit on the brand color of the Company, as a fill.
    expect(cards[0]!.find('[data-brand]').attributes('data-brand')).toBe('#e8412c')
    expect(cards[0]!.find('[data-brand]').text()).toBe('AV')
  })

  it('says beside each part which setting decides it', async () => {
    const { host } = await openHr()

    expect(factValue(roster(host), 'survival.livesPerEmployee')).toBe('9')
    expect(fact(roster(host), 'survival.livesPerEmployee').find('[data-test="path"]').text()).toBe(
      'survival.livesPerEmployee',
    )
    expect(meter(host).attributes('data-setting')).toBe('reconstitution.maxPerDay')
    expect(meter(host).find('[data-test="meter-count"]').text()).toBe('0 of 3')
    expect(factValue(roster(host), 'survival.enabled')).toBe('on')
    expect(factValue(roster(host), 'survival.alertAfterLosses')).toBe('3 losses')
    expect(factValue(roster(host), 'survival.alertChannel')).toBe('#anvils-overhead')
    expect(factValue(roster(host), 'survival.resetCycle')).toBe('per-episode')
    expect(factValue(roster(host), 'reconstitution.requiresForm')).toBe('TD-7 (Flattened)')

    expect(methods(host).attributes('data-setting')).toBe('reconstitution.methods')
    expect(methods(host).text()).toContain('accordion-shake · next')
    expect(methods(host).text()).toContain('inflate-with-bicycle-pump')
    expect(methods(host).findAll('[data-next="true"]')).toHaveLength(1)

    // The leave of a year, as the configuration adds it up.
    expect(factValue(desk(host), 'leave.baseDays')).toBe('20 days')
    expect(factValue(desk(host), 'leave.bonusDays')).toBe('7 days')
    expect(factValue(desk(host), 'leave.totalDays')).toBe('27 days')
    expect(factValue(desk(host), 'leave.carryOver')).toBe('yes')
    expect(desk(host).find('[data-test="leave-sum"]').text()).toMatch(/Base.*\+ bonus.*= total/)

    const policy = host.find('[data-test="hr-policy"]')
    expect(factValue(policy, 'payroll.cycle')).toBe('monthly')
    expect(factValue(policy, 'payroll.payday')).toBe('day 25 of the month')
    expect(factValue(policy, 'payroll.currency')).toBe('USD')
    expect(factValue(policy, 'reviews.frequency')).toBe('after-every-incident')
    expect(factValue(policy, 'onboarding.durationDays')).toBe('14 days')
    expect(factValue(policy, 'seats')).toBe('43')
    expect(factValue(policy, 'riskProfile')).toBe('high')
    expect(fact(policy, 'onboarding.checklist').text()).toContain('3 items')
    expect(fact(policy, 'onboarding.checklist').text()).toMatch(/contract.*badge.*laptop/)

    // ToonDayHR has no perks to show.
    expect(host.find('[data-test="hr-perks"]').exists()).toBe(false)
    // Nothing has changed yet, so nothing is marked.
    expect(host.find('[data-test="app-main"]').find('[data-marked="true"]').exists()).toBe(false)
  })

  it('invites to a first incident and a first request before anything happened', async () => {
    const { host } = await openHr()

    expect(host.find('[data-test="roster-empty"]').text()).toBe(
      'Nobody has needed a reconstitution yet. Report an incident to see how it goes.',
    )
    expect(host.find('[data-test="leave-empty"]').text()).toBe('No requests yet. The calendar is suspiciously empty.')
    expect(host.find('[data-test="incident-result"]').exists()).toBe(false)
    expect(host.find('[data-test="act-notice"]').exists()).toBe(false)
  })

  it('takes a life at an incident, and names the method and the form of the reconstitution', async () => {
    const { host } = await openHr()

    const ann = await report(host, 'ann-vill')

    expect(hearts(host, 'ann-vill').attributes('data-left')).toBe('8')
    expect(hearts(host, 'ann-vill').findAll('[data-heart="whole"]')).toHaveLength(8)
    expect(hearts(host, 'ann-vill').findAll('[data-heart="lost"]')).toHaveLength(1)
    expect(hearts(host, 'ann-vill').find('[data-test="lives"]').text()).toBe('8 of 9 lives left')
    // Nobody else was hurt.
    expect(hearts(host, 'luke-downe').attributes('data-left')).toBe('9')

    const result = ann.find('[data-test="incident-result"]')
    expect(result.text()).toContain('Ann Vill lost a life. 8 of 9 left.')
    // The block came into the page with its text, so the page says the answer in the region of the layout.
    expect(liveRegionOf(result)).toBeNull()
    expect(spoken()).toEqual([
      'Ann Vill lost a life. 8 of 9 left. Shaken back into shape. May play a faint tune when walking.',
    ])
    expect(result.find('[data-test="incident-message"]').text()).toBe(
      'Shaken back into shape. May play a faint tune when walking.',
    )
    expect(result.find('[data-test="incident-method"]').text()).toContain('accordion-shake')
    expect(result.find('[data-test="incident-method"]').text()).toContain('reconstitution.methods')
    expect(result.find('[data-test="incident-form"]').text()).toContain('TD-7 (Flattened)')
    expect(result.find('[data-test="incident-form"]').text()).toContain('reconstitution.requiresForm')
    // One loss is no alert in Anvil Logistics.
    expect(result.find('[data-test="incident-alert"]').exists()).toBe(false)

    // The day's count moved, the next method is the second one, and the invitation is gone.
    expect(meter(host).find('[data-test="meter-count"]').text()).toBe('1 of 3')
    expect(meter(host).attributes('data-used')).toBe('1')
    expect(methods(host).find('[data-next="true"]').text()).toContain('inflate-with-bicycle-pump')
    expect(host.find('[data-test="roster-empty"]').exists()).toBe(false)
  })

  it('posts an alert to the channel of the Department once the losses reach its number', async () => {
    // Rocket Skates hears of it after two losses.
    const { host } = await openHr(rocketSkates)
    expect(factValue(roster(host), 'survival.alertAfterLosses')).toBe('2 losses')

    const first = await report(host, 'axel-rate')
    expect(first.find('[data-test="incident-alert"]').exists()).toBe(false)

    const second = await report(host, 'axel-rate')
    await vi.waitFor(() => expect(second.find('[data-test="incident-alert"]').exists()).toBe(true))

    const alert = second.find('[data-test="incident-alert"]')
    expect(alert.text()).toContain('Alert posted to #skates-launch-log')
    expect(alert.text()).toContain('Axel Rate is down 2 lives, and this Department hears of it from 2 losses on.')
    expect(alert.findAll('[data-test="path"]').map((path) => path.text())).toEqual([
      'survival.alertAfterLosses',
      'survival.alertChannel',
    ])
    expect(second.find('[data-test="incident-result"]').attributes('data-alert')).toBe('true')
    expect(second.find('[data-test="incident-message"]').text()).toBe(
      'Inflated back to regulation size. Please keep away from cacti.',
    )
    expect(hearts(host, 'axel-rate').find('[data-test="lives"]').text()).toBe('7 of 9 lives left')
  })

  it('shows the answer of the last incident only, in the card it happened in', async () => {
    const { host } = await openHr(rocketSkates)

    await report(host, 'axel-rate')
    await report(host, 'otto-brakes')

    expect(roster(host).findAll('[data-test="incident-result"]')).toHaveLength(1)
    expect(card(host, 'otto-brakes').find('[data-test="incident-result"]').text()).toContain('Otto Brakes lost a life.')
    expect(card(host, 'axel-rate').find('[data-test="incident-result"]').exists()).toBe(false)
    // The hearts keep what happened.
    expect(hearts(host, 'axel-rate').attributes('data-left')).toBe('8')
  })

  it('says an answer once the buttons are free again: the focus that returns would cut it short', async () => {
    const { host } = await openHr()
    const button = reportButton(host, 'ann-vill').element as HTMLButtonElement
    const announcer = useAnnouncerStore()
    // Whether the button was still held when the page spoke.
    const heldWhenSaid: boolean[] = []
    const say = announcer.announce
    vi.spyOn(announcer, 'announce').mockImplementation((text) => {
      heldWhenSaid.push(button.disabled)
      say(text)
    })

    await report(host, 'ann-vill')

    // The button is held while the application is asked, and a browser takes the focus from a held button. The
    // page gives it back when the answer is there, and speaks after that.
    expect(heldWhenSaid).toEqual([false])
  })

  it("shows the application's own refusal when the day's reconstitutions are used up", async () => {
    const { host } = await openHr()

    await report(host, 'ann-vill')
    await report(host, 'luke-downe')
    await report(host, 'miles-below')
    expect(meter(host).attributes('data-full')).toBe('true')
    expect(meter(host).text()).toContain('3 of 3')
    expect(meter(host).text()).toContain('The desk takes no more today.')

    const hugo = await report(host, 'hugo-first')

    const notice = hugo.find('[data-test="act-notice"]')
    expect(notice.attributes('data-kind')).toBe('refused')
    expect(liveRegionOf(notice)).toBeNull()
    expect(spoken().at(-1)).toBe(
      'The configuration says no. The reconstitution desk has reached its limit for today. Please stay in one piece until tomorrow.',
    )
    expect(spoken()).toHaveLength(4)
    expect(notice.text()).toContain('The configuration says no')
    expect(notice.text()).toContain(
      'The reconstitution desk has reached its limit for today. Please stay in one piece until tomorrow.',
    )
    // Refused: no life was lost, and the count stays.
    expect(hearts(host, 'hugo-first').attributes('data-left')).toBe('9')
    expect(meter(host).find('[data-test="meter-count"]').text()).toBe('3 of 3')
    expect(hugo.find('[data-test="incident-result"]').exists()).toBe(false)
  })

  it('holds every button while an incident is on its way', async () => {
    const { host } = await openHr()
    let release!: () => void
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    // The application takes its time; the mock answers once the gate opens.
    server.use(
      http.post(`${mockConfig.apps.hr}/api/tenants/:key/incidents`, async () => {
        await gate
      }),
    )

    await reportButton(host, 'luke-downe').trigger('click')
    await settle()

    expect(
      roster(host)
        .findAll('[data-test="report-incident"]')
        .every((button) => button.attributes('disabled') !== undefined),
    ).toBe(true)
    expect(desk(host).find('[data-test="request-leave"]').attributes('disabled')).toBeDefined()
    expect(card(host, 'luke-downe').find('[data-test="incident-result"]').exists()).toBe(false)

    release()
    await vi.waitFor(() => expect(card(host, 'luke-downe').find('[data-test="incident-result"]').exists()).toBe(true))
    await settle()

    expect(
      roster(host)
        .findAll('[data-test="report-incident"]')
        .every((button) => button.attributes('disabled') === undefined),
    ).toBe(true)
    expect(desk(host).find('[data-test="request-leave"]').attributes('disabled')).toBeUndefined()
    expect(hearts(host, 'luke-downe').attributes('data-left')).toBe('8')
  })

  it('says that a call failed, in the card, and leaves the hearts alone', async () => {
    const { host } = await openHr()
    server.use(http.post(`${mockConfig.apps.hr}/api/tenants/:key/:action`, () => HttpResponse.error()))

    const ann = await report(host, 'ann-vill')

    expect(ann.find('[data-test="act-notice"]').attributes('data-kind')).toBe('failed')
    expect(ann.find('[data-test="act-notice"]').text()).toContain('That did not work')
    expect(ann.find('[data-test="act-notice"]').text()).toContain('ToonDayHR and HammockHR cannot be reached.')
    expect(hearts(host, 'ann-vill').attributes('data-left')).toBe('9')

    // The leave desk says the same of its own call.
    const leave = await requestLeave(host, 0, 1)
    expect(leave.find('[data-test="act-notice"]').attributes('data-kind')).toBe('failed')
    expect(leave.find('[data-test="leave-result"]').exists()).toBe(false)

    // And the next try works.
    server.resetHandlers()
    expect((await report(host, 'ann-vill')).find('[data-test="incident-result"]').exists()).toBe(true)
  })

  it('forgets the answers of one tenant when the visitor opens another', async () => {
    const { host, router } = await openHr()
    await report(host, 'ann-vill')
    await requestLeave(host, 1, 0)
    expect(host.find('[data-test="incident-result"]').exists()).toBe(true)
    expect(host.find('[data-test="leave-result"]').exists()).toBe(true)

    await router.push(`/apps/hr?tenant=${tunnelPainting}`)
    await settle()

    expect(host.find('[data-test="tenant-band"] h2').text()).toBe('ToonDayHR for Tunnel Painting R&D')
    expect(
      roster(host)
        .findAll('[data-test="employee"] h4')
        .map((name) => name.text()),
    ).toEqual(['Matt Finish', 'Perry Spective', 'Dee Tour', 'Walter Wall'])
    expect(host.find('[data-test="incident-result"]').exists()).toBe(false)
    expect(host.find('[data-test="leave-result"]').exists()).toBe(false)
    expect(factValue(desk(host), 'leave.totalDays')).toBe('22 days')
    // The leave desk starts with the first employee of this roster.
    expect(desk(host).find('[data-test="leave-employee"] [role="radio"][aria-checked="true"]').exists()).toBe(true)

    // An answer of this tenant does not follow the visitor back either: both tenants hold a session now.
    await requestLeave(host, 0, 1)
    expect(desk(host).find('[data-test="leave-result"]').text()).toContain('Matt Finish takes 5 days.')

    // Back in the first tenant the hearts and the days are as they were left; only the answers are gone.
    await router.push(`/apps/hr?tenant=${anvilLogistics}`)
    await settle()
    expect(host.find('[data-test="leave-result"]').exists()).toBe(false)
    expect(hearts(host, 'ann-vill').attributes('data-left')).toBe('8')
    expect(desk(host).find('[data-balance="luke-downe"]').text()).toBe('26 of 27 days left')
    expect(host.find('[data-test="incident-result"]').exists()).toBe(false)
  })

  it('forgets the answers when the application forgot the visitor', async () => {
    const { host } = await openHr()
    await report(host, 'ann-vill')
    expect(hearts(host, 'ann-vill').attributes('data-left')).toBe('8')

    // Twenty quiet minutes, or a restart of the application.
    mockHooks().forgetAppSessions()
    await poll()

    expect(hearts(host, 'ann-vill').attributes('data-left')).toBe('9')
    expect(host.find('[data-test="incident-result"]').exists()).toBe(false)
    expect(meter(host).find('[data-test="meter-count"]').text()).toBe('0 of 3')
    expect(host.find('[data-test="session-restarted"]').exists()).toBe(true)
    expect(host.find('[data-test="roster-empty"]').exists()).toBe(true)
  })
})

describe('the leave desk', () => {
  it('lets the visitor pick an employee and one of four spans, the first employee and five days to start with', async () => {
    const { host } = await openHr()
    const form = desk(host).find('[data-test="leave-form"]')

    const who = form.find('[data-test="leave-employee"]')
    expect(who.find('legend').text()).toBe('Who is asking')
    expect(who.findAll('[role="radio"]')).toHaveLength(4)
    expect(who.findAll('[role="radio"]').map((radio) => radio.attributes('aria-checked'))).toEqual([
      'true',
      'false',
      'false',
      'false',
    ])
    expect(who.text()).toContain('Ann Vill')
    expect(who.text()).toContain('Senior Anvil Rigger')
    expect(who.findAll('[data-balance]').map((balance) => balance.text())).toEqual(Array(4).fill('27 of 27 days left'))

    const span = form.find('[data-test="leave-days"]')
    expect(span.find('legend').text()).toBe('For how long')
    expect(span.findAll('[data-slot="label"]').map((label) => label.text())).toEqual([
      '1 day',
      '5 days',
      '10 days',
      '30 days',
    ])
    expect(span.findAll('[role="radio"]').map((radio) => radio.attributes('aria-checked'))).toEqual([
      'false',
      'true',
      'false',
      'false',
    ])

    // The button says which setting decides.
    expect(form.find('[data-test="request-leave"]').text()).toBe('Request leave')
    expect(form.find('[data-test="request-leave"]').attributes('type')).toBe('submit')
    expect(form.findAll('[data-test="path"]').map((path) => path.text())).toContain('leave.totalDays')
  })

  it('approves a request within the total, and shows the days that are left', async () => {
    const { host } = await openHr()

    const leave = await requestLeave(host, 1, 2)

    const result = leave.find('[data-test="leave-result"]')
    expect(liveRegionOf(result)).toBeNull()
    expect(spoken()).toEqual([
      'Approved. The calendar has been warned. Luke Downe takes 10 days. 17 of 27 days are left.',
    ])
    expect(result.text()).toContain('Approved. The calendar has been warned.')
    expect(result.text()).toContain('Luke Downe takes 10 days. 17 of 27 days are left.')
    expect(leave.find('[data-balance="luke-downe"]').text()).toBe('17 of 27 days left')
    expect(leave.find('[data-balance="ann-vill"]').text()).toBe('27 of 27 days left')
    expect(leave.find('[data-test="leave-empty"]').exists()).toBe(false)
    // Leave costs no life.
    expect(hearts(host, 'luke-downe').attributes('data-left')).toBe('9')
    expect(meter(host).find('[data-test="meter-count"]').text()).toBe('0 of 3')
  })

  it("refuses a request beyond the total with the application's own reason, as no error", async () => {
    const { host } = await openHr()

    const leave = await requestLeave(host, 2, 3)

    const notice = leave.find('[data-test="act-notice"]')
    expect(notice.attributes('data-kind')).toBe('refused')
    expect(notice.text()).toContain('The configuration says no')
    expect(notice.text()).toContain('That is more leave than is left: 27 of 27 days.')
    expect(leave.find('[data-test="leave-result"]').exists()).toBe(false)
    expect(leave.find('[data-balance="miles-below"]').text()).toBe('27 of 27 days left')
    expect(leave.find('[data-test="leave-outdated"]').exists()).toBe(false)
  })

  it('refuses the days that are left over after an approved request', async () => {
    const { host } = await openHr(tunnelPainting)

    await requestLeave(host, 3, 2)
    expect(desk(host).find('[data-balance="walter-wall"]').text()).toBe('12 of 22 days left')

    const again = await requestLeave(host, 3, 3)
    await vi.waitFor(() => expect(again.find('[data-test="act-notice"]').exists()).toBe(true))
    expect(again.find('[data-test="act-notice"]').text()).toContain('That is more leave than is left: 12 of 22 days.')
  })
})

describe('HammockHR', () => {
  it('shows the perks in place of hearts: the relocation, the dress code and a payroll in gold', async () => {
    const { host } = await openHr(talentAcquisition)
    const perks = host.find('[data-test="hr-perks"]')

    expect(perks.find('h3').text()).toBe('The perks')
    expect(perks.text()).toContain('HammockHR counts no lives. It keeps its people with perks instead.')
    expect(perks.findAll('h4').map((heading) => heading.text())).toEqual([
      'Relocation',
      'The dress code',
      'The payroll',
    ])

    expect(factValue(perks, 'relocation.package')).toBe('Cypress Creek Deluxe')
    expect(factValue(perks, 'relocation.quarterlyTarget')).toBe('128')
    expect(fact(perks, 'relocation.includes').text()).toMatch(/split-level home.*moving truck.*welcome basket/)
    expect(factValue(perks, 'dressCode.default')).toBe('casual')
    expect(factValue(perks, 'dressCode.neckties')).toBe('strongly discouraged')
    expect(factValue(perks, 'dressCode.shoes')).toBe('optional')
    expect(factValue(perks, 'payroll.currency')).toBe('XAU (gold)')
    expect(factValue(perks, 'payroll.bonusDelivery')).toBe('gold bars, hand-delivered by the CEO')
    // The fills are Globex purple.
    expect(new Set(perks.findAll('[data-brand]').map((fill) => fill.attributes('data-brand')))).toEqual(
      new Set(['#7a2bd1']),
    )

    const policy = host.find('[data-test="hr-policy"]')
    expect(fact(policy, 'onboarding.checklist').text()).toContain('7 items')
    expect(fact(policy, 'onboarding.checklist').text()).toMatch(
      /hammock-fitting.*monorail-pass.*lair-orientation.*meet-hank/,
    )
    expect(factValue(policy, 'onboarding.durationDays')).toBe('half a day')
    expect(factValue(policy, 'reviews.frequency')).toBe('annual')
    expect(fact(policy, 'riskProfile').exists()).toBe(false)
  })

  it('has a roster without hearts, and says that its configuration counts no lives', async () => {
    const { host } = await openHr(talentAcquisition)

    expect(roster(host).text()).toContain(
      'Four employees of Talent Acquisition. HammockHR counts no lives, so nobody here has hearts.',
    )
    expect(
      roster(host)
        .findAll('[data-test="employee"] h4')
        .map((name) => name.text()),
    ).toEqual(['Rhea Locate', 'Dot Edline', 'Van Parker', 'Sy Esta'])
    expect(roster(host).find('[data-test="hearts"]').exists()).toBe(false)
    expect(
      roster(host)
        .findAll('[data-test="no-lives"]')
        .map((line) => line.text()),
    ).toEqual(Array(4).fill('No lives counted'))
    expect(meter(host).exists()).toBe(false)
    expect(fact(roster(host), 'survival.livesPerEmployee').exists()).toBe(false)
    expect(factValue(roster(host), 'survival')).toBe('not in this configuration')
  })

  it("answers an incident with the application's refusal", async () => {
    const { host } = await openHr(talentAcquisition)

    const dot = await report(host, 'dot-edline')

    const notice = dot.find('[data-test="act-notice"]')
    expect(notice.attributes('data-kind')).toBe('refused')
    expect(notice.text()).toContain('Nobody counts lives here. Everybody is expected to make do with one.')
    expect(dot.find('[data-test="incident-result"]').exists()).toBe(false)
  })

  it('has the same leave desk, against its own total', async () => {
    const { host } = await openHr(talentAcquisition)

    expect(factValue(desk(host), 'leave.baseDays')).toBe('20 days')
    expect(factValue(desk(host), 'leave.bonusDays')).toBe('15 days')
    expect(factValue(desk(host), 'leave.totalDays')).toBe('35 days')

    const leave = await requestLeave(host, 3, 3)

    expect(leave.find('[data-test="leave-result"]').text()).toContain('Sy Esta takes 30 days. 5 of 35 days are left.')
    expect(leave.find('[data-balance="sy-esta"]').text()).toBe('5 of 35 days left')
  })
})

describe('a scenario that plays while the page is open', () => {
  it('nine-lives: three hearts in place of nine, without a reload, with the old value beside the new one', async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    const { host } = await openHr(rocketSkates)
    await report(host, 'axel-rate')
    expect(hearts(host, 'axel-rate').find('[data-test="lives"]').text()).toBe('8 of 9 lives left')

    await play('nine-lives')

    for (const employee of ['otto-brakes', 'crash-landon', 'cliff-hanger']) {
      expect(hearts(host, employee).attributes('data-lives')).toBe('3')
      expect(hearts(host, employee).findAll('[data-heart]')).toHaveLength(3)
      expect(hearts(host, employee).find('[data-test="lives"]').text()).toBe('3 of 3 lives left')
    }
    // The life that was lost before stays lost.
    expect(hearts(host, 'axel-rate').find('[data-test="lives"]').text()).toBe('2 of 3 lives left')
    expect(hearts(host, 'axel-rate').findAll('[data-heart="lost"]')).toHaveLength(1)

    // Marked as "What the platform says" marks it: a tint, an icon and the old value in words.
    const lives = fact(roster(host), 'survival.livesPerEmployee')
    expect(lives.find('[data-test="fact-value"]').text()).toBe('3')
    expect(lives.attributes('data-marked')).toBe('true')
    expect(lives.find('[data-test="fact-mark"]').text()).toBe('changed, was 9')
    expect(roster(host).findAll('[data-marked="true"]')).toHaveLength(1)

    // The answer of before is of another configuration, and says so.
    expect(card(host, 'axel-rate').find('[data-test="incident-outdated"]').text()).toBe(
      'The configuration changed since this answer. Report again to see what it says now.',
    )

    // The next incidents count down from three, and the fourth is the application's refusal.
    await report(host, 'axel-rate')
    expect(card(host, 'axel-rate').find('[data-test="incident-outdated"]').exists()).toBe(false)
    expect(card(host, 'axel-rate').find('[data-test="incident-result"]').text()).toContain(
      'Axel Rate lost a life. 1 of 3 left.',
    )
    await report(host, 'axel-rate')
    expect(hearts(host, 'axel-rate').find('[data-test="lives"]').text()).toBe('0 of 3 lives left')
    expect(hearts(host, 'axel-rate').findAll('[data-heart="whole"]')).toHaveLength(0)

    const refused = await report(host, 'axel-rate')
    await vi.waitFor(() => expect(refused.find('[data-test="act-notice"]').exists()).toBe(true))
    expect(refused.find('[data-test="act-notice"]').text()).toContain(
      'This employee is out of lives. Please stop dropping things on them.',
    )
  })

  it('nine-lives leaves HammockHR alone', async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    const { host } = await openHr(talentAcquisition)

    await play('nine-lives')

    expect(roster(host).find('[data-test="hearts"]').exists()).toBe(false)
    expect(host.find('[data-test="app-main"]').find('[data-marked="true"]').exists()).toBe(false)
  })

  it('more-leave: the total grows by five, and a request that was refused is approved', async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    const { host } = await openHr(rocketSkates)
    // Thirty days are the whole year of Rocket Skates; five more are refused.
    await requestLeave(host, 0, 3)
    const refused = await requestLeave(host, 0, 1)
    await vi.waitFor(() => expect(refused.find('[data-test="act-notice"]').exists()).toBe(true))
    expect(refused.find('[data-test="act-notice"]').text()).toContain('That is more leave than is left: 0 of 30 days.')
    expect(refused.find('[data-balance="axel-rate"]').text()).toBe('0 of 30 days left')

    await play('more-leave')

    expect(factValue(desk(host), 'leave.baseDays')).toBe('25 days')
    expect(factValue(desk(host), 'leave.bonusDays')).toBe('10 days')
    expect(factValue(desk(host), 'leave.totalDays')).toBe('35 days')
    expect(fact(desk(host), 'leave.baseDays').find('[data-test="fact-mark"]').text()).toBe('changed, was 20')
    expect(fact(desk(host), 'leave.totalDays').find('[data-test="fact-mark"]').text()).toBe('changed, was 30')
    expect(fact(desk(host), 'leave.bonusDays').attributes('data-marked')).toBeUndefined()
    expect(desk(host).find('[data-balance="axel-rate"]').text()).toBe('5 of 35 days left')
    expect(desk(host).find('[data-balance="otto-brakes"]').text()).toBe('35 of 35 days left')
    // The refusal of before is of another configuration, and says so.
    expect(desk(host).find('[data-test="leave-outdated"]').text()).toBe(
      'The configuration changed since this answer. Ask again to see what it says now.',
    )

    // The choice of the visitor is kept through the poll: the same request again is approved now.
    await desk(host).find('[data-test="leave-form"]').trigger('submit')
    await vi.waitFor(() => expect(desk(host).find('[data-test="leave-result"]').exists()).toBe(true))
    expect(desk(host).find('[data-test="leave-result"]').text()).toContain(
      'Axel Rate takes 5 days. 0 of 35 days are left.',
    )
    expect(desk(host).find('[data-test="leave-outdated"]').exists()).toBe(false)
  })

  it('more-leave reaches HammockHR too: another Company, the same Solution', async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    const { host } = await openHr(talentAcquisition)

    await play('more-leave')

    expect(factValue(desk(host), 'leave.totalDays')).toBe('40 days')
    expect(fact(desk(host), 'leave.totalDays').find('[data-test="fact-mark"]').text()).toBe('changed, was 35')
    expect(desk(host).find('[data-balance="rhea-locate"]').text()).toBe('40 of 40 days left')
  })

  it('rebrand-acme: the initials of the roster turn teal with the band', async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    const { host } = await openHr()

    await play('rebrand-acme')

    expect(host.find('[data-test="tenant-band"]').attributes('data-brand')).toBe('#0e8a7d')
    expect(
      new Set(
        roster(host)
          .findAll('[data-brand]')
          .map((fill) => fill.attributes('data-brand')),
      ),
    ).toEqual(new Set(['#0e8a7d']))
  })
})

describe('a tenant that takes no work', () => {
  const disabled = () =>
    http.get(`${mockConfig.apps.hr}/api/tenants`, () =>
      HttpResponse.json(
        tenantsOf('hr', (tenants) => {
          tenants[0]!.status = 'Disabled'
          tenants[3]!.status = 'Expired'
        }),
      ),
    )

  it('shows the roster and the leave of everybody, and says what it would do in place of the actions', async () => {
    server.use(disabled())
    const { host } = await openHr()

    expect(host.find('[data-test="tenant-inactive"]').text()).toContain('This tenant is disabled')
    expect(host.find('[data-test="report-incident"]').exists()).toBe(false)
    expect(host.find('[data-test="leave-form"]').exists()).toBe(false)
    expect(host.find('[data-test="request-leave"]').exists()).toBe(false)

    expect(host.find('[data-test="roster-inactive"]').text()).toBe(
      'ToonDayHR files no incidents while this tenant is disabled. On an active tenant every report costs a life.',
    )
    expect(host.find('[data-test="leave-inactive"]').text()).toBe(
      'ToonDayHR approves no leave while this tenant is disabled. On an active tenant a request is checked against the total above.',
    )
    // What there is to see stays: the hearts, the meter, the sum and where everybody stands.
    expect(roster(host).findAll('[data-test="hearts"]')).toHaveLength(4)
    expect(meter(host).find('[data-test="meter-count"]').text()).toBe('0 of 3')
    expect(factValue(desk(host), 'leave.totalDays')).toBe('27 days')
    expect(
      desk(host)
        .find('[data-test="leave-balances"]')
        .findAll('li')
        .map((entry) => entry.text()),
    ).toEqual([
      'Ann Vill27 of 27 days left',
      'Luke Downe27 of 27 days left',
      'Miles Below27 of 27 days left',
      'Hugo First27 of 27 days left',
    ])
    expect(host.find('[data-test="roster-empty"]').exists()).toBe(false)
    expect(host.find('[data-test="hr-policy"]').exists()).toBe(true)
  })

  it('says it in the words of HammockHR where nobody counts lives', async () => {
    server.use(disabled())
    const { host } = await openHr(talentAcquisition)

    expect(host.find('[data-test="roster-inactive"]').text()).toBe(
      'HammockHR files no incidents while this tenant is expired. On an active tenant it would only say that nobody counts lives here.',
    )
    expect(host.find('[data-test="leave-inactive"]').text()).toContain(
      'HammockHR approves no leave while this tenant is expired.',
    )
    expect(host.find('[data-test="report-incident"]').exists()).toBe(false)
    expect(host.find('[data-test="hr-perks"]').exists()).toBe(true)
  })

  it('shows the refusal of a tenant that was switched off since the last poll, and then its status', async () => {
    const { host } = await openHr()
    // The page still shows the buttons; the application already knows better.
    server.use(
      disabled(),
      http.post(`${mockConfig.apps.hr}/api/tenants/:key/:action`, () =>
        HttpResponse.json(
          {
            type: 'about:blank',
            title: 'Conflict',
            status: 409,
            code: 'TenantInactive',
            detail: 'This tenant is disabled, so the application takes no work for it.',
            tenantStatus: 'Disabled',
          },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )

    await reportButton(host, 'ann-vill').trigger('click')

    // The page asks for the tenants at once and shows the status in place of the actions.
    await vi.waitFor(() => expect(host.find('[data-test="roster-inactive"]').exists()).toBe(true))
    await settle()
    const notice = card(host, 'ann-vill').find('[data-test="act-notice"]')
    expect(notice.attributes('data-kind')).toBe('inactive')
    expect(notice.text()).toContain('This tenant is disabled, so the application takes no work for it.')
    expect(host.find('[data-test="report-incident"]').exists()).toBe(false)
  })
})

describe('an answer that the page was not built for', () => {
  it('shows that the page and its application disagree, in place of the application', async () => {
    server.use(
      http.get(`${mockConfig.apps.hr}/api/tenants`, () =>
        HttpResponse.json(
          tenantsOf('hr', (tenants) => {
            tenants[0]!.settings.survival.livesPerEmployee = 'nine'
          }),
        ),
      ),
    )
    const { host } = await openHr()

    expect(host.find('[data-test="mismatch"]').text()).toContain('This page and its application disagree')
    expect(host.find('[data-test="mismatch"]').text()).toContain('survival.livesPerEmployee')
    expect(host.find('[data-test="hr-roster"]').exists()).toBe(false)
    // The shell's own parts do not depend on the page's schemas.
    expect(host.find('[data-test="tenant-settings"]').exists()).toBe(true)
  })

  it('draws a ToonDayHR whose configuration lost its numbers, and lets the application refuse', async () => {
    server.use(
      http.get(`${mockConfig.apps.hr}/api/tenants`, () =>
        HttpResponse.json(
          tenantsOf('hr', (tenants) => {
            const settings = tenants[0]!.settings
            settings.survival.enabled = false
            delete settings.survival.livesPerEmployee
            delete settings.reconstitution.maxPerDay
            settings.reconstitution.methods = []
            delete settings.leave.totalDays
          }),
        ),
      ),
    )
    const { host } = await openHr()

    expect(factValue(roster(host), 'survival.livesPerEmployee')).toBe('not set')
    expect(factValue(roster(host), 'survival.enabled')).toBe('off')
    expect(hearts(host, 'ann-vill').attributes('data-lives')).toBe('0')
    expect(hearts(host, 'ann-vill').find('[data-test="lives"]').text()).toBe('0 of 0 lives left')
    expect(hearts(host, 'ann-vill').findAll('[data-heart]')).toHaveLength(0)
    expect(meter(host).find('[data-test="meter-count"]').text()).toBe('0, and no limit is set')
    expect(methods(host).find('[data-test="fact-value"]').text()).toBe('none')
    expect(factValue(desk(host), 'leave.totalDays')).toBe('not set')
    expect(desk(host).find('[data-balance="ann-vill"]').text()).toBe('No total is set, so nothing can be approved.')
  })
})
