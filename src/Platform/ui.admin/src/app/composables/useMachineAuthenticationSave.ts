import { ref, watch } from 'vue'
import { useQueryClient } from '@tanstack/vue-query'
import {
  getKeyValuePolicy,
  getMachineAuthentication,
  hasErrorCode,
  setKeyValuePolicy,
  setMachineAuthentication,
  type MachineAuthenticationPolicy,
  type MachineCredentialKind,
} from '@42for.net/2splatform.sdk'
import SecretDeliveryDialog from '@/components/secrets/SecretDeliveryDialog.vue'
import { invalidateMachineAuthentication } from '@/queries/invalidation'
import { useContextStore } from '@/stores/context'
import { describeError, errorMessage, isUnanswered, writeFailureTitle } from '@/utils/errors'
import { returnFocus } from '@/utils/focus'
import { credentialKinds } from '@/utils/machines'
import { isFeatureRefusal } from '@/utils/organization-features'
import {
  boxesWithoutKind,
  deliveryInWords,
  deliveryKindsOf,
  deliverySentence,
  deliveryUpdate,
  lostDelivery,
  sameDelivery,
  secretDeliveryKinds,
  secretDeliveryLabels,
  secretDeliveryTitle,
  startSentence,
  type LostDelivery,
  type SecretDeliveryKind,
} from '@/utils/secret-delivery'

/** What the page says after a save that did not do everything that was asked. */
export interface MachineAuthenticationNotice {
  title: string
  description: string
}

/**
 * Saves the credential kinds of the project's machines, and what follows for its secrets (424-480). When the last kind
 * of the machines that get them goes, the secrets stay closed until someone opens them, so the save asks first
 * (SecretDeliveryDialog). The kinds are saved before the setting: when the second save fails, the secrets are closed,
 * never open by accident, and `notice` says what is left to do.
 */
export function useMachineAuthenticationSave() {
  const context = useContextStore()
  const queryClient = useQueryClient()
  const toast = useToast()
  const dialog = useOverlay().create(SecretDeliveryDialog)
  const saving = ref(false)
  const notice = ref<MachineAuthenticationNotice>()
  let running = false

  watch(
    () => context.projectKey,
    () => (notice.value = undefined),
  )

  /** Unticks the lost boxes, on the policy as it is now; the notice says why it could not. */
  async function untick(
    org: string,
    project: string,
    ticked: SecretDeliveryKind[],
    { lost, left }: LostDelivery,
  ): Promise<MachineAuthenticationNotice | undefined> {
    const names = lost.map((kind) => `"${secretDeliveryLabels[kind]}"`).join(' and ')
    const closed = left.length > 0 ? 'Nothing opened to other machines.' : 'No machine gets secrets now.'
    const next = `${closed} To change it, untick ${names} in the Secrets section and save.`
    const title = 'The credential kinds were saved, but not which machines get secrets'
    let sent = false
    try {
      const current = await getKeyValuePolicy(org, project)
      const kinds = deliveryKindsOf(current)
      if (sameDelivery(kinds, left)) {
        return undefined
      }
      if (!sameDelivery(kinds, ticked)) {
        return {
          title: 'Someone else changed which machines get secrets',
          description: `The credential kinds were saved, and the setting stays as it is now: secrets for ${deliveryInWords(kinds)}. Check "${secretDeliveryTitle}" in the Secrets section.`,
        }
      }
      sent = true
      const saved = await setKeyValuePolicy(org, project, { ...deliveryUpdate(left), ExpectedVersion: current.Version })
      return sameDelivery(deliveryKindsOf(saved), left)
        ? undefined
        : { title, description: `The API kept the setting as it was. ${next}` }
    } catch (error) {
      // Someone saved the policy between the read and the change, so nothing is known about the setting as it is now.
      if (hasErrorCode(error, 'PolicyVersionMismatch')) {
        return {
          title,
          description: `Someone else changed the secrets policy at the same time, so it stays as they saved it. Check "${secretDeliveryTitle}" in the Secrets section.`,
        }
      }
      // Without an answer to the change, or after a failure of the API, the setting may be changed or not, so the text
      // claims neither.
      const maybeSaved = sent && (isUnanswered(error) || (describeError(error).status ?? 0) >= 500)
      return maybeSaved
        ? {
            title: 'The credential kinds were saved; which machines get secrets may have changed or not',
            description: `${errorMessage(error)} Check "${secretDeliveryTitle}" in the Secrets section.`,
          }
        : { title, description: `${errorMessage(error)} ${next}` }
    }
  }

  /**
   * The turned-off kinds that the deployment offers again since the page read them: the project keeps them, so their
   * machines work after the save. When the policy can't be read, they count as still turned off.
   */
  async function offeredAgain(projectKey: string, turnedOff: readonly MachineCredentialKind[]) {
    if (turnedOff.length === 0) {
      return []
    }
    const enabled = await getMachineAuthentication(projectKey).then(
      (policy) => policy.EnabledCredentialKinds,
      () => undefined,
    )
    return turnedOff.filter((kind) => enabled?.includes(kind))
  }

  async function run(
    org: string,
    project: string,
    policy: MachineAuthenticationPolicy,
    before: readonly MachineCredentialKind[],
    turnedOff: readonly MachineCredentialKind[],
    opener: Element | null,
  ): Promise<boolean> {
    const asked = policy.EnabledCredentialKinds ?? []
    /** The kinds whose machines work after the save. */
    let after = asked
    let ticked: SecretDeliveryKind[] = []
    let change: LostDelivery | undefined
    let answer: 'untick' | 'keep' = 'keep'
    let result: MachineAuthenticationNotice | undefined
    const tell = (value: MachineAuthenticationNotice | undefined) => {
      if (context.projectKey === `${org}.${project}`) {
        notice.value = value
      }
    }

    // The policy is read whenever a box is left without a kind, and freshly: someone else may have enabled the kind that
    // this save turns off, and ticked its box, since the page read both.
    if (boxesWithoutKind(secretDeliveryKinds, after).length > 0) {
      try {
        const again = await offeredAgain(`${org}.${project}`, turnedOff)
        after = credentialKinds.filter((kind) => asked.includes(kind) || again.includes(kind))
        const current = await getKeyValuePolicy(org, project)
        ticked = deliveryKindsOf(current)
        change = lostDelivery(ticked, before, after, current)
      } catch {
        // Nearly every save reads the policy, so only one that turns off the last kind the page knew of a box warns.
        if (lostDelivery(secretDeliveryKinds, before, after)) {
          result = {
            title: 'Check which machines get secrets',
            description: `The credential kinds were saved. The secrets policy could not be read, so it was left as it is; machines may have stopped getting secrets. Check "${secretDeliveryTitle}" in the Secrets section.`,
          }
        }
      }
    }
    if (change) {
      // the dialog gives the focus back to the button
      saving.value = false
      await returnFocus(opener)
      const picked = await dialog.open({ ticked, change, enabled: [...after] }).result
      if (picked !== 'untick' && picked !== 'keep') {
        return true
      }
      answer = picked
    }

    saving.value = true
    try {
      await setMachineAuthentication(`${org}.${project}`, {
        ...policy,
        ...(turnedOff.length ? { TurnedOffCredentialKinds: [...turnedOff] } : {}),
      })
    } catch (error) {
      const unanswered = isUnanswered(error)
      toast.add({
        title: writeFailureTitle(
          error,
          unanswered ? 'The API gave no answer; the policy may have been saved' : 'The policy was not saved',
        ),
        description: errorMessage(error),
        color: 'error',
      })
      if (isFeatureRefusal(error)) {
        // The deployment or the plan changed since the page read them: the kinds show what can be enabled now.
        await invalidateMachineAuthentication(queryClient, org, project)
      }
      if (unanswered) {
        // The page shows the kinds that are stored now, and says that the answer about the secrets was not used.
        if (change) {
          tell({
            title: 'Check which machines get secrets',
            description: `The credential kinds may be saved or not, and the setting "${secretDeliveryTitle}" was not changed. Check the enabled kinds here, and the setting in the Secrets section.`,
          })
        }
        await invalidateMachineAuthentication(queryClient, org, project)
      }
      return !unanswered
    }
    if (change && answer === 'untick') {
      result = await untick(org, project, ticked, change)
    }
    await invalidateMachineAuthentication(queryClient, org, project)
    tell(result)
    const kinds = change && answer === 'untick' ? change.left : ticked
    toast.add({
      title: 'Machine policy saved',
      description: change && !result ? startSentence(deliverySentence(kinds, after)) : undefined,
      color: 'success',
      icon: 'i-lucide-check',
    })
    return true
  }

  /**
   * `before` are the enabled kinds as the page knows them until this save. `turnedOff` are the kinds of the project that
   * the deployment turned off (424-458): they are sent back, so the project keeps the ones it still has, also when one is
   * offered again meanwhile, and until then no machine uses them. False when the API gave no answer: the kinds may be saved or not, so the form has
   * to show the stored ones, which were read again.
   */
  async function save(
    policy: MachineAuthenticationPolicy,
    before: readonly MachineCredentialKind[],
    turnedOff: readonly MachineCredentialKind[] = [],
  ): Promise<boolean> {
    const { org, project } = context
    if (!org || !project || running) {
      return true
    }
    running = true
    saving.value = true
    notice.value = undefined
    try {
      return await run(org, project, policy, before, turnedOff, document.activeElement)
    } finally {
      running = false
      saving.value = false
    }
  }

  return { save, saving, notice }
}
