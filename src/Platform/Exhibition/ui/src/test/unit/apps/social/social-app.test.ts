import { afterEach, describe, expect, it, vi } from 'vitest'
import type { DOMWrapper, VueWrapper } from '@vue/test-utils'
import { http, HttpResponse } from 'msw'
import SocialApp from '@/components/apps/social/SocialApp.vue'
import { mockProblems, mockTenantsAt, sessionOf } from '@/mock/apps'
import { startMockRun } from '@/mock/stage'
import { useAnnouncerStore } from '@/stores/announcer'
import { useAppFeedStore } from '@/stores/app-feeds'
import type { LooseTenant } from '../../../answers'
import { mountInApp, settle } from '../../../helpers'
import { mockConfig, mockHooks, useMockBackends } from '../../../mock-backends'

// The page of ScorpioSlack on the mock backends: what a visitor sees of a channel's configuration, what the three
// actions come to, and that the page follows the platform from poll to poll without a reload.

const server = useMockBackends()

const doomsdayUx = 'exe.globex.social.doomsday-ux'
const talentAcquisition = 'exe.globex.social.talent-acquisition'

afterEach(() => {
  vi.useRealTimers()
})

type Host = VueWrapper
type Part = DOMWrapper<Element>

/** Opens the page at a tenant and waits for the channel and for the canned messages of GET /api/app. */
async function openSocial(tenant?: string, options: { messages?: boolean } = {}) {
  const mounted = await mountInApp(SocialApp, { path: tenant ? `/apps/social?tenant=${tenant}` : '/apps/social' })
  await vi.waitFor(() => expect(mounted.host.find('[data-test="tenant-band"]').exists()).toBe(true))
  if (options.messages !== false) {
    await vi.waitFor(() => expect(mounted.host.findAll('[data-message]')).toHaveLength(5))
  }
  await settle()
  return mounted
}

const main = (host: Host) => host.find('[data-test="app-main"]')
const countdown = (host: Host) => host.find('[data-test="social-countdown"]')
const channel = (host: Host) => host.find('[data-test="social-channel"]')
const gifs = (host: Host) => host.find('[data-test="social-gifs"]')
const poll = (host: Host) => host.find('[data-test="social-poll"]')
const setting = (part: Part, path: string) => part.find(`[data-setting="${path}"]`)
const notice = (part: Part) => part.find('[data-test="act-notice"]')
/** What the page said in the live region of the layout, which is in the page before any answer. */
const spoken = () => useAnnouncerStore().messages.map((message) => message.text)

/** Presses a button of the page and waits until the application answered: every button is free again. */
async function press(host: Host, selector: string): Promise<void> {
  await host.find(selector).trigger('click')
  await vi.waitFor(() => expect(main(host).find('[aria-disabled="true"]').exists()).toBe(false))
  await settle()
}

const post = (host: Host, message: string) => press(host, `button[data-message="${message}"]`)
const sticker = (host: Host, gif: string) => press(host, `button[data-gif="${gif}"]`)
const vote = (host: Host, option: string) => press(host, `button[data-option="${option}"]`)

/** Asks the application for its tenants now, as the next poll would. */
async function nextPoll(): Promise<void> {
  await useAppFeedStore().feed('social').refresh()
  await settle()
}

/** Another visitor starts a scenario, and the application reads the platform a moment later. */
async function play(scenario: string): Promise<void> {
  expect(startMockRun(scenario, 'other', Date.now()).ok).toBe(true)
  vi.setSystemTime(Date.now() + 6000)
  await nextPoll()
}

/** The application answers its tenants with something that no scenario makes. */
function withTenants(change: (tenants: LooseTenant[]) => void): void {
  server.use(
    http.get(`${mockConfig.apps.social}/api/tenants`, ({ request }) => {
      const answer = mockTenantsAt('social', sessionOf(request) ?? undefined, Date.now())
      change(answer.tenants as LooseTenant[])
      return HttpResponse.json(answer)
    }),
  )
}

describe('ScorpioSlack', () => {
  it('shows the channel of the tenant: the countdown, the channel, the GIFs and the poll, in this order', async () => {
    const { host } = await openSocial()

    expect(
      main(host)
        .findAll('h3')
        .map((heading) => heading.text()),
    ).toEqual(['The countdown', '#doomsday-device-ux', 'Team-building GIFs', 'The poll'])

    expect(countdown(host).find('[data-test="countdown-title"]').text()).toBe('East Coast takeover')
    expect(countdown(host).text()).toContain('The widget that Globex pins to every channel.')
    expect(countdown(host).find('[data-test="countdown-message"]').text()).toBe(
      'Only 7 days to go! (It is always 7 days to go.)',
    )
    // Seven days after the application's last read, counted on the application's clock.
    expect(countdown(host).find('[data-part="days"]').text()).toMatch(/^[67]days$/)

    expect(channel(host).find('[data-test="channel-members"]').text()).toBe('12 members')
    expect(channel(host).find('[data-test="channel-pinned"] li').text()).toBe(
      'Every doomsday device needs at least 4 cupholders.',
    )
    expect(channel(host).find('[data-test="message-icebreaker"]').text()).toContain(
      'Rate this launch button from 1 to apocalypse.',
    )
    expect(channel(host).find('[data-test="channel-empty"]').exists()).toBe(true)

    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('0 of 10 today')
    expect(poll(host).find('[data-test="poll-question"]').text()).toBe('Big red button or friendly teal toggle?')
  })

  it('names beside each part the setting that decides it, as "What the platform says" lists it', async () => {
    const { host } = await openSocial()
    const own = main(host)
      .findAll('[data-setting]')
      .map((entry) => entry.attributes('data-setting'))

    expect(own).toEqual([
      'countdown.title',
      'countdown.message',
      'countdown.endsAt',
      'channel',
      'members',
      'channels.defaults',
      'pinned',
      'welcomeMessage',
      'icebreaker',
      'reactions.default',
      'messages.editWindowMinutes',
      'moderation.profanityFilter',
      'messages.maxLength',
      'gifs.quotaPerDay',
      'gifs.favourites',
      'gifs.enabled',
      'gifs.rating',
      'poll.question',
      'poll.enabled',
    ])

    // Every one of them is a path of the tenant's settings.
    await host.find('[data-test="tenant-settings"] button').trigger('click')
    const listed = host.findAll('[data-test="tenant-settings"] [data-path]').map((row) => row.attributes('data-path'))
    for (const path of own) {
      expect(listed, path).toContain(path)
    }
  })

  it('takes no text from a visitor: the page has no field at all', async () => {
    const { host } = await openSocial()

    expect(main(host).findAll('input, textarea, select, [contenteditable]')).toHaveLength(0)
    expect(main(host).findAll('img')).toHaveLength(0)
  })

  it('posts a canned message into the channel, with the reaction of the channel', async () => {
    const { host } = await openSocial()

    await post(host, 'cookies')

    const messages = channel(host).findAll('[data-test="message"]')
    expect(messages).toHaveLength(1)
    expect(messages[0]!.find('[data-test="message-text"]').text()).toBe(
      'Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.',
    )
    expect(messages[0]!.text()).toContain('just now')
    expect(messages[0]!.find('[data-test="message-edit"]').text()).toBe('edits close in 15 min')
    expect(messages[0]!.find('[data-test="message-reaction"]').text()).toContain('🦂')
    expect(messages[0]!.find('[data-test="message-masked"]').exists()).toBe(false)
    expect(channel(host).find('[data-test="channel-empty"]').exists()).toBe(false)
    expect(channel(host).find('[data-test="post-result"]').text()).toBe(
      'Posted in #doomsday-device-ux. The channel reacted with 🦂.',
    )
  })

  it('posts the rude one masked, because the profanity filter of the workspace is on', async () => {
    const { host } = await openSocial()
    expect(setting(channel(host), 'moderation.profanityFilter').find('[data-test="setting-value"]').text()).toBe('true')

    await post(host, 'submarine')

    const message = channel(host).find('[data-test="message"]')
    expect(message.find('[data-test="message-text"]').text()).toBe(
      'Which ********** parked a submarine in my spot again?',
    )
    expect(message.find('[data-test="message-masked"]').text()).toBe('masked by the filter')
    expect(channel(host).find('[data-test="post-result"]').text()).toBe(
      'Posted in #doomsday-device-ux. The profanity filter masked a word of it. The channel reacted with 🦂.',
    )
    // The offer itself stays as written: the channel masks, not the page.
    expect(host.find('[data-message="submarine"]').text()).toContain('nincompoop')
  })

  it('posts a GIF and counts it against the quota of the channel', async () => {
    const { host } = await openSocial()

    await sticker(host, 'volcano-high-five')

    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('1 of 10 today')
    expect(gifs(host).find('[data-test="gif-left"]').text()).toBe('9 left')
    expect(gifs(host).findAll('[data-test="gif-pips"] > [data-spent="true"]')).toHaveLength(1)
    const posted = gifs(host).find('[data-test="gif-result"]')
    expect(posted.attributes('data-gif')).toBe('volcano-high-five')
    expect(posted.text()).toContain('Posted: Volcano high five.')
    expect(posted.text()).toContain('Rated pg. That is 1 of 10 today, 9 left.')
    expect(gifs(host).find('[data-test="gifs-empty"]').exists()).toBe(false)
  })

  it("refuses the eleventh GIF of the day in the application's own words, and keeps the count", async () => {
    const { host } = await openSocial()
    for (let index = 0; index < 10; index++) {
      await sticker(host, 'thumbs-up')
    }
    expect(gifs(host).attributes('data-gate')).toBe('reached')
    expect(gifs(host).find('[data-test="gif-gate"]').text()).toBe('Used up')
    expect(gifs(host).find('[data-test="gif-result"]').text()).toContain('That is 10 of 10 today, 0 left.')

    await sticker(host, 'thumbs-up')

    expect(notice(gifs(host)).attributes('data-kind')).toBe('refused')
    expect(notice(gifs(host)).text()).toContain('The configuration says no')
    expect(notice(gifs(host)).text()).toContain(
      'The GIF quota of this channel is 10 a day, and you have posted 10. Use your words until tomorrow.',
    )
    expect(gifs(host).find('[data-test="gif-result"]').exists()).toBe(false)
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('10 of 10 today')
    // A refusal is an answer, not a failure: nothing else on the page reports one.
    expect(host.findAll('[data-test="act-notice"]')).toHaveLength(1)
  })

  it('takes a vote, shows it as the pressed option, and moves it with a second one', async () => {
    const { host } = await openSocial()

    await vote(host, 'a')

    expect(poll(host).find('[data-option="a"]').attributes('aria-pressed')).toBe('true')
    expect(poll(host).find('[data-option="a"] [data-test="poll-mine"]').text()).toBe('your vote')
    expect(poll(host).find('[data-test="poll-result"]').text()).toBe(
      'Your vote is in. Hank Scorpio reads every one of them. He has people for that.',
    )

    await vote(host, 'b')

    expect(poll(host).find('[data-option="a"]').attributes('aria-pressed')).toBe('false')
    expect(poll(host).find('[data-option="b"]').attributes('aria-pressed')).toBe('true')
    expect(poll(host).find('[data-test="poll-result"]').text()).toBe('Vote changed. Nobody at Globex will ask why.')
  })

  it('keeps what the visitor did when the page is opened again in the same session', async () => {
    const first = await openSocial()
    await post(first.host, 'hammock')
    await sticker(first.host, 'thumbs-up')
    await vote(first.host, 'b')
    first.host.unmount()

    const { host } = await openSocial()

    expect(channel(host).findAll('[data-test="message"]')).toHaveLength(1)
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('1 of 10 today')
    expect(poll(host).find('[data-option="b"]').attributes('aria-pressed')).toBe('true')
    // The answers of before are gone with the page that got them; the state is the application's.
    expect(host.find('[data-test="post-result"]').exists()).toBe(false)
    expect(host.find('[data-test="gif-result"]').exists()).toBe(false)
    expect(host.find('[data-test="poll-result"]').exists()).toBe(false)
  })
})

describe('the two channels of Globex', () => {
  it('differ where their AppUsages do: the channel, the members, the pinned messages, the quota and the poll', async () => {
    const { host } = await openSocial(talentAcquisition)

    expect(channel(host).find('h3').text()).toBe('#welcome-to-cypress-creek')
    expect(channel(host).find('[data-test="channel-members"]').text()).toBe('64 members')
    expect(channel(host).findAll('[data-test="channel-pinned"] li')).toHaveLength(2)
    expect(channel(host).find('[data-test="message-icebreaker"]').text()).toContain('Two truths and a doomsday device.')
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('0 of 50 today')
    expect(gifs(host).find('[data-test="gif-bar"]').exists()).toBe(true)

    // Talent Acquisition has no poll: one quiet sentence, nothing to press.
    expect(poll(host).attributes('data-poll')).toBe('none')
    expect(poll(host).find('[data-test="poll-none"]').text()).toBe('This channel runs no poll. Nobody asked.')
    expect(poll(host).findAll('button')).toHaveLength(0)
    // What the workspace says is the same in both.
    expect(countdown(host).find('[data-test="countdown-title"]').text()).toBe('East Coast takeover')
  })

  it('keep their own messages, counts and answers when the visitor switches', async () => {
    const { host, router } = await openSocial(doomsdayUx)
    await post(host, 'cookies')
    await sticker(host, 'thumbs-up')
    await vote(host, 'a')

    await router.push(`/apps/social?tenant=${talentAcquisition}`)
    await settle()

    expect(channel(host).find('h3').text()).toBe('#welcome-to-cypress-creek')
    expect(channel(host).findAll('[data-test="message"]')).toHaveLength(0)
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('0 of 50 today')
    // An answer belongs to the channel it came from.
    expect(host.find('[data-test="post-result"]').exists()).toBe(false)
    expect(host.find('[data-test="gif-result"]').exists()).toBe(false)

    await sticker(host, 'evil-laugh-but-friendly')
    expect(gifs(host).find('[data-test="gif-result"]').text()).toContain('That is 1 of 50 today, 49 left.')

    await router.push(`/apps/social?tenant=${doomsdayUx}`)
    await settle()

    expect(channel(host).findAll('[data-test="message"]')).toHaveLength(1)
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('1 of 10 today')
    expect(poll(host).find('[data-option="a"]').attributes('aria-pressed')).toBe('true')
    expect(host.find('[data-test="gif-result"]').exists()).toBe(false)
  })
})

describe('a scenario, seen from the page', () => {
  it('west-coast: the countdown of both channels turns to the West Coast, marked with the old title', async () => {
    const { host, router } = await openSocial(doomsdayUx)

    await play('west-coast')

    expect(countdown(host).find('[data-test="countdown-title"]').text()).toBe('West Coast takeover')
    const title = setting(countdown(host), 'countdown.title')
    expect(title.attributes('data-marked')).toBe('true')
    expect(title.find('[data-test="mark"]').text()).toBe('changed, was East Coast takeover')
    // The end of the countdown moves with every read: that is no change.
    expect(setting(countdown(host), 'countdown.endsAt').attributes('data-marked')).toBeUndefined()
    expect(main(host).findAll('[data-marked="true"]')).toHaveLength(1)

    await router.push(`/apps/social?tenant=${talentAcquisition}`)
    await settle()
    expect(countdown(host).find('[data-test="countdown-title"]').text()).toBe('West Coast takeover')
    expect(setting(countdown(host), 'countdown.title').find('[data-test="mark"]').text()).toBe(
      'changed, was East Coast takeover',
    )
  })

  it('gif-freeze: #doomsday-device-ux is frozen, and the application refuses the next GIF there', async () => {
    const { host, router } = await openSocial(doomsdayUx)
    await sticker(host, 'thumbs-up')
    await sticker(host, 'thumbs-up')

    await play('gif-freeze')

    expect(gifs(host).attributes('data-gate')).toBe('frozen')
    expect(gifs(host).find('[data-test="gif-gate"]').text()).toBe('Frozen')
    // One quota on the panel, and in words: not "2 of 0 today" above an answer that still says "2 of 10 today".
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('No GIFs today')
    expect(gifs(host).find('[data-test="gif-before-freeze"]').text()).toBe('You posted 2 before the freeze.')
    expect(gifs(host).find('[data-test="gif-result"]').exists()).toBe(false)
    expect(gifs(host).text()).not.toContain('of 10 today')
    const quota = setting(gifs(host), 'gifs.quotaPerDay')
    expect(quota.find('[data-test="setting-value"]').text()).toBe('0')
    expect(quota.find('[data-test="mark"]').text()).toBe('changed, was 10')
    expect(gifs(host).find('[data-test="gif-hint"]').text()).toContain('ScorpioSlack refuses every GIF')
    expect(gifs(host).findAll('[data-test="gif-frozen"]')).toHaveLength(3)
    // The stickers stay buttons: the refusal is the application's to make.
    expect(gifs(host).findAll('button[data-gif]')).toHaveLength(3)

    await sticker(host, 'volcano-high-five')

    expect(notice(gifs(host)).attributes('data-kind')).toBe('refused')
    expect(notice(gifs(host)).text()).toContain(
      'The GIF quota of this channel is 0 a day. No GIFs until the doomsday device ships.',
    )
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('No GIFs today')
    // The refusal is the point of the scenario: a screen reader hears it, in the application's own words.
    expect(spoken().at(-1)).toBe(
      'The configuration says no. The GIF quota of this channel is 0 a day. No GIFs until the doomsday device ships.',
    )

    // The other channel inherits nothing from this AppUsage: it posts on.
    await router.push(`/apps/social?tenant=${talentAcquisition}`)
    await settle()
    expect(gifs(host).attributes('data-gate')).toBe('open')
    expect(setting(gifs(host), 'gifs.quotaPerDay').attributes('data-marked')).toBeUndefined()
    await sticker(host, 'volcano-high-five')
    expect(gifs(host).find('[data-test="gif-result"]').text()).toContain('That is 1 of 50 today, 49 left.')
  })

  it('drops a refusal once the setting that it spoke of has changed', async () => {
    const { host } = await openSocial(doomsdayUx)
    await play('gif-freeze')
    await sticker(host, 'thumbs-up')
    expect(notice(gifs(host)).exists()).toBe(true)

    // The hold ends, the Director puts the quota back, and the application reads it.
    vi.setSystemTime(Date.now() + 70_000)
    await nextPoll()

    expect(gifs(host).attributes('data-gate')).toBe('open')
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('0 of 10 today')
    expect(setting(gifs(host), 'gifs.quotaPerDay').find('[data-test="mark"]').text()).toBe('changed, was 0')
    expect(notice(gifs(host)).exists()).toBe(false)
  })
})

// The answer of an action shows beside its control, in a block that comes into the page with its text. The page
// says it in the live region of the layout, which is there before the answer.
describe('what a screen reader is told of an action', () => {
  it('hears a message, a GIF and a vote, each once, as the page shows them', async () => {
    const { host } = await openSocial(doomsdayUx)

    await post(host, 'submarine')
    expect(spoken()).toEqual([channel(host).find('[data-test="post-result"]').text()])
    expect(spoken()[0]).toMatch(/^Posted in #doomsday-device-ux\. The profanity filter masked a word of it\./)

    await sticker(host, 'volcano-high-five')
    expect(spoken().at(-1)).toBe('Posted: Volcano high five. Rated pg. That is 1 of 10 today, 9 left.')

    await vote(host, 'b')
    expect(spoken().at(-1)).toBe(poll(host).find('[data-test="poll-result"]').text())
    expect(spoken()).toHaveLength(3)

    // None of the three blocks is a live region of its own.
    for (const block of ['post-result', 'gif-result', 'poll-result']) {
      const element = host.find(`[data-test="${block}"]`).element
      expect(element.closest('[aria-live], [role="status"], [role="log"], [role="alert"]')).toBeNull()
    }
  })

  it('hears the same answer again when it comes again', async () => {
    const { host } = await openSocial(doomsdayUx)

    await sticker(host, 'thumbs-up')
    await sticker(host, 'thumbs-up')

    expect(spoken()).toEqual([
      'Posted: Thumbs up. Rated pg. That is 1 of 10 today, 9 left.',
      'Posted: Thumbs up. Rated pg. That is 2 of 10 today, 8 left.',
    ])
  })
})

describe('what the configuration decides, beyond the catalog', () => {
  it('says before a click what the channel will do: the filter off, and a message too long', async () => {
    withTenants((tenants) => {
      tenants[0]!.settings.moderation.profanityFilter = false
      tenants[0]!.settings.messages.maxLength = 280
    })
    const { host } = await openSocial()

    expect(host.find('[data-message="submarine"] [data-test="fate"]').text()).toBe(
      'the filter is off, so it arrives as written',
    )
    expect(host.find('[data-message="monologue"] [data-test="fate"]').text()).toBe('too long for this workspace')
    expect(setting(channel(host), 'messages.maxLength').find('[data-test="setting-value"]').text()).toBe('280')
  })

  it('shows the GIFs as switched off, the poll as closed, and a channel without a countdown', async () => {
    withTenants((tenants) => {
      tenants[0]!.settings.gifs.enabled = false
      tenants[0]!.settings.poll.enabled = false
      delete tenants[0]!.settings.countdown
    })
    const { host } = await openSocial()

    expect(gifs(host).attributes('data-gate')).toBe('off')
    expect(poll(host).attributes('data-poll')).toBe('closed')
    expect(countdown(host).find('[data-test="countdown-none"]').exists()).toBe(true)
  })
})

describe('the states of the page', () => {
  it('shows what the application would offer for a tenant that is not active, and no button', async () => {
    withTenants((tenants) => {
      tenants[0]!.status = 'Disabled'
    })
    const { host } = await openSocial()

    expect(host.find('[data-test="tenant-inactive"]').text()).toContain('This tenant is disabled')
    expect(main(host).findAll('button')).toHaveLength(0)
    // The channel still shows: its countdown, its messages to pick from, its stickers and its poll.
    expect(countdown(host).find('[data-test="countdown-title"]').text()).toBe('East Coast takeover')
    expect(main(host).findAll('[data-message]')).toHaveLength(5)
    expect(main(host).findAll('[data-gif]')).toHaveLength(3)
    expect(main(host).findAll('[data-option]')).toHaveLength(2)
    expect(channel(host).text()).toContain(
      'ScorpioSlack takes nothing for this channel while its tenant is not active.',
    )
    expect(gifs(host).find('[data-test="gifs-closed"]').exists()).toBe(true)
    expect(poll(host).find('[data-test="poll-inactive"]').exists()).toBe(true)
  })

  it('says so when the tenant stopped taking work between a poll and a click', async () => {
    const { host } = await openSocial()
    server.use(
      http.post(`${mockConfig.apps.social}/api/tenants/:key/:action`, () => {
        const problem = mockProblems.tenantInactive('Disabled')
        return HttpResponse.json(problem.body as object, { status: problem.status, headers: problem.headers })
      }),
    )

    await sticker(host, 'thumbs-up')

    expect(notice(gifs(host)).attributes('data-kind')).toBe('inactive')
    expect(notice(gifs(host)).text()).toContain('This tenant takes no work')
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('0 of 10 today')
  })

  it('shows a call that failed in the panel it was made from, and works again afterwards', async () => {
    const { host } = await openSocial()
    mockHooks().appDown('social')

    await post(host, 'cookies')

    expect(notice(channel(host)).attributes('data-kind')).toBe('failed')
    expect(notice(channel(host)).text()).toContain('That did not work')
    expect(notice(channel(host)).text()).toContain('The platform did not answer. The application keeps asking.')
    expect(channel(host).findAll('[data-test="message"]')).toHaveLength(0)
    expect(notice(gifs(host)).exists()).toBe(false)
    expect(notice(poll(host)).exists()).toBe(false)

    mockHooks().appDown('social', false)
    await post(host, 'cookies')

    expect(notice(channel(host)).exists()).toBe(false)
    expect(channel(host).findAll('[data-test="message"]')).toHaveLength(1)
  })

  it('holds every button of the page while an action is on its way, and marks the busy one', async () => {
    const { host } = await openSocial()
    let release!: () => void
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    server.use(
      http.post(`${mockConfig.apps.social}/api/tenants/:key/:action`, async () => {
        await held
        // Not this handler's to answer: the mock takes it from here.
        return undefined
      }),
    )

    await host.find('button[data-gif="thumbs-up"]').trigger('click')
    await settle()

    const buttons = main(host).findAll('button')
    expect(buttons).toHaveLength(10)
    expect(buttons.every((button) => button.attributes('aria-disabled') === 'true')).toBe(true)
    expect(
      main(host)
        .findAll('[aria-busy="true"]')
        .map((button) => button.attributes('data-gif')),
    ).toEqual(['thumbs-up'])

    release()
    await vi.waitFor(() => expect(main(host).find('[aria-disabled="true"]').exists()).toBe(false))
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('1 of 10 today')
    expect(main(host).findAll('[aria-busy="true"]')).toHaveLength(0)
  })

  it('waits for the canned messages while the application has not named them, and shows the rest', async () => {
    server.use(http.get(`${mockConfig.apps.social}/api/app`, () => HttpResponse.error()))
    const { host } = await openSocial(undefined, { messages: false })

    expect(channel(host).find('[data-test="composer-loading"]').text()).toBe(
      'Asking ScorpioSlack which messages it takes.',
    )
    expect(main(host).findAll('[data-message]')).toHaveLength(0)
    expect(gifs(host).findAll('button[data-gif]')).toHaveLength(3)

    // They come with a later poll.
    server.resetHandlers()
    await nextPoll()
    await vi.waitFor(() => expect(main(host).findAll('[data-message]')).toHaveLength(5))
  })

  it('forgets the answers of a session that the application lost', async () => {
    const { host } = await openSocial()
    await post(host, 'cookies')
    await sticker(host, 'thumbs-up')
    await vote(host, 'a')

    // Twenty quiet minutes, or a restart of the application.
    mockHooks().forgetAppSessions()
    await nextPoll()

    expect(host.find('[data-test="session-restarted"]').exists()).toBe(true)
    expect(channel(host).find('[data-test="channel-empty"]').exists()).toBe(true)
    expect(gifs(host).find('[data-test="gif-standing"]').text()).toBe('0 of 10 today')
    expect(poll(host).find('[data-option="a"]').attributes('aria-pressed')).toBe('false')
    expect(host.find('[data-test="post-result"]').exists()).toBe(false)
    expect(host.find('[data-test="gif-result"]').exists()).toBe(false)
    expect(host.find('[data-test="poll-result"]').exists()).toBe(false)
  })

  it('shows the shell alone while the application has not answered, and the channel once it has', async () => {
    let wake!: () => void
    const asleep = new Promise<void>((resolve) => {
      wake = resolve
    })
    server.use(
      http.get(`${mockConfig.apps.social}/`, async () => {
        await asleep
        // Not this handler's to answer: the mock takes it from here.
        return undefined
      }),
    )
    const { host } = await mountInApp(SocialApp, { path: '/apps/social' })

    expect(host.find('[data-test="app-shell"]').attributes('data-app')).toBe('social')
    expect(host.find('[data-test="app-main"]').exists()).toBe(false)
    expect(host.find('[data-test="social-channel"]').exists()).toBe(false)

    wake()
    await vi.waitFor(() => expect(host.find('[data-test="social-channel"]').exists()).toBe(true))
    expect(channel(host).find('h3').text()).toBe('#doomsday-device-ux')
  })
})
