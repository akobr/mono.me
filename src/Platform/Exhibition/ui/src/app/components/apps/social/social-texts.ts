import { gifLabel } from './social-logic'
import type { GifResult, MessageResult } from './social-schemas'

/**
 * Every text of ScorpioSlack's page, so a change of the wording is this one file. What a tenant's settings say (the
 * channel, the welcome message, the countdown, the question of the poll) is never here, and neither is what the
 * application answers (the reason of a refusal, its remark on a vote): the page shows those as they come.
 */

const count = (value: number, one: string, many: string) => `${value} ${value === 1 ? one : many}`

export const socialTexts = {
  /** Beside a path: the mark of a value that a poll saw change. */
  changed: 'changed',
  was: (old: string) => `was ${old}`,
  /** A member that the configuration of the tenant does not have. */
  notSet: 'not set',
  /** A tenant that is not Active: the page shows what the application would offer, without the buttons. */
  closed: (application: string) => `${application} takes nothing for this channel while its tenant is not active.`,
  /** The badge of a panel of such a tenant, in place of what the configuration would allow. */
  onHold: 'Tenant not active',

  countdown: {
    heading: 'The countdown',
    lead: (company: string) => `The widget that ${company} pins to every channel.`,
    /** Above the title, on the widget. */
    to: 'Counting down to',
    untitled: 'A countdown without a title',
    clock: 'Time left',
    days: (value: number) => (value === 1 ? 'day' : 'days'),
    hours: (value: number) => (value === 1 ? 'hour' : 'hours'),
    minutes: 'min',
    seconds: 's',
    over: 'The time is up. Somebody should tell the coast.',
    /** While the updates are paused. */
    standing: 'The clock stands while updates are paused.',
    noEnd: 'No end is set, so there is nothing to count.',
    endsAt: 'The platform sets the end anew at every read, so the count starts over each time.',
    none: 'This channel counts down to nothing. A quiet week.',
  },

  channel: {
    unnamed: 'A channel without a name',
    lead: (application: string) => `One channel of ${application}, as its tenant configures it.`,
    members: (value: number) => count(value, 'member', 'members'),
    sidebar: {
      heading: 'Channels',
      here: 'you are here',
      note: 'Every workspace starts with these. They are scenery: one tenant, one channel.',
    },
    pinned: {
      heading: 'Pinned',
      none: 'Nothing is pinned here.',
    },
    feed: 'Messages',
    welcome: 'welcomes you',
    icebreaker: 'breaks the ice',
    you: 'You',
    masked: 'masked by the filter',
    reaction: 'The channel reacts to every message with',
    /** Before the reaction under a message, for a screen reader. */
    reacted: 'Reaction:',
    editWindow: 'A message stays open for edits for this many minutes:',
    editable: (minutes: number) => `edits close in ${minutes} min`,
    editClosed: 'edits are closed',
    empty: 'You have said nothing here yet. Pick a message below.',
    earlier: (value: number) => `${count(value, 'earlier message', 'earlier messages')} of yours, not shown.`,
    kept: (application: string) => `${application} keeps your last twenty messages, and only for you.`,
  },

  composer: {
    heading: 'Say something',
    lead: (application: string) =>
      `${application} takes these messages and no others. There is nothing to type, so nothing you type is stored.`,
    loading: (application: string) => `Asking ${application} which messages it takes.`,
    characters: (value: number) => count(value, 'character', 'characters'),
    rude: 'rude',
    /** What the channel will do with a message, said before the application is asked. */
    fate: {
      masked: 'the filter will mask it',
      asWritten: 'the filter is off, so it arrives as written',
      tooLong: 'too long for this workspace',
    },
    posted: (channel: string | undefined) => (channel ? `Posted in ${channel}.` : 'Posted.'),
    postedMasked: 'The profanity filter masked a word of it.',
    postedReaction: (reaction: string) => `The channel reacted with ${reaction}.`,
  },

  gifs: {
    heading: 'Team-building GIFs',
    lead: "The workspace's favorites, drawn by hand. Each channel has its own quota.",
    favorites: 'Favorites',
    none: 'This workspace has no favorite GIFs.',
    /** Before the name of a sticker, for a screen reader: the button posts it. */
    post: 'Post',
    empty: 'No GIF from you yet today. Pick a sticker.',
    today: (posted: number, quota: number) => `${posted} of ${quota} today`,
    noQuota: (posted: number) => `${posted} today, and no quota`,
    /** A quota of zero has nothing to count against: "2 of 0 today" would be no sentence. */
    frozenToday: 'No GIFs today',
    beforeFreeze: (posted: number) => `You posted ${posted} before the freeze.`,
    left: (value: number) => `${value} left`,
    states: {
      open: 'Open',
      reached: 'Used up',
      frozen: 'Frozen',
      off: 'Switched off',
      unlimited: 'No quota',
    },
    frozen: (quota: number, application: string) =>
      `The quota of this channel is ${quota} a day, so ${application} refuses every GIF. Press one and hear it from the application.`,
    reached: (application: string) => `The quota of today is used up. Press one and ${application} says so itself.`,
    off: (application: string) =>
      `GIFs are switched off for the whole workspace. Press one and ${application} says so itself.`,
    posted: (gif: string) => `Posted: ${gif}.`,
    rated: (rating: string) => `Rated ${rating}.`,
    standing: (posted: number, quota: number, remaining: number) =>
      `That is ${posted} of ${quota} today, ${remaining} left.`,
    standingNoQuota: (posted: number) => `That is ${posted} today.`,
    frozenMark: 'frozen',
  },

  poll: {
    heading: 'The poll',
    lead: 'One question, two options, one vote per visitor.',
    noQuestion: 'A poll without a question',
    states: {
      open: 'Open',
      closed: 'Closed',
    },
    option: (letter: string) => `Option ${letter}`,
    notVoted: 'You have not voted yet.',
    yours: 'your vote',
    closed: (application: string) => `The poll is closed. Press an option and ${application} says so itself.`,
    tally: (application: string) => `${application} keeps one vote per visitor and adds nothing up.`,
    none: 'This channel runs no poll. Nobody asked.',
  },
} as const

/**
 * What the application did with a message, in the page's words: the line under the composer, and what a screen
 * reader is told.
 */
export const messageSaid = (result: MessageResult): string =>
  [
    socialTexts.composer.posted(result.channel),
    result.masked ? socialTexts.composer.postedMasked : undefined,
    result.reaction ? socialTexts.composer.postedReaction(result.reaction) : undefined,
  ]
    .filter((sentence) => sentence !== undefined)
    .join(' ')

/** Where the application says the visitor stands after a GIF: its rating, and the quota of the day. */
export const gifStanding = (result: GifResult): string =>
  [
    result.rating ? socialTexts.gifs.rated(result.rating) : undefined,
    result.quotaPerDay !== undefined && result.remaining !== undefined
      ? socialTexts.gifs.standing(result.postedToday, result.quotaPerDay, result.remaining)
      : socialTexts.gifs.standingNoQuota(result.postedToday),
  ]
    .filter((sentence) => sentence !== undefined)
    .join(' ')

/** A posted GIF as a screen reader is told of it: the two lines of its answer in one. */
export const gifSaid = (result: GifResult): string =>
  `${socialTexts.gifs.posted(gifLabel(result.gif))} ${gifStanding(result)}`
