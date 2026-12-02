import { directorErrorCodes } from '@/api/director-schemas'
import { clientErrorCodes } from '@/api/errors'
import { shellTexts } from '@/utils/shell-texts'

/**
 * Every text of the catalog and of the scenario player, so a change of the wording is this one file. The scenarios
 * bring their own texts (title, teaser, story, steps, notes); the Director brings the words of its refusals.
 */

/** A level of the exhibition's project as the catalog shows it. */
export interface LevelInfo {
  label: string
  /** A literal name: the icon bundle is built by scanning the source. They are the icons of the project's types. */
  icon: string
  /** What the level is, in one line. */
  explain: string
}

/**
 * The levels a scenario can change, by the name the Director uses: the type names of the exhibition's project, and
 * `KeyValue` for a pair. The order is from the widest to the narrowest.
 */
export const levels: Record<string, LevelInfo> = {
  Solution: {
    label: 'Solution',
    icon: 'i-lucide-puzzle',
    explain: 'A product of Fourth Wall Software, such as CRM. Every Application of it inherits its configuration.',
  },
  Company: {
    label: 'Company',
    icon: 'i-lucide-building-2',
    explain: 'A customer of Fourth Wall Software: Acme Corp or Globex.',
  },
  Application: {
    label: 'Application',
    icon: 'i-lucide-monitor',
    explain: 'One Solution as one Company runs it, such as BoomDesk, the CRM of Acme Corp.',
  },
  Department: {
    label: 'Department',
    icon: 'i-lucide-users',
    explain: 'A part of a Company, such as Rocket Skates.',
  },
  AppUsage: {
    label: 'AppUsage',
    icon: 'i-lucide-rocket',
    explain: 'One Application in one Department. An application calls it a tenant.',
  },
  Job: {
    label: 'Job',
    icon: 'i-lucide-cog',
    explain: 'A piece of background work that a Solution defines.',
  },
  JobInstance: {
    label: 'JobInstance',
    icon: 'i-lucide-zap',
    explain: 'A Job as it runs for one AppUsage.',
  },
  KeyValue: {
    label: 'Key/value pair',
    icon: 'i-lucide-key-round',
    explain: 'A named value of the view, outside every configuration. A binding reads it.',
  },
}

/** A level the SPA does not know is shown by its name, without an explanation. */
export const levelOf = (level: string): LevelInfo =>
  Object.hasOwn(levels, level) ? levels[level]! : { label: level, icon: 'i-lucide-layers', explain: '' }

const plural = (count: number, one: string, many: string) => `${count} ${count === 1 ? one : many}`

/** "LooneyCAD", "LooneyCAD and ScorpioSlack", "LooneyCAD, BoomDesk and ScorpioSlack". */
export function listOf(names: readonly string[]): string {
  return names.length <= 1 ? (names[0] ?? '') : `${names.slice(0, -1).join(', ')} and ${names.at(-1)}`
}

export const catalogTexts = {
  loading: 'Asking the Director for the catalog…',
  asleep: 'The Director is waking up. Give it half a minute.',
  failed: 'The catalog did not come',
  empty: {
    title: 'The catalog is empty',
    text: 'The Director has no scenario to play right now.',
  },
  list: 'Scenarios',
  /** The stage in words, above the cards. */
  stage: {
    asking: 'Asking the Director about the stage…',
    asleep: 'The Director is waking up. Give it half a minute.',
    silent: {
      title: 'The Director does not answer',
      text: 'So nobody knows what is on stage. The catalog below is the last one it sent.',
      retry: 'Try again',
    },
    free: {
      title: 'The stage is free',
      text: 'Pick a scenario and start it. It changes one thing, holds it for a while and puts it back.',
    },
    /** The stage is free, and every scenario of the catalog rests: there is nothing to pick. */
    resting: {
      title: 'Nothing can be played right now',
      text: 'Every scenario rests. Each card says why.',
    },
    preparing: {
      title: 'The stage is being set',
      text: 'The Director puts every value back to its baseline before a run. It takes a moment.',
    },
    busy: {
      title: 'On stage now',
      /** Whose run it is, as far as this tab knows. */
      yours: 'Your run.',
      another: `Another visitor's run.`,
      applying: 'It is being applied.',
      holds: (left: string) => `It goes back in ${left}.`,
      holdsUnknown: 'It goes back soon.',
      restoring: 'It is being put back.',
      shared: 'One scenario plays at a time, for everyone.',
      watch: 'Watch it',
    },
    paused: 'Updates are paused, so this may be old news.',
  },
  card: {
    touches: 'Touches',
    onStage: 'On stage',
    resting: 'Resting',
  },
  /** The compact catalog of the wizard's last step. */
  compact: {
    heading: 'The catalog',
    here: 'In the player below',
  },
  levels: {
    /** Above the cards, with the way to the list below them. */
    intro: 'Every scenario changes one thing at one level of the exhibition.',
    jump: 'What the levels mean',
    heading: 'The levels',
    lead: 'From the widest to the narrowest. The wider the level, the more tenants follow a change.',
  },
} as const

export const playerTexts = {
  loading: catalogTexts.loading,
  asleep: catalogTexts.asleep,
  failed: catalogTexts.failed,
  notFound: {
    title: 'No such scenario',
    text: (id: string) => `The catalog is short, and "${id}" is not in it.`,
    back: 'To the catalog',
  },
  holdsFor: (seconds: number) => `Holds for ${seconds} seconds, then goes back by itself.`,
  /** The names of the two parts: the columns of a wide screen, the tabs of a phone. */
  panes: {
    script: 'The script',
    effect: 'The effect',
  },
  buttons: {
    start: 'Start',
    again: 'Start again',
    putBack: 'Put it back',
    next: 'Next scenario',
    wizard: 'Back to the wizard',
    retry: 'Try again',
    wake: 'Retry',
  },
  /** The line of the stage in the player: where things stand, and why Start is closed when it is. */
  status: {
    asking: 'Asking the Director about the stage…',
    asleep: 'The Director is waking up. Give it half a minute.',
    silent: 'The Director does not answer, so nothing can be started.',
    preparing: {
      title: 'The stage is being set',
      text: 'The Director puts every value back to its baseline first. Start opens in a moment.',
    },
    free: {
      title: 'The stage is free',
      text: 'Start sends the script to the platform. The effect shows what the applications make of it.',
      /** Beside a Start that only leads to the wizard. The step has a number, which is also true inside the wizard. */
      account: 'Starting needs an account. Start takes you to step 2 of the wizard, and back here once you are in.',
      /** The same for a visitor who is signed in: the join of step 3 is what is missing. */
      membership:
        'Starting needs you in the exhibition. Start takes you to step 3 of the wizard, and back here once you are in.',
      checking: 'Checking your sign-in…',
    },
    waking: {
      title: 'The stage is free',
      text: (names: string, count: number) =>
        `Waking ${names}. Start opens once ${count === 1 ? 'it has' : 'they have'} answered.`,
      unreachable: (names: string, count: number) =>
        `${names} ${count === 1 ? 'does' : 'do'} not answer, so the effect could not be shown.`,
    },
    unavailable: {
      title: 'This scenario rests',
      /** After the Director's reason, which says how long. Left out when no scenario of the catalog plays. */
      text: 'The other scenarios still play.',
    },
    busy: {
      title: (scenario: string) => `On stage now: ${scenario}`,
      another: `Another visitor's run.`,
      yours: 'Your run.',
      applying: 'It is being applied.',
      holds: (left: string) => `It goes back in ${left}.`,
      holdsUnknown: 'It goes back soon.',
      restoring: 'It is being put back.',
      after: 'Start opens when the stage is free.',
      watch: 'Watch its effect',
    },
    applying: {
      title: 'Applying',
      text: (step: number, steps: number) =>
        steps === 1
          ? 'The write is on its way to the platform.'
          : `Step ${step} of ${steps} is on its way to the platform.`,
      another: 'Another visitor started this scenario. You see what they see.',
    },
    applied: {
      title: 'Applied',
      yours: 'The platform has the change. Now the applications read it, each at its own pace.',
      another: 'Another visitor started this scenario. You see what they see.',
      holds: (left: string) => `It goes back in ${left}.`,
      holdsUnknown: 'It goes back soon.',
    },
    restoring: {
      title: 'Putting it back',
      text: 'The Director sends the restore of every step, in reverse order.',
    },
    failing: {
      title: 'The run failed',
      text: 'The Director puts back what was written.',
    },
    restored: {
      title: 'Back at the baseline',
      text: 'Nothing was deployed and nothing restarted. The applications read the platform again, that is all.',
    },
    failed: {
      title: 'The run failed',
      restored: 'Everything that was written is put back.',
      notRestored: 'Not everything could be put back. The Director tries again when it starts next.',
      /** The run ended before its first write: the stage is as it was. */
      nothingSent: 'No step was sent, so this run changed nothing.',
    },
    wait: (left: string) => `Start opens again in ${left}.`,
    /** In the notice of a 429, which does not tick: what the Director asked for. */
    asked: (wait: string) => `The Director asks for ${wait}.`,
    paused: 'Updates are paused, so the stage may have moved on.',
    /** Paused before the stage ever answered. */
    notAsked: 'Updates are paused, so the stage is not asked.',
    stale: 'The Director did not answer the last time. This is the stage as it last was.',
  },
  /** What a screen reader is told when the run moves on: once per change, in the polite live region. */
  announce: {
    applying: (scenario: string) => `${scenario}: the run started.`,
    applied: (scenario: string, seconds?: number) =>
      seconds === undefined
        ? `${scenario}: applied.`
        : `${scenario}: applied. It goes back in ${plural(seconds, 'second', 'seconds')}.`,
    restoring: (scenario: string) => `${scenario}: being put back.`,
    restored: (scenario: string) => `${scenario}: everything is back at the baseline.`,
    failed: (scenario: string, message: string) => `${scenario}: the run failed. ${message}`,
    busy: (scenario: string) => `Another scenario is on stage: ${scenario}.`,
    free: 'The stage is free.',
    copied: 'The call is on the clipboard.',
  },
  script: {
    steps: 'The steps',
    step: (number: number) => `Step ${number}`,
    /** Before a run: the step is one that the platform must refuse. */
    planned: 'Meant to be refused',
    marks: {
      pending: 'Pending',
      sending: 'Sending',
      done: 'Done',
      failed: 'Failed',
      refused: 'Refused, as planned',
    },
    contentType: 'Content-Type',
    noBody: 'No body.',
    copy: 'Copy',
    copied: 'Copied',
    copyFailed: 'Not copied',
    answer: 'The answer',
    notSent: 'Not sent yet.',
    onItsWay: 'On its way…',
    noAnswer: (code: string | null) => (code ? `No answer (${code})` : 'No answer'),
    status: (status: number) => `Status ${status}`,
    duration: (milliseconds: number) => `${milliseconds} ms`,
    attempts: (count: number) => plural(count, 'attempt', 'attempts'),
    version: (version: number) => `New version ${version}`,
    refused: {
      title: (status: number) => `The platform answered ${status}`,
      text: 'That is the point of this step: the schema said no, and nothing was stored.',
    },
    restore: {
      summary: 'The call that puts it back',
      none: 'Nothing to put back: the platform stores nothing of a write it refuses.',
      done: 'Put back',
    },
  },
  effect: {
    lead: 'What the applications show right now. They read the platform themselves; this page only watches.',
    none: 'This scenario changes nothing that an application shows.',
    changed: (count: number) => `${plural(count, 'value', 'values')} changed`,
    /** After the bare count on the tab of a phone, for a screen reader. */
    changedUnit: (count: number) => (count === 1 ? 'value changed' : 'values changed'),
    tryIt: (application: string) => `Try it in ${application}`,
    /** Above the effects of a step, in a scenario with several steps. */
    afterStep: (number: number, title: string) => `After step ${number}: ${title}`,
    tenants: 'Tenants',
  },
  admin: {
    heading: 'In the admin UI',
    lead: 'The same change on the stage of the exhibition.',
    note: shellTexts.admin.note,
    newTab: shellTexts.admin.newTab,
  },
  next: (title: string) => `Next scenario: ${title}`,
  nav: 'More scenarios',
} as const

/**
 * The title of a refusal of the Director, by the code of its problem. The sentence under it is the Director's own
 * (`detail`), so each code reads in its own words.
 */
const problemTitles: Record<string, string> = {
  [directorErrorCodes.unauthorized]: 'The Director wants to see a sign-in',
  [directorErrorCodes.stageBusy]: 'The stage is taken',
  [directorErrorCodes.scenarioUnavailable]: 'This scenario rests',
  [directorErrorCodes.scenarioNotFound]: 'No such scenario',
  [directorErrorCodes.platformUnavailable]: 'The Director cannot play right now',
  [directorErrorCodes.tooSoon]: 'Too soon',
  [directorErrorCodes.visitorLimit]: 'Your runs of this hour are used up',
  [directorErrorCodes.scenarioLimit]: 'This scenario is done for today',
  [directorErrorCodes.dailyLimit]: 'The stage is closed for today',
  [directorErrorCodes.rateLimited]: 'Too many requests',
  [directorErrorCodes.notYours]: 'Not your run',
  [directorErrorCodes.runNotApplied]: 'Nothing to put back',
  [clientErrorCodes.unreachable]: 'The Director does not answer',
  [clientErrorCodes.timeout]: 'The Director did not answer in time',
}

export const problemTitle = (code: string): string =>
  Object.hasOwn(problemTitles, code) ? problemTitles[code]! : 'That did not work'
