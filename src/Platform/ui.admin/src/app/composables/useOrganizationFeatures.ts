import { computed, toValue, type MaybeRefOrGetter } from 'vue'
import type { FeatureState, KeyValueProtection, MachineCredentialKind } from '@42for.net/2splatform.sdk'
import { useGetOrganizationFeatures } from '@42for.net/2splatform.sdk/vue-query'
import { organizationTypeOf } from '@/utils/organization-features'

/**
 * The type, the plan and the features of an organization (424-458), asked with the key of the organization or of one of
 * its projects (`acme`, `acme.billing`): any role on that key may read them, and the answer is about the organization.
 *
 * They only explain what the API decides. So while they load, after a failure (no error toast) and without them in an
 * older deployment (404), every state is undefined and nothing is restricted; the API still refuses what it doesn't
 * allow. An answer from before a failed refresh doesn't count either.
 */
export function useOrganizationFeatures(key: MaybeRefOrGetter<string | undefined>) {
  const query = useGetOrganizationFeatures(() => toValue(key) ?? '', {
    query: { enabled: () => !!toValue(key), meta: { silent: true } },
  })

  const features = computed(() => (query.isSuccess.value ? query.data.value : undefined))
  const stateIn = (states: FeatureState[] | undefined, name: string | null | undefined) =>
    name ? states?.find((state) => state.Name === name) : undefined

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
  }
}
