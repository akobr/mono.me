import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import type { RouteRecordRaw } from 'vue-router'
import { setupServer } from 'msw/node'
import CallbackPage from '@/pages/callback.vue'
import { useSessionStore } from '@/stores/session'
import { accountOf, fakeAuth, handlers, mountInApp, settle } from '../../helpers'

// The return from AuthKit (spec 5.3): the app is mounted before the sign-in has booted, so the page waits, then goes
// back to where the visitor was; a sign-in that did not complete goes to the account step with the reason.

const server = setupServer()
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
})
afterAll(() => server.close())

const stub = { render: () => null }
const routes: RouteRecordRaw[] = [
  { path: '/', component: stub },
  { path: '/callback', component: stub },
  { path: '/scenarios/:id', component: stub },
]

describe('/callback', () => {
  it('waits for the sign-in to boot, then returns to where the visitor was', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    const session = useSessionStore()
    let ready!: () => void
    const booted = session.boot(
      () =>
        new Promise((resolve) => {
          ready = () => resolve(fakeAuth(undefined, '/?step=account&then=/scenarios/kaboom'))
        }),
    )
    const { host, router } = await mountInApp(CallbackPage, { path: '/callback?code=abc&state=xyz', routes })

    expect(host.find('[role="status"]').text()).toBe('Signing you in…')
    expect(router.currentRoute.value.path).toBe('/callback')

    ready()
    await booted
    await settle()

    expect(router.currentRoute.value.fullPath).toBe('/?step=account&then=/scenarios/kaboom')
  })

  it('returns to the account step when the sign-in carried no path', async () => {
    server.use(handlers.account(404), handlers.agreements(), handlers.exhibition())
    await useSessionStore().boot(async () => fakeAuth())

    const { router } = await mountInApp(CallbackPage, { path: '/callback', routes })

    expect(router.currentRoute.value.fullPath).toBe('/?step=account')
  })

  it('goes to the account step with the reason of a sign-in that AuthKit refused', async () => {
    await useSessionStore().boot(async () => fakeAuth(null))

    const { router } = await mountInApp(CallbackPage, {
      path: '/callback?error=access_denied&error_description=The%20sign-in%20was%20cancelled.',
      routes,
    })

    expect(router.currentRoute.value.path).toBe('/')
    expect(router.currentRoute.value.query).toEqual({ step: 'account', error: 'The sign-in was cancelled.' })
  })

  it('goes to the account step when the code exchange left nobody signed in', async () => {
    await useSessionStore().boot(async () => fakeAuth(null))

    const { router } = await mountInApp(CallbackPage, { path: '/callback?code=abc', routes })

    expect(router.currentRoute.value.query).toEqual({ step: 'account', error: 'The sign-in did not complete.' })
  })

  it('goes to the account step with the reason when the sign-in is unavailable', async () => {
    await useSessionStore().boot(async () => {
      throw new Error('The platform is asleep.')
    })

    const { router } = await mountInApp(CallbackPage, { path: '/callback?code=abc', routes })

    expect(router.currentRoute.value.query).toEqual({ step: 'account', error: 'The platform is asleep.' })
  })

  it('reports the error of the address even when somebody is signed in', async () => {
    server.use(handlers.account(accountOf()), handlers.exhibition())
    await useSessionStore().boot(async () => fakeAuth(undefined, '/scenarios/kaboom'))

    const { router } = await mountInApp(CallbackPage, { path: '/callback?error=access_denied', routes })

    expect(router.currentRoute.value.query).toEqual({ step: 'account', error: 'access_denied' })
  })
})
