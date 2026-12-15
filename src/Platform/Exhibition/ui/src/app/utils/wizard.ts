import { safeReturnTo } from './return-to'

/**
 * The steps, the texts and every link of the wizard, so a change of the wording is this one file. The two facts of
 * the exhibition step (where the data is hosted, who signs people in) repeat docs/Platform/Deployment/decisions.md
 * and the admin UI's app/utils/onboarding.ts, and the question about the agreements repeats that file and the admin
 * UI's app/utils/agreements.ts: change them together.
 */

export type WizardStep = 'welcome' | 'account' | 'exhibition' | 'apps' | 'scenarios'

/** The steps in their order. Account and exhibition can be skipped: the applications are open to everyone. */
export const wizardSteps: readonly WizardStep[] = ['welcome', 'account', 'exhibition', 'apps', 'scenarios']

export const stepNames: Record<WizardStep, string> = {
  welcome: 'Welcome',
  account: 'Account',
  exhibition: 'Exhibition',
  apps: 'Applications',
  scenarios: 'Scenarios',
}

/** The accessible name of a step in the step list; `number` counts from 1. */
export const stepLabel = (number: number, step: WizardStep) => `Step ${number}: ${stepNames[step]}`

// Query values arrive as strings or arrays.
const first = (value: unknown) => (Array.isArray(value) ? value[0] : value)

/** The step of `?step=`; none or an unknown one is the first step. */
export function stepOf(value: unknown): WizardStep {
  return wizardSteps.find((step) => step === first(value)) ?? 'welcome'
}

/**
 * The target of `?then=`: where the visitor wanted to go when the wizard was asked for an account. Only a same-origin
 * path counts; the address is untrusted input.
 */
export function targetOf(value: unknown): string | undefined {
  return safeReturnTo(first(value))
}

/** A value of a query, encoded; the slashes of a path stay readable, as the router writes them. */
const queryValue = (value: string) => encodeURIComponent(value).replaceAll('%2F', '/')

/**
 * The address of the wizard at a step; the first step has no `step` in it. A target travels along as `then`
 * (`/?step=account&then=/scenarios/kaboom`). It is a path, not a location object: an object with a member named
 * `then` is one an `await` would call.
 */
export function wizardLocation(step: WizardStep, target?: string): string {
  const query = [...(step === 'welcome' ? [] : [`step=${step}`]), ...(target ? [`then=${queryValue(target)}`] : [])]

  return query.length > 0 ? `/?${query.join('&')}` : '/'
}

/**
 * Where a page sends a visitor who pressed Start signed out: the account step, with the page as the target
 * (`router.push(accountStepFor(route.fullPath))`). The wizard returns there once the visitor is in.
 */
export const accountStepFor = (target: string): string => wizardLocation('account', target)

/**
 * The same for a visitor who is signed in and lacks only the membership: the exhibition step, where the join is. The
 * account step would have nothing for them to do.
 */
export const exhibitionStepFor = (target: string): string => wizardLocation('exhibition', target)

export interface WizardLink {
  label: string
  to: string
}

/** A fact that stands above the join, with the pages that have the details. */
export interface WizardFact {
  text: string
  links: readonly WizardLink[]
}

export const exhibitionFacts: readonly WizardFact[] = [
  {
    text: 'All customer data, configuration, secrets and machine access are stored and processed only in the EU (Sweden).',
    links: [
      { label: 'Cloud hosting', to: 'https://42for.net/platform/cloud' },
      { label: 'Sub-processors list', to: 'https://42for.software/legal/sub-processors' },
    ],
  },
  {
    text: 'WorkOS (USA) signs you in and processes only your name, email, IP address and session data; 2S alone decides what you may do.',
    links: [{ label: 'Security details', to: 'https://42for.net/platform/security' }],
  },
]

export const wizardTexts = {
  title: 'The exhibition of the 2S Platform',
  stepList: 'Wizard steps',
  back: 'Back',
  next: 'Next',
  /** Shown while a target waits for the account and the membership. */
  target: 'Once you are in, you go back to where you were.',
  welcome: {
    heading: 'Welcome to the exhibition',
    lead: 'The 2S Platform keeps the configuration of applications in one place. Here you can watch it do that.',
    story: [
      'Fourth Wall Software is a fictional software house with four Solutions: CAD, CRM, HR and Social.',
      'Acme Corp, its first customer, runs on cartoon physics and orders anvils from itself.',
      'Globex, its second, gives every employee a hammock and keeps a doomsday device in the basement.',
    ],
    ahead: {
      title: 'The next few minutes',
      items: [
        'Get an account and join the exhibition as a Reader.',
        'Try the four applications, which read their configuration from the platform.',
        'Play a scenario: change a value and watch the applications follow.',
      ],
    },
    skip: 'In a hurry? Steps 2 and 3 can wait. The applications are open to everyone.',
  },
  account: {
    heading: 'Get an account',
    text: 'An account lets you join the exhibition and start scenarios. It is free.',
    create: 'Create an account',
    have: 'I have one',
    authenticator: 'A new account sets up an authenticator app, so keep your phone close.',
    skip: 'You can skip this step. The applications are open to everyone.',
    loading: 'Checking your sign-in…',
    signedIn: (name: string) => `You are signed in as ${name}.`,
    signedInNext: 'Next: the exhibition.',
    /** The same while a target waits: the way back to it leads through the join of the next step. */
    signedInNextTarget: 'Next: join the exhibition. Then you go back to where you were.',
    signOut: 'Sign out',
    unavailable: {
      title: 'Sign-in is not available right now',
      text: 'The applications and the scenarios still work. Starting a scenario has to wait.',
      retry: 'Retry',
    },
    failed: 'The sign-in did not complete',
  },
  exhibition: {
    heading: 'Join the exhibition',
    what: 'The exhibition is a real project on the 2S Platform: Fourth Wall Software, its two customers and their applications, 30 annotations in all. You join as a Reader, so you can look at everything and break nothing.',
    signedOut: 'Joining needs an account.',
    toAccount: 'Go to step 2',
    loading: 'Asking the platform for the exhibition…',
    notLoaded: 'The exhibition did not load',
    join: 'Join the exhibition',
    /**
     * How the person signs up, asked above the join when it creates the account and the deployment has agreements: a
     * business accepts the CLA and the DPA, a private person the CLA. Everyone must be at least 18.
     */
    signUp: {
      legend: 'How do you sign up?',
      business: { label: 'As a business', description: 'A company, a sole trader, or for my employer.' },
      consumer: { label: 'As a private person', description: 'For myself, outside any business.' },
      age: 'I am at least 18 years old.',
      missingAnswer: 'Choose how you sign up.',
      missingAge: 'Confirm that you are at least 18.',
    },
    /**
     * The agreements of the account that the join creates. Their links and versions come from the API; the line below
     * the join follows the answer, with the documents between its parts.
     */
    agreements: {
      customerLicense: 'Customer License Agreement',
      dataProcessing: 'Data Processing Agreement',
      privacyPolicy: 'Privacy Policy',
      lineStart: 'By joining the exhibition, you agree to the',
      lineAnd: 'and the',
      privacyPolicyStart: 'The',
      privacyPolicyEnd: 'says how we handle your personal data.',
      notLoaded: 'The agreements did not load',
      retry: 'Retry',
      changed: 'The agreements changed since you opened this page. Review them, then try again.',
    },
    member: {
      title: 'You are in',
      text: 'You are a Reader of the exhibition. The stage is the view that the applications read and the scenarios change; the exhibition itself stays as it was seeded.',
      exhibition: 'Open the exhibition',
      stage: 'Open its stage',
      note: 'The admin UI asks for one more click to sign in.',
    },
    closed: {
      title: 'The exhibition is closed for now',
      text: 'Nobody can join it today. The applications and the scenarios work without it.',
    },
    failed: {
      title: 'Joining the exhibition failed',
      retry: 'Try again',
    },
  },
  apps: {
    heading: 'Meet the applications',
    lead: 'Four small applications run on the configuration of the exhibition. Open one, or go on to the scenarios.',
    how: {
      title: 'How to read them',
      items: [
        'A tenant is an AppUsage: one Application in one Department.',
        'An application reads the platform every half minute, and every few seconds while a scenario plays.',
        'Nothing is deployed when a value changes. The next read brings it.',
      ],
    },
  },
  scenarios: {
    heading: 'Change a value, see what happens',
    lead: 'A scenario changes one thing on the stage, holds it for a while and puts it back. The stage is shared: what one visitor starts, everyone sees.',
    all: 'All scenarios',
  },
} as const

/** The texts of the session outside the wizard: the header and the notice of a session that ended. */
export const sessionTexts = {
  signOut: 'Sign out',
  signedOutNotice: {
    title: 'Your session ended',
    text: 'You are signed out. The applications still work; sign in again to start a scenario.',
    action: 'Sign in again',
    dismiss: 'Dismiss',
  },
} as const
