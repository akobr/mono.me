import {
  socialActions,
  socialChoicesSchema,
  type GifResult,
  type MessageResult,
  type PollVoteResult,
  type SocialMessage,
  type SocialSettings,
  type SocialState,
} from '@/components/apps/social/social-schemas'
import { defineMockActions, type MockAction } from '../apps'
import socialApp from '../fixtures/social.app.json'

/**
 * The three actions of the mock ScorpioSlack, by the rules of the real one (Apps.Social/src/SocialApp.cs) and with
 * its sentences, so a visitor of the mock and a test see the same kinds of answers: a message that is masked or
 * refused as too long, a GIF that is counted against the channel's quota, a vote that moves.
 */

type SocialAction = MockAction<SocialSettings, SocialState>

// The canned messages are the application's own list: the mock takes the one of its fixture, as it offers it.
const canned = socialChoicesSchema.parse(socialApp.choices).messages

/** How many messages of a session a channel keeps. */
const keptMessages = 20

// The filter's one word, as rude as a cartoon gets. Every letter of it becomes an asterisk.
const rudeWord = /nincompoop/gi

const noSuchMessage = `A message is one of the canned ones: ${canned.map((message) => message.id).join(', ')}.`

/** POST …/messages with { message }: not longer than messages.maxLength, masked while the filter is on. */
const messages: SocialAction = ({ settings, state, body, now, done, refused, invalid }) => {
  const message = canned.find((entry) => entry.id === body.message)
  if (!message) {
    return invalid(noSuchMessage)
  }

  const maxLength = settings.messages?.maxLength
  if (maxLength !== undefined && message.text.length > maxLength) {
    return refused(
      `That message has ${message.text.length} characters, and this workspace takes ${maxLength} at most. A channel is no place for a monologue.`,
    )
  }

  const text =
    settings.moderation?.profanityFilter === true
      ? message.text.replaceAll(rudeWord, (word) => '*'.repeat(word.length))
      : message.text
  const posted: SocialMessage = { id: message.id, text, masked: text !== message.text, at: now }
  const result: MessageResult = {
    id: posted.id,
    text,
    masked: posted.masked,
    channel: settings.channel,
    reaction: settings.reactions?.default,
  }

  return done(result, { ...state, messages: [...state.messages.slice(-(keptMessages - 1)), posted] })
}

/** POST …/gifs with { gif }: one of the favorites, while GIFs are on and the channel's quota is not used up. */
const gifs: SocialAction = ({ settings, state, body, done, refused, invalid }) => {
  const gif = settings.gifs?.favourites?.find((entry) => entry === body.gif)
  if (gif === undefined) {
    return invalid("A GIF is one of gifs.favourites of this tenant's settings.")
  }
  if (settings.gifs?.enabled === false) {
    return refused('GIFs are switched off in this workspace. Please emote in writing.')
  }

  const quota = settings.gifs?.quotaPerDay
  if (quota !== undefined && state.gifsToday >= quota) {
    return refused(
      quota <= 0
        ? `The GIF quota of this channel is ${quota} a day. No GIFs until the doomsday device ships.`
        : `The GIF quota of this channel is ${quota} a day, and you have posted ${state.gifsToday}. Use your words until tomorrow.`,
    )
  }

  const postedToday = state.gifsToday + 1
  const result: GifResult = {
    gif,
    rating: settings.gifs?.rating,
    postedToday,
    quotaPerDay: quota,
    remaining: quota === undefined ? undefined : quota - postedToday,
  }

  return done(result, { ...state, gifsToday: postedToday })
}

/** POST …/poll-votes with { option }: a or b, where the channel runs a poll. A second vote moves the first. */
const pollVotes: SocialAction = ({ settings, state, body, done, refused, invalid }) => {
  const option = body.option === 'a' || body.option === 'b' ? body.option : undefined
  if (option === undefined) {
    return invalid('A vote takes an option: a or b.')
  }
  if (!settings.poll) {
    return refused('This channel runs no poll. Nobody asked, so nobody votes.')
  }
  if (settings.poll.enabled !== true) {
    return refused('The poll of this channel is closed. The decision was made without it.')
  }

  const previous = state.votes.mine ?? undefined
  const result: PollVoteResult = {
    option,
    previous,
    question: settings.poll.question,
    message:
      previous === undefined
        ? 'Your vote is in. Hank Scorpio reads every one of them. He has people for that.'
        : previous === option
          ? 'You voted for that already. The enthusiasm is noted.'
          : 'Vote changed. Nobody at Globex will ask why.',
  }

  return done(result, { ...state, votes: { a: option === 'a' ? 1 : 0, b: option === 'b' ? 1 : 0, mine: option } })
}

/** The actions by the last segment of their routes; a test calls them with settings of its own. */
export const socialMockActions = {
  [socialActions.messages]: messages,
  [socialActions.gifs]: gifs,
  [socialActions.pollVotes]: pollVotes,
} satisfies Record<string, SocialAction>

export default defineMockActions<SocialSettings, SocialState>('social', socialMockActions)
