import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { setBootState } from '@/boot/state'
import type { AuthService, SignInOptions } from '@/boot/auth'
import AcceptPage from '@/pages/invitations/accept.vue'
import { mountScreen, settle } from '../../helpers'

// The landing page of an invitation email, /invitations/accept?invitation_token=…: signing in with the token is what
// accepts the invitation (424-575). The mock's sign-in ignores the token, so no test on the mock sees a lost one.

const signIn = vi.fn(async (_options?: SignInOptions) => {})
let user: ReturnType<AuthService['getUser']>
const mounted: { host: { unmount: () => void } }[] = []

beforeEach(() => {
  signIn.mockClear()
  user = null
  setBootState({
    status: 'ready',
    auth: {
      kind: 'mock',
      getUser: () => user,
      getAccessToken: async () => 'token',
      signIn,
      signOut: async () => {},
      consumeReturnTo: () => undefined,
      getAuthTime: async () => Date.now(),
      getStepUpReturn: () => undefined,
    },
  })
})
afterEach(() => mounted.splice(0).forEach((view) => view.host.unmount()))

async function openLanding(query: string) {
  const view = await mountScreen(AcceptPage, {}, { path: `/invitations/accept${query}`, account: null })
  mounted.push(view)
  await settle()
  return view
}

async function continueFrom(query: string) {
  const { host } = await openLanding(query)
  await host.findAll('button').find((button) => button.text() === 'Continue')!.trigger('click')
  await settle()
}

describe('the landing page of an invitation', () => {
  it('signs in with the token of the link and returns to the invitations', async () => {
    await continueFrom('?invitation_token=inv-token-1&id=invitation_1')

    expect(signIn).toHaveBeenCalledExactlyOnceWith({ returnTo: '/invitations', invitationToken: 'inv-token-1' })
  })

  it('takes the first of two tokens', async () => {
    await continueFrom('?invitation_token=inv-token-1&invitation_token=inv-token-2')

    expect(signIn).toHaveBeenCalledExactlyOnceWith({ returnTo: '/invitations', invitationToken: 'inv-token-1' })
  })

  it.each(['', '?invitation_token='])('signs in without a token when the link has none (%s)', async (query) => {
    await continueFrom(query)

    expect(signIn).toHaveBeenCalledExactlyOnceWith({ returnTo: '/invitations', invitationToken: undefined })
  })

  it('opens the invitations of a signed-in user without a sign-in', async () => {
    user = { id: 'user_1', email: 'ada@example.com', name: 'Ada' }

    const { router } = await openLanding('?invitation_token=inv-token-1')

    expect(router.currentRoute.value.path).toBe('/invitations')
    expect(signIn).not.toHaveBeenCalled()
  })
})
