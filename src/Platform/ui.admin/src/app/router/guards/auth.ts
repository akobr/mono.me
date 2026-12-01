import type { RouteLocationNormalized, RouteLocationRaw, Router } from 'vue-router'
import { useBootState } from '@/boot/state'
import { useSessionStore } from '@/stores/session'

/**
 * Spec section 3:
 * - without a working auth configuration every route shows /unsupported;
 * - public routes pass; a signed-out user is sent to AuthKit with the target as returnTo;
 * - the account is loaded once; a user without one goes to their pending invitations, or to onboarding.
 * The agreements load with the account, once per session (424-279), so the first page renders with the question of an
 * account that has to accept them, and onboarding with their links.
 */
export async function authGuard(to: RouteLocationNormalized): Promise<boolean | RouteLocationRaw> {
  const boot = useBootState().value

  if (boot.status !== 'ready') {
    return to.path === '/unsupported' ? true : { path: '/unsupported', replace: true }
  }

  if (to.meta.public) {
    return true
  }

  const session = useSessionStore()
  session.refreshUser()

  if (!session.user) {
    await session.signIn(to.fullPath)
    return false
  }

  // Started together, the account first, so the requests go out in the same order every time. A failed load of the
  // agreements asks nothing this session: the store keeps the failure until the next session.
  await Promise.all([session.loadAccount(), session.loadAgreements()])

  if (session.accountStatus === 'missing') {
    if (to.meta.allowWithoutAccount) {
      return true
    }
    // Invited users accept first; everyone else creates an organization.
    return { path: (await session.hasPendingInvitations()) ? '/invitations' : '/onboarding', replace: true }
  }

  if (session.accountStatus === 'ready' && to.path === '/onboarding') {
    return { path: '/', replace: true }
  }

  return true
}

export function installAuthGuard(router: Router): void {
  router.beforeEach(authGuard)
}
