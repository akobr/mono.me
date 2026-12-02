import type { DeskKind } from './crm-desk'

/**
 * Every text of the CRM page, so a change of the wording is this one file. What the application itself says (an
 * automatic reply, a refusal, the report of the seismograph) comes from the application and is not here.
 */

/** The paths of the settings that the page names beside its parts, as the scenarios name them. */
export const crmPaths = {
  numberFormat: 'tickets.numberFormat',
  prefix: 'tickets.prefix',
  categories: 'tickets.categories',
  priority: 'tickets.priority',
  queue: 'tickets.queue',
  escalateTo: 'tickets.escalateTo',
  autoClose: 'tickets.autoCloseAfterMinutes',
  autoReply: 'tickets.autoReply',
  digest: 'tickets.digest',
  responseMinutes: 'support.responseMinutes',
  customerOfRecord: 'customers.customerOfRecord',
  singleCustomerMode: 'customers.singleCustomerMode',
  ransomAmount: 'ransom.defaultAmount',
  ransomCurrency: 'ransom.currency',
  tectonics: 'threats.tectonicDisruption',
} as const

/** What some currency codes stand for; any other code stands for itself. */
const currencyNotes: Record<string, string> = {
  XAU: 'XAU is gold, counted in troy ounces.',
}

export const crmTexts = {
  /** Beside a value: which setting decides it. Read out before the path; the path itself is the small print. */
  decidedBy: 'Decided by the setting',
  notSet: 'not set',
  changed: 'changed',
  was: (old: string) => `was ${old}`,

  desk: {
    title: 'The ticket desk',
    lead: {
      incidents: 'Something went wrong with a product. Pick what, and the desk files it.',
      candidates: 'A candidate moved along the pipeline. Pick the stage, and the desk files it.',
      plain: 'Pick a category, and the desk files a ticket.',
    } satisfies Record<DeskKind, string>,
    seats: (count: string) => `${count} seats`,

    rules: 'What the next ticket gets',
    rulesClosed: 'What the next ticket would get',
    number: 'Number',
    priority: 'Priority',
    queue: 'Queue',
    escalateTo: 'Escalates to',
    respondWithin: 'Answer within',
    autoClose: 'Closes itself after',
    digest: 'Digest',

    file: 'File a ticket',
    fileHint: 'One click files one.',
    filing: (category: string) => `Filing ${category}`,
    noCategories: 'This tenant has no categories, so the desk has nothing to file.',

    closed: {
      title: 'The desk is closed',
      text: (application: string, status: string) =>
        `${application} files no ticket for a tenant that is ${status.toLowerCase()}. Above is what it would do, and here is what it would take:`,
    },

    newest: 'The newest ticket',
    newestEmpty: 'No ticket yet. The newest one shows here, with everything the configuration decided for it.',
    /** After a reload: the list still has the tickets, but only the answer of a filing has the rest. */
    newestKept: (number: string) =>
      `${number} is in your list below. The application says where a ticket goes once, when it files it: file another one to see.`,
    filed: (number: string, priority: string) => `Ticket ${number} filed, priority ${priority}.`,
  },

  ticket: {
    label: 'Ticket',
    category: 'About',
    queue: 'Queue',
    escalateTo: 'Escalates to',
    respondWithin: 'Answer within',
    replies: (application: string) => `${application} replies`,
    noReply: (application: string) => `${application} sends no automatic reply for this tenant.`,
    noRouting: 'No queue and nobody to escalate to: this tenant sets neither.',
    digest: 'Digest',
  },

  session: {
    title: 'Your tickets',
    lead: 'The last ten of this session, newest first. A ticket keeps the number it got.',
    empty: 'Nothing filed yet.',
    /** The number follows, in one piece. */
    first: 'The first one will be',
    filedAgo: (ago: string) => `filed ${ago}`,
    count: (count: number) => `${count} ${count === 1 ? 'ticket' : 'tickets'}`,
  },

  customer: {
    title: 'The customer of record',
    name: 'Customer',
    none: 'No customer of record.',
    mode: 'Single customer mode',
    on: 'On',
    off: 'Off',
    single: 'The whole desk works for this one customer.',
    many: 'Tickets may come from anybody.',
  },

  ransom: {
    title: 'The ransom',
    lead: (application: string) => `What ${application} asks for when nobody says otherwise.`,
    amount: 'Default amount',
    currency: 'Currency',
    note: (currency: string | undefined) => (currency === undefined ? undefined : currencyNotes[currency]),
    unpaid: 'Nobody has paid yet.',
  },

  tectonics: {
    title: 'Threats',
    lead: 'For when a friendly letter did not work.',
    setting: 'Tectonic disruption',
    enabled: 'Enabled',
    off: 'Switched off',
    button: 'Adjust the tectonic plates',
    empty: 'Nothing has moved yet.',
    closed: 'Closed with the desk: no plates move for a tenant that takes no work.',
    seismograph: (magnitude: string) => `The line of a seismograph with one tremor, of magnitude ${magnitude}.`,
    magnitude: 'Magnitude',
    moved: 'Plates moved',
    centimeters: (count: string) => `${count} cm`,
    reports: (application: string) => `${application} reports`,
    moves: (magnitude: string, centimeters: string) =>
      `The plates moved ${centimeters} ${centimeters === '1' ? 'centimeter' : 'centimeters'}, magnitude ${magnitude}.`,

    /** A desk without the threat: the button is there to be turned down. */
    elsewhere: {
      title: 'Not on this desk',
      lead: 'LairForce CRM, the same CRM at Globex, has one more button. This desk has no setting for it. Press it anyway.',
    },
  },

  /** The application's own answer to something it turned down. */
  answers: (application: string) => `${application} answers`,
} as const
