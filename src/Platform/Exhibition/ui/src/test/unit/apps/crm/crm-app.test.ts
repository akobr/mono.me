import { describe, expect, it, vi } from 'vitest'
import type { DOMWrapper, VueWrapper } from '@vue/test-utils'
import { http, HttpResponse } from 'msw'
import { appClient } from '@/api/apps'
import CrmApp from '@/components/apps/crm/CrmApp.vue'
import CrmDesk from '@/components/apps/crm/CrmDesk.vue'
import CrmFact from '@/components/apps/crm/CrmFact.vue'
import CrmSeismograph from '@/components/apps/crm/CrmSeismograph.vue'
import CrmSpeech from '@/components/apps/crm/CrmSpeech.vue'
import { crmActions, crmSettingsSchema } from '@/components/apps/crm/crm-schemas'
import { mockActionAt, mockTenantsAt, sessionOf } from '@/mock/apps'
import { startMockRun } from '@/mock/stage'
import { useAnnouncerStore } from '@/stores/announcer'
import { useAppFeedStore } from '@/stores/app-feeds'
import { tenantOf } from '../../../answers'
import { byText, mountInApp, settle } from '../../../helpers'
import { mockConfig, mockHooks, useMockBackends } from '../../../mock-backends'

// The page of the CRM application on the mock backends: the ticket desk of BoomDesk and of LairForce CRM, what the
// settings do on it, and every state of its two actions. The shell around it has its own tests.

const server = useMockBackends()

const rocketSkates = 'exe.acme.crm.rocket-skates'
const tunnelPainting = 'exe.acme.crm.tunnel-painting'
const lairForce = 'exe.globex.crm.talent-acquisition'

const actions = `${mockConfig.apps.crm}/api/tenants/:key/:action`

async function openDesk(tenant = rocketSkates) {
  const mounted = await mountInApp(CrmApp, { path: `/apps/crm?tenant=${tenant}` })
  await vi.waitFor(() => expect(mounted.host.find('[data-test="crm-desk"]').exists()).toBe(true))
  await settle()
  return mounted
}

type Host = VueWrapper | DOMWrapper<Element>

const desk = (host: Host) => host.find('[data-test="crm-desk"]')
const fact = (host: Host, path: string) => host.find(`[data-fact="${path}"]`)
const factValue = (host: Host, path: string) => fact(host, path).find('[data-test="fact-value"]').text()
const card = (host: Host) => host.find('[data-test="crm-ticket"]')
const rows = (host: Host) => host.findAll('[data-test="crm-ticket-row"]').map((row) => row.text())
const tectonics = (host: Host) => host.find('[data-test="crm-tectonics"]')
const plates = (host: Host) => tectonics(host).find('[data-test="tectonics-button"]')

async function file(host: VueWrapper, category: string, number: string): Promise<void> {
  await byText(desk(host), 'button', category)!.trigger('click')
  await vi.waitFor(() => expect(card(host).find('[data-test="ticket-number"]').text()).toBe(number))
  await settle()
}

/** The next poll of the page, now. */
async function poll(): Promise<void> {
  await useAppFeedStore().feed('crm').refresh()
  await settle()
}

describe('the ticket desk of BoomDesk', () => {
  it('shows what the next ticket gets, each value with the setting that decides it', async () => {
    const { host } = await openDesk()

    expect(desk(host).find('h3').text()).toBe('The ticket desk')
    expect(desk(host).text()).toContain('Something went wrong with a product. Pick what, and the desk files it.')
    expect(desk(host).find('[data-test="crm-seats"]').text()).toBe('23 seats')
    expect(desk(host).find('h4').text()).toBe('What the next ticket gets')

    expect(factValue(host, 'tickets.numberFormat')).toBe('BOOM-000001')
    expect(factValue(host, 'tickets.priority')).toBe('critical')
    expect(factValue(host, 'tickets.queue')).toBe('propulsion-incidents')
    expect(factValue(host, 'tickets.escalateTo')).toBe('Rhoda Rocket')
    expect(factValue(host, 'support.responseMinutes')).toBe('60 minutes')
    expect(factValue(host, 'tickets.autoCloseAfterMinutes')).toBe('3 minutes')
    expect(factValue(host, 'tickets.digest')).toBe('hourly')

    // The small print: the path as "What the platform says" lists it, read out with a few words before it.
    for (const path of ['tickets.numberFormat', 'tickets.priority', 'support.responseMinutes']) {
      expect(fact(host, path).find('[data-test="path"]').text()).toBe(path)
      expect(fact(host, path).find('.sr-only').text()).toBe('Decided by the setting')
      expect(fact(host, path).attributes('data-marked')).toBeUndefined()
    }
  })

  it('offers the categories of the tenant, one button each, with their setting beside them', async () => {
    const { host } = await openDesk()
    const group = desk(host).find('[data-test="crm-categories"]')

    expect(group.attributes('role')).toBe('group')
    expect(host.find(`#${group.attributes('aria-labelledby')}`).text()).toBe('File a ticket')
    expect(group.findAll('button').map((button) => button.text())).toEqual([
      'failed-to-stop',
      'ignition-stuck',
      'reached-orbit',
    ])
    expect(desk(host).text()).toContain('tickets.categories')
  })

  it('is empty before the first ticket, and says which number comes first', async () => {
    const { host } = await openDesk()

    expect(card(host).exists()).toBe(false)
    expect(desk(host).find('[data-test="crm-no-ticket"]').text()).toBe(
      'No ticket yet. The newest one shows here, with everything the configuration decided for it.',
    )
    expect(host.find('[data-test="crm-tickets"] h3').text()).toBe('Your tickets')
    expect(host.find('[data-test="crm-tickets-empty"]').text()).toMatch(
      /^Nothing filed yet\. The first one will be\s+BOOM-000001\s*\.$/,
    )
    expect(rows(host)).toEqual([])
    expect(host.find('[data-test="act-notice"]').exists()).toBe(false)
  })

  it('files a ticket and shows it as a card with everything the configuration decided', async () => {
    const { host } = await openDesk()

    await file(host, 'failed-to-stop', 'BOOM-000001')

    const ticket = card(host)
    expect(ticket.attributes('aria-label')).toBe('Ticket BOOM-000001')
    expect(ticket.find('[data-test="ticket-priority"]').text()).toBe('critical')
    expect(ticket.find('[data-test="ticket-category"]').text()).toBe('failed-to-stop')
    expect(ticket.find('[data-test="ticket-queue"]').text()).toBe('propulsion-incidents')
    expect(ticket.find('[data-test="ticket-escalate"]').text()).toBe('Rhoda Rocket')
    expect(ticket.find('[data-test="ticket-respond"]').text()).toBe('60 minutes')
    expect(ticket.find('[data-test="ticket-digest"]').text()).toBe('hourly')

    // The automatic reply is what the application says, in its own bubble.
    const reply = ticket.find('[data-test="crm-speech"]')
    expect(reply.find('figcaption').text()).toBe('BoomDesk replies')
    expect(reply.find('blockquote').text()).toBe(
      "We're sorry the product did not work as expected. Have you considered ordering a bigger one?",
    )
    expect(reply.find('[data-test="path"]').text()).toBe('tickets.autoReply')
    expect(reply.attributes('data-refused')).toBeUndefined()

    // The band of the ticket is a fill in the brand color, with black on it.
    const band = ticket.find('[data-brand]')
    expect(band.attributes('data-brand')).toBe('#e8412c')
    expect(band.attributes('style')).toContain('color: #000000')

    expect(desk(host).find('[data-test="crm-filed"]').text()).toBe('Ticket BOOM-000001 filed, priority critical.')
    expect(desk(host).find('[data-test="crm-filed"]').attributes('role')).toBe('status')
    expect(factValue(host, 'tickets.numberFormat')).toBe('BOOM-000002')
    expect(host.find('[data-test="crm-ticket-count"]').text()).toBe('1 ticket')
  })

  it('lists the tickets of the session, newest first', async () => {
    const { host } = await openDesk()

    await file(host, 'failed-to-stop', 'BOOM-000001')
    await file(host, 'reached-orbit', 'BOOM-000002')

    expect(host.findAll('[data-test="crm-ticket-row"] [data-test="number"]').map((number) => number.text())).toEqual([
      'BOOM-000002',
      'BOOM-000001',
    ])
    expect(rows(host)[0]).toMatch(/^BOOM-000002\s*reached-orbit\s*critical\s*filed (just now|\d+ s ago)$/)
    expect(host.find('[data-test="crm-ticket-count"]').text()).toBe('2 tickets')
    expect(card(host).find('[data-test="ticket-category"]').text()).toBe('reached-orbit')
    expect(host.find('[data-test="crm-tickets-empty"]').exists()).toBe(false)
  })

  it('shows its single customer of record, and no ransom', async () => {
    const { host } = await openDesk()
    const customer = host.find('[data-test="crm-customer"]')

    expect(customer.find('h3').text()).toBe('The customer of record')
    expect(customer.find('[data-test="customer-name"]').text()).toBe('A. Coyote, Super Genius')
    expect(fact(customer, 'customers.customerOfRecord').find('[data-test="path"]').text()).toBe(
      'customers.customerOfRecord',
    )
    expect(customer.find('[data-test="customer-mode"]').text()).toBe('On')
    expect(customer.text()).toContain('The whole desk works for this one customer.')
    expect(host.find('[data-test="crm-ransom"]').exists()).toBe(false)
  })

  it('follows the tenant: the Department next door has its own queue, priority and categories', async () => {
    const { host } = await openDesk(tunnelPainting)

    expect(factValue(host, 'tickets.priority')).toBe('normal')
    expect(factValue(host, 'tickets.queue')).toBe('illusion-incidents')
    expect(factValue(host, 'tickets.escalateTo')).toBe('Vincent van Gopher')
    expect(fact(host, 'tickets.autoCloseAfterMinutes').exists()).toBe(false)
    expect(
      desk(host)
        .findAll('[data-test="crm-categories"] button')
        .map((button) => button.text()),
    ).toEqual(['ran-into-painted-tunnel', 'train-came-out-of-painting', 'paint-still-wet'])
  })
})

describe('the desk of LairForce CRM', () => {
  it('files candidates by their stage, with no queue and no automatic reply', async () => {
    const { host } = await openDesk(lairForce)

    expect(desk(host).text()).toContain('A candidate moved along the pipeline. Pick the stage, and the desk files it.')
    expect(factValue(host, 'tickets.numberFormat')).toBe('HIRE-000001')
    expect(factValue(host, 'support.responseMinutes')).toBe('5 minutes')
    expect(factValue(host, 'tickets.digest')).toBe('realtime')
    expect(fact(host, 'tickets.queue').exists()).toBe(false)
    expect(fact(host, 'tickets.escalateTo').exists()).toBe(false)

    await file(host, 'charmed', 'HIRE-000001')

    const ticket = card(host)
    expect(ticket.find('[data-test="ticket-queue"]').exists()).toBe(false)
    expect(ticket.find('[data-test="ticket-escalate"]').exists()).toBe(false)
    expect(ticket.find('[data-test="ticket-respond"]').text()).toBe('5 minutes')
    expect(ticket.find('[data-test="ticket-unrouted"]').text()).toBe(
      'No queue and nobody to escalate to: this tenant sets neither.',
    )
    expect(ticket.find('[data-test="ticket-no-reply"]').text()).toBe(
      'LairForce CRM sends no automatic reply for this tenant.',
    )
    expect(ticket.find('[data-test="crm-speech"]').exists()).toBe(false)
    // White on Globex purple.
    expect(ticket.find('[data-brand]').attributes('style')).toContain('color: #ffffff')
  })

  it('shows the ransom with separators, never in exponent form, and no customer of record', async () => {
    const { host } = await openDesk(lairForce)
    const ransom = host.find('[data-test="crm-ransom"]')

    expect(ransom.find('h3').text()).toBe('The ransom')
    expect(ransom.find('[data-test="ransom-amount"]').text()).toBe('100,000,000,000')
    expect(ransom.text()).not.toMatch(/\de\+?\d/i)
    expect(ransom.find('[data-test="ransom-currency"]').text()).toBe('XAU')
    expect(ransom.text()).toContain('XAU is gold, counted in troy ounces.')
    expect(fact(ransom, 'ransom.defaultAmount').find('[data-test="path"]').text()).toBe('ransom.defaultAmount')
    expect(fact(ransom, 'ransom.currency').find('[data-test="path"]').text()).toBe('ransom.currency')
    expect(host.find('[data-test="crm-customer"]').exists()).toBe(false)
  })

  it('adjusts the tectonic plates while the threat is enabled, and draws the tremor', async () => {
    const { host } = await openDesk(lairForce)
    const panel = tectonics(host)

    expect(panel.find('h3').text()).toBe('Threats')
    expect(panel.find('[data-test="tectonics-setting"]').text()).toBe('Enabled')
    expect(fact(panel, 'threats.tectonicDisruption').find('[data-test="path"]').text()).toBe(
      'threats.tectonicDisruption',
    )
    expect(panel.find('[data-test="tectonics-empty"]').text()).toBe('Nothing has moved yet.')
    expect(plates(host).text()).toBe('Adjust the tectonic plates')

    await plates(host).trigger('click')
    await vi.waitFor(() => expect(panel.find('[data-test="seismograph"]').exists()).toBe(true))

    expect(panel.find('[data-test="seismograph"]').attributes('data-magnitude')).toBe('4.2')
    expect(panel.find('[data-test="tectonics-magnitude"]').text()).toBe('4.2')
    expect(panel.find('[data-test="tectonics-moved"]').text()).toBe('4 cm')
    const report = panel.find('[data-test="crm-speech"]')
    expect(report.find('figcaption').text()).toBe('LairForce CRM reports')
    expect(report.find('blockquote').text()).toBe(
      'The plates moved four centimeters. Nobody was hurt, and everybody got the message.',
    )
    expect(panel.find('[data-test="tectonics-said"]').text()).toBe('The plates moved 4 centimeters, magnitude 4.2.')
    expect(panel.find('[data-test="tectonics-empty"]').exists()).toBe(false)
    expect(panel.find('[data-test="act-notice"]').exists()).toBe(false)
    // Nothing was filed.
    expect(rows(host)).toEqual([])
  })
})

describe('an action that is refused', () => {
  it("is BoomDesk's own answer to the button that is not part of its desk, and no error", async () => {
    const { host } = await openDesk()
    const panel = tectonics(host)

    // The desk has no setting for it, and says so before the visitor presses anything.
    expect(panel.find('h3').text()).toBe('Not on this desk')
    expect(panel.find('[data-test="tectonics-setting"]').text()).toBe('not set')

    await plates(host).trigger('click')
    await vi.waitFor(() => expect(panel.find('[data-test="crm-speech"]').exists()).toBe(true))

    const answer = panel.find('[data-test="crm-speech"]')
    expect(answer.attributes('data-refused')).toBe('true')
    expect(answer.find('figcaption').text()).toMatch(/^BoomDesk answers\s*The configuration says no$/)
    expect(answer.find('blockquote').text()).toBe(
      'This desk files tickets about things that fall. It does not move tectonic plates.',
    )
    expect(panel.find('[data-test="tectonics-said"]').text()).toBe(
      'BoomDesk answers: This desk files tickets about things that fall. It does not move tectonic plates.',
    )
    // Said once: the panel has a region of its own for it, so the region of the layout stays silent.
    expect(useAnnouncerStore().messages).toEqual([])
    // Not an alert, and no seismograph.
    expect(host.find('[data-test="act-notice"]').exists()).toBe(false)
    expect(host.find('[role="alert"]').exists()).toBe(false)
    expect(panel.find('[data-test="seismograph"]').exists()).toBe(false)
  })

  it('is said in the bubble for a filing too, should the application ever turn one down', async () => {
    server.use(
      http.post(actions, () =>
        HttpResponse.json({
          outcome: 'Refused',
          reason: 'The desk is out of ticket paper.',
          state: { startedAt: null, tickets: [] },
          now: '2026-12-01T10:00:00Z',
        }),
      ),
    )
    const { host } = await openDesk()

    await byText(desk(host), 'button', 'failed-to-stop')!.trigger('click')
    await vi.waitFor(() => expect(desk(host).find('[data-test="crm-speech"]').exists()).toBe(true))

    expect(desk(host).find('[data-test="crm-speech"] blockquote').text()).toBe('The desk is out of ticket paper.')
    expect(desk(host).find('[data-test="act-notice"]').exists()).toBe(false)
    expect(card(host).exists()).toBe(false)
  })
})

describe('an action on its way, and one that fails', () => {
  it('keeps every button of the page still until the application answered', async () => {
    let answer!: () => void
    const held = new Promise<void>((resolve) => {
      answer = resolve
    })
    let asked = 0
    server.use(
      http.post(actions, async ({ request, params }) => {
        asked++
        const body: unknown = await request.json()
        await held
        const reply = mockActionAt(
          'crm',
          String(params.key),
          String(params.action),
          sessionOf(request),
          body,
          Date.now(),
        )
        return HttpResponse.json(reply.body as object, { status: reply.status })
      }),
    )
    const { host } = await openDesk()
    const buttons = () => desk(host).findAll('[data-test="crm-categories"] button')

    await buttons()[1]!.trigger('click')
    await settle()

    // The one that was pressed is busy, the others wait.
    expect(buttons().map((button) => button.attributes('disabled') !== undefined)).toEqual([true, true, true])
    expect(buttons().map((button) => button.find('.animate-spin').exists())).toEqual([false, true, false])
    expect(plates(host).attributes('disabled')).toBeDefined()
    expect(desk(host).find('[data-test="crm-filed"]').text()).toBe('Filing ignition-stuck')

    // A second press while the first is on its way files nothing.
    await buttons()[0]!.trigger('click')
    await settle()
    expect(asked).toBe(1)

    answer()
    await vi.waitFor(() => expect(card(host).find('[data-test="ticket-number"]').text()).toBe('BOOM-000001'))
    await settle()
    expect(card(host).find('[data-test="ticket-category"]').text()).toBe('ignition-stuck')
    expect(buttons().map((button) => button.attributes('disabled') !== undefined)).toEqual([false, false, false])
    expect(plates(host).attributes('disabled')).toBeUndefined()
  })

  it('says that a call failed, and leaves the desk as it was', async () => {
    const { host } = await openDesk()
    await file(host, 'failed-to-stop', 'BOOM-000001')
    server.use(http.post(actions, () => HttpResponse.error()))

    await byText(desk(host), 'button', 'reached-orbit')!.trigger('click')
    await vi.waitFor(() => expect(desk(host).find('[data-test="act-notice"]').exists()).toBe(true))

    const notice = desk(host).find('[data-test="act-notice"]')
    expect(notice.attributes('data-kind')).toBe('failed')
    expect(notice.text()).toContain('That did not work')
    expect(notice.text()).toContain('BoomDesk and LairForce CRM cannot be reached.')
    // The notice is no live region, and the desk's own region has nothing to say of a failure: the page says it,
    // once. The ticket before it was said by the desk.
    expect(notice.element.closest('[aria-live], [role="status"], [role="log"], [role="alert"]')).toBeNull()
    expect(useAnnouncerStore().messages.map((message) => message.text)).toEqual([
      'That did not work. BoomDesk and LairForce CRM cannot be reached.',
    ])
    // The ticket of before is still in the list; its card made room for the failure.
    expect(rows(host)).toHaveLength(1)
    expect(factValue(host, 'tickets.numberFormat')).toBe('BOOM-000002')
    expect(desk(host).find('[data-test="crm-filed"]').text()).toBe('')

    // The next good filing clears it.
    server.resetHandlers()
    await file(host, 'reached-orbit', 'BOOM-000002')
    expect(desk(host).find('[data-test="act-notice"]').exists()).toBe(false)
  })

  it('says that the plates did not move when that call failed', async () => {
    const { host } = await openDesk(lairForce)
    server.use(http.post(actions, () => HttpResponse.error()))

    await plates(host).trigger('click')
    await vi.waitFor(() => expect(tectonics(host).find('[data-test="act-notice"]').exists()).toBe(true))

    expect(tectonics(host).find('[data-test="act-notice"]').attributes('data-kind')).toBe('failed')
    expect(tectonics(host).find('[data-test="seismograph"]').exists()).toBe(false)
    expect(tectonics(host).find('[data-test="tectonics-said"]').text()).toBe('')
    expect(useAnnouncerStore().messages.map((message) => message.text)).toEqual([
      'That did not work. BoomDesk and LairForce CRM cannot be reached.',
    ])
  })
})

describe('a setting that changes between two polls', () => {
  it('kaboom: the next ticket is numbered KABOOM, and the earlier one keeps its number', async () => {
    const { host } = await openDesk()
    await file(host, 'failed-to-stop', 'BOOM-000001')

    // Another visitor renamed the tickets ten seconds ago; the page learns it with its next poll.
    startMockRun('kaboom', 'other', Date.now() - 10_000)
    await poll()

    const number = fact(host, 'tickets.numberFormat')
    expect(number.find('[data-test="fact-value"]').text()).toBe('KABOOM-000002')
    expect(number.attributes('data-marked')).toBe('true')
    // The old value in the fact's own words: the number that the next ticket would have got.
    expect(number.find('[data-test="fact-mark"]').text()).toBe('changed, was BOOM-000002')
    expect(number.find('[data-test="fact-mark"] [aria-hidden="true"]').exists()).toBe(true)
    expect(fact(host, 'tickets.priority').attributes('data-marked')).toBeUndefined()
    // The card of the ticket that is filed already says what it said.
    expect(card(host).find('[data-test="ticket-number"]').text()).toBe('BOOM-000001')

    await file(host, 'ignition-stuck', 'KABOOM-000002')

    expect(host.findAll('[data-test="crm-ticket-row"] [data-test="number"]').map((entry) => entry.text())).toEqual([
      'KABOOM-000002',
      'BOOM-000001',
    ])
    expect(factValue(host, 'tickets.numberFormat')).toBe('KABOOM-000003')
  })

  it('kaboom reaches the Department next door, and not LairForce CRM', async () => {
    const { host, router } = await openDesk(tunnelPainting)
    startMockRun('kaboom', 'other', Date.now() - 10_000)
    await poll()

    expect(factValue(host, 'tickets.numberFormat')).toBe('KABOOM-000001')
    expect(fact(host, 'tickets.numberFormat').attributes('data-marked')).toBe('true')

    await router.push(`/apps/crm?tenant=${lairForce}`)
    await settle()
    expect(factValue(host, 'tickets.numberFormat')).toBe('HIRE-000001')
    expect(fact(host, 'tickets.numberFormat').attributes('data-marked')).toBeUndefined()
  })

  it('slow-skates: tickets of Rocket Skates drop from critical to high', async () => {
    const { host } = await openDesk()
    await file(host, 'failed-to-stop', 'BOOM-000001')

    startMockRun('slow-skates', 'other', Date.now() - 10_000)
    await poll()

    const priority = fact(host, 'tickets.priority')
    expect(priority.find('[data-test="priority"]').attributes('data-priority')).toBe('high')
    expect(priority.attributes('data-marked')).toBe('true')
    expect(priority.find('[data-test="fact-mark"]').text()).toBe('changed, was critical')

    await file(host, 'reached-orbit', 'BOOM-000002')

    expect(card(host).find('[data-test="ticket-priority"]').text()).toBe('high')
    expect(host.findAll('[data-test="crm-ticket-row"] [data-test="priority"]').map((entry) => entry.text())).toEqual([
      'high',
      'critical',
    ])
  })

  it('rebrand-acme: the band of the ticket takes the new color at once', async () => {
    const { host } = await openDesk()
    await file(host, 'failed-to-stop', 'BOOM-000001')

    startMockRun('rebrand-acme', 'other', Date.now() - 10_000)
    await poll()

    expect(card(host).find('[data-brand]').attributes('data-brand')).toBe('#0e8a7d')
  })

  it('marks any value of the desk with a word and an icon, in the words of the value', async () => {
    const { host } = await openDesk()
    server.use(
      http.get(`${mockConfig.apps.crm}/api/tenants`, ({ request }) => {
        const answer = mockTenantsAt('crm', sessionOf(request) ?? undefined, Date.now())
        const settings = answer.tenants[0]!.settings as Record<string, Record<string, unknown>>
        settings.support!.responseMinutes = 15
        settings.tickets!.categories = ['failed-to-stop', 'fell-off-cliff']
        settings.customers!.customerOfRecord = 'R. Runner'
        return HttpResponse.json(answer)
      }),
    )
    await poll()

    expect(factValue(host, 'support.responseMinutes')).toBe('15 minutes')
    expect(fact(host, 'support.responseMinutes').find('[data-test="fact-mark"]').text()).toBe('changed, was 60 minutes')
    expect(fact(host, 'customers.customerOfRecord').find('[data-test="fact-mark"]').text()).toBe(
      'changed, was A. Coyote, Super Genius',
    )
    // The buttons follow the list, and the change is said in words beside them.
    expect(
      desk(host)
        .findAll('[data-test="crm-categories"] button')
        .map((button) => button.text()),
    ).toEqual(['failed-to-stop', 'fell-off-cliff'])
    expect(desk(host).find('[data-test="categories-mark"]').text()).toBe('changed')
  })
})

describe('a tenant that takes no work', () => {
  it('contract-over: the desk of Rocket Skates is closed, and still shows what it would do', async () => {
    const { host } = await openDesk()
    await file(host, 'failed-to-stop', 'BOOM-000001')

    startMockRun('contract-over', 'other', Date.now() - 10_000)
    await poll()

    // The shell says the status; the desk says what that means here.
    expect(host.find('[data-test="tenant-inactive"]').text()).toContain('This tenant is disabled')
    const closed = desk(host).find('[data-test="crm-closed"]')
    expect(closed.find('h4').text()).toBe('The desk is closed')
    expect(closed.text()).toContain('BoomDesk files no ticket for a tenant that is disabled.')
    expect(closed.findAll('[data-test="crm-closed-categories"] li').map((entry) => entry.text())).toEqual([
      'failed-to-stop',
      'ignition-stuck',
      'reached-orbit',
    ])

    // No button to press anywhere, and the values are still there.
    expect(desk(host).find('[data-test="crm-categories"]').exists()).toBe(false)
    expect(desk(host).findAll('button')).toHaveLength(0)
    expect(desk(host).find('h4').text()).toBe('What the next ticket would get')
    expect(factValue(host, 'tickets.numberFormat')).toBe('BOOM-000002')
    expect(plates(host).exists()).toBe(false)
    expect(tectonics(host).find('[data-test="tectonics-closed"]').text()).toBe(
      'Closed with the desk: no plates move for a tenant that takes no work.',
    )
    // What was filed before stays on the page.
    expect(card(host).find('[data-test="ticket-number"]').text()).toBe('BOOM-000001')
    expect(rows(host)).toHaveLength(1)
  })

  it('contract-over leaves the Department next door open', async () => {
    startMockRun('contract-over', 'other', Date.now() - 10_000)
    const { host } = await openDesk(tunnelPainting)

    expect(desk(host).find('[data-test="crm-closed"]').exists()).toBe(false)
    await file(host, 'paint-still-wet', 'BOOM-000001')
  })

  it('a desk that was never open has no newest ticket to show', async () => {
    startMockRun('contract-over', 'other', Date.now() - 10_000)
    const { host } = await openDesk()

    expect(desk(host).find('[data-test="crm-closed"]').exists()).toBe(true)
    expect(desk(host).text()).not.toContain('The newest ticket')
    expect(desk(host).find('[data-test="crm-no-ticket"]').exists()).toBe(false)
  })

  it('says so when the tenant closed between the last poll and the click, then closes the desk', async () => {
    const { host } = await openDesk()
    startMockRun('contract-over', 'other', Date.now() - 10_000)

    await byText(desk(host), 'button', 'failed-to-stop')!.trigger('click')
    await vi.waitFor(() => expect(desk(host).find('[data-test="act-notice"]').exists()).toBe(true))

    expect(desk(host).find('[data-test="act-notice"]').attributes('data-kind')).toBe('inactive')
    expect(desk(host).find('[data-test="act-notice"]').text()).toContain('This tenant takes no work')
    await vi.waitFor(() => expect(desk(host).find('[data-test="crm-closed"]').exists()).toBe(true))
    expect(card(host).exists()).toBe(false)
  })
})

describe('what the page keeps', () => {
  it('keeps the answers of each tenant apart, and finds them again', async () => {
    const { host, router } = await openDesk()
    await file(host, 'failed-to-stop', 'BOOM-000001')
    await plates(host).trigger('click')
    await vi.waitFor(() => expect(tectonics(host).find('[data-test="crm-speech"]').exists()).toBe(true))

    await router.push(`/apps/crm?tenant=${lairForce}`)
    await settle()
    expect(card(host).exists()).toBe(false)
    expect(tectonics(host).find('[data-test="crm-speech"]').exists()).toBe(false)
    expect(rows(host)).toEqual([])

    await router.push(`/apps/crm?tenant=${rocketSkates}`)
    await settle()
    expect(card(host).find('[data-test="ticket-number"]').text()).toBe('BOOM-000001')
    expect(tectonics(host).find('[data-test="crm-speech"]').attributes('data-refused')).toBe('true')
  })

  it('lists the tickets of a session it did not see filed, and says where their details went', async () => {
    // A visitor who reloads: the application still has the tickets, the page no longer has its answer.
    await appClient('crm').postAction(rocketSkates, crmActions.tickets, { category: 'reached-orbit' })
    const { host } = await openDesk()

    expect(rows(host)).toHaveLength(1)
    expect(card(host).exists()).toBe(false)
    expect(desk(host).find('[data-test="crm-no-ticket"]').text()).toBe(
      'BOOM-000001 is in your list below. The application says where a ticket goes once, when it files it: file another one to see.',
    )
    expect(factValue(host, 'tickets.numberFormat')).toBe('BOOM-000002')
  })

  it('forgets its answers when the application forgot the visitor', async () => {
    const { host } = await openDesk()
    await file(host, 'failed-to-stop', 'BOOM-000001')

    // Twenty quiet minutes, or a restart of the application.
    mockHooks().forgetAppSessions()
    await poll()

    expect(host.find('[data-test="session-restarted"]').exists()).toBe(true)
    expect(card(host).exists()).toBe(false)
    expect(rows(host)).toEqual([])
    expect(factValue(host, 'tickets.numberFormat')).toBe('BOOM-000001')
    expect(desk(host).find('[data-test="crm-no-ticket"]').text()).toContain('No ticket yet.')
    expect(desk(host).find('[data-test="crm-filed"]').text()).toBe('')
  })

  it('forgets the tremor of a session that the application forgot, and keeps the other tenants', async () => {
    const { host, router } = await openDesk()
    await plates(host).trigger('click')
    await vi.waitFor(() => expect(tectonics(host).find('[data-test="crm-speech"]').exists()).toBe(true))

    await router.push(`/apps/crm?tenant=${lairForce}`)
    await settle()
    await plates(host).trigger('click')
    await vi.waitFor(() => expect(tectonics(host).find('[data-test="seismograph"]').exists()).toBe(true))

    mockHooks().forgetAppSessions()
    await poll()

    // The tremor started a session at LairForce CRM, which is gone now, and its line with it.
    expect(tectonics(host).find('[data-test="seismograph"]').exists()).toBe(false)
    expect(tectonics(host).find('[data-test="tectonics-empty"]').exists()).toBe(true)
    expect(tectonics(host).find('[data-test="tectonics-said"]').text()).toBe('')

    // A refusal starts no session, so there was nothing to forget at BoomDesk: its answer stays.
    await router.push(`/apps/crm?tenant=${rocketSkates}`)
    await settle()
    expect(tectonics(host).find('[data-test="crm-speech"]').attributes('data-refused')).toBe('true')
  })
})

describe('the desk by itself', () => {
  const settings = crmSettingsSchema.parse(tenantOf('crm', rocketSkates).settings)
  const ticket = { number: 'BOOM-000001', category: 'failed-to-stop', priority: 'critical' }
  const kept = { ...ticket, createdAt: '2026-12-01T10:00:00Z' }
  const filed = { startedAt: '2026-12-01T10:00:00Z', tickets: [kept] }
  const base = { settings, state: filed, application: 'BoomDesk', status: 'Active', active: true, marks: {} }

  it('shows the ticket of the last filing only while the session still has it', async () => {
    const last = { kind: 'done', result: ticket, state: filed }

    const known = await mountInApp(CrmDesk, { props: { ...base, last } })
    expect(card(known.host).find('[data-test="ticket-number"]').text()).toBe('BOOM-000001')

    // The application forgot the visitor: the list is empty, and the page shows no ticket that it no longer knows.
    const forgotten = await mountInApp(CrmDesk, {
      props: { ...base, state: { startedAt: null, tickets: [] }, last },
    })
    expect(card(forgotten.host).exists()).toBe(false)
    expect(forgotten.host.find('[data-test="crm-no-ticket"]').text()).toContain('No ticket yet.')
    expect(forgotten.host.find('[data-test="crm-filed"]').text()).toBe('')
  })

  it('says so when the tenant has no categories at all', async () => {
    const bare = { ...settings, tickets: { ...settings.tickets, categories: [] } }
    const { host } = await mountInApp(CrmDesk, { props: { ...base, settings: bare } })

    expect(host.find('[data-test="crm-categories"]').exists()).toBe(false)
    expect(host.find('[data-test="crm-no-categories"]').text()).toBe(
      'This tenant has no categories, so the desk has nothing to file.',
    )
  })

  it('is closed for a tenant that has not started, or has expired, in the words of its status', async () => {
    const scheduled = await mountInApp(CrmDesk, { props: { ...base, status: 'Scheduled', active: false } })
    expect(scheduled.host.find('[data-test="crm-closed"]').text()).toContain(
      'BoomDesk files no ticket for a tenant that is scheduled.',
    )

    const expired = await mountInApp(CrmDesk, { props: { ...base, status: 'Expired', active: false } })
    expect(expired.host.find('[data-test="crm-closed"]').text()).toContain(
      'BoomDesk files no ticket for a tenant that is expired.',
    )
    expect(expired.host.findAll('button')).toHaveLength(0)
  })

  it('says that an input was not one the application takes', async () => {
    const last = {
      kind: 'invalid',
      message: "A ticket takes a category: one of tickets.categories of this tenant's settings.",
    }
    const { host } = await mountInApp(CrmDesk, { props: { ...base, last } })

    const notice = host.find('[data-test="act-notice"]')
    expect(notice.attributes('data-kind')).toBe('invalid')
    expect(notice.text()).toContain('Not an input this application takes')
    expect(notice.text()).toContain('A ticket takes a category')
    expect(host.find('[data-test="crm-speech"]').exists()).toBe(false)
  })

  it('numbers the next ticket by the prefix where the format names no counter', async () => {
    const plain = { ...settings, tickets: { ...settings.tickets, numberFormat: undefined, prefix: 'SKATE' } }
    const { host } = await mountInApp(CrmDesk, { props: { ...base, settings: plain } })

    expect(host.find('[data-test="next-number"]').text()).toBe('SKATE-000002')
  })
})

describe('the parts of the page', () => {
  it('a fact says its value, its path and, while it is marked, what it was', async () => {
    const mark = { path: 'tickets.queue', old: 'propulsion-incidents', new: 'slow-lane', until: 1 }
    const { host } = await mountInApp(CrmFact, { props: { label: 'Queue', path: 'tickets.queue', mark } })

    expect(host.find('dt').text()).toBe('Queue')
    expect(host.find('[data-test="path"]').text()).toBe('tickets.queue')
    expect(host.find('[data-fact]').attributes('data-marked')).toBe('true')
    expect(host.find('[data-test="fact-mark"]').text()).toBe('changed, was propulsion-incidents')

    const plain = await mountInApp(CrmFact, { props: { label: 'Magnitude' } })
    expect(plain.host.find('[data-test="path"]').exists()).toBe(false)
    expect(plain.host.find('[data-test="fact-mark"]').exists()).toBe(false)
  })

  it('a fact says an old value that was not set', async () => {
    const mark = { path: 'tickets.queue', old: undefined, new: 'slow-lane', until: 1 }
    const { host } = await mountInApp(CrmFact, { props: { label: 'Queue', path: 'tickets.queue', mark } })

    expect(host.find('[data-test="fact-mark"]').text()).toBe('changed, was not set')
  })

  it('the seismograph is a picture with a name, and its line is drawn from the magnitude', async () => {
    const { host } = await mountInApp(CrmSeismograph, { props: { magnitude: 4.2 } })
    const picture = host.find('svg[role="img"]')

    expect(picture.attributes('aria-label')).toBe('The line of a seismograph with one tremor, of magnitude 4.2.')
    expect(picture.find('path').attributes('d')).toMatch(/^M0\.0,[\d.]+ L[\d.]+,[\d.]+ L/)
    // The paper behind it is decoration.
    expect(host.findAll('svg[aria-hidden="true"]')).toHaveLength(1)
  })

  it('a speech bubble draws the words of the application as text', async () => {
    const { host } = await mountInApp(CrmSpeech, {
      props: { who: 'BoomDesk replies', text: '<b>Have you considered</b> ordering a bigger one?' },
    })

    expect(host.find('blockquote').text()).toBe('<b>Have you considered</b> ordering a bigger one?')
    expect(host.find('blockquote b').exists()).toBe(false)
    expect(host.find('[data-test="speech-refused"]').exists()).toBe(false)
  })
})
