import { ref, shallowRef } from 'vue'
import { useRouter } from 'vue-router'
import {
  createAccount,
  getAccount,
  isAgreementVersionsOutdated,
  isNotFound,
  isSignUpIncomplete,
  joinExhibition,
  type Account,
  type Exhibition,
} from '@42for.net/2splatform.sdk'
import type { OrganizationForm } from '@/forms/names.schema'
import { useSessionStore } from '@/stores/session'
import { signUpRequestOf } from '@/utils/agreements'
import { projectPath } from '@/utils/memberships'
import { isSignUpComplete, onboardingTexts as texts, type SignUpAnswer } from '@/utils/onboarding'

/** `working`: a request of the end is in flight. `joinFailed`: the account exists, the join did not work. */
export type OnboardingEndState = 'idle' | 'working' | 'joinFailed'

/**
 * The end of the onboarding wizard (424-267, spec 3.6): an own organization, an own organization with the exhibition,
 * or the exhibition only. The account that the API answers stays here until the wizard leaves: an account in the
 * session makes the auth guard send every further navigation of /onboarding to "/". Both ways to end accept the
 * agreements the page shows (424-279): they send their versions, and wait until the session has loaded them. When the
 * deployment asks for agreements, they also send how the person signs up and that they are at least 18 (424-357), and
 * send nothing until both are answered; a private person sends no DPA version.
 */
export function useOnboardingEnd(exhibition: () => Exhibition | undefined, signUp: () => SignUpAnswer) {
  const router = useRouter()
  const session = useSessionStore()
  const toast = useToast()

  const state = ref<OnboardingEndState>('idle')
  /** Why the join failed once the account existed; the page shows it in place of the steps. */
  const joinError = shallowRef<unknown>()
  /** Why "Continue with the exhibition only" failed without leaving an account. */
  const exhibitionOnlyError = shallowRef<unknown>()
  /** In joinFailed: Try again is in flight, or the wizard is leaving. */
  const retrying = ref(false)
  /**
   * A join of the exhibition only failed, and so did the read of the account after it (not with a 404): the account
   * may exist, and createAccount would refuse it. Until the button settles it, the form creates nothing.
   */
  const accountUnknown = ref(false)
  /** The API refused the versions of the agreements the page showed: they changed since it loaded them (424-279). */
  const agreementsChanged = ref(false)
  /** The API refused the sign-up without how the person signs up or their age (SignUpIncomplete, 424-357). */
  const signUpError = shallowRef<unknown>()

  let account: Account | undefined
  /** The project the user created, when they did. */
  let ownPath: string | undefined

  /** The agreements are known: loaded, or the deployment asks for none, and no reload of them failed since. */
  const agreementsKnown = () =>
    (session.agreementsStatus === 'ready' || session.agreementsStatus === 'none') &&
    session.agreementsError === undefined
  /** The answers are given, or the deployment asks for no agreements, so neither is asked. */
  const answered = () => !session.agreements || isSignUpComplete(signUp())
  /**
   * The acceptance of the agreements the page shows, for the answer: the versions of its capacity, the capacity and the
   * age; none for a deployment that asks for none.
   */
  const acceptance = () => {
    const { signedUpAs } = signUp()
    return signedUpAs ? signUpRequestOf(session.agreements, signedUpAs) : undefined
  }

  /**
   * The versions the page showed are no longer the current ones, so no account was created: the page shows the new
   * ones, the form keeps its values, and the user tries again. Never thrown: the form shows every 409 as an existing
   * organization.
   */
  async function agreementsOutdated(): Promise<void> {
    await session.loadAgreements(true)
    // A reload that failed keeps the old versions: the page shows the failure with Retry instead, and holds both ends.
    agreementsChanged.value = session.agreementsError === undefined
    state.value = 'idle'
  }

  /**
   * The API wanted the answers, and no account was created: its message shows in the step, and the form keeps its
   * values. A page that asked nothing (it knew of no agreements) loads them, so the question shows.
   */
  async function signUpIncomplete(error: unknown): Promise<void> {
    if (!session.agreements) {
      await session.loadAgreements(true)
    }
    signUpError.value = error
    state.value = 'idle'
  }

  /** The start of a way to end: the messages of the last try go. */
  function begin(): void {
    state.value = 'working'
    exhibitionOnlyError.value = undefined
    agreementsChanged.value = false
    signUpError.value = undefined
  }

  /** The session gets the account immediately before the navigation that leaves the wizard, and only here. */
  async function leave(path: string, joined?: Exhibition): Promise<void> {
    if (joined) {
      // With an own project the wizard ends there, so the toast is the way to the exhibition.
      const open = ownPath
        ? [
            {
              label: texts.end.open,
              to: projectPath(joined.Organization, joined.Project),
              color: 'neutral' as const,
              variant: 'outline' as const,
            },
          ]
        : undefined
      toast.add({
        title: texts.end.joined,
        color: 'success',
        icon: 'i-lucide-party-popper',
        ...(open ? { duration: 10_000, actions: open } : {}),
      })
    }

    session.setAccount(account!)
    try {
      await router.replace(path)
    } catch {
      // The navigation itself failed (a page that did not load, for one). The account exists and is in the session, so
      // the wizard cannot go on; a full load of the target ends it as well.
      window.location.replace(router.resolve(path).href)
    }
  }

  /** The join of a user who has an account by now. Its failure is never thrown: it belongs to the page, not the form. */
  async function join(target: Exhibition): Promise<void> {
    try {
      // The account exists by now, so the API records nothing for the acceptance.
      account = await joinExhibition(acceptance())
    } catch (error) {
      if (isNotFound(error)) {
        // The deployment stopped offering the exhibition since the wizard loaded it: Try again could never work, so the
        // wizard ends without it, where it would have ended.
        toast.add({ title: texts.end.notOffered, color: 'warning', icon: 'i-lucide-circle-alert' })
        await leave(ownPath ?? '/orgs')
        return
      }
      joinError.value = error
      state.value = 'joinFailed'
      retrying.value = false
      return
    }

    await leave(ownPath ?? projectPath(target.Organization, target.Project), target)
  }

  /**
   * The submit of the organization form. createAccount comes first: the join would create a bare account, and
   * createAccount refuses an existing one. Its failure is thrown for the form to show, but for agreements that changed
   * and for a sign-up that the API found incomplete.
   */
  async function createOrganization(values: OrganizationForm, withExhibition: boolean): Promise<void> {
    if (state.value !== 'idle' || accountUnknown.value || !agreementsKnown() || !answered()) {
      return
    }

    const target = withExhibition ? exhibition() : undefined
    begin()

    try {
      account = await createAccount({
        Organization: values.organization,
        Project: values.project,
        ProjectDescription: values.description?.trim() || undefined,
        ...acceptance(),
      })
    } catch (error) {
      if (isAgreementVersionsOutdated(error)) {
        await agreementsOutdated()
        return
      }
      if (isSignUpIncomplete(error)) {
        await signUpIncomplete(error)
        return
      }
      state.value = 'idle'
      throw error
    }

    ownPath = projectPath(values.organization, values.project)
    await (target ? join(target) : leave(ownPath))
  }

  /** "Continue with the exhibition only": the join creates the account. */
  async function joinOnly(): Promise<void> {
    const target = exhibition()
    if (state.value !== 'idle' || !target || !agreementsKnown() || !answered()) {
      return
    }

    begin()

    try {
      account = await joinExhibition(acceptance())
    } catch (error) {
      // Refused before the account was created: there is no account to look for.
      if (isAgreementVersionsOutdated(error)) {
        await agreementsOutdated()
        return
      }
      if (isSignUpIncomplete(error)) {
        await signUpIncomplete(error)
        return
      }
      // The API creates the account before it joins. With an account the form could create nothing any more
      // (createAccount refuses it), so the wizard goes on from joinFailed; without one the button tries again. Only a
      // 404 says there is none: after any other failure of the read the account is unknown, and the form waits.
      let unknown = false
      account = await getAccount().catch((reason: unknown) => {
        unknown = !isNotFound(reason)
        return undefined
      })
      accountUnknown.value = unknown
      if (account) {
        joinError.value = error
        state.value = 'joinFailed'
      } else {
        exhibitionOnlyError.value = error
        state.value = 'idle'
      }
      return
    }

    accountUnknown.value = false

    await leave(projectPath(target.Organization, target.Project), target)
  }

  /** "Try again" of joinFailed. */
  async function retryJoin(): Promise<void> {
    const target = exhibition()
    if (state.value !== 'joinFailed' || retrying.value || !target) {
      return
    }

    retrying.value = true
    await join(target)
  }

  /** "Continue without the exhibition" of joinFailed: to the new project, or to /orgs after a join only. */
  async function continueWithout(): Promise<void> {
    if (state.value !== 'joinFailed' || retrying.value) {
      return
    }

    retrying.value = true
    await leave(ownPath ?? '/orgs')
  }

  return {
    state,
    joinError,
    exhibitionOnlyError,
    retrying,
    accountUnknown,
    agreementsChanged,
    signUpError,
    createOrganization,
    joinOnly,
    retryJoin,
    continueWithout,
  }
}
