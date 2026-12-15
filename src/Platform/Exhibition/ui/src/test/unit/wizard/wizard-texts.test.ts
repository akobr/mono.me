import { describe, expect, it } from 'vitest'
import {
  accountStepFor,
  exhibitionFacts,
  exhibitionStepFor,
  sessionTexts,
  stepLabel,
  stepNames,
  stepOf,
  targetOf,
  wizardLocation,
  wizardSteps,
  wizardTexts,
} from '@/utils/wizard'

// The texts of the wizard (spec 5.4): one file holds every text and link of the five steps.

describe('the steps and their names', () => {
  it('are welcome, account, exhibition, apps and scenarios', () => {
    expect(wizardSteps).toEqual(['welcome', 'account', 'exhibition', 'apps', 'scenarios'])
    expect(wizardSteps.map((step) => stepNames[step])).toEqual([
      'Welcome',
      'Account',
      'Exhibition',
      'Applications',
      'Scenarios',
    ])
  })

  it('are named by their number and name in the step list', () => {
    expect(stepLabel(1, 'welcome')).toBe('Step 1: Welcome')
    expect(stepLabel(3, 'exhibition')).toBe('Step 3: Exhibition')
    expect(stepLabel(5, 'scenarios')).toBe('Step 5: Scenarios')
  })

  it('come from the query: none or an unknown one is the first step', () => {
    expect(stepOf('exhibition')).toBe('exhibition')
    expect(stepOf(['apps', 'scenarios'])).toBe('apps')
    expect(stepOf(undefined)).toBe('welcome')
    expect(stepOf('organization')).toBe('welcome')
    expect(stepOf('')).toBe('welcome')
  })
})

describe('the addresses of the wizard', () => {
  it('have the step in the query, except the first', () => {
    expect(wizardLocation('welcome')).toBe('/')
    expect(wizardLocation('account')).toBe('/?step=account')
    expect(wizardLocation('scenarios')).toBe('/?step=scenarios')
  })

  it('carry the target of a visitor who came for something else', () => {
    expect(wizardLocation('exhibition', '/scenarios/kaboom')).toBe('/?step=exhibition&then=/scenarios/kaboom')
    expect(wizardLocation('welcome', '/scenarios/kaboom')).toBe('/?then=/scenarios/kaboom')
    expect(accountStepFor('/apps/crm?tenant=exe.acme.crm.rocket-skates&x=1')).toBe(
      '/?step=account&then=/apps/crm%3Ftenant%3Dexe.acme.crm.rocket-skates%26x%3D1',
    )
    // The target comes back whole from the address.
    const address = new URL(accountStepFor('/apps/crm?tenant=exe.acme.crm.rocket-skates&x=1'), 'http://localhost')
    expect(targetOf(address.searchParams.get('then'))).toBe('/apps/crm?tenant=exe.acme.crm.rocket-skates&x=1')
  })

  it('lead a visitor who is signed in to the join, with the same target', () => {
    expect(exhibitionStepFor('/scenarios/kaboom')).toBe('/?step=exhibition&then=/scenarios/kaboom')
    expect(exhibitionStepFor('/?step=scenarios')).toBe('/?step=exhibition&then=/%3Fstep%3Dscenarios')
  })

  it('take only a path of this origin as the target', () => {
    expect(targetOf('/scenarios/kaboom')).toBe('/scenarios/kaboom')
    expect(targetOf(['/apps/crm?tenant=exe.acme.crm.rocket-skates'])).toBe(
      '/apps/crm?tenant=exe.acme.crm.rocket-skates',
    )
    expect(targetOf('https://evil.example/')).toBeUndefined()
    expect(targetOf('//evil.example')).toBeUndefined()
    // A dot segment that the address parser drops would leave two slashes at the start.
    expect(targetOf('/.//evil.example')).toBeUndefined()
    expect(targetOf('javascript:alert(1)')).toBeUndefined()
    expect(targetOf(undefined)).toBeUndefined()
  })
})

describe('the welcome step', () => {
  it('tells Fourth Wall Software, Acme Corp and Globex in three sentences', () => {
    expect(wizardTexts.welcome.story).toEqual([
      'Fourth Wall Software is a fictional software house with four Solutions: CAD, CRM, HR and Social.',
      'Acme Corp, its first customer, runs on cartoon physics and orders anvils from itself.',
      'Globex, its second, gives every employee a hammock and keeps a doomsday device in the basement.',
    ])
  })

  it('says what the next minutes hold, and that the account can wait', () => {
    expect(wizardTexts.welcome.heading).toBe('Welcome to the exhibition')
    expect(wizardTexts.welcome.ahead.title).toBe('The next few minutes')
    expect(wizardTexts.welcome.ahead.items).toEqual([
      'Get an account and join the exhibition as a Reader.',
      'Try the four applications, which read their configuration from the platform.',
      'Play a scenario: change a value and watch the applications follow.',
    ])
    expect(wizardTexts.welcome.skip).toBe('In a hurry? Steps 2 and 3 can wait. The applications are open to everyone.')
  })
})

describe('the account step', () => {
  it('offers a new account and an existing one, with the note about the authenticator app', () => {
    expect(wizardTexts.account.heading).toBe('Get an account')
    expect(wizardTexts.account.create).toBe('Create an account')
    expect(wizardTexts.account.have).toBe('I have one')
    expect(wizardTexts.account.authenticator).toBe(
      'A new account sets up an authenticator app, so keep your phone close.',
    )
  })

  it('names the person, and says that the step can be skipped', () => {
    expect(wizardTexts.account.signedIn('Wile E. Visitor')).toBe('You are signed in as Wile E. Visitor.')
    expect(wizardTexts.account.skip).toBe('You can skip this step. The applications are open to everyone.')
  })

  it('says what still works while the sign-in is unavailable', () => {
    expect(wizardTexts.account.unavailable).toEqual({
      title: 'Sign-in is not available right now',
      text: 'The applications and the scenarios still work. Starting a scenario has to wait.',
      retry: 'Retry',
    })
    expect(wizardTexts.account.failed).toBe('The sign-in did not complete')
  })
})

describe('the exhibition step', () => {
  it('says what the exhibition is and what joining does', () => {
    expect(wizardTexts.exhibition.heading).toBe('Join the exhibition')
    expect(wizardTexts.exhibition.what).toBe(
      'The exhibition is a real project on the 2S Platform: Fourth Wall Software, its two customers and their applications, 30 annotations in all. You join as a Reader, so you can look at everything and break nothing.',
    )
    expect(wizardTexts.exhibition.join).toBe('Join the exhibition')
    expect(wizardTexts.exhibition.signedOut).toBe('Joining needs an account.')
  })

  it('states where the data is hosted and who signs people in, a sentence each', () => {
    expect(exhibitionFacts.map((fact) => fact.text)).toEqual([
      'All customer data, configuration, secrets and machine access are stored and processed only in the EU (Sweden).',
      'WorkOS (USA) signs you in and processes only your name, email, IP address and session data; 2S alone decides what you may do.',
    ])
    expect(exhibitionFacts.map((fact) => fact.links)).toEqual([
      [
        { label: 'Cloud hosting', to: 'https://42for.net/platform/cloud' },
        { label: 'Sub-processors list', to: 'https://42for.software/legal/sub-processors' },
      ],
      [{ label: 'Security details', to: 'https://42for.net/platform/security' }],
    ])
  })

  it('asks how the person signs up, and their age, above the join', () => {
    expect(wizardTexts.exhibition.signUp).toEqual({
      legend: 'How do you sign up?',
      business: { label: 'As a business', description: 'A company, a sole trader, or for my employer.' },
      consumer: { label: 'As a private person', description: 'For myself, outside any business.' },
      age: 'I am at least 18 years old.',
      missingAnswer: 'Choose how you sign up.',
      missingAge: 'Confirm that you are at least 18.',
    })
  })

  it('names the agreements below the join, without an address: the API has their links', () => {
    expect(wizardTexts.exhibition.agreements).toEqual({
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
    })
    expect(JSON.stringify(wizardTexts.exhibition.agreements)).not.toContain('http')
  })

  it('tells a member that they are in, where the stage is, and about the one more click', () => {
    expect(wizardTexts.exhibition.member).toEqual({
      title: 'You are in',
      text: 'You are a Reader of the exhibition. The stage is the view that the applications read and the scenarios change; the exhibition itself stays as it was seeded.',
      exhibition: 'Open the exhibition',
      stage: 'Open its stage',
      note: 'The admin UI asks for one more click to sign in.',
    })
  })

  it('says that a closed exhibition stops nothing else, and offers another try after a failure', () => {
    expect(wizardTexts.exhibition.closed).toEqual({
      title: 'The exhibition is closed for now',
      text: 'Nobody can join it today. The applications and the scenarios work without it.',
    })
    expect(wizardTexts.exhibition.failed).toEqual({ title: 'Joining the exhibition failed', retry: 'Try again' })
  })
})

describe('the applications and the scenarios steps', () => {
  it('say how to read an application', () => {
    expect(wizardTexts.apps.how.items).toEqual([
      'A tenant is an AppUsage: one Application in one Department.',
      'An application reads the platform every half minute, and every few seconds while a scenario plays.',
      'Nothing is deployed when a value changes. The next read brings it.',
    ])
  })

  it('say that the stage is shared', () => {
    expect(wizardTexts.scenarios.heading).toBe('Change a value, see what happens')
    expect(wizardTexts.scenarios.lead).toBe(
      'A scenario changes one thing on the stage, holds it for a while and puts it back. The stage is shared: what one visitor starts, everyone sees.',
    )
  })
})

describe('the notice of a session that ended', () => {
  it('says that nothing else stopped, and where to sign in again', () => {
    expect(sessionTexts.signedOutNotice).toEqual({
      title: 'Your session ended',
      text: 'You are signed out. The applications still work; sign in again to start a scenario.',
      action: 'Sign in again',
      dismiss: 'Dismiss',
    })
  })
})

describe('the links of the wizard', () => {
  // The links of the two facts; those of the agreements come from the API.
  const links = exhibitionFacts.flatMap((fact) => fact.links)

  it('are https addresses, each with its own label', () => {
    for (const link of links) {
      expect(new URL(link.to).protocol, link.label).toBe('https:')
    }
    expect(new Set(links.map((link) => link.label)).size).toBe(links.length)
    expect(new Set(links.map((link) => link.to)).size).toBe(links.length)
  })
})
