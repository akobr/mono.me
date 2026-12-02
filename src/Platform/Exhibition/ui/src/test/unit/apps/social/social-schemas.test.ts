import { describe, expect, it } from 'vitest'
import { tenantsAnswerSchema } from '@/api/app-schemas'
import {
  gifResultSchema,
  messageResultSchema,
  pollVoteResultSchema,
  socialChoicesSchema,
  socialSettingsSchema,
  socialStateSchema,
} from '@/components/apps/social/social-schemas'
import socialApp from '@/mock/fixtures/social.app.json'
import socialTenants from '@/mock/fixtures/social.tenants.json'
import { mismatchOf } from '../../../fixtures'

// The schemas of ScorpioSlack's page against the real answers of the application: the fixtures that its .NET tests
// write, and the examples of its engineer's report for what no fixture holds (a state after some actions, the
// results of the three actions). A member that a schema refuses or would drop fails with its path.

const doomsdayUx = 'exe.globex.social.doomsday-ux'
const talentAcquisition = 'exe.globex.social.talent-acquisition'

const tenants = tenantsAnswerSchema.parse(socialTenants).tenants
const tenantOf = (key: string) => tenants.find((tenant) => tenant.key === key)!

describe('the settings of a channel', () => {
  it.each([doomsdayUx, talentAcquisition])('fit the fixture of %s, member for member', (key) => {
    expect(mismatchOf(socialSettingsSchema, tenantOf(key).settings)).toBeUndefined()
  })

  it('have a poll in #doomsday-device-ux and none in #welcome-to-cypress-creek', () => {
    const ux = socialSettingsSchema.parse(tenantOf(doomsdayUx).settings)
    const talent = socialSettingsSchema.parse(tenantOf(talentAcquisition).settings)

    expect(ux.poll).toEqual({ enabled: true, question: 'Big red button or friendly teal toggle?' })
    expect(talent.poll).toBeUndefined()
    expect([ux.gifs?.quotaPerDay, talent.gifs?.quotaPerDay]).toEqual([10, 50])
    expect([ux.channel, talent.channel]).toEqual(['#doomsday-device-ux', '#welcome-to-cypress-creek'])
  })

  it('take a document that sets nothing of the application: every member of its own is optional', () => {
    const common = {
      application: {},
      branding: { primaryColor: '#2E8B57' },
      support: {},
      features: [],
    }

    expect(mismatchOf(socialSettingsSchema, common)).toBeUndefined()
  })

  it('take a part with one of its values alone', () => {
    const settings = socialSettingsSchema.parse({
      application: {},
      branding: { primaryColor: '#2E8B57' },
      support: {},
      features: [],
      // The quota comes from the AppUsage, the rest of the GIFs from the Solution: the part can be the quota alone.
      gifs: { quotaPerDay: 0 },
      countdown: { title: 'West Coast takeover' },
      poll: { question: 'Hammock or volcano?' },
      messages: { editWindowMinutes: 15 },
    })

    expect(settings.gifs).toEqual({ quotaPerDay: 0 })
    expect(settings.countdown).toEqual({ title: 'West Coast takeover' })
    expect(settings.poll).toEqual({ question: 'Hammock or volcano?' })
  })

  it('keep the end of the countdown as the text of the document, with its seven digits of fraction', () => {
    const settings = structuredClone(tenantOf(doomsdayUx).settings) as unknown as { countdown: { endsAt: string } }
    settings.countdown.endsAt = '2026-12-08T10:00:00.1234567Z'

    expect(socialSettingsSchema.parse(settings).countdown?.endsAt).toBe('2026-12-08T10:00:00.1234567Z')
  })

  it('name the member that has another type', () => {
    const settings = structuredClone(tenantOf(doomsdayUx).settings) as unknown as { gifs: { quotaPerDay: unknown } }
    settings.gifs.quotaPerDay = 'ten'

    expect(mismatchOf(socialSettingsSchema, settings)).toMatch(/^gifs\.quotaPerDay: /)
  })
})

describe('the state of a visitor', () => {
  it.each([doomsdayUx, talentAcquisition])('fits the empty state of %s', (key) => {
    expect(mismatchOf(socialStateSchema, tenantOf(key).state)).toBeUndefined()
    expect(socialStateSchema.parse(tenantOf(key).state)).toEqual({
      startedAt: null,
      messages: [],
      gifsToday: 0,
      votes: { a: 0, b: 0, mine: null },
    })
  })

  it('fits a state after some actions', () => {
    const state = {
      startedAt: '2026-12-01T10:00:00Z',
      messages: [
        {
          id: 'cookies',
          text: 'Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.',
          masked: false,
          at: '2026-12-01T10:00:00Z',
        },
        {
          id: 'submarine',
          text: 'Which ********** parked a submarine in my spot again?',
          masked: true,
          at: '2026-12-01T10:00:05Z',
        },
      ],
      gifsToday: 1,
      votes: { a: 0, b: 1, mine: 'b' },
    }

    expect(mismatchOf(socialStateSchema, state)).toBeUndefined()
  })

  it('refuses a vote for an option that no poll has', () => {
    const state = { startedAt: null, messages: [], gifsToday: 0, votes: { a: 0, b: 0, mine: 'c' } }

    expect(mismatchOf(socialStateSchema, state)).toMatch(/^votes\.mine: /)
  })
})

describe('the canned messages', () => {
  it('fit the choices of GET /api/app, member for member', () => {
    expect(mismatchOf(socialChoicesSchema, socialApp.choices)).toBeUndefined()
  })

  it('are five, in the order of the application, with one rude one', () => {
    const { messages } = socialChoicesSchema.parse(socialApp.choices)

    expect(messages.map((message) => message.id)).toEqual([
      'cookies',
      'hammock',
      'cupholders',
      'submarine',
      'monologue',
    ])
    expect(messages.filter((message) => message.rude).map((message) => message.id)).toEqual(['submarine'])
  })
})

describe('the results of the three actions', () => {
  it('fit a posted message, with and without the channel and the reaction', () => {
    const message = {
      id: 'submarine',
      text: 'Which ********** parked a submarine in my spot again?',
      masked: true,
      channel: '#doomsday-device-ux',
      reaction: '🦂',
    }

    expect(mismatchOf(messageResultSchema, message)).toBeUndefined()
    expect(mismatchOf(messageResultSchema, { id: 'cookies', text: 'Take two.', masked: false })).toBeUndefined()
  })

  it('fit a posted GIF, with and without a quota', () => {
    const gif = { gif: 'thumbs-up', rating: 'pg', postedToday: 1, quotaPerDay: 10, remaining: 9 }

    expect(mismatchOf(gifResultSchema, gif)).toBeUndefined()
    expect(mismatchOf(gifResultSchema, { gif: 'thumbs-up', postedToday: 4 })).toBeUndefined()
  })

  it('fit a first vote and a moved one', () => {
    const first = {
      option: 'a',
      question: 'Big red button or friendly teal toggle?',
      message: 'Your vote is in. Hank Scorpio reads every one of them. He has people for that.',
    }
    const moved = { ...first, option: 'b', previous: 'a', message: 'Vote changed. Nobody at Globex will ask why.' }

    expect(mismatchOf(pollVoteResultSchema, first)).toBeUndefined()
    expect(mismatchOf(pollVoteResultSchema, moved)).toBeUndefined()
    expect(mismatchOf(pollVoteResultSchema, { option: 'a', message: 'Noted.' })).toBeUndefined()
  })
})
