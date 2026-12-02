import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { appClient } from '@/api/apps'
import type { ActionAnswer, TenantView } from '@/api/app-schemas'
import type { BackendError } from '@/api/errors'
import {
  gifResultSchema,
  messageResultSchema,
  pollVoteResultSchema,
  socialActions,
  socialSettingsSchema,
  socialStateSchema,
  type SocialSettings,
  type SocialState,
} from '@/components/apps/social/social-schemas'
import { mockActionsOf, type MockActionOutcome } from '@/mock/apps'
import socialTenants from '@/mock/fixtures/social.tenants.json'
import { socialMockActions } from '@/mock/modules/social'
import { startMockRun } from '@/mock/stage'
import { mismatchOf } from '../../../fixtures'
import { useMockBackends } from '../../../mock-backends'

// The three actions of the mock application "social" (app/mock/modules/social.ts). They follow the rules and the
// sentences of the real ScorpioSlack, so the mock, the page and the e2e tests agree with it. First through the
// client of the SPA, as a visitor of the mock meets them; then by themselves, with settings that no scenario makes.

const t0 = Date.parse('2026-12-01T10:00:00Z')
const doomsdayUx = 'exe.globex.social.doomsday-ux'
const talentAcquisition = 'exe.globex.social.talent-acquisition'

useMockBackends()

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'], now: t0 + 7000 })
})
afterEach(() => {
  vi.useRealTimers()
})

const social = () => appClient('social')
const post = (tenant: string, message: unknown) => social().postAction(tenant, socialActions.messages, { message })
const gif = (tenant: string, name: unknown) => social().postAction(tenant, socialActions.gifs, { gif: name })
const vote = (tenant: string, option: unknown) => social().postAction(tenant, socialActions.pollVotes, { option })

const failure = (call: Promise<unknown>) =>
  call.then(
    () => undefined,
    (error: BackendError) => error,
  )

function resultOf(answer: ActionAnswer): unknown {
  expect(answer.outcome).toBe('Done')
  return (answer as Extract<ActionAnswer, { outcome: 'Done' }>).result
}

const refusalOf = (answer: ActionAnswer) =>
  answer.outcome === 'Refused' ? answer.reason : `not refused: ${answer.outcome}`

const stateOf = (answer: ActionAnswer) => socialStateSchema.parse(answer.state)

const emptyState: SocialState = { startedAt: null, messages: [], gifsToday: 0, votes: { a: 0, b: 0, mine: null } }

describe('the mock of social', () => {
  it('has the three actions of the application', () => {
    expect(mockActionsOf('social')).toEqual(expect.arrayContaining(['messages', 'gifs', 'poll-votes']))
  })
})

describe('a message in the mock of social', () => {
  it('is posted as written, with the channel and its reaction, and starts the session', async () => {
    const answer = await post(doomsdayUx, 'cookies')
    const result = resultOf(answer)

    expect(mismatchOf(messageResultSchema, result)).toBeUndefined()
    // The answer of the real application, as its report prints it.
    expect(result).toEqual({
      id: 'cookies',
      text: 'Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.',
      masked: false,
      channel: '#doomsday-device-ux',
      reaction: '🦂',
    })
    expect(answer.state).toEqual({
      startedAt: '2026-12-01T10:00:07Z',
      messages: [
        {
          id: 'cookies',
          text: 'Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.',
          masked: false,
          at: '2026-12-01T10:00:07Z',
        },
      ],
      gifsToday: 0,
      votes: { a: 0, b: 0, mine: null },
    })
  })

  it('masks the rude word while the filter of the workspace is on: every letter an asterisk', async () => {
    const result = messageResultSchema.parse(resultOf(await post(doomsdayUx, 'submarine')))

    expect(result.text).toBe('Which ********** parked a submarine in my spot again?')
    expect(result.masked).toBe(true)
    // The text keeps its length, as with the real filter.
    expect(result.text).toHaveLength('Which nincompoop parked a submarine in my spot again?'.length)
  })

  it('is kept for the session, per tenant: the next poll has it in its channel only', async () => {
    await post(doomsdayUx, 'hammock')
    await post(doomsdayUx, 'submarine')

    const tenants = (await social().getTenants()).tenants
    const mine = socialStateSchema.parse(tenants.find((tenant) => tenant.key === doomsdayUx)!.state)

    expect(mine.messages.map((message) => [message.id, message.masked])).toEqual([
      ['hammock', false],
      ['submarine', true],
    ])
    expect(tenants.find((tenant) => tenant.key === talentAcquisition)!.state).toEqual(socialTenants.tenants[1]!.state)
  })

  it('keeps the last twenty of the session, the oldest first', async () => {
    for (let index = 0; index < 22; index++) {
      vi.setSystemTime(t0 + 7000 + index * 1000)
      await post(talentAcquisition, index === 0 ? 'cookies' : index === 21 ? 'submarine' : 'hammock')
    }

    const state = stateOf(await post(talentAcquisition, 'cupholders'))

    expect(state.messages).toHaveLength(20)
    expect(state.messages.some((message) => message.id === 'cookies')).toBe(false)
    expect(state.messages.at(-2)!.id).toBe('submarine')
    expect(state.messages.at(-1)!.id).toBe('cupholders')
    expect(state.startedAt).toBe('2026-12-01T10:00:07Z')
  })

  it.each([['Cookies'], ['a text of my own'], [''], [undefined], [7]])(
    'answers 400 to %s, which is none of the canned messages, and keeps nothing',
    async (message) => {
      const error = await failure(post(doomsdayUx, message))

      expect(error).toMatchObject({
        status: 400,
        code: 'InvalidInput',
        detail: 'A message is one of the canned ones: cookies, hammock, cupholders, submarine, monologue.',
      })
      expect((await social().getTenants()).tenants[0]!.state).toEqual(emptyState)
    },
  )
})

describe('a GIF in the mock of social', () => {
  it('is counted against the quota of the channel', async () => {
    const answer = await gif(doomsdayUx, 'thumbs-up')
    const result = resultOf(answer)

    expect(mismatchOf(gifResultSchema, result)).toBeUndefined()
    expect(result).toEqual({ gif: 'thumbs-up', rating: 'pg', postedToday: 1, quotaPerDay: 10, remaining: 9 })
    expect(stateOf(answer)).toEqual({
      startedAt: '2026-12-01T10:00:07Z',
      messages: [],
      gifsToday: 1,
      votes: { a: 0, b: 0, mine: null },
    })
  })

  it('has a quota per channel: fifty in #welcome-to-cypress-creek', async () => {
    expect(resultOf(await gif(talentAcquisition, 'volcano-high-five'))).toEqual({
      gif: 'volcano-high-five',
      rating: 'pg',
      postedToday: 1,
      quotaPerDay: 50,
      remaining: 49,
    })
  })

  it('is refused once the quota of the day is used up, with the quota and the count in the reason', async () => {
    for (let index = 1; index <= 10; index++) {
      const posted = gifResultSchema.parse(resultOf(await gif(doomsdayUx, 'evil-laugh-but-friendly')))
      expect([posted.postedToday, posted.remaining]).toEqual([index, 10 - index])
    }

    const eleventh = await gif(doomsdayUx, 'thumbs-up')

    expect(refusalOf(eleventh)).toBe(
      'The GIF quota of this channel is 10 a day, and you have posted 10. Use your words until tomorrow.',
    )
    expect(stateOf(eleventh).gifsToday).toBe(10)
    // The other channel has its own count and its own quota.
    expect(gifResultSchema.parse(resultOf(await gif(talentAcquisition, 'thumbs-up'))).postedToday).toBe(1)
  })

  it('is refused in #doomsday-device-ux only while gif-freeze is applied: the quota is zero there', async () => {
    expect(startMockRun('gif-freeze', 'other', Date.now()).ok).toBe(true)
    vi.setSystemTime(Date.now() + 6000)

    const frozen = await gif(doomsdayUx, 'thumbs-up')

    expect(refusalOf(frozen)).toBe('The GIF quota of this channel is 0 a day. No GIFs until the doomsday device ships.')
    // A refusal starts no session.
    expect(stateOf(frozen)).toEqual(emptyState)
    expect(gifResultSchema.parse(resultOf(await gif(talentAcquisition, 'thumbs-up')))).toMatchObject({
      quotaPerDay: 50,
      remaining: 49,
    })
  })

  it.each([['Thumbs-Up'], ['monorail-wave'], [''], [undefined]])(
    'answers 400 to %s, which is none of the favorites',
    async (name) => {
      expect(await failure(gif(doomsdayUx, name))).toMatchObject({
        status: 400,
        code: 'InvalidInput',
        detail: "A GIF is one of gifs.favourites of this tenant's settings.",
      })
    },
  )
})

describe('a vote in the mock of social', () => {
  it('is taken where the channel runs a poll, with the remark of the application', async () => {
    const answer = await vote(doomsdayUx, 'a')
    const result = resultOf(answer)

    expect(mismatchOf(pollVoteResultSchema, result)).toBeUndefined()
    expect(result).toEqual({
      option: 'a',
      question: 'Big red button or friendly teal toggle?',
      message: 'Your vote is in. Hank Scorpio reads every one of them. He has people for that.',
    })
    expect(stateOf(answer).votes).toEqual({ a: 1, b: 0, mine: 'a' })
  })

  it('moves with a second vote, and notes a repeated one', async () => {
    await vote(doomsdayUx, 'a')

    const moved = await vote(doomsdayUx, 'b')
    const again = await vote(doomsdayUx, 'b')

    expect(resultOf(moved)).toMatchObject({
      option: 'b',
      previous: 'a',
      message: 'Vote changed. Nobody at Globex will ask why.',
    })
    expect(stateOf(moved).votes).toEqual({ a: 0, b: 1, mine: 'b' })
    expect(resultOf(again)).toMatchObject({
      option: 'b',
      previous: 'b',
      message: 'You voted for that already. The enthusiasm is noted.',
    })
    expect(stateOf(again).votes).toEqual({ a: 0, b: 1, mine: 'b' })
  })

  it('is refused in the channel without a poll, and the state stays empty', async () => {
    const answer = await vote(talentAcquisition, 'a')

    expect(refusalOf(answer)).toBe('This channel runs no poll. Nobody asked, so nobody votes.')
    expect(stateOf(answer)).toEqual(emptyState)
  })

  it.each([['A'], ['c'], [''], [undefined]])('answers 400 to the option %s, in either channel', async (option) => {
    for (const tenant of [doomsdayUx, talentAcquisition]) {
      expect(await failure(vote(tenant, option))).toMatchObject({
        status: 400,
        code: 'InvalidInput',
        detail: 'A vote takes an option: a or b.',
      })
    }
  })
})

describe('the rules of the three actions, with settings that no scenario makes', () => {
  const baseline = socialSettingsSchema.parse(socialTenants.tenants[0]!.settings)

  /** Runs one action of the mock by itself: the settings and the state are the test's own. */
  function run(
    action: keyof typeof socialMockActions,
    body: Record<string, unknown>,
    settings: SocialSettings,
    state: SocialState = emptyState,
  ): MockActionOutcome {
    return socialMockActions[action]({
      app: 'social',
      tenant: socialTenants.tenants[0] as unknown as TenantView,
      settings,
      state,
      body,
      now: '2026-12-01T10:00:07Z',
      setState: () => {},
      done: (result, next) => ({ kind: 'done', result, state: next ?? state }),
      refused: (reason) => ({ kind: 'refused', reason }),
      invalid: (detail) => ({ kind: 'invalid', detail }),
    })
  }

  /** The result of a done action as it travels: a member that is undefined is absent. */
  function resultOnTheWire(outcome: MockActionOutcome): unknown {
    expect(outcome.kind).toBe('done')
    return JSON.parse(JSON.stringify((outcome as Extract<MockActionOutcome, { kind: 'done' }>).result))
  }

  it('posts the rude word as written when the filter is off, or not set', () => {
    for (const moderation of [{ profanityFilter: false }, undefined]) {
      const outcome = run('messages', { message: 'submarine' }, { ...baseline, moderation })

      expect(outcome).toMatchObject({
        kind: 'done',
        result: { text: 'Which nincompoop parked a submarine in my spot again?', masked: false },
      })
    }
  })

  it('refuses a message that is longer than messages.maxLength, with both numbers in the reason', () => {
    const short = { ...baseline, messages: { maxLength: 280 } }

    expect(run('messages', { message: 'monologue' }, short)).toEqual({
      kind: 'refused',
      reason:
        'That message has 362 characters, and this workspace takes 280 at most. A channel is no place for a monologue.',
    })
    expect(run('messages', { message: 'cookies' }, short).kind).toBe('done')
    // Exactly as long as the workspace allows is still a message.
    expect(run('messages', { message: 'monologue' }, { ...baseline, messages: { maxLength: 362 } }).kind).toBe('done')
    expect(run('messages', { message: 'monologue' }, { ...baseline, messages: undefined }).kind).toBe('done')
  })

  it('leaves the channel and the reaction out of the result where the settings have none', () => {
    const outcome = run('messages', { message: 'cookies' }, { ...baseline, channel: undefined, reactions: undefined })

    expect(mismatchOf(messageResultSchema, resultOnTheWire(outcome))).toBeUndefined()
    expect(resultOnTheWire(outcome)).toEqual({
      id: 'cookies',
      text: 'Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.',
      masked: false,
    })
  })

  it('refuses every GIF while the workspace has them switched off, whatever the quota says', () => {
    const off = { ...baseline, gifs: { ...baseline.gifs, enabled: false } }

    expect(run('gifs', { gif: 'thumbs-up' }, off)).toEqual({
      kind: 'refused',
      reason: 'GIFs are switched off in this workspace. Please emote in writing.',
    })
    // The input is checked first: a GIF that is no favorite is a wrong input even then.
    expect(run('gifs', { gif: 'monorail-wave' }, off).kind).toBe('invalid')
  })

  it('posts on without a quota, and answers neither the quota nor what is left', () => {
    const free = { ...baseline, gifs: { enabled: true, favourites: ['thumbs-up'] } }
    const outcome = run('gifs', { gif: 'thumbs-up' }, free, { ...emptyState, gifsToday: 99 })

    expect(mismatchOf(gifResultSchema, resultOnTheWire(outcome))).toBeUndefined()
    expect(resultOnTheWire(outcome)).toEqual({
      gif: 'thumbs-up',
      postedToday: 100,
    })
  })

  it('answers 400 to any GIF where the settings have no favorites', () => {
    expect(run('gifs', { gif: 'thumbs-up' }, { ...baseline, gifs: { quotaPerDay: 10 } }).kind).toBe('invalid')
    expect(run('gifs', { gif: 'thumbs-up' }, { ...baseline, gifs: undefined }).kind).toBe('invalid')
  })

  it('refuses a vote while the poll is closed, and keeps the vote of before', () => {
    const voted: SocialState = { ...emptyState, votes: { a: 1, b: 0, mine: 'a' } }

    for (const enabled of [false, undefined]) {
      const closed = { ...baseline, poll: { enabled, question: 'Big red button or friendly teal toggle?' } }

      expect(run('poll-votes', { option: 'b' }, closed, voted)).toEqual({
        kind: 'refused',
        reason: 'The poll of this channel is closed. The decision was made without it.',
      })
    }
  })

  it('leaves the question out of the result where the poll has none', () => {
    const outcome = run('poll-votes', { option: 'b' }, { ...baseline, poll: { enabled: true } })

    expect(mismatchOf(pollVoteResultSchema, resultOnTheWire(outcome))).toBeUndefined()
    expect(resultOnTheWire(outcome)).toEqual({
      option: 'b',
      message: 'Your vote is in. Hank Scorpio reads every one of them. He has people for that.',
    })
  })
})
