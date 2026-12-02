import { formatSeconds } from './values'

/**
 * Every text of the application shell, the pause of the updates and the compact tenant card, so a change of the
 * wording is this one file. The four applications bring their own texts; these are the ones they share.
 */

export const pauseTexts = {
  /** Three minutes without a pointer, key, wheel, scroll or touch event. */
  idle: {
    title: 'The exhibition paused',
    description: 'Nothing moved for three minutes, so it stopped asking for updates and lets the applications sleep.',
  },
  /** The visitor pressed Pause updates. */
  user: {
    title: 'Updates are paused',
    description: 'The exhibition asks for nothing while paused, so the applications get to sleep.',
  },
  resume: 'Resume',
  pauseButton: 'Pause updates',
  resumeButton: 'Resume updates',
} as const

/** How the outcome of an action reads when it is not done: the title of its notice. */
export const actTexts = {
  refused: 'The configuration says no',
  inactive: 'This tenant takes no work',
  invalid: 'Not an input this application takes',
  rateLimited: 'Too many requests',
  failed: 'That did not work',
} as const

export const limitTexts = {
  title: (name: string) => `${name} asked for a breath`,
  description: (seconds: number) => `That was a lot of requests. The next update comes in ${formatSeconds(seconds)}.`,
} as const

export const shellTexts = {
  switcher: {
    label: 'Tenants',
    unknown: (key: string) => `No tenant "${key}" here. Showing the first one.`,
    dismiss: 'Dismiss',
  },
  band: {
    version: (version: string) => `version ${version}`,
  },
  updates: {
    read: (ago: string) => `Read ${ago}`,
    notRead: 'Not read yet',
    paused: 'Paused',
    /** The stage is live: a run is on, or the stage is being set, or either ended less than a minute ago. */
    live: (seconds?: number) =>
      `The stage is live: reads the platform every ${seconds === undefined ? 'few seconds' : formatSeconds(seconds)}`,
    pace: (seconds: number) => `Reads the platform every ${formatSeconds(seconds)}`,
  },
  waking: {
    quiet: (name: string) => `Asking ${name}…`,
    title: (name: string) => `${name} is waking up`,
    text: 'It was asleep, as nobody had asked for it in a while. Give it half a minute.',
    again: (name: string) => `${name} is waking up again. These are the values of its last answer.`,
  },
  unreachable: {
    title: (name: string) => `${name} cannot be reached`,
    text: 'It did not answer within a minute. It may be down, or still getting up.',
    retry: 'Retry',
  },
  failed: {
    title: (name: string) => `${name} has nothing to show yet`,
    retry: 'Try now',
  },
  noTenants: {
    title: (name: string) => `${name} has no tenants`,
    text: 'The stage holds no AppUsage of this Solution right now.',
  },
  outdated: {
    title: 'The last update failed',
    text: (ago: string) => `These are the values of the answer from ${ago}. The exhibition keeps asking.`,
  },
  stale: {
    title: 'The platform did not answer the last read',
    text: 'These are the values of the last read that worked. The application keeps asking.',
  },
  unread: {
    title: (application: string) => `${application} has not read this tenant yet`,
    text: 'Without its configuration it has nothing to work with. It keeps asking the platform.',
  },
  restarted: {
    title: 'Your session started anew',
    text: (application: string) =>
      `${application} forgets a visitor after twenty quiet minutes, and when it restarts. What you did here before is gone.`,
  },
  mismatch: {
    title: 'This page and its application disagree',
    text: 'The answer has another shape than this page was built for, so the application itself is not shown.',
  },
  inactive: {
    title: (status: string) => `This tenant is ${status.toLowerCase()}`,
  },
  settings: {
    heading: 'What the platform says',
    lead: (application: string) => `The settings ${application} made of this tenant's configuration.`,
    changed: 'changed',
    was: (old: string) => `was ${old}`,
    showAll: (count: number) => `Show all ${count} values`,
    showLess: 'Show fewer values',
    more: (count: number) => `and ${count} more`,
    empty: 'No settings yet.',
  },
  configuration: {
    heading: 'The configuration as read',
    lead: 'The resolved document of this tenant, as the application last read it from the platform.',
    show: 'Show the document',
    hide: 'Hide the document',
    again: 'Read again',
    loading: 'Asking for the document…',
    failed: 'The document did not come',
    version: 'Version',
    etag: 'ETag',
    readAt: 'Read',
    stale: 'From the last read that worked',
    document: 'The resolved configuration, as JSON',
  },
  admin: {
    heading: 'In the admin UI',
    lead: 'The same tenant on the stage of the exhibition.',
    annotation: 'Its annotation',
    configuration: 'Its configuration, with the composition',
    /** The same sentence under every list of links to the admin UI: the wizard's, the shell's and the player's. */
    note: 'The admin UI asks for one more click to sign in. Only members of the exhibition get in.',
    /** After the name of a link, for a screen reader. */
    newTab: 'opens in a new tab',
  },
  solution: {
    heading: 'The Solution',
  },
  /** The name of the column beside the application, for a screen reader. */
  aside: 'What the platform knows about this tenant',
} as const

/** The texts of the compact tenant card that the scenario player shows for an effect. */
export const effectTexts = {
  /** The card of a tenant whose application did not answer yet. */
  noAnswer: (name: string) => `${name} has not answered yet.`,
  /** The tenant is not among the application's tenants. */
  missing: (name: string) => `${name} has no such tenant right now.`,
  unread: (application: string) => `${application} has not read this tenant yet.`,
  values: 'The values this step changes',
  /** Beside a value that equals the expected one: the old value is the baseline. */
  changed: 'changed',
  was: (baseline: string) => `was ${baseline}`,
  /** Beside a value that still equals the baseline while the application is expected to change it. */
  expecting: (expected: string) => `will be ${expected}`,
  /** Beside a value that is neither: the stage is off its baseline. */
  baseline: (baseline: string) => `baseline ${baseline}`,
  open: (application: string) => `Open ${application}`,
  /** While nothing plays: where the tenant stands by itself. */
  idle: {
    baseline: 'At the baseline',
    applied: 'Changed',
    neither: 'Off the baseline',
  },
  mark: {
    waiting: (application: string) => `Waiting for ${application} to notice`,
    noticed: 'Noticed',
    noticedAfter: (seconds: number) => `Noticed after ${seconds} s`,
    late: (application: string) => `${application} has not noticed yet`,
    restoring: 'Going back to the baseline',
    restored: 'Back at the baseline',
    untouched: 'Untouched',
  },
  read: {
    never: 'It has not read this tenant yet.',
    stale: 'Its last read of the platform failed.',
    at: (ago: string) => `It last read the platform ${ago}.`,
  },
} as const
