import type { KeyValueProtection } from '@42for.net/2splatform.sdk'
import { useOrganizationFeatures } from '@/composables/useOrganizationFeatures'
import { useContextStore } from '@/stores/context'
import { levelMeta } from '@/utils/key-values'
import { featureReason, isRestricted } from '@/utils/organization-features'

/** What a select or a menu adds to the item of a level that no new secret can have. */
export interface LevelRestriction {
  disabled?: true
  /** Why no new secret can have it. */
  description?: string
  ui?: { itemDescription: string }
}

/**
 * The protection levels that a value of the project can have now (424-458): not one that the deployment doesn't offer,
 * and one outside the plan only where a secret has it already. Public has no state, so it is always usable, and while
 * nothing is known about the features, so is every level.
 */
export function useUsableLevels() {
  const context = useContextStore()
  const { levelState } = useOrganizationFeatures(() => context.projectKey)

  /** Whether a new secret can have the level. */
  const isUsable = (level: KeyValueProtection) => !isRestricted(levelState(level))
  /** Whether the values of the level can be read and written at all. */
  const isOffered = (level: KeyValueProtection | undefined) => levelState(level)?.State !== 'NotOffered'

  /** `current` is the level that the secret has already: it keeps it, also without the plan. */
  const canHave = (level: KeyValueProtection, current?: KeyValueProtection) =>
    isUsable(level) || (level === current && isOffered(level))
  const described = (level: KeyValueProtection): LevelRestriction => ({
    description: featureReason(levelState(level)),
    ui: { itemDescription: 'max-w-64 text-clip whitespace-normal' },
  })

  function restriction(level: KeyValueProtection, current?: KeyValueProtection): LevelRestriction {
    return canHave(level, current) ? {} : { disabled: true, ...described(level) }
  }

  /**
   * The same for a row of an import, which doesn't know the level that the secret has now: a level outside the plan
   * stays pickable with its reason, because the secret may have it already.
   */
  function importRestriction(level: KeyValueProtection): LevelRestriction {
    if (isUsable(level)) {
      return {}
    }
    return isOffered(level) ? described(level) : { disabled: true, ...described(level) }
  }

  /**
   * "HSM: The plan of the organization doesn't include it.", one per level that can't be chosen. For the text that a
   * select or the button of a menu names with aria-describedby: a screen reader reads only the name of an item, and
   * the keyboard skips a disabled one.
   */
  const reasonsOf = (levels: readonly KeyValueProtection[], current?: KeyValueProtection): string[] =>
    levels
      .filter((level) => !canHave(level, current))
      .map((level) => `${levelMeta[level].label}: ${featureReason(levelState(level))}`)

  return { isUsable, isOffered, restriction, importRestriction, reasonsOf }
}
