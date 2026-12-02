import { z } from 'zod'
import { commonSettingsShape, isoTime, sessionStateShape } from '@/api/app-schemas'

/**
 * The contract of the application `social` (ScorpioSlack, spec 3.6) as Zod schemas: the settings of a tenant, the
 * visitor's state in it, the canned messages of GET /api/app and the results of its three actions. A member that the
 * tenant's document does not set is absent, never null, so every member of the application's own is optional. A part
 * (`gifs`, `countdown`, `poll`) is absent as a whole when the document gave none of its values.
 */

/** The three actions of the application, by the last segment of their routes. */
export const socialActions = { messages: 'messages', gifs: 'gifs', pollVotes: 'poll-votes' } as const

/** The two options of a poll. The question names what they stand for. */
export const pollOptions = ['a', 'b'] as const
export const pollOptionSchema = z.enum(pollOptions)
export type PollOption = z.infer<typeof pollOptionSchema>

export const socialSettingsSchema = z.object({
  ...commonSettingsShape,
  /** The channel of the tenant, with its hash (`#doomsday-device-ux`), and how many people are in it. */
  channel: z.string().optional(),
  members: z.number().optional(),
  channels: z.object({ defaults: z.array(z.string()) }).optional(),
  messages: z.object({ maxLength: z.number().optional(), editWindowMinutes: z.number().optional() }).optional(),
  moderation: z.object({ profanityFilter: z.boolean() }).optional(),
  gifs: z
    .object({
      enabled: z.boolean().optional(),
      rating: z.string().optional(),
      favourites: z.array(z.string()).optional(),
      quotaPerDay: z.number().optional(),
    })
    .optional(),
  /**
   * `endsAt` stays a text here: the application sends the text of the document (ISO 8601 with up to seven digits of
   * fraction), and `parseTime` of social-logic.ts reads it. A text that is no time only leaves the clock out.
   */
  countdown: z
    .object({ title: z.string().optional(), endsAt: z.string().optional(), message: z.string().optional() })
    .optional(),
  pinned: z.array(z.string()).optional(),
  poll: z.object({ enabled: z.boolean().optional(), question: z.string().optional() }).optional(),
  icebreaker: z.string().optional(),
  reactions: z.object({ default: z.string() }).optional(),
  welcomeMessage: z.string().optional(),
})
export type SocialSettings = z.infer<typeof socialSettingsSchema>

/** A message of the session. `id` is the id of the canned message, so it repeats: a list is keyed by position. */
export const socialMessageSchema = z.object({ id: z.string(), text: z.string(), masked: z.boolean(), at: isoTime })
export type SocialMessage = z.infer<typeof socialMessageSchema>

export const socialStateSchema = z.object({
  ...sessionStateShape,
  /** The last twenty messages of the session in the tenant, the oldest first. */
  messages: z.array(socialMessageSchema),
  /** The GIFs of the session in the tenant. It never starts again while the session lives. */
  gifsToday: z.number(),
  /** The session's vote: `a` and `b` are 0 or 1 and add up to one at most. */
  votes: z.object({ a: z.number(), b: z.number(), mine: pollOptionSchema.nullable() }),
})
export type SocialState = z.infer<typeof socialStateSchema>

/** A canned message as GET /api/app offers it: the text as written, and whether the profanity filter works on it. */
export const messageChoiceSchema = z.object({ id: z.string(), text: z.string(), rude: z.boolean() })
export type MessageChoice = z.infer<typeof messageChoiceSchema>

export const socialChoicesSchema = z.object({ messages: z.array(messageChoiceSchema) })
export type SocialChoices = z.infer<typeof socialChoicesSchema>

/** POST …/messages: the message as the channel shows it. */
export const messageResultSchema = z.object({
  id: z.string(),
  text: z.string(),
  masked: z.boolean(),
  channel: z.string().optional(),
  reaction: z.string().optional(),
})
export type MessageResult = z.infer<typeof messageResultSchema>

/** POST …/gifs: the GIF, and where the session stands with the quota. No quota: neither `quotaPerDay` nor `remaining`. */
export const gifResultSchema = z.object({
  gif: z.string(),
  rating: z.string().optional(),
  postedToday: z.number(),
  quotaPerDay: z.number().optional(),
  remaining: z.number().optional(),
})
export type GifResult = z.infer<typeof gifResultSchema>

/** POST …/poll-votes: the vote, the one before it (absent with a first vote), and the application's remark. */
export const pollVoteResultSchema = z.object({
  option: pollOptionSchema,
  previous: pollOptionSchema.optional(),
  question: z.string().optional(),
  message: z.string(),
})
export type PollVoteResult = z.infer<typeof pollVoteResultSchema>
