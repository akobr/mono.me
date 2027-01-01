import { computed, toValue, type MaybeRefOrGetter } from 'vue'
import type { FeatureState, KeyValueProtection, MachineCredentialKind } from '@42for.net/2splatform.sdk'
import { useGetOrganizationFeatures } from '@42for.net/2splatform.sdk/vue-query'
import { showsNotOffered } from '@/boot/state'
import { organizationTypeOf } from '@/utils/organization-features'

/**
 * The type, the plan and the features of an organization (424-458), asked with the key of the organization or of one of
 * its projects (`acme`, `acme.billing`): any role on that key may read them, and the answer is about the organization.
 *
 * They only explain what the API decides. So while they load, after a failure (no error toast) and without them in an
 * older deployment (404), every state is undefined and nothing is restricted; the API still refuses what it doesn't
 * allow. An answer from before a failed refresh doesn't count either.
 *
 * A deployment can have what it doesn't offer left out instead of shown with the reason (424-607). Then a page waits for
 * the features (`isAwaited`), so that nothing appears and goes again, and leaves out what `isHidden` names, unless the
 * project uses it. Without an answer nothing is left out.
 */
export function useOrganizationFeatures(key: MaybeRefOrGetter<string | undefined>) {
  const query = useGetOrganizationFeatures(() => toValue(key) ?? '', {
    query: { enabled: () => !!toValue(key), meta: { silent: true } },
  })

  const features = computed(() => (query.isSuccess.value ? query.data.value : undefined))
  const stateIn = (states: FeatureState[] | undefined, name: string | null | undefined) =>
    name ? states?.find((state) => state.Name === name) : undefined

  const hidesNotOffered = computed(() => !showsNotOffered() && features.value !== undefined)

  return {
    /** The answer of the API; undefined while it is not known. */
    features,
    /** The type of the organization; undefined while it is not known. */
    type: computed(() => organizationTypeOf(features.value?.Type)),
    /** The plan; its State is None when no plan decides about the organization. */
    plan: computed(() => features.value?.Plan),
    /** The state of a machine credential kind (`Federated`), for the texts of utils/organization-features.ts. */
    kindState: (kind: MachineCredentialKind | null | undefined) =>
      stateIn(features.value?.MachineCredentialKinds, kind),
    /** The state of a protection level of secrets (`Byok`); Public is no secret, so it has none. */
    levelState: (level: KeyValueProtection | null | undefined) => stateIn(features.value?.SecretProtections, level),
    /** Whether what the deployment doesn't offer is left out; false while the features are not known. */
    hidesNotOffered,
    /** Whether this feature, kind or level is left out, as long as nothing uses it; never one that is not in the plan. */
    isHidden: (state: FeatureState | undefined) => hidesNotOffered.value && state?.State === 'NotOffered',
    /**
     * Whether the page must wait for the features before it shows what may be left out. Only for the first answer that the
     * page itself gets, also a failed one: whatever it shows after a failure asks again, and a page that waited for that
     * would take it away. A failure from before the page doesn't count, because the page asks again when it opens.
     */
    isAwaited: computed(
      () => !showsNotOffered() && !!toValue(key) && query.isPending.value && !query.isFetchedAfterMount.value,
    ),
  }
}
