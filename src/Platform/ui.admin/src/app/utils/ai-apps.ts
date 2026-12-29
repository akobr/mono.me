import type { WriteConsentRequest } from '@42for.net/2splatform.sdk'
import { formatRelative } from './dates'

/**
 * The AI apps that may write for a person (424-335, docs/Platform/Storyteller/access.md#write-consents): the texts of the
 * approval page (/account/ai-apps) and of the card on the Account page, the code of a request, and the choice that waits
 * for a new sign-in. The API calls what the person gives a write consent.
 */

/** The access point key of a request or a consent: "acme.billing". */
export const projectKeyOf = ({ Organization, Project }: Pick<WriteConsentRequest, 'Organization' | 'Project'>) =>
  `${Organization}.${Project}`

/** The role a person needs in the project to let an app write there; the API asks for the same. */
export const requiredRole = 'Contributor'

/** How long an app may write, in the order the page offers it. The API takes 1 hour to 7 days. */
export const consentDurations = [
  { label: '1 hour', value: 1 },
  { label: '8 hours', value: 8 },
  { label: '1 day', value: 24 },
  { label: '7 days', value: 168 },
]

/** The duration the API takes when an approval names none. */
export const defaultConsentHours = 24

const hour = 3_600_000

/** When a consent given now ends. */
export const consentEnd = (hours: number, now: Date = new Date()): Date => new Date(now.getTime() + hours * hour)

/**
 * The code as the API writes it, 482-915-037, from what a person typed or a link carries: with or without the hyphens
 * and spaces, as the API reads it (WriteConsentRules.NormalizeCode). Undefined when it can't be a code.
 */
export function normalizeConsentCode(text: unknown): string | undefined {
  if (typeof text !== 'string') {
    return undefined
  }
  return /^(\d{3})(\d{3})(\d{3})$/.exec(text.replaceAll(/[-\s]/g, ''))?.slice(1).join('-')
}

/** Why a text is no code. One with letters is a device's (sform, AuthKit): nobody may take it for this one. */
export const codeError = (text: string): string =>
  /[a-z]/i.test(text)
    ? 'This code has only digits, such as 482-915-037. One with letters signs in a device, which gives full access.'
    : 'The code has nine digits, such as 482-915-037.'

/** How long a request still waits: "The request ends in 14 minutes." Empty when no time is left on this clock. */
export function waitingText(expiresAt: string, now: Date = new Date()): string {
  const end = new Date(expiresAt)
  const left = end.getTime() - now.getTime()
  return left <= 0 ? '' : `The request ends ${left < 60_000 ? 'within a minute' : formatRelative(end, now)}.`
}

/**
 * Whether a request or a consent the API answered at `loadedAt` has ended since. The API answers none that has ended, so
 * one that looks ended on arrival still holds, and the browser's clock runs ahead: hiding it would hide an app that may
 * write, or refuse every request.
 */
export function hasEndedSince(expiresAt: string, loadedAt: number, now: Date): boolean {
  const end = Date.parse(expiresAt)
  return end > loadedAt && end <= now.getTime()
}

// The choice of a person whose sign-in is not recent: the new sign-in reloads the page. It waits in this tab, never in the
// address, so a link can't choose for the person, and only for the code it was made for.
const choiceKey = '2s-admin:ai-app-choice'

export function keepConsentChoice(code: string, hours: number): void {
  try {
    sessionStorage.setItem(choiceKey, JSON.stringify({ code, hours }))
  } catch {
    // a storage that refuses it (full, or off in the browser) costs only the choice, never the sign-in
  }
}

export function dropConsentChoice(): void {
  try {
    sessionStorage.removeItem(choiceKey)
  } catch {
    // a storage that is off keeps none
  }
}

/** The choice that waited for the sign-in, once; undefined for another code or a duration the page doesn't offer. */
export function takeConsentChoice(code: string): number | undefined {
  try {
    const stored = sessionStorage.getItem(choiceKey)
    sessionStorage.removeItem(choiceKey)
    const choice = JSON.parse(stored ?? 'null') as { code?: unknown; hours?: unknown } | null
    return choice?.code === code ? consentDurations.find(({ value }) => value === choice.hours)?.value : undefined
  } catch {
    return undefined
  }
}

/**
 * The approval page. `may` and `mayNot` say what the API allows: WriteConsentOperations (the operations, which a unit test
 * compares with `may`) and WriteConsentLimits (no secret, no reference to one, no new binding except @public(key), no deleted
 * annotation created again). An app exports key/values without any consent (ReadOnlyOperations), so only the export of a view is
 * named. A person has to read the page in twenty seconds, so every line is short.
 */
export const approvalTexts = {
  heading: 'AI apps',
  enterDescription: 'An app showed you a code? Enter it to let the app write in a project.',
  codeLabel: 'Code',
  codeExample: '482-915-037',
  find: 'Continue',

  title: (project: string) => `Let an app write in ${project}?`,
  description: 'It makes changes for you, until the time you choose.',
  app: 'App',
  appHint: (actor: string) => `Through ${actor}. An app can use any id, so compare the code.`,
  project: 'Project',
  yourRole: 'Your role:',
  code: 'Code',
  codeHint: 'Your conversation with the app must show the same code.',
  duration: 'How long may it write?',
  end: (time: string) => `Until ${time}. You can revoke it on your account page at any time.`,

  mayTitle: 'It may, as far as your role allows',
  may: [
    'Create, change, delete and restore annotations',
    'Create, change and delete configurations',
    'Create and change schemas and templates',
    'Create, change and delete public key/values',
  ],
  mayNotTitle: 'It may not',
  mayNot: [
    'Read or change secrets',
    'Add references to secrets, or any binding except @public(key)',
    'Delete schemas or templates',
    'Delete anything for good',
    'Write over a deleted annotation',
    'Import or export a view',
    'Import or restore key/values',
    'Change members, machines, views or settings',
  ],
  risk: 'It can change what running systems read',
  riskDescription:
    "Some changes can't be undone: an overwritten annotation loses its old description, objects and lists, and old public key/values stay for a year only.",
  reach: (project: string) =>
    `This covers every view of ${project} and every conversation with this app, on all your computers.`,
  onlyHere: (host: string) =>
    `You allow it only on this page of ${host}. A page that asks you to sign in a device gives an app full access.`,

  allow: 'Allow',
  refuse: "Don't allow",
  allowed: (project: string) => `The app may write in ${project}`,
  allowedUntil: (time: string) => `Until ${time}. Tell it to try the change again.`,
  failed: 'The app was not allowed to write',
  unanswered: 'No answer came: the app may be allowed already',
  unansweredHint: 'Look at the AI apps on your account page before you try again.',

  ended: 'The request has ended',
  endedDescription: 'A request waits for 15 minutes. Ask the app for a new code.',
  notFound: 'No request waits with this code',
  notFoundDescription: (account: string) =>
    `You're signed in as ${account}. If the app acts for another account, sign out and open the link again. Otherwise the code is wrong, used or older than 15 minutes: ask the app for a new one.`,
  roleTooLow: (project: string) => `You need the ${requiredRole} role in ${project}`,
  roleTooLowDescription:
    'An app can do no more than you, so it could change nothing there. Ask an Owner or an Administrator of the project for the role.',
  lookupFailed: 'The request could not be loaded',
  notOffered: "Apps can't ask for write access here",
  notOfferedDescription:
    'The operator of this platform has not turned it on. The operator decides which apps may write wherever your role allows it, and which only read.',
  toAccount: 'Go to your account',
} as const

/** The card of the Account page. */
export const aiAppsCardTexts = {
  heading: 'AI apps',
  description: 'The apps you let write for you, each in one project.',
  none: 'You let no app write.',
  trusted: 'Apps the operator of the platform trusts are not listed here. They may write wherever your role allows it.',
  loadFailed: 'The AI apps could not be loaded',
  revoke: 'Revoke',
  revokeTitle: (project: string) => `Revoke write access to ${project}?`,
  revokeDescription: 'The next change of this app is refused. It can still read, and it can ask you again.',
  revoked: 'Write access revoked',
  ended: 'The write access had ended already',
  revokeFailed: 'The write access was not revoked',
} as const
