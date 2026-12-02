import type { MessageChoice, PollOption, SocialSettings } from './social-schemas'

/**
 * What ScorpioSlack's page works out from a tenant's settings before the application is asked: how the countdown
 * reads, where the GIF quota stands, what the filter will do to a message. The application decides every action
 * itself; these only let the page say beforehand which setting will decide, and how.
 */

// ISO 8601 with its zone, as the application lets it through: a fraction of one to seven digits, then Z or an offset.
const isoTime = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(?:\.(\d{1,7}))?(Z|[+-]\d{2}:\d{2})$/

/**
 * A time of the platform in milliseconds since the epoch, or undefined for a text that is none. The platform writes
 * up to seven digits of fraction (`2026-12-08T10:00:00.1234567Z`), which not every browser's `Date.parse` takes, so
 * the parts are read here and the fraction is cut to milliseconds.
 */
export function parseTime(text: string | null | undefined): number | undefined {
  const match = isoTime.exec(text ?? '')
  if (!match) {
    return undefined
  }

  const [year, month, day, hour, minute, second] = match.slice(1, 7).map(Number) as [
    number,
    number,
    number,
    number,
    number,
    number,
  ]
  const milliseconds = Number((match[7] ?? '').padEnd(3, '0').slice(0, 3))
  const zone = match[8]!

  const time = new Date(0)
  time.setUTCFullYear(year, month - 1, day)
  time.setUTCHours(hour, minute, second, milliseconds)
  // A date that rolled over (the 31st of a short month, an hour 25) is no time.
  if (
    time.getUTCFullYear() !== year ||
    time.getUTCMonth() !== month - 1 ||
    time.getUTCDate() !== day ||
    time.getUTCHours() !== hour ||
    time.getUTCMinutes() !== minute ||
    time.getUTCSeconds() !== second
  ) {
    return undefined
  }

  if (zone === 'Z') {
    return time.getTime()
  }

  const offsetMinutes = Number(zone.slice(1, 3)) * 60 + Number(zone.slice(4, 6))
  return time.getTime() - (zone.startsWith('-') ? -1 : 1) * offsetMinutes * 60_000
}

/** What is left of a countdown, in the parts a clock shows. `over` once the end has come. */
export interface CountdownParts {
  days: number
  hours: number
  minutes: number
  seconds: number
  over: boolean
}

/** The time from `now` to `endsAt` (both in milliseconds), in whole seconds; all zeros once it is over. */
export function countdownParts(endsAt: number, now: number): CountdownParts {
  const left = Math.max(0, Math.floor((endsAt - now) / 1000))
  return {
    days: Math.floor(left / 86_400),
    hours: Math.floor((left % 86_400) / 3600),
    minutes: Math.floor((left % 3600) / 60),
    seconds: left % 60,
    over: endsAt <= now,
  }
}

/**
 * Where the GIFs of a channel stand, in the order the application decides:
 * - `off`: `gifs.enabled` is false, the workspace has no GIFs;
 * - `frozen`: the quota is zero (the scenario gif-freeze), nothing was ever allowed;
 * - `reached`: the session used the quota up;
 * - `open`: `left` more may be posted;
 * - `unlimited`: the channel has no quota.
 */
export type GifGate =
  | { kind: 'off'; posted: number }
  | { kind: 'frozen'; posted: number; quota: number }
  | { kind: 'reached'; posted: number; quota: number }
  | { kind: 'open'; posted: number; quota: number; left: number }
  | { kind: 'unlimited'; posted: number }

export function gifGate(gifs: SocialSettings['gifs'], posted: number): GifGate {
  if (gifs?.enabled === false) {
    return { kind: 'off', posted }
  }

  const quota = gifs?.quotaPerDay
  if (quota === undefined) {
    return { kind: 'unlimited', posted }
  }
  if (quota <= 0) {
    return { kind: 'frozen', posted, quota }
  }
  return posted >= quota ? { kind: 'reached', posted, quota } : { kind: 'open', posted, quota, left: quota - posted }
}

/**
 * What the channel will do with a canned message: refuse it as longer than `messages.maxLength`, mask its rude word
 * while `moderation.profanityFilter` is true, or post it as written. The length is counted as the application counts
 * it: in UTF-16 units.
 */
export type MessageFate = 'tooLong' | 'masked' | 'asWritten'

export function messageFate(
  choice: MessageChoice,
  settings: Pick<SocialSettings, 'messages' | 'moderation'>,
): MessageFate {
  const maxLength = settings.messages?.maxLength
  if (maxLength !== undefined && choice.text.length > maxLength) {
    return 'tooLong'
  }
  return choice.rude && settings.moderation?.profanityFilter === true ? 'masked' : 'asWritten'
}

const capitalized = (text: string) => (text ? text[0]!.toUpperCase() + text.slice(1) : text)

/**
 * The names of a poll's two options. The options are only `a` and `b`; the question names what they stand for
 * ("Big red button or friendly teal toggle?"). A question of exactly that form gives each option its half; any
 * other question leaves both without a name, and the page shows the letters alone.
 */
export function pollLabels(question: string | undefined): Partial<Record<PollOption, string>> {
  const halves = (question ?? '')
    .trim()
    .replace(/\?+$/, '')
    .split(/\s+or\s+/i)
  const [a, b] = halves.map((half) => half.trim())

  return halves.length === 2 && a && b ? { a: capitalized(a), b: capitalized(b) } : {}
}

/** The drawings this page has. Any other favorite gets the plain sticker. */
export const stickerNames = ['thumbs-up', 'volcano-high-five', 'evil-laugh-but-friendly'] as const
export type StickerName = (typeof stickerNames)[number]

export const stickerOf = (gif: string): StickerName | 'plain' =>
  (stickerNames as readonly string[]).includes(gif) ? (gif as StickerName) : 'plain'

/** A favorite as words: `volcano-high-five` reads "Volcano high five". The name itself is what the action takes. */
export const gifLabel = (gif: string): string => capitalized(gif.replaceAll(/[-_]+/g, ' ').trim()) || gif

/**
 * The whole minutes a message can still be edited: `messages.editWindowMinutes` from the moment it was posted.
 * Zero once the window closed; undefined when the workspace sets no window or a time is missing.
 */
export function editMinutesLeft(
  postedAt: number | undefined,
  windowMinutes: number | undefined,
  now: number | undefined,
): number | undefined {
  if (postedAt === undefined || windowMinutes === undefined || now === undefined) {
    return undefined
  }
  return Math.max(0, Math.ceil((postedAt + windowMinutes * 60_000 - now) / 60_000))
}
