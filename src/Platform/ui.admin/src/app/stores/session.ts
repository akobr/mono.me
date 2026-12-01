import { computed, ref, shallowRef } from 'vue'
import { defineStore } from 'pinia'
import {
  getAccount,
  getAgreements,
  getMyInvitations,
  isNotFound,
  type Account,
  type AccountAccessMap,
  type CurrentAgreements,
} from '@42for.net/2splatform.sdk'
import { getAuthService } from '@/boot/state'
import type { AuthUser, SignInOptions } from '@/boot/auth'
import { hasAccepted } from '@/utils/agreements'

export type AccountStatus = 'unknown' | 'loading' | 'ready' | 'missing' | 'error'

/** `none`: the deployment asks for no agreements (404). `loading` only before the first answer. */
export type AgreementsStatus = 'unknown' | 'loading' | 'ready' | 'none' | 'error'

type SignOutHook = () => void | Promise<void>

const signOutHooks = new Set<SignOutHook>()

/** Registers cleanup that must run on sign-out (query cache, catalog, snapshots); returns the unregister function. */
export function onSignOut(hook: SignOutHook): () => void {
  signOutHooks.add(hook)
  return () => signOutHooks.delete(hook)
}

/** How long a failed load of the agreements waits before a navigation tries it again (424-279). */
export const agreementsRetryMs = 30_000

export const useSessionStore = defineStore('session', () => {
  const user = shallowRef<AuthUser | null>(getAuthService()?.getUser() ?? null)
  const account = shallowRef<Account | null>(null)
  const accountStatus = ref<AccountStatus>('unknown')
  const accountError = shallowRef<unknown>()
  let pending: Promise<void> | undefined
  const agreements = shallowRef<CurrentAgreements | null>(null)
  const agreementsStatus = ref<AgreementsStatus>('unknown')
  const agreementsError = shallowRef<unknown>()
  let agreementsPending: Promise<void> | undefined
  /** When the last load of the agreements failed; a later navigation tries again after agreementsRetryMs. */
  let agreementsFailedAt = 0

  const status = computed(() => (user.value ? 'signedIn' : 'signedOut'))
  const accessMap = computed<AccountAccessMap>(() => account.value?.AccessMap ?? {})
  /**
   * The account has to accept the current agreements before it goes on (424-279): it exists, the deployment asks for
   * agreements, and no acceptance of the account has the current versions of its capacity (424-357): both for a
   * business, the CLA for a private person. Unknown agreements ask nothing.
   */
  const agreementsDue = computed(
    () =>
      accountStatus.value === 'ready' &&
      agreementsStatus.value === 'ready' &&
      !!agreements.value &&
      !hasAccepted(account.value, agreements.value),
  )

  function refreshUser(): void {
    user.value = getAuthService()?.getUser() ?? null
  }

  function setAccount(value: Account): void {
    account.value = value
    accountStatus.value = 'ready'
    accountError.value = undefined
  }

  /** Loads GET v1/access/account once per session; 404 means the user has no account yet (onboarding). */
  async function loadAccount(force = false): Promise<void> {
    if (!force && (accountStatus.value === 'ready' || accountStatus.value === 'missing')) {
      return
    }

    pending ??= (async () => {
      accountStatus.value = 'loading'

      try {
        setAccount(await getAccount())
      } catch (error) {
        account.value = null
        accountError.value = error
        accountStatus.value = isNotFound(error) ? 'missing' : 'error'
      } finally {
        pending = undefined
      }
    })()

    return pending
  }

  /**
   * Loads GET v1/access/agreements once per session (424-279); 404 means the deployment asks for none. A failure is
   * tried again by a later navigation, at most every agreementsRetryMs, so an account that has not accepted is asked once
   * the API answers again; until then the question is not asked. A forced load keeps the agreements it has until the
   * answer comes, and keeps them when it fails (its error in agreementsError), so an open question neither closes and
   * opens again nor closes on a failed reload.
   */
  async function loadAgreements(force = false): Promise<void> {
    const retry = agreementsStatus.value === 'error' && Date.now() - agreementsFailedAt >= agreementsRetryMs
    if (!force && !retry && agreementsStatus.value !== 'unknown' && agreementsStatus.value !== 'loading') {
      return
    }

    agreementsPending ??= (async () => {
      if (agreementsStatus.value === 'unknown') {
        agreementsStatus.value = 'loading'
      }

      try {
        agreements.value = await getAgreements()
        agreementsStatus.value = 'ready'
        agreementsError.value = undefined
      } catch (error) {
        agreementsError.value = isNotFound(error) ? undefined : error
        // A 404 means the deployment asks for none now; any other failure of a reload keeps what was loaded.
        if (!force || agreementsStatus.value !== 'ready' || isNotFound(error)) {
          agreements.value = null
          agreementsStatus.value = isNotFound(error) ? 'none' : 'error'
          agreementsFailedAt = Date.now()
        }
      } finally {
        agreementsPending = undefined
      }
    })()

    return agreementsPending
  }

  let invitationsChecked: Promise<boolean> | undefined

  /** Whether the user has pending invitations (asked once per session, for users without an account). */
  function hasPendingInvitations(): Promise<boolean> {
    invitationsChecked ??= getMyInvitations()
      .then((invitations) => invitations.some((invitation) => invitation.Status === 'Pending'))
      .catch(() => false)
    return invitationsChecked
  }

  async function signIn(returnTo?: string, options: Omit<SignInOptions, 'returnTo'> = {}): Promise<void> {
    await getAuthService()?.signIn({ ...options, returnTo })
  }

  async function signOut(): Promise<void> {
    for (const hook of signOutHooks) {
      await hook()
    }

    account.value = null
    accountStatus.value = 'unknown'
    agreements.value = null
    agreementsStatus.value = 'unknown'
    agreementsError.value = undefined
    user.value = null
    await getAuthService()?.signOut(`${location.origin}/login`)
  }

  return {
    user,
    account,
    accountStatus,
    accountError,
    status,
    accessMap,
    agreements,
    agreementsStatus,
    agreementsError,
    agreementsDue,
    refreshUser,
    setAccount,
    hasPendingInvitations,
    loadAccount,
    loadAgreements,
    signIn,
    signOut,
  }
})
