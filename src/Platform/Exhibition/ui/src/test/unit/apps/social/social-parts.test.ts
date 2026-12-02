import { describe, expect, it, vi } from 'vitest'
import type { Component } from 'vue'
import type { VueWrapper } from '@vue/test-utils'
import SocialChannel from '@/components/apps/social/SocialChannel.vue'
import SocialCountdown from '@/components/apps/social/SocialCountdown.vue'
import SocialGifs from '@/components/apps/social/SocialGifs.vue'
import SocialPoll from '@/components/apps/social/SocialPoll.vue'
import SocialSetting from '@/components/apps/social/SocialSetting.vue'
import SocialSticker from '@/components/apps/social/SocialSticker.vue'
import {
  socialChoicesSchema,
  socialSettingsSchema,
  type SocialSettings,
  type SocialState,
} from '@/components/apps/social/social-schemas'
import socialApp from '@/mock/fixtures/social.app.json'
import socialTenants from '@/mock/fixtures/social.tenants.json'
import { useActivityStore } from '@/stores/activity'
import type { ValueMarks } from '@/utils/changes'
import { mountInApp } from '../../../helpers'

// The parts of ScorpioSlack's page by themselves, with settings and states that no scenario of the catalog makes:
// a filter that is off, a short maximum length, GIFs that are switched off, a poll that is closed, a channel
// without a countdown. Each part gets what the page would give it; nothing here calls a backend.

const t0 = Date.parse('2026-12-01T10:00:00Z')

const doomsdayUx = socialSettingsSchema.parse(socialTenants.tenants[0]!.settings)
const talentAcquisition = socialSettingsSchema.parse(socialTenants.tenants[1]!.settings)
const choices = socialChoicesSchema.parse(socialApp.choices)

const quiet: SocialState = { startedAt: null, messages: [], gifsToday: 0, votes: { a: 0, b: 0, mine: null } }
const noMarks: ValueMarks = {}

const markOf = (path: string, old: unknown, next: unknown): ValueMarks => ({
  [path]: { path, old, new: next, until: Number.MAX_SAFE_INTEGER },
})

async function show(component: Component, props: Record<string, unknown>): Promise<VueWrapper> {
  return (await mountInApp(component, { props })).host
}

const setting = (host: VueWrapper, path: string) => host.find(`[data-setting="${path}"]`)

/** Gives a mounted part other props, as its page would with the next answer. */
const give = (host: VueWrapper, props: Record<string, unknown>) => host.setProps(props as never)

describe('the small print of a setting', () => {
  it('writes the path, and the value when it is given one', async () => {
    const host = await show(SocialSetting, { path: 'gifs.quotaPerDay', marks: noMarks })

    expect(setting(host, 'gifs.quotaPerDay').find('[data-test="path"]').text()).toBe('gifs.quotaPerDay')
    expect(setting(host, 'gifs.quotaPerDay').attributes('data-marked')).toBeUndefined()
    expect(host.find('[data-test="mark"]').exists()).toBe(false)
  })

  it('marks a changed value with a word and the old value, not with a color alone', async () => {
    const host = await show(SocialSetting, { path: 'gifs.quotaPerDay', marks: markOf('gifs.quotaPerDay', 10, 0) })

    expect(setting(host, 'gifs.quotaPerDay').attributes('data-marked')).toBe('true')
    expect(host.find('[data-test="mark"]').text()).toBe('changed, was 10')
    expect(host.find('[data-test="mark"] svg, [data-test="mark"] .iconify').exists()).toBe(true)
  })

  it('says of a value that was not there before that it was not set', async () => {
    const host = await show(SocialSetting, { path: 'poll.enabled', marks: markOf('poll.enabled', undefined, true) })

    expect(host.find('[data-test="mark"]').text()).toBe('changed, was not set')
  })
})

describe('the countdown', () => {
  const props = (settings: SocialSettings, now: () => number | undefined = () => t0, marks = noMarks) => ({
    company: 'Globex',
    settings,
    marks,
    now,
  })

  it('shows the title, the time left on the clock of the application, and the message', async () => {
    const host = await show(SocialCountdown, props(doomsdayUx))

    expect(host.find('h3').text()).toBe('The countdown')
    expect(host.text()).toContain('The widget that Globex pins to every channel.')
    expect(host.find('[data-test="countdown-title"]').text()).toBe('East Coast takeover')
    expect(host.find('[data-test="countdown-title"]').element.tagName).toBe('H4')
    expect(host.findAll('[data-test="countdown-clock"] [data-part]').map((part) => part.text())).toEqual([
      '7days',
      '00hours',
      '00min',
      '00s',
    ])
    expect(host.find('[data-test="countdown-message"]').text()).toBe('Only 7 days to go! (It is always 7 days to go.)')
    // The clock ticks every second: it is a timer, which no screen reader reads out by itself.
    expect(host.find('[data-test="countdown-clock"]').attributes('role')).toBe('timer')
    expect(host.find('[data-test="countdown-clock"]').attributes('aria-label')).toBe('Time left')
  })

  it('names the three settings behind it', async () => {
    const host = await show(SocialCountdown, props(doomsdayUx))

    for (const path of ['countdown.title', 'countdown.message', 'countdown.endsAt']) {
      expect(setting(host, path).find('[data-test="path"]').text()).toBe(path)
    }
  })

  it('draws the widget as a fill in the brand color of the Company, with the digits on chips', async () => {
    const host = await show(SocialCountdown, props(doomsdayUx))
    const widget = host.find('[data-test="countdown-widget"]')

    expect(widget.attributes('data-brand')).toBe('#7a2bd1')
    // White on the purple of Globex, and the chips the other way round.
    expect(widget.attributes('style')).toContain('background-color: #7a2bd1')
    expect(widget.attributes('style')).toContain('color: #ffffff')
    expect(host.find('[data-part="days"]').attributes('style')).toContain('background-color: #ffffff')
    expect(host.find('[data-part="days"]').attributes('style')).toContain('color: #000000')
  })

  it('falls back to the neutral fill of the theme for a color that is none', async () => {
    const settings = { ...doomsdayUx, branding: { primaryColor: 'purple; background: url(x)' } }
    const host = await show(SocialCountdown, props(settings))

    expect(host.find('[data-test="countdown-widget"]').attributes('data-brand')).toBe('neutral')
    expect(host.find('[data-test="countdown-widget"]').attributes('style')).toBeUndefined()
    expect(host.find('[data-part="days"]').classes()).toContain('bg-inverted')
  })

  it('counts against the time of the application and takes seven digits of fraction', async () => {
    let now = t0
    const settings = {
      ...doomsdayUx,
      countdown: { ...doomsdayUx.countdown, endsAt: '2026-12-01T12:03:05.1234567Z' },
    }
    const host = await show(
      SocialCountdown,
      props(settings, () => now),
    )

    const clock = () => host.findAll('[data-test="countdown-clock"] [data-part]').map((part) => part.text())
    expect(clock()).toEqual(['0days', '02hours', '03min', '05s'])

    // The clock follows the application's time with the next tick, a second later at most.
    now = t0 + 6000
    await vi.waitFor(() => expect(clock()).toEqual(['0days', '02hours', '02min', '59s']), { timeout: 3000 })
  })

  it('stands while the updates are paused, says so, and goes on from the time of the application', async () => {
    let now = t0
    const settings = { ...doomsdayUx, countdown: { ...doomsdayUx.countdown, endsAt: '2026-12-01T10:01:00Z' } }
    const host = await show(
      SocialCountdown,
      props(settings, () => now),
    )
    const seconds = () => host.find('[data-part="seconds"]').text()
    expect(seconds()).toBe('00s')
    expect(host.find('[data-part="minutes"]').text()).toBe('01min')
    expect(host.find('[data-test="countdown-standing"]').exists()).toBe(false)

    useActivityStore().pause()
    now = t0 + 20_000
    await vi.waitFor(() => expect(host.find('[data-test="countdown-standing"]').exists()).toBe(true))
    // Longer than a tick: the clock has not moved.
    await new Promise((resolve) => setTimeout(resolve, 1200))
    expect(seconds()).toBe('00s')
    expect(host.find('[data-test="countdown-standing"]').text()).toBe('The clock stands while updates are paused.')
    expect(host.find('[data-test="countdown-clock"]').attributes('data-standing')).toBe('true')

    useActivityStore().resume()
    await vi.waitFor(() => expect(seconds()).toBe('40s'), { timeout: 3000 })
    expect(host.find('[data-test="countdown-standing"]').exists()).toBe(false)
  })

  it('shows no seconds to a visitor who asked for less motion, so the clock moves once a minute', async () => {
    vi.spyOn(window, 'matchMedia').mockImplementation(
      (query) =>
        ({
          matches: query.includes('prefers-reduced-motion: reduce'),
          media: query,
          addEventListener: () => {},
          removeEventListener: () => {},
        }) as unknown as MediaQueryList,
    )
    const host = await show(SocialCountdown, props(doomsdayUx))

    expect(host.findAll('[data-test="countdown-clock"] [data-part]').map((part) => part.text())).toEqual([
      '7days',
      '00hours',
      '00min',
    ])
    expect(host.find('[data-test="countdown-clock"]').classes()).toContain('grid-cols-3')
  })

  it('says day and hour in the singular', async () => {
    const settings = { ...doomsdayUx, countdown: { ...doomsdayUx.countdown, endsAt: '2026-12-02T11:00:00Z' } }
    const host = await show(SocialCountdown, props(settings))

    expect(host.findAll('[data-part]').map((part) => part.text())).toEqual(['1day', '01hour', '00min', '00s'])
  })

  it('stands at zero and says so once the time is up', async () => {
    const host = await show(
      SocialCountdown,
      props(doomsdayUx, () => Date.parse('2026-12-09T00:00:00Z')),
    )

    expect(host.findAll('[data-part]').map((part) => part.text())).toEqual(['0days', '00hours', '00min', '00s'])
    expect(host.find('[data-test="countdown-over"]').text()).toBe('The time is up. Somebody should tell the coast.')
  })

  it('shows the title without a clock when the end is no time, or the application has not answered yet', async () => {
    const withoutEnd = { ...doomsdayUx, countdown: { title: 'East Coast takeover' } }
    const first = await show(SocialCountdown, props(withoutEnd))

    expect(first.find('[data-test="countdown-title"]').text()).toBe('East Coast takeover')
    expect(first.find('[data-test="countdown-clock"]').exists()).toBe(false)
    expect(first.find('[data-test="countdown-no-end"]').text()).toBe('No end is set, so there is nothing to count.')
    expect(first.find('[data-test="countdown-message"]').exists()).toBe(false)

    const second = await show(
      SocialCountdown,
      props(doomsdayUx, () => undefined),
    )
    expect(second.find('[data-test="countdown-clock"]').exists()).toBe(false)
  })

  it('says one quiet sentence for a channel without a countdown', async () => {
    const host = await show(SocialCountdown, props({ ...doomsdayUx, countdown: undefined }))

    expect(host.find('[data-test="countdown-none"]').text()).toBe('This channel counts down to nothing. A quiet week.')
    expect(host.find('[data-test="countdown-widget"]').exists()).toBe(false)
  })

  it('marks a title that a scenario changed, under the widget', async () => {
    const settings = { ...doomsdayUx, countdown: { ...doomsdayUx.countdown, title: 'West Coast takeover' } }
    const marks = markOf('countdown.title', 'East Coast takeover', 'West Coast takeover')
    const host = await show(
      SocialCountdown,
      props(settings, () => t0, marks),
    )

    expect(host.find('[data-test="countdown-title"]').text()).toBe('West Coast takeover')
    expect(setting(host, 'countdown.title').attributes('data-marked')).toBe('true')
    expect(setting(host, 'countdown.title').find('[data-test="mark"]').text()).toBe('changed, was East Coast takeover')
    // The mark stands on the panel, not on the brand color.
    expect(host.find('[data-test="countdown-widget"]').find('[data-test="mark"]').exists()).toBe(false)
  })
})

describe('the channel', () => {
  const props = (change: Record<string, unknown> = {}) => ({
    settings: doomsdayUx,
    state: quiet,
    active: true,
    marks: noMarks,
    choices,
    acting: undefined,
    result: undefined,
    now: () => t0 + 60_000,
    ...change,
  })

  const offered = (host: VueWrapper, id: string) => host.find(`[data-message="${id}"]`)

  it('is headed by the name of the channel, with its members', async () => {
    const host = await show(SocialChannel, props())

    expect(host.find('h3').text()).toBe('#doomsday-device-ux')
    expect(host.find('[data-test="channel-members"]').text()).toBe('12 members')
    expect(host.text()).toContain('One channel of ScorpioSlack, as its tenant configures it.')
  })

  it('lists the default channels as scenery: no link, no button, and the own channel marked in words', async () => {
    const own = await show(SocialChannel, props())
    const sidebar = own.find('[data-test="channel-sidebar"]')

    // #doomsday-device-ux is no default of the workspace, so it stands above them.
    expect(sidebar.findAll('li').map((item) => item.text())).toEqual([
      '#doomsday-device-ux (you are here)',
      '#general',
      '#random',
      '#welcome-to-cypress-creek',
      '#hammock-reservations',
      '#world-domination',
    ])
    expect(sidebar.findAll('a, button')).toHaveLength(0)
    expect(sidebar.find('[data-test="sidebar-current"]').attributes('aria-current')).toBe('true')
    expect(sidebar.find('[data-brand]').attributes('data-brand')).toBe('#7a2bd1')

    // #welcome-to-cypress-creek is one of the defaults: it is marked in its place.
    const among = await show(SocialChannel, props({ settings: talentAcquisition }))
    const items = among.find('[data-test="channel-sidebar"]').findAll('li')
    expect(items).toHaveLength(5)
    expect(items.map((item) => item.attributes('aria-current'))).toEqual([
      undefined,
      undefined,
      'true',
      undefined,
      undefined,
    ])
    expect(items[2]!.text()).toBe('#welcome-to-cypress-creek (you are here)')
  })

  it('shows the pinned messages, the welcome and the icebreaker as the configuration has them', async () => {
    const host = await show(SocialChannel, props({ settings: talentAcquisition }))

    expect(
      host
        .find('[data-test="channel-pinned"]')
        .findAll('li')
        .map((item) => item.text()),
    ).toEqual(['Welcome! The exits are decorative.', 'The hammock sign-up sheet is in #hammock-reservations.'])
    expect(host.find('[data-test="message-welcome"]').text()).toContain(
      'Hi there! Your Enterprise Social Network is now fully Globex-compliant. Help yourself to a cookie.',
    )
    expect(host.find('[data-test="message-welcome"]').text()).toContain('ScorpioSlackwelcomes you')
    expect(host.find('[data-test="message-icebreaker"]').text()).toContain('Two truths and a doomsday device.')
  })

  it('names the setting behind each part', async () => {
    const host = await show(SocialChannel, props())

    for (const path of [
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
    ]) {
      expect(setting(host, path).find('[data-test="path"]').text(), path).toBe(path)
    }
    expect(setting(host, 'moderation.profanityFilter').find('[data-test="setting-value"]').text()).toBe('true')
    expect(setting(host, 'messages.maxLength').find('[data-test="setting-value"]').text()).toBe('4000')
    expect(setting(host, 'reactions.default').find('[data-test="setting-value"]').text()).toBe('🦂')
  })

  it('says so when nothing is pinned, and leaves out a welcome that the configuration does not have', async () => {
    const settings = { ...doomsdayUx, pinned: [], welcomeMessage: undefined, icebreaker: undefined }
    const host = await show(SocialChannel, props({ settings }))

    expect(host.find('[data-test="channel-pinned"]').text()).toContain('Nothing is pinned here.')
    expect(host.find('[data-test="message-welcome"]').exists()).toBe(false)
    expect(host.find('[data-test="message-icebreaker"]').exists()).toBe(false)
  })

  it('offers the canned messages of the application as buttons, and no field to type in', async () => {
    const host = await show(SocialChannel, props())
    const buttons = host.find('[data-test="channel-composer"]').findAll('button')

    expect(buttons.map((button) => button.attributes('data-message'))).toEqual([
      'cookies',
      'hammock',
      'cupholders',
      'submarine',
      'monologue',
    ])
    expect(buttons[0]!.text()).toContain(
      'Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.',
    )
    expect(buttons[0]!.text()).toContain('78 characters')
    expect(host.findAll('input, textarea, [contenteditable]')).toHaveLength(0)
    expect(host.find('[data-test="channel-empty"]').text()).toBe(
      'You have said nothing here yet. Pick a message below.',
    )
  })

  it('marks the rude one, and says what the filter will do with it', async () => {
    const on = await show(SocialChannel, props())

    expect(on.findAll('[data-test="rude"]')).toHaveLength(1)
    expect(offered(on, 'submarine').find('[data-test="rude"]').text()).toBe('rude')
    expect(offered(on, 'submarine').attributes('data-fate')).toBe('masked')
    expect(offered(on, 'submarine').find('[data-test="fate"]').text()).toBe('the filter will mask it')
    // The text is offered as written: the channel masks it when it is posted.
    expect(offered(on, 'submarine').text()).toContain('Which nincompoop parked a submarine in my spot again?')
    expect(offered(on, 'cookies').find('[data-test="fate"]').exists()).toBe(false)

    const off = await show(
      SocialChannel,
      props({ settings: { ...doomsdayUx, moderation: { profanityFilter: false } } }),
    )
    expect(offered(off, 'submarine').attributes('data-fate')).toBe('asWritten')
    expect(offered(off, 'submarine').find('[data-test="fate"]').text()).toBe(
      'the filter is off, so it arrives as written',
    )
    expect(setting(off, 'moderation.profanityFilter').find('[data-test="setting-value"]').text()).toBe('false')
  })

  it('says of a message that is longer than the workspace allows that it is too long, and still offers it', async () => {
    const settings = { ...doomsdayUx, messages: { maxLength: 280, editWindowMinutes: 15 } }
    const host = await show(SocialChannel, props({ settings }))

    expect(offered(host, 'monologue').attributes('data-fate')).toBe('tooLong')
    expect(offered(host, 'monologue').find('[data-test="fate"]').text()).toBe('too long for this workspace')
    expect(offered(host, 'monologue').text()).toContain('362 characters')
    expect(offered(host, 'monologue').element.tagName).toBe('BUTTON')
    expect(offered(host, 'cookies').find('[data-test="fate"]').exists()).toBe(false)
    expect(setting(host, 'messages.maxLength').find('[data-test="setting-value"]').text()).toBe('280')
  })

  it('asks for a message by its id', async () => {
    const mounted = await mountInApp(SocialChannel, { props: props() })

    await offered(mounted.host, 'hammock').trigger('click')

    expect(mounted.inner().emitted('post')).toEqual([['hammock']])
  })

  it('shows the messages of the session with their age, the edit window, the reaction and the mask', async () => {
    const state: SocialState = {
      ...quiet,
      startedAt: '2026-12-01T10:00:00Z',
      messages: [
        {
          id: 'cookies',
          text: 'Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.',
          masked: false,
          at: '2026-12-01T09:30:00Z',
        },
        {
          id: 'submarine',
          text: 'Which ********** parked a submarine in my spot again?',
          masked: true,
          at: '2026-12-01T10:00:50.1234567Z',
        },
      ],
    }
    const host = await show(SocialChannel, props({ state }))
    const messages = host.findAll('[data-test="message"]')

    expect(messages).toHaveLength(2)
    expect(host.find('[data-test="channel-empty"]').exists()).toBe(false)

    expect(messages[0]!.find('[data-test="message-text"]').text()).toBe(
      'Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.',
    )
    expect(messages[0]!.text()).toContain('31 min ago')
    expect(messages[0]!.find('[data-test="message-edit"]').text()).toBe('edits are closed')
    expect(messages[0]!.find('[data-test="message-masked"]').exists()).toBe(false)
    expect(messages[0]!.find('[data-test="message-reaction"]').text()).toContain('🦂')

    expect(messages[1]!.attributes('data-masked')).toBe('true')
    expect(messages[1]!.find('[data-test="message-text"]').text()).toBe(
      'Which ********** parked a submarine in my spot again?',
    )
    expect(messages[1]!.text()).toContain('10 s ago')
    expect(messages[1]!.find('[data-test="message-edit"]').text()).toBe('edits close in 15 min')
    expect(messages[1]!.find('[data-test="message-masked"]').text()).toBe('masked by the filter')
  })

  it('shows the latest five messages and counts the earlier ones', async () => {
    const messages = Array.from({ length: 8 }, (_, index) => ({
      id: 'hammock',
      text: `Message ${index + 1}`,
      masked: false,
      at: '2026-12-01T10:00:00Z',
    }))
    const host = await show(SocialChannel, props({ state: { ...quiet, messages } }))

    expect(host.findAll('[data-test="message-text"]').map((message) => message.text())).toEqual([
      'Message 4',
      'Message 5',
      'Message 6',
      'Message 7',
      'Message 8',
    ])
    expect(host.find('[data-test="messages-earlier"]').text()).toBe('3 earlier messages of yours, not shown.')
  })

  it('says what the application did with the last message', async () => {
    const result = {
      kind: 'done',
      state: quiet,
      result: {
        id: 'submarine',
        text: 'Which ********** parked a submarine in my spot again?',
        masked: true,
        channel: '#doomsday-device-ux',
        reaction: '🦂',
      },
    }
    const host = await show(SocialChannel, props({ result }))

    expect(host.find('[data-test="post-result"]').text()).toBe(
      'Posted in #doomsday-device-ux. The profanity filter masked a word of it. The channel reacted with 🦂.',
    )
    // The line comes into the page with its text: it is no live region, the page says the answer (SocialApp).
    expect(
      host
        .find('[data-test="post-result"]')
        .element.closest('[aria-live], [role="status"], [role="log"], [role="alert"]'),
    ).toBeNull()
    expect(host.find('[data-test="act-notice"]').exists()).toBe(false)
  })

  it("shows a refusal as the application's own answer, in place", async () => {
    const result = {
      kind: 'refused',
      message:
        'That message has 362 characters, and this workspace takes 280 at most. A channel is no place for a monologue.',
    }
    const host = await show(SocialChannel, props({ result }))
    const notice = host.find('[data-test="channel-composer"] [data-test="act-notice"]')

    expect(notice.attributes('data-kind')).toBe('refused')
    expect(notice.element.closest('[aria-live], [role="status"], [role="log"], [role="alert"]')).toBeNull()
    expect(notice.text()).toContain('The configuration says no')
    expect(notice.text()).toContain('A channel is no place for a monologue.')
    expect(host.find('[data-test="post-result"]').exists()).toBe(false)
  })

  it('holds every button while a message is on its way, and says which one is busy', async () => {
    const { host } = await mountInApp(SocialChannel, { props: props() })
    await offered(host, 'cupholders').trigger('click')
    await give(host, { acting: 'messages' })

    expect(host.findAll('[data-message]').every((button) => button.attributes('aria-disabled') === 'true')).toBe(true)
    expect(host.findAll('[aria-busy="true"]').map((button) => button.attributes('data-message'))).toEqual([
      'cupholders',
    ])

    // Another action of the page holds them too, and none of them is the busy one.
    await give(host, { acting: 'gifs' })
    expect(host.findAll('[data-message]').every((button) => button.attributes('aria-disabled') === 'true')).toBe(true)
    expect(host.findAll('[aria-busy="true"]')).toHaveLength(0)

    await give(host, { acting: undefined })
    expect(host.findAll('[data-message]').every((button) => button.attributes('aria-disabled') === undefined)).toBe(
      true,
    )
  })

  it('takes no second press while an action is on its way, and keeps its buttons in reach of the keyboard', async () => {
    const mounted = await mountInApp(SocialChannel, { props: props({ acting: 'poll-votes' }) })

    await offered(mounted.host, 'hammock').trigger('click')

    expect(mounted.inner().emitted('post')).toBeUndefined()
    // Held, not disabled: a disabled button would drop the focus of the keyboard.
    expect(offered(mounted.host, 'hammock').attributes('disabled')).toBeUndefined()
    expect(offered(mounted.host, 'hammock').attributes('aria-disabled')).toBe('true')
  })

  it('says that it waits for the messages while the application has not named them', async () => {
    const host = await show(SocialChannel, props({ choices: undefined }))

    expect(host.find('[data-test="composer-loading"]').text()).toBe('Asking ScorpioSlack which messages it takes.')
    expect(host.findAll('[data-message]')).toHaveLength(0)
  })

  it('shows what it would offer for a tenant that is not active, without a button', async () => {
    const host = await show(SocialChannel, props({ active: false }))
    const composer = host.find('[data-test="channel-composer"]')

    expect(composer.findAll('button')).toHaveLength(0)
    expect(composer.findAll('[data-message]')).toHaveLength(5)
    expect(composer.text()).toContain('ScorpioSlack takes nothing for this channel while its tenant is not active.')
    // What the filter would do still stands there.
    expect(offered(host, 'submarine').find('[data-test="fate"]').text()).toBe('the filter will mask it')
  })

  it('marks a setting that changed, beside the part it decides', async () => {
    const marks = markOf('moderation.profanityFilter', true, false)
    const settings = { ...doomsdayUx, moderation: { profanityFilter: false } }
    const host = await show(SocialChannel, props({ settings, marks }))

    expect(setting(host, 'moderation.profanityFilter').attributes('data-marked')).toBe('true')
    expect(setting(host, 'moderation.profanityFilter').find('[data-test="mark"]').text()).toBe('changed, was true')
    expect(setting(host, 'messages.maxLength').attributes('data-marked')).toBeUndefined()
  })
})

describe('the GIFs', () => {
  const props = (change: Record<string, unknown> = {}) => ({
    settings: doomsdayUx,
    state: quiet,
    active: true,
    marks: noMarks,
    acting: undefined,
    result: undefined,
    ...change,
  })

  const withGifs = (gifs: Partial<NonNullable<SocialSettings['gifs']>>): SocialSettings => ({
    ...doomsdayUx,
    gifs: { ...doomsdayUx.gifs, ...gifs },
  })

  const panel = (host: VueWrapper) => host.find('[data-test="social-gifs"]')

  it('offers the favorites of the workspace as stickers, each a button with its name', async () => {
    const host = await show(SocialGifs, props())
    const buttons = host.findAll('button[data-gif]')

    expect(host.find('h3').text()).toBe('Team-building GIFs')
    expect(buttons.map((button) => button.attributes('data-gif'))).toEqual([
      'thumbs-up',
      'volcano-high-five',
      'evil-laugh-but-friendly',
    ])
    expect(buttons.map((button) => button.text())).toEqual([
      'Post Thumbs up',
      'Post Volcano high five',
      'Post Evil laugh but friendly',
    ])
    // Each sticker is a drawing of the page itself: no image comes from anywhere.
    expect(buttons.map((button) => button.find('svg[data-sticker]').attributes('data-sticker'))).toEqual([
      'thumbs-up',
      'volcano-high-five',
      'evil-laugh-but-friendly',
    ])
    expect(host.findAll('img')).toHaveLength(0)
  })

  it('shows the quota of the day as a count, with a pip per GIF', async () => {
    const host = await show(SocialGifs, props({ state: { ...quiet, gifsToday: 3 } }))

    expect(panel(host).attributes('data-gate')).toBe('open')
    expect(host.find('[data-test="gif-gate"]').text()).toBe('Open')
    expect(host.find('[data-test="gif-standing"]').text()).toBe('3 of 10 today')
    expect(host.find('[data-test="gif-left"]').text()).toBe('7 left')
    expect(host.findAll('[data-test="gif-pips"] > span')).toHaveLength(10)
    expect(host.findAll('[data-test="gif-pips"] > [data-spent="true"]')).toHaveLength(3)
    // The pips are decoration: the count stands beside them in words.
    expect(host.find('[data-test="gif-pips"]').attributes('aria-hidden')).toBe('true')
    expect(setting(host, 'gifs.quotaPerDay').find('[data-test="setting-value"]').text()).toBe('10')
    expect(host.find('[data-test="gif-hint"]').exists()).toBe(false)
  })

  it('draws a large quota as a bar', async () => {
    const host = await show(SocialGifs, props({ settings: talentAcquisition, state: { ...quiet, gifsToday: 10 } }))

    expect(host.find('[data-test="gif-standing"]').text()).toBe('10 of 50 today')
    expect(host.find('[data-test="gif-pips"]').exists()).toBe(false)
    expect(host.find('[data-test="gif-bar"] > div').attributes('style')).toContain('width: 20%')
  })

  it('names the settings behind the stickers', async () => {
    const host = await show(SocialGifs, props())

    expect(setting(host, 'gifs.favourites').find('[data-test="path"]').text()).toBe('gifs.favourites')
    expect(setting(host, 'gifs.enabled').find('[data-test="setting-value"]').text()).toBe('true')
    expect(setting(host, 'gifs.rating').find('[data-test="setting-value"]').text()).toBe('pg')
  })

  it('says before the first GIF that there is none yet', async () => {
    const host = await show(SocialGifs, props())

    expect(host.find('[data-test="gifs-empty"]').text()).toBe('No GIF from you yet today. Pick a sticker.')
  })

  it('is frozen with a quota of zero: said in words, drawn on ice, and the stickers stay buttons', async () => {
    const marks = markOf('gifs.quotaPerDay', 10, 0)
    const host = await show(SocialGifs, props({ settings: withGifs({ quotaPerDay: 0 }), marks }))

    expect(panel(host).attributes('data-gate')).toBe('frozen')
    expect(host.find('[data-test="gif-gate"]').text()).toBe('Frozen')
    // A quota of zero has nothing to count against: no "0 of 0 today".
    expect(host.find('[data-test="gif-standing"]').text()).toBe('No GIFs today')
    expect(host.find('[data-test="gif-before-freeze"]').exists()).toBe(false)
    expect(host.find('[data-test="gif-left"]').exists()).toBe(false)
    expect(host.find('[data-test="gif-hint"]').text()).toBe(
      'The quota of this channel is 0 a day, so ScorpioSlack refuses every GIF. Press one and hear it from the application.',
    )
    expect(setting(host, 'gifs.quotaPerDay').find('[data-test="mark"]').text()).toBe('changed, was 10')

    const buttons = host.findAll('button[data-gif]')
    expect(buttons).toHaveLength(3)
    expect(buttons.every((button) => button.attributes('aria-disabled') === undefined)).toBe(true)
    expect(buttons.every((button) => button.find('[data-test="gif-frozen"]').text() === 'frozen')).toBe(true)
    expect(buttons.every((button) => button.find('svg').attributes('data-frozen') === 'true')).toBe(true)
    expect(host.find('[data-test="gifs-empty"]').exists()).toBe(false)
  })

  it('says what the visitor posted before the freeze, in words', async () => {
    const settings = withGifs({ quotaPerDay: 0 })
    const host = await show(SocialGifs, props({ settings, state: { ...quiet, gifsToday: 2 } }))

    expect(host.find('[data-test="gif-standing"]').text()).toBe('No GIFs today')
    expect(host.find('[data-test="gif-before-freeze"]').text()).toBe('You posted 2 before the freeze.')
    expect(host.find('[data-test="gif-quota"]').text()).not.toContain('of 0')
  })

  it('is used up once the session reached the quota', async () => {
    const host = await show(SocialGifs, props({ state: { ...quiet, gifsToday: 10 } }))

    expect(panel(host).attributes('data-gate')).toBe('reached')
    expect(host.find('[data-test="gif-gate"]').text()).toBe('Used up')
    expect(host.find('[data-test="gif-standing"]').text()).toBe('10 of 10 today')
    expect(host.findAll('[data-test="gif-pips"] > [data-spent="true"]')).toHaveLength(10)
    expect(host.find('[data-test="gif-hint"]').text()).toBe(
      'The quota of today is used up. Press one and ScorpioSlack says so itself.',
    )
    expect(host.findAll('button[data-gif]')).toHaveLength(3)
  })

  it('is switched off when the workspace says so', async () => {
    const host = await show(SocialGifs, props({ settings: withGifs({ enabled: false }) }))

    expect(panel(host).attributes('data-gate')).toBe('off')
    expect(host.find('[data-test="gif-gate"]').text()).toBe('Switched off')
    expect(host.find('[data-test="gif-hint"]').text()).toBe(
      'GIFs are switched off for the whole workspace. Press one and ScorpioSlack says so itself.',
    )
    expect(setting(host, 'gifs.enabled').find('[data-test="setting-value"]').text()).toBe('false')
  })

  it('counts without a limit where the channel has no quota', async () => {
    const settings = { ...doomsdayUx, gifs: { enabled: true, favourites: ['thumbs-up'] } }
    const host = await show(SocialGifs, props({ settings, state: { ...quiet, gifsToday: 4 } }))

    expect(panel(host).attributes('data-gate')).toBe('unlimited')
    expect(host.find('[data-test="gif-gate"]').text()).toBe('No quota')
    expect(host.find('[data-test="gif-standing"]').text()).toBe('4 today, and no quota')
    expect(setting(host, 'gifs.quotaPerDay').find('[data-test="setting-value"]').text()).toBe('not set')
    expect(setting(host, 'gifs.rating').find('[data-test="setting-value"]').text()).toBe('not set')
  })

  it('gives a favorite it has no drawing for the plain sticker, under its own name', async () => {
    const host = await show(SocialGifs, props({ settings: withGifs({ favourites: ['monorail-wave'] }) }))
    const button = host.find('button[data-gif="monorail-wave"]')

    expect(button.text()).toBe('Post Monorail wave')
    expect(button.find('svg').attributes('data-sticker')).toBe('plain')
  })

  it('says so when the workspace has no favorites', async () => {
    const host = await show(SocialGifs, props({ settings: withGifs({ favourites: [] }) }))

    expect(host.find('[data-test="gifs-none"]').text()).toBe('This workspace has no favorite GIFs.')
    expect(host.findAll('[data-gif]')).toHaveLength(0)
  })

  it('asks for a GIF by its name', async () => {
    const mounted = await mountInApp(SocialGifs, { props: props() })

    await mounted.host.find('button[data-gif="volcano-high-five"]').trigger('click')

    expect(mounted.inner().emitted('post')).toEqual([['volcano-high-five']])
  })

  it('shows the posted GIF with where the quota stands, as the application answered it', async () => {
    const result = {
      kind: 'done',
      state: { ...quiet, gifsToday: 3 },
      result: { gif: 'volcano-high-five', rating: 'pg', postedToday: 3, quotaPerDay: 10, remaining: 7 },
    }
    const host = await show(SocialGifs, props({ state: { ...quiet, gifsToday: 3 }, result }))
    const posted = host.find('[data-test="gif-result"]')

    expect(posted.element.closest('[aria-live], [role="status"], [role="log"], [role="alert"]')).toBeNull()
    expect(posted.attributes('data-gif')).toBe('volcano-high-five')
    expect(posted.find('svg[data-sticker]').attributes('data-sticker')).toBe('volcano-high-five')
    expect(posted.text()).toContain('Posted: Volcano high five.')
    expect(posted.find('[data-test="gif-result-standing"]').text()).toBe('Rated pg. That is 3 of 10 today, 7 left.')
  })

  it('answers without a quota in fewer words', async () => {
    const result = { kind: 'done', state: quiet, result: { gif: 'thumbs-up', postedToday: 4 } }
    const host = await show(SocialGifs, props({ result }))

    expect(host.find('[data-test="gif-result-standing"]').text()).toBe('That is 4 today.')
  })

  it("shows a refusal as the application's own answer, in place", async () => {
    const result = {
      kind: 'refused',
      message: 'The GIF quota of this channel is 0 a day. No GIFs until the doomsday device ships.',
    }
    const host = await show(SocialGifs, props({ settings: withGifs({ quotaPerDay: 0 }), result }))
    const notice = panel(host).find('[data-test="act-notice"]')

    expect(notice.attributes('data-kind')).toBe('refused')
    expect(notice.text()).toContain('The configuration says no')
    expect(notice.text()).toContain(
      'The GIF quota of this channel is 0 a day. No GIFs until the doomsday device ships.',
    )
    expect(host.find('[data-test="gif-result"]').exists()).toBe(false)
  })

  it('holds the stickers while an action is on its way, and takes no press meanwhile', async () => {
    const mounted = await mountInApp(SocialGifs, { props: props({ acting: 'messages' }) })
    const buttons = mounted.host.findAll('button[data-gif]')

    expect(buttons.every((button) => button.attributes('aria-disabled') === 'true')).toBe(true)
    // Held, not disabled: the focus of the keyboard stays where it is.
    expect(buttons.every((button) => button.attributes('disabled') === undefined)).toBe(true)

    await buttons[0]!.trigger('click')
    expect(mounted.inner().emitted('post')).toBeUndefined()
  })

  it('says which sticker is on its way', async () => {
    const { host } = await mountInApp(SocialGifs, { props: props() })
    await host.find('button[data-gif="evil-laugh-but-friendly"]').trigger('click')
    await give(host, { acting: 'gifs' })

    expect(host.findAll('[aria-busy="true"]').map((button) => button.attributes('data-gif'))).toEqual([
      'evil-laugh-but-friendly',
    ])
  })

  it('shows the stickers of a tenant that is not active, and none is a button', async () => {
    const host = await show(SocialGifs, props({ active: false }))

    expect(host.findAll('button')).toHaveLength(0)
    expect(host.findAll('[data-gif]')).toHaveLength(3)
    expect(host.find('[data-test="gifs-closed"]').text()).toBe(
      'ScorpioSlack takes nothing for this channel while its tenant is not active.',
    )
    // What the configuration would allow still stands there; the badge says that nothing is taken now.
    expect(host.find('[data-test="gif-standing"]').text()).toBe('0 of 10 today')
    expect(host.find('[data-test="gif-gate"]').text()).toBe('Tenant not active')
    expect(host.find('[data-test="gifs-empty"]').exists()).toBe(false)
  })
})

describe('the poll', () => {
  const props = (change: Record<string, unknown> = {}) => ({
    settings: doomsdayUx,
    state: quiet,
    active: true,
    marks: noMarks,
    acting: undefined,
    result: undefined,
    ...change,
  })

  const panel = (host: VueWrapper) => host.find('[data-test="social-poll"]')
  const option = (host: VueWrapper, letter: string) => host.find(`[data-option="${letter}"]`)

  it('asks the question of the channel, with its two options named out of it', async () => {
    const host = await show(SocialPoll, props())

    expect(host.find('h3').text()).toBe('The poll')
    expect(panel(host).attributes('data-poll')).toBe('open')
    expect(host.find('[data-test="poll-state"]').text()).toBe('Open')
    expect(host.find('[data-test="poll-question"]').text()).toBe('Big red button or friendly teal toggle?')
    expect(host.findAll('button[data-option]').map((button) => button.text())).toEqual([
      'AOption A: Big red button',
      'BOption B: Friendly teal toggle',
    ])
    // The two belong to the question.
    expect(host.find('[role="group"]').attributes('aria-labelledby')).toBe(
      host.find('[data-test="poll-question"]').attributes('id'),
    )
    expect(host.find('[data-test="poll-empty"]').text()).toBe('You have not voted yet.')
  })

  it('names the settings behind it', async () => {
    const host = await show(SocialPoll, props())

    expect(setting(host, 'poll.question').find('[data-test="path"]').text()).toBe('poll.question')
    expect(setting(host, 'poll.enabled').find('[data-test="setting-value"]').text()).toBe('true')
  })

  it('shows the letters alone for a question that names no two options', async () => {
    const settings = { ...doomsdayUx, poll: { enabled: true, question: 'Should the device have cupholders?' } }
    const host = await show(SocialPoll, props({ settings }))

    expect(host.findAll('button[data-option]').map((button) => button.text())).toEqual(['AOption A', 'BOption B'])
  })

  it("shows the visitor's vote in words and as a pressed button", async () => {
    const host = await show(SocialPoll, props({ state: { ...quiet, votes: { a: 0, b: 1, mine: 'b' } } }))

    expect(option(host, 'a').attributes('aria-pressed')).toBe('false')
    expect(option(host, 'b').attributes('aria-pressed')).toBe('true')
    expect(option(host, 'b').attributes('data-mine')).toBe('true')
    expect(option(host, 'b').find('[data-test="poll-mine"]').text()).toBe('your vote')
    expect(option(host, 'a').find('[data-test="poll-mine"]').exists()).toBe(false)
    expect(host.find('[data-test="poll-empty"]').exists()).toBe(false)
  })

  it('asks for a vote by its option', async () => {
    const mounted = await mountInApp(SocialPoll, { props: props() })

    await option(mounted.host, 'b').trigger('click')

    expect(mounted.inner().emitted('vote')).toEqual([['b']])
  })

  it("shows the application's remark on a vote", async () => {
    const result = {
      kind: 'done',
      state: quiet,
      result: { option: 'b', previous: 'a', message: 'Vote changed. Nobody at Globex will ask why.' },
    }
    const host = await show(SocialPoll, props({ result }))

    expect(host.find('[data-test="poll-result"]').text()).toBe('Vote changed. Nobody at Globex will ask why.')
    expect(
      host
        .find('[data-test="poll-result"]')
        .element.closest('[aria-live], [role="status"], [role="log"], [role="alert"]'),
    ).toBeNull()
  })

  it('says that a poll is closed, and still lets the visitor hear it from the application', async () => {
    const settings = { ...doomsdayUx, poll: { enabled: false, question: 'Big red button or friendly teal toggle?' } }
    const result = { kind: 'refused', message: 'The poll of this channel is closed. The decision was made without it.' }
    const host = await show(SocialPoll, props({ settings, result }))

    expect(panel(host).attributes('data-poll')).toBe('closed')
    expect(host.find('[data-test="poll-state"]').text()).toBe('Closed')
    expect(host.find('[data-test="poll-closed"]').text()).toBe(
      'The poll is closed. Press an option and ScorpioSlack says so itself.',
    )
    expect(host.findAll('button[data-option]')).toHaveLength(2)
    expect(setting(host, 'poll.enabled').find('[data-test="setting-value"]').text()).toBe('false')
    expect(panel(host).find('[data-test="act-notice"]').text()).toContain('The decision was made without it.')
    expect(host.find('[data-test="poll-empty"]').exists()).toBe(false)
  })

  it('says one quiet sentence in a channel without a poll, and offers nothing to press', async () => {
    const host = await show(SocialPoll, props({ settings: talentAcquisition }))

    expect(panel(host).attributes('data-poll')).toBe('none')
    expect(host.find('[data-test="poll-none"]').text()).toBe('This channel runs no poll. Nobody asked.')
    expect(host.findAll('button')).toHaveLength(0)
    expect(host.findAll('[data-option]')).toHaveLength(0)
    expect(host.find('[data-test="poll-state"]').exists()).toBe(false)
    expect(setting(host, 'poll').find('[data-test="setting-value"]').text()).toBe('not set')
  })

  it('shows the options of a tenant that is not active, and neither is a button', async () => {
    const host = await show(SocialPoll, props({ active: false }))

    expect(host.findAll('button')).toHaveLength(0)
    expect(host.findAll('[data-option]')).toHaveLength(2)
    expect(option(host, 'a').attributes('aria-pressed')).toBeUndefined()
    expect(host.find('[data-test="poll-state"]').text()).toBe('Tenant not active')
    expect(host.find('[data-test="poll-inactive"]').text()).toBe(
      'ScorpioSlack takes nothing for this channel while its tenant is not active.',
    )
  })

  it('holds the options while an action is on its way, and takes no press meanwhile', async () => {
    const mounted = await mountInApp(SocialPoll, { props: props({ acting: 'gifs' }) })
    const buttons = mounted.host.findAll('button[data-option]')

    expect(buttons.every((button) => button.attributes('aria-disabled') === 'true')).toBe(true)
    expect(buttons.every((button) => button.attributes('disabled') === undefined)).toBe(true)

    await buttons[1]!.trigger('click')
    expect(mounted.inner().emitted('vote')).toBeUndefined()
  })

  it('says which option is on its way', async () => {
    const { host } = await mountInApp(SocialPoll, { props: props() })
    await option(host, 'b').trigger('click')
    await give(host, { acting: 'poll-votes' })

    expect(host.findAll('[aria-busy="true"]').map((button) => button.attributes('data-option'))).toEqual(['b'])
  })
})

describe('a sticker', () => {
  it('is a drawing that no screen reader meets: the name stands beside it', async () => {
    const host = await show(SocialSticker, { gif: 'thumbs-up' })
    const drawing = host.find('svg')

    expect(drawing.attributes('aria-hidden')).toBe('true')
    expect(drawing.attributes('focusable')).toBe('false')
    expect(drawing.attributes('data-sticker')).toBe('thumbs-up')
    expect(host.findAll('image, use, foreignObject')).toHaveLength(0)
  })

  it('moves only when it was just posted', async () => {
    const still = await show(SocialSticker, { gif: 'evil-laugh-but-friendly' })
    const lively = await show(SocialSticker, { gif: 'evil-laugh-but-friendly', lively: true })

    expect(still.find('svg').classes()).not.toContain('sticker-lively')
    expect(lively.find('svg').classes()).toContain('sticker-lively')
  })

  it('goes on ice when it is frozen', async () => {
    const host = await show(SocialSticker, { gif: 'volcano-high-five', frozen: true })

    expect(host.find('svg').attributes('data-frozen')).toBe('true')
    expect(host.find('svg').findAll('g').at(-1)!.find('circle').attributes('fill')).toBe('#BAE6FD')
  })
})
