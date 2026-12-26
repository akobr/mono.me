import { ref, watch } from 'vue'
import { useQueryClient } from '@tanstack/vue-query'
import {
  getKeyValuePolicy,
  setKeyValuePolicy,
  setMachineAuthentication,
  type MachineAuthenticationPolicy,
  type MachineCredentialKind,
} from '@42for.net/2splatform.sdk'
import SecretDeliveryDialog from '@/components/secrets/SecretDeliveryDialog.vue'
import { invalidateMachineAuthentication } from '@/queries/invalidation'
import { useContextStore } from '@/stores/context'
import { describeError, errorMessage, writeFailureTitle } from '@/utils/errors'
import {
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
      const saved = await setKeyValuePolicy(org, project, { ...deliveryUpdate(left), ExpectedVersion: current.Version })
      return sameDelivery(deliveryKindsOf(saved), left)
        ? undefined
        : { title, description: `The API kept the setting as it was. ${next}` }
    } catch (error) {
      // Without an answer the setting may be changed or not, so the text claims neither.
      const rest = describeError(error).timedOut ? `Check "${secretDeliveryTitle}" in the Secrets section.` : next
      return { title: writeFailureTitle(error, title), description: `${errorMessage(error)} ${rest}` }
    }
  }

  async function run(
    org: string,
    project: string,
    policy: MachineAuthenticationPolicy,
    before: readonly MachineCredentialKind[],
  ) {
    const after = policy.EnabledCredentialKinds ?? []
    let ticked: SecretDeliveryKind[] = []
    let change: LostDelivery | undefined
    let answer: 'untick' | 'keep' = 'keep'
    let result: MachineAuthenticationNotice | undefined

    // The policy is read only when this change could take the last kind of a box, and freshly: what the page holds may
    // be older than the answer to give.
    if (lostDelivery(secretDeliveryKinds, before, after)) {
      try {
        ticked = deliveryKindsOf(await getKeyValuePolicy(org, project))
        change = lostDelivery(ticked, before, after)
      } catch {
        result = {
          title: 'Check which machines get secrets',
          description: `The credential kinds were saved. The secrets policy could not be read, so it was left as it is; machines may have stopped getting secrets. Check "${secretDeliveryTitle}" in the Secrets section.`,
        }
      }
    }
    if (change) {
      const picked = await dialog.open({ ticked, change, enabled: [...after] }).result
      if (picked !== 'untick' && picked !== 'keep') {
        return
      }
      answer = picked
    }

    saving.value = true
    try {
      await setMachineAuthentication(`${org}.${project}`, policy)
    } catch (error) {
      toast.add({ title: 'The policy was not saved', description: errorMessage(error), color: 'error' })
      return
    }
    if (change && answer === 'untick') {
      result = await untick(org, project, ticked, change)
    }
    await invalidateMachineAuthentication(queryClient, org, project)
    if (context.projectKey === `${org}.${project}`) {
      notice.value = result
    }
    const kinds = change && answer === 'untick' ? change.left : ticked
    toast.add({
      title: 'Machine policy saved',
      description: change && !result ? startSentence(deliverySentence(kinds, after)) : undefined,
      color: 'success',
      icon: 'i-lucide-check',
    })
  }

  /** `before` are the kinds that are enabled until this save. */
  async function save(policy: MachineAuthenticationPolicy, before: readonly MachineCredentialKind[]) {
    const { org, project } = context
    if (!org || !project || running) {
      return
    }
    running = true
    notice.value = undefined
    try {
      await run(org, project, policy, before)
    } finally {
      running = false
      saving.value = false
    }
  }

  return { save, saving, notice }
}
