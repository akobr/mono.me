import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import type { RouteRecordRaw } from 'vue-router'
import type { VueWrapper } from '@vue/test-utils'
import { setupServer } from 'msw/node'
import ScenarioStage from '@/components/scenarios/ScenarioStage.vue'
import WizardPage from '@/pages/index.vue'
import { useSessionStore } from '@/stores/session'
import { exhibitionStepFor } from '@/utils/wizard'
import { accountOf, bootSession, byText, fakeAuth, handlers, mountInApp, settle, type FakeAuth } from '../../helpers'

// The wizard of spec 5.4: five steps in the query, the account and the exhibition steps in every state of the
// session, and the target of a visitor who came for something else.

const server = setupServer()
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
})
afterAll(() => server.close())

const stub = { render: () => null }
const routes: RouteRecordRaw[] = [
  { path: '/', component: stub },
  { path: '/apps/:app', component: stub },
  { path: '/scenarios', component: stub },
  { path: '/scenarios/:id', component: stub },
]

// The player of the last step has tests of its own and calls the Director: here it is a stub.
const open = (path = '/') => mountInApp(WizardPage, { path, routes, stubs: { ScenarioStage: true } })

const heading = (host: VueWrapper) => host.find('h2').text()
const current = (host: VueWrapper) => host.find('[aria-current="step"]').attributes('aria-label')
const button = (host: VueWrapper, text: string) => byText(host, 'button', text)!
const press = async (host: VueWrapper, text: string) => {
  await button(host, text).trigger('click')
  await settle()
}

/** A visitor: the sign-in has booted, nobody is signed in. */
const visitorSession = (auth: FakeAuth = fakeAuth(null)) => bootSession(auth)

describe('the steps of the wizard', () => {
  it('lists five numbered steps and starts with the welcome', async () => {
    await visitorSession()
    const { host, router } = await open()

    const steps = host.find('nav[aria-label="Wizard steps"]').findAll('button')
    expect(steps.map((step) => step.attributes('aria-label'))).toEqual([
      'Step 1: Welcome',
      'Step 2: Account',
      'Step 3: Exhibition',
      'Step 4: Applications',
      'Step 5: Scenarios',
    ])
    expect(current(host)).toBe('Step 1: Welcome')
    expect(heading(host)).toBe('Welcome to the exhibition')
    expect(host.find('h1').text()).toBe('The exhibition of the 2S Platform')
    expect(router.currentRoute.value.query).toEqual({})
    expect(button(host, 'Back')).toBeUndefined()
  })

  it('walks through the steps with Next, each in the query', async () => {
    await visitorSession()
    const { host, router } = await open()
    const seen: [string, unknown][] = []

    for (let index = 0; index < 4; index++) {
      await press(host, 'Next')
      seen.push([heading(host), router.currentRoute.value.query.step])
    }

    expect(seen).toEqual([
      ['Get an account', 'account'],
      ['Join the exhibition', 'exhibition'],
      ['Meet the applications', 'apps'],
      ['Change a value, see what happens', 'scenarios'],
    ])
    expect(current(host)).toBe('Step 5: Scenarios')
    expect(button(host, 'Next')).toBeUndefined()
  })

  it('goes back, to the first step without a step in the query', async () => {
    await visitorSession()
    const { host, router } = await open('/?step=account')

    await press(host, 'Back')

    expect(heading(host)).toBe('Welcome to the exhibition')
    expect(router.currentRoute.value.fullPath).toBe('/')
  })

  it('opens any step from the step list, and by its address', async () => {
    await visitorSession()
    const { host, router } = await open('/?step=apps')
    expect(heading(host)).toBe('Meet the applications')

    await host.find('button[aria-label="Step 5: Scenarios"]').trigger('click')
    await settle()

    expect(heading(host)).toBe('Change a value, see what happens')
    expect(router.currentRoute.value.query.step).toBe('scenarios')
  })

  it('follows the browser back and forward', async () => {
    await visitorSession()
    const { host, router } = await open()
    await press(host, 'Next')
    await press(host, 'Next')

    router.back()
    await settle()
    expect(heading(host)).toBe('Get an account')

    router.forward()
    await settle()
    expect(heading(host)).toBe('Join the exhibition')
  })

  it('shows the first step for an unknown one', async () => {
    await visitorSession()
    const { host } = await open('/?step=organization')

    expect(heading(host)).toBe('Welcome to the exhibition')
    expect(current(host)).toBe('Step 1: Welcome')
  })

  it('moves the focus to the heading of a new step, and not on the first load', async () => {
    await visitorSession()
    const { host } = await open()
    expect(document.activeElement).toBe(document.body)

    await press(host, 'Next')

    expect(document.activeElement).toBe(host.find('h2').element)
    expect(host.find('h2').attributes('tabindex')).toBe('-1')
  })
})

describe('the account step', () => {
  it('offers both ways in, with the note about the authenticator app', async () => {
    await visitorSession()
    const { host } = await open('/?step=account')

    expect(button(host, 'Create an account')).toBeDefined()
    expect(button(host, 'I have one')).toBeDefined()
    expect(host.text()).toContain('A new account sets up an authenticator app, so keep your phone close.')
    expect(host.text()).toContain('You can skip this step. The applications are open to everyone.')
  })

  it('signs up and comes back to this step', async () => {
    const auth = fakeAuth(null)
    await visitorSession(auth)
    const { host } = await open('/?step=account')

    await press(host, 'Create an account')

    expect(auth.signUp).toHaveBeenCalledExactlyOnceWith({ returnTo: '/?step=account' })
    expect(auth.signIn).not.toHaveBeenCalled()
  })

  it('signs in and comes back to this step with the target, without the error of an earlier try', async () => {
    const auth = fakeAuth(null)
    await visitorSession(auth)
    const { host } = await open('/?step=account&then=/scenarios/kaboom&error=The%20sign-in%20was%20cancelled.')

    await press(host, 'I have one')

    expect(auth.signIn).toHaveBeenCalledExactlyOnceWith({ returnTo: '/?step=account&then=/scenarios/kaboom' })
    expect(host.text()).toContain('Once you are in, you go back to where you were.')
  })

  it('holds both buttons while the redirect to the sign-in is on its way', async () => {
    await visitorSession()
    const { host } = await open('/?step=account')

    await press(host, 'I have one')

    expect(button(host, 'I have one').attributes('disabled')).toBeDefined()
    expect(button(host, 'Create an account').attributes('disabled')).toBeDefined()
  })

  it.each(['I have one', 'Create an account'])(
    'has both buttons work again when the browser shows the page again after Back from the sign-in (%s)',
    async (pressed) => {
      const auth = fakeAuth(null)
      await visitorSession(auth)
      const { host } = await open('/?step=account')
      await press(host, pressed)

      // A page that is loaded anew starts fresh by itself; this event is not that.
      window.dispatchEvent(Object.assign(new Event('pageshow'), { persisted: false }))
      await settle()
      expect(button(host, 'I have one').attributes('disabled')).toBeDefined()

      // Back from AuthKit's page: the browser restores this one from its back/forward cache, as it was when it left.
      window.dispatchEvent(Object.assign(new Event('pageshow'), { persisted: true }))
      await settle()

      for (const label of ['I have one', 'Create an account']) {
        expect(button(host, label).attributes('disabled')).toBeUndefined()
        expect(button(host, label).attributes('aria-busy')).toBeUndefined()
      }

      // And the other way in works: the visitor went back to pick it.
      await press(host, 'Create an account')
      expect(auth.signUp).toHaveBeenCalledWith({ returnTo: '/?step=account' })
    },
  )

  it('shows why a sign-in did not complete, as text', async () => {
    await visitorSession()
    const { host } = await open('/?step=account&error=%3Cb%3EThe%20sign-in%20was%20cancelled.%3C%2Fb%3E')

    const alert = host.find('[role="alert"]')
    expect(alert.text()).toContain('The sign-in did not complete')
    expect(alert.text()).toContain('<b>The sign-in was cancelled.</b>')
    expect(alert.find('b').exists()).toBe(false)
  })

  it('names the person who is signed in, and offers no sign-in', async () => {
    server.use(handlers.account(404), handlers.exhibition())
    const auth = fakeAuth()
    await bootSession(auth)
    const { host } = await open('/?step=account')

    expect(host.find('[data-test="signed-in"]').text()).toContain('You are signed in as Wile E. Visitor.')
    expect(host.text()).toContain('Next: the exhibition.')
    expect(button(host, 'Create an account')).toBeUndefined()
    expect(button(host, 'I have one')).toBeUndefined()

    await press(host, 'Sign out')
    expect(auth.signOut).toHaveBeenCalledOnce()
  })

  it('says that it is checking while the sign-in boots', async () => {
    const session = useSessionStore()
    void session.boot(() => new Promise(() => {}))
    const { host } = await open('/?step=account')

    expect(host.find('[role="status"]').text()).toBe('Checking your sign-in…')
    expect(button(host, 'Create an account')).toBeUndefined()
  })

  it('offers Retry while the sign-in is unavailable, and goes on anyway', async () => {
    const session = useSessionStore()
    let attempts = 0
    await session.boot(async () => {
      if (attempts++ === 0) {
        throw new Error('The platform is asleep.')
      }
      return fakeAuth(null)
    })
    const { host } = await open('/?step=account')

    const alert = host.find('[role="alert"]')
    expect(alert.text()).toContain('Sign-in is not available right now')
    expect(alert.text()).toContain('The applications and the scenarios still work.')
    expect(alert.text()).toContain('The platform is asleep.')
    expect(button(host, 'Next')).toBeDefined()

    await press(host, 'Retry')

    expect(session.status).toBe('signedOut')
    expect(button(host, 'Create an account')).toBeDefined()
  })
})

describe('the exhibition step', () => {
  it('says what the exhibition is and points a visitor to the account step', async () => {
    await visitorSession()
    const { host, router } = await open('/?step=exhibition')

    expect(host.text()).toContain('The exhibition is a real project on the 2S Platform')
    expect(host.text()).toContain('Joining needs an account.')
    expect(button(host, 'Join the exhibition')).toBeUndefined()

    await press(host, 'Go to step 2')

    expect(heading(host)).toBe('Get an account')
    expect(router.currentRoute.value.query.step).toBe('account')
  })

  it('shows the exhibition with the two facts above the join and the agreements below it', async () => {
    server.use(handlers.account(404), handlers.exhibition())
    await bootSession()
    const { host } = await open('/?step=exhibition')

    const offer = host.find('[data-test="offer"]')
    expect(offer.text()).toContain('Toons & Tyrants: the demo project.')
    expect(offer.text()).toContain('stored and processed only in the EU (Sweden).')
    expect(offer.text()).toContain('2S alone decides what you may do.')
    expect(offer.text()).toContain(
      'By joining the exhibition, you agree to the Customer License Agreement and the Data Processing Agreement.',
    )
    const links = offer.findAll('a').map((link) => [link.text(), link.attributes('href')])
    expect(links).toEqual([
      ['Cloud hosting', 'https://42for.net/platform/cloud'],
      ['Sub-processors list', 'https://42for.software/legal/sub-processors'],
      ['Security details', 'https://42for.net/platform/security'],
      ['Customer License Agreement', 'https://42for.software/legal/customer-license-agreement'],
      ['Data Processing Agreement', 'https://42for.software/legal/data-processing-agreement'],
    ])
    // The facts stand above the button, the agreements below it.
    const html = offer.html()
    expect(html.indexOf('Security details')).toBeLessThan(html.indexOf('Join the exhibition'))
    expect(html.indexOf('Join the exhibition')).toBeLessThan(html.indexOf('Customer License Agreement'))
    for (const link of offer.findAll('a')) {
      expect(link.attributes('target')).toBe('_blank')
      expect(link.attributes('rel')).toBe('noopener')
    }
  })

  it('joins, and tells the member that they are in, with the links to the exhibition and its stage', async () => {
    server.use(handlers.account(404), handlers.exhibition())
    const session = await bootSession()
    const { host, router } = await open('/?step=exhibition')
    server.use(handlers.join(accountOf()))

    await press(host, 'Join the exhibition')

    const member = host.find('[data-test="member"]')
    expect(member.find('h3').text()).toBe('You are in')
    expect(member.findAll('a').map((link) => [link.text(), link.attributes('href')])).toEqual([
      ['Open the exhibition', 'http://admin.test/fourth-wall/toons-and-tyrants/default/annotations'],
      ['Open its stage', 'http://admin.test/fourth-wall/toons-and-tyrants/stage/annotations'],
    ])
    expect(member.text()).toContain('The admin UI asks for one more click to sign in.')
    expect(button(host, 'Join the exhibition')).toBeUndefined()
    expect(session.isMember).toBe(true)
    // The join leaves the visitor on the step, and the focus on its result.
    expect(router.currentRoute.value.fullPath).toBe('/?step=exhibition')
    expect(document.activeElement).toBe(member.find('h3').element)
  })

  it('shows a member that they are in at once', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    await bootSession()
    const { host } = await open('/?step=exhibition')

    expect(host.find('[data-test="member"]').exists()).toBe(true)
    expect(host.find('[data-test="offer"]').exists()).toBe(false)
  })

  it('says that the exhibition is closed for now, and goes on', async () => {
    server.use(handlers.account(404), handlers.exhibition(404))
    await bootSession()
    const { host } = await open('/?step=exhibition')

    expect(host.text()).toContain('The exhibition is closed for now')
    expect(host.text()).toContain('The applications and the scenarios work without it.')
    expect(button(host, 'Join the exhibition')).toBeUndefined()

    await press(host, 'Next')
    expect(heading(host)).toBe('Meet the applications')
  })

  it('finds the exhibition closed when the join answers 404', async () => {
    server.use(handlers.account(404), handlers.exhibition())
    await bootSession()
    const { host } = await open('/?step=exhibition')
    server.use(handlers.join(404))

    await press(host, 'Join the exhibition')

    expect(host.text()).toContain('The exhibition is closed for now')
    expect(host.find('[data-test="offer"]').exists()).toBe(false)
    expect(button(host, 'Next')).toBeDefined()
  })

  it.each([409, 500])('shows a %s of the join with Try again, which joins', async (status) => {
    server.use(handlers.account(404), handlers.exhibition())
    await bootSession()
    const { host } = await open('/?step=exhibition')
    server.use(handlers.join(status))

    await press(host, 'Join the exhibition')

    const alert = host.find('[data-test="offer"] [role="alert"]')
    expect(alert.text()).toContain('Joining the exhibition failed')
    expect(alert.text()).toContain(`The API answered ${status}.`)
    expect(button(host, 'Join the exhibition')).toBeUndefined()
    expect(document.activeElement).toBe(button(host, 'Try again').element)
    // The wizard goes on.
    expect(button(host, 'Next')).toBeDefined()

    server.use(handlers.join(accountOf()))
    await press(host, 'Try again')

    expect(host.find('[data-test="member"] h3').text()).toBe('You are in')
    expect(host.find('[role="alert"]').exists()).toBe(false)
  })

  it('shows an exhibition that did not load with Retry', async () => {
    server.use(handlers.account(404), handlers.exhibition(503))
    await bootSession()
    const { host } = await open('/?step=exhibition')

    expect(host.find('[role="alert"]').text()).toContain('The exhibition did not load')
    server.use(handlers.exhibition())

    await press(host, 'Retry')

    expect(button(host, 'Join the exhibition')).toBeDefined()
  })

  it('renders the description of the project as text', async () => {
    server.use(
      handlers.account(404),
      handlers.exhibition({ Organization: 'fourth-wall', Project: 'toons-and-tyrants', Description: '<img src=x>' }),
    )
    await bootSession()
    const { host } = await open('/?step=exhibition')

    expect(host.find('[data-test="offer"]').text()).toContain('<img src=x>')
    expect(host.find('[data-test="offer"] img').exists()).toBe(false)
  })
})

describe('the applications and the scenarios steps', () => {
  it('introduce the four applications, each with its page', async () => {
    await visitorSession()
    const { host } = await open('/?step=apps')

    const cards = host.findAll('[data-app]')
    expect(cards.map((card) => card.attributes('data-app'))).toEqual(['cad', 'crm', 'hr', 'social'])
    expect(cards.map((card) => card.find('h3').text())).toEqual([
      'LooneyCAD',
      'BoomDesk and LairForce CRM',
      'ToonDayHR and HammockHR',
      'ScorpioSlack',
    ])
    expect(cards.map((card) => card.find('a').attributes('href'))).toEqual([
      '/apps/cad',
      '/apps/crm',
      '/apps/hr',
      '/apps/social',
    ])
    for (const card of cards) {
      expect(card.findAll('dt').map((term) => term.text())).toEqual(['What it is', 'Who uses it', 'One thing to try'])
    }
    expect(host.text()).toContain('A tenant is an AppUsage: one Application in one Department.')
    expect(host.text()).toContain('Nothing is deployed when a value changes.')
  })

  it('render the scenario player in the last step, without a scenario, and lead to the catalog', async () => {
    await visitorSession()
    const { host } = await open('/?step=scenarios')

    const stage = host.findComponent(ScenarioStage)
    expect(stage.exists()).toBe(true)
    expect(stage.props('scenarioId')).toBeUndefined()
    expect(byText(host, 'a', 'All scenarios')!.attributes('href')).toBe('/scenarios')
  })
})

describe('a visitor who came for something else', () => {
  it('keeps the target through the steps', async () => {
    await visitorSession()
    const { host, router } = await open('/?step=account&then=/scenarios/kaboom')

    await press(host, 'Next')
    expect(router.currentRoute.value.fullPath).toBe('/?step=exhibition&then=/scenarios/kaboom')

    await press(host, 'Back')
    await press(host, 'Back')
    expect(router.currentRoute.value.fullPath).toBe('/?then=/scenarios/kaboom')
  })

  it('goes back to the target after the join', async () => {
    server.use(handlers.account(404), handlers.exhibition())
    await bootSession()
    const { host, router } = await open('/?step=exhibition&then=/scenarios/kaboom')
    server.use(handlers.join(accountOf()))

    await press(host, 'Join the exhibition')

    expect(router.currentRoute.value.fullPath).toBe('/scenarios/kaboom')
  })

  it('goes back at once when the visitor returns from the sign-in as a member', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    await bootSession()

    const { router } = await open('/?step=account&then=/scenarios/kaboom')

    expect(router.currentRoute.value.fullPath).toBe('/scenarios/kaboom')
  })

  it('goes back when the exhibition is closed: it asks for no membership', async () => {
    server.use(handlers.account(404), handlers.exhibition(404))
    await bootSession()

    const { router } = await open('/?step=account&then=/apps/crm?tenant=exe.acme.crm.rocket-skates')

    expect(router.currentRoute.value.fullPath).toBe('/apps/crm?tenant=exe.acme.crm.rocket-skates')
  })

  it('stays in the wizard while the visitor is signed out, or signed in without the membership', async () => {
    await visitorSession()
    const signedOut = await open('/?step=account&then=/scenarios/kaboom')
    expect(signedOut.router.currentRoute.value.path).toBe('/')
    signedOut.host.unmount()

    server.use(handlers.account(404), handlers.exhibition())
    await bootSession()
    const signedIn = await open('/?step=account&then=/scenarios/kaboom')
    expect(signedIn.router.currentRoute.value.path).toBe('/')
    // Signed in, nothing is left to do on this step: it points to the join, which is what stands between the visitor
    // and the way back.
    expect(signedIn.host.find('[data-test="signed-in-next"]').text()).toBe(
      'Next: join the exhibition. Then you go back to where you were.',
    )
    expect(signedIn.host.text()).not.toContain('Once you are in, you go back to where you were.')

    await press(signedIn.host, 'Next')
    expect(signedIn.router.currentRoute.value.fullPath).toBe('/?step=exhibition&then=/scenarios/kaboom')
    expect(button(signedIn.host, 'Join the exhibition')).toBeDefined()
  })

  it('takes a signed-in visitor who was sent to the join back to the target once they joined', async () => {
    server.use(handlers.account(404), handlers.exhibition())
    await bootSession()
    // Where Start of a scenario sends somebody who is signed in and no member yet.
    const { host, router } = await open(exhibitionStepFor('/scenarios/kaboom'))
    expect(router.currentRoute.value.fullPath).toBe('/?step=exhibition&then=/scenarios/kaboom')
    server.use(handlers.join(accountOf()))

    await press(host, 'Join the exhibition')

    expect(router.currentRoute.value.fullPath).toBe('/scenarios/kaboom')
  })

  it('ignores a target that is not a path of this origin', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    await bootSession()

    const { host, router } = await open('/?step=exhibition&then=https://evil.example/')

    expect(router.currentRoute.value.path).toBe('/')
    expect(host.find('[data-test="member"]').exists()).toBe(true)

    await press(host, 'Next')
    expect(router.currentRoute.value.query).toEqual({ step: 'apps' })
  })
})
