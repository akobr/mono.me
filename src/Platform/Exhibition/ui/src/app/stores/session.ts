import { computed, ref, shallowRef } from 'vue'
import { defineStore } from 'pinia'
import {
  getAccount,
  getExhibition,
  isNotFound,
  joinExhibition,
  roleRank,
  type Account,
} from '@42for.net/2splatform.sdk'
import { getAppConfig } from '@/boot/app-config'
import type { AuthHooks, AuthService, AuthUser } from '@/boot/auth'
import { adminLink, defaultStageView, exhibitionView } from '@/utils/admin-links'
import { errorMessage } from '@/utils/errors'

/**
 * The sign-in of the visitor. `loading` while the sign-in boots in the background of the mounted app; `unavailable`
 * when the 2S API or AuthKit failed (Retry); then `signedOut` or `signedIn`. The applications and the catalog work
 * in every state.
 */
export type SessionStatus = 'loading' | 'unavailable' | 'signedOut' | 'signedIn'

/** GET v1/access/account of a signed-in person: `missing` is its 404, the person has no account yet. */
export type AccountState = 'unknown' | 'loading' | 'ready' | 'missing' | 'error'

/** GET v1/access/exhibition of a signed-in person: `closed` is its 404, the deployment offers none for now. */
export type ExhibitionState = 'unknown' | 'loading' | 'offered' | 'closed' | 'error'

/**
 * What a signed-in person is to the exhibition: `missing` without an account, `member` with a role on its project in
 * the account's AccessMap, `notMember` otherwise. `unknown` while signed out, loading, or after a failure.
 */
export type Membership = 'unknown' | 'missing' | 'notMember' | 'member'

/** The exhibition as the API offers it. */
export interface ExhibitionInfo {
  organization: string
  project: string
  description?: string
}

/** What the session tells the visitor outside the wizard: it ended without their doing. */
export type SessionNotice = 'sessionEnded'

/** Makes the auth service of the session: AuthKit, or the mock's. It may fail; the session is then unavailable. */
export type AuthFactory = (hooks: AuthHooks) => Promise<AuthService>

type SignOutHook = () => void | Promise<void>

const signOutHooks = new Set<SignOutHook>()

/**
 * Registers cleanup that must run when the person signs out or the session ends (what a page keeps of a signed-in
 * person); returns the unregister function.
 */
export function onSignOut(hook: SignOutHook): () => void {
  signOutHooks.add(hook)
  return () => signOutHooks.delete(hook)
}

/** As the admin UI: the exhibition is optional, and a slow answer must not hold the wizard up. */
const exhibitionTimeoutMs = 10_000

export const useSessionStore = defineStore('session', () => {
  const status = ref<SessionStatus>('loading')
  /** Why the sign-in is unavailable, for the account step. */
  const unavailableReason = ref<string>()
  const user = shallowRef<AuthUser | null>(null)
  const account = shallowRef<Account | null>(null)
  const accountState = ref<AccountState>('unknown')
  const accountError = shallowRef<unknown>()
  const exhibition = shallowRef<ExhibitionInfo | null>(null)
  const exhibitionState = ref<ExhibitionState>('unknown')
  const exhibitionError = shallowRef<unknown>()
  const notice = ref<SessionNotice>()
  const stageView = ref(defaultStageView)

  let auth: AuthService | undefined
  let factory: AuthFactory | undefined
  let booting: Promise<void> | undefined
  // Moves whenever the person behind the session changes; an answer that was asked for before is dropped.
  let generation = 0

  const isSignedIn = computed(() => status.value === 'signedIn')

  const membership = computed<Membership>(() => {
    if (!isSignedIn.value) {
      return 'unknown'
    }
    if (accountState.value === 'missing') {
      return 'missing'
    }
    if (accountState.value !== 'ready' || (exhibitionState.value !== 'offered' && exhibitionState.value !== 'closed')) {
      return 'unknown'
    }

    const key = exhibition.value ? `${exhibition.value.organization}.${exhibition.value.project}` : undefined
    return key && roleRank(account.value?.AccessMap?.[key]) > 0 ? 'member' : 'notMember'
  })

  const isMember = computed(() => membership.value === 'member')

  /**
   * Whether the person may start a run: signed in, and a member while the exhibition is offered. The Director checks
   * the sign-in only; the membership is the exhibition's own rule, so a closed exhibition asks for none.
   */
  const canStart = computed(() => isSignedIn.value && (isMember.value || exhibitionState.value === 'closed'))

  /** The exhibition and its stage in the admin UI; undefined until the API named the project. */
  const adminLinks = computed(() => {
    const target = exhibition.value
    if (!target) {
      return undefined
    }

    const { adminUrl } = getAppConfig()
    return {
      exhibition: adminLink(adminUrl, { ...target, view: exhibitionView }),
      stage: adminLink(adminUrl, { ...target, view: stageView.value }),
    }
  })

  /** Where the header's link leads: the stage for a member, the admin UI itself for everyone else. */
  const adminHome = computed(() =>
    isMember.value && adminLinks.value ? adminLinks.value.stage : getAppConfig().adminUrl,
  )

  /**
   * A page of the stage in the admin UI (`{adminUrl}/{organization}/{project}/{view}/{path}`), or of another view;
   * undefined until the API named the project.
   */
  function adminLinkTo(path?: string, view: string = stageView.value): string | undefined {
    return exhibition.value ? adminLink(getAppConfig().adminUrl, { ...exhibition.value, view }, path) : undefined
  }

  /** The view of the stage, once the Director named it; `stage` until then. */
  function setStageView(view: string): void {
    stageView.value = view
  }

  function forget(): void {
    generation++
    user.value = null
    account.value = null
    accountState.value = 'unknown'
    accountError.value = undefined
    exhibition.value = null
    exhibitionState.value = 'unknown'
    exhibitionError.value = undefined
  }

  /** True when the person changed, or left, since `asked`. */
  const stale = (asked: number) => asked !== generation || status.value !== 'signedIn'

  function setAccount(value: Account): void {
    account.value = value
    accountState.value = 'ready'
    accountError.value = undefined
  }

  /** GET v1/access/account. Only for a signed-in person: the call answers 401 to everyone else. */
  async function loadAccount(): Promise<void> {
    if (!isSignedIn.value) {
      return
    }

    const asked = generation
    accountState.value = 'loading'

    try {
      const value = await getAccount()
      if (!stale(asked)) {
        setAccount(value)
      }
    } catch (error) {
      if (stale(asked)) {
        return
      }
      account.value = null
      accountError.value = isNotFound(error) ? undefined : error
      accountState.value = isNotFound(error) ? 'missing' : 'error'
    }
  }

  /** GET v1/access/exhibition. Only for a signed-in person: the call answers 401 to everyone else. */
  async function loadExhibition(): Promise<void> {
    if (!isSignedIn.value) {
      return
    }

    const asked = generation
    exhibitionState.value = 'loading'

    try {
      const value = await getExhibition({ timeoutMs: exhibitionTimeoutMs })
      if (stale(asked)) {
        return
      }
      exhibition.value = { organization: value.Organization, project: value.Project, description: value.Description }
      exhibitionError.value = undefined
      exhibitionState.value = 'offered'
    } catch (error) {
      if (stale(asked)) {
        return
      }
      exhibition.value = null
      exhibitionError.value = isNotFound(error) ? undefined : error
      exhibitionState.value = isNotFound(error) ? 'closed' : 'error'
    }
  }

  /** The account and the exhibition of the signed-in person, read together. */
  async function loadMembership(): Promise<void> {
    await Promise.all([loadAccount(), loadExhibition()])
  }

  async function start(): Promise<void> {
    const asked = ++generation
    status.value = 'loading'
    unavailableReason.value = undefined

    try {
      const service = await factory!({ onSessionLost: expire })
      if (asked !== generation) {
        return
      }
      auth = service
      user.value = service.getUser()
      status.value = user.value ? 'signedIn' : 'signedOut'
    } catch (error) {
      if (asked !== generation) {
        return
      }
      auth = undefined
      user.value = null
      unavailableReason.value = errorMessage(error)
      status.value = 'unavailable'
      return
    }

    await loadMembership()
  }

  /**
   * Boots the sign-in with the given factory, in the background of the mounted app: the discovery of the 2S API, then
   * the AuthKit client. Without a factory it boots again with the last one (Retry).
   */
  function boot(create?: AuthFactory): Promise<void> {
    factory = create ?? factory
    if (!factory) {
      return Promise.reject(new Error('The session has no auth factory to boot with.'))
    }

    booting ??= start().finally(() => {
      booting = undefined
    })
    return booting
  }

  /** Retry of an unavailable sign-in. */
  const retry = () => boot()

  /**
   * POST v1/access/exhibition/join: makes the person a Reader of the exhibition and creates the account when it is
   * missing. The API answers the account, which the session takes. `closed` is its 404; any other failure is thrown
   * for the page to show.
   */
  async function join(): Promise<'joined' | 'closed'> {
    if (!isSignedIn.value) {
      throw new Error('Joining the exhibition needs a sign-in.')
    }

    const asked = generation

    try {
      const value = await joinExhibition()
      if (!stale(asked)) {
        setAccount(value)
      }
      return 'joined'
    } catch (error) {
      if (!isNotFound(error)) {
        throw error
      }
      if (!stale(asked)) {
        exhibition.value = null
        exhibitionError.value = undefined
        exhibitionState.value = 'closed'
      }
      return 'closed'
    }
  }

  async function runSignOutHooks(): Promise<void> {
    for (const hook of signOutHooks) {
      await hook()
    }
  }

  /** The sign-in of AuthKit, then back to `returnTo` (a same-origin path). Only the buttons of the wizard call it. */
  async function signIn(returnTo?: string): Promise<void> {
    await auth?.signIn({ returnTo })
  }

  /** The sign-up of AuthKit: a new account. */
  async function signUp(returnTo?: string): Promise<void> {
    await auth?.signUp({ returnTo })
  }

  /** Signs out and returns to the wizard. */
  async function signOut(): Promise<void> {
    await runSignOutHooks()
    forget()
    notice.value = undefined
    status.value = 'signedOut'
    await auth?.signOut(`${location.origin}/`)
  }

  /**
   * The session ended behind the person's back: a 401 of the 2S API or of the Director that survived a refresh, or a
   * refresh that failed. The person is signed out here, with a notice, and nothing redirects: an application that
   * needs no account stays as it is.
   *
   * After a 401 the AuthKit client still holds the session, and a reload would sign the same person in again without
   * a prompt, while the page says "You are signed out" and offers no Sign out. So the session is ended there too,
   * in the background: the notice does not wait for it, and a failure of it changes nothing here.
   */
  function expire(): void {
    if (!isSignedIn.value) {
      return
    }

    forget()
    status.value = 'signedOut'
    notice.value = 'sessionEnded'
    void runSignOutHooks()
    void auth?.endSession().catch(() => undefined)
  }

  function dismissNotice(): void {
    notice.value = undefined
  }

  /** The access token of the signed-in person, for the 2S API and the Director's two POST routes; undefined otherwise. */
  async function getAccessToken(options?: { forceRefresh?: boolean }): Promise<string | undefined> {
    return isSignedIn.value ? await auth?.getAccessToken(options) : undefined
  }

  /** The returnTo of the completed sign-in, read once by the /callback page. */
  const consumeReturnTo = () => auth?.consumeReturnTo()

  return {
    status,
    unavailableReason,
    user,
    account,
    accountState,
    accountError,
    exhibition,
    exhibitionState,
    exhibitionError,
    notice,
    stageView,
    isSignedIn,
    membership,
    isMember,
    canStart,
    adminLinks,
    adminHome,
    adminLinkTo,
    setStageView,
    boot,
    retry,
    loadAccount,
    loadExhibition,
    loadMembership,
    join,
    signIn,
    signUp,
    signOut,
    expire,
    dismissNotice,
    getAccessToken,
    consumeReturnTo,
  }
})
