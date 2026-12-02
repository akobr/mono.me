import type { TenantView } from '@/api/app-schemas'
import type { RunState, ScenarioEffect } from '@/api/director-schemas'
import { sameValue, valueAt } from './changes'

/**
 * The effect of a scenario's step, read from a tenant's current view (spec 5.6). Nothing here remembers a change:
 * a visitor who reloads, arrives during the hold or watches another visitor's run gets the same answer.
 */

/** Where one watched path of a tenant stands. */
export interface EffectPath {
  path: string
  baseline: unknown
  expect: unknown
  /** The tenant's value now; undefined when the tenant has none, or was not read yet. */
  current: unknown
  is: 'expect' | 'baseline' | 'neither'
}

/**
 * `applied`: every path equals `expect`. `baseline`: every path equals `baseline`. `neither`: anything else, also a
 * tenant that did not answer yet.
 */
export interface EffectEvaluation {
  state: 'applied' | 'baseline' | 'neither'
  paths: EffectPath[]
}

/** The paths of an effect in the order of the catalog: `baseline` and `expect` name the same ones. */
export function effectPaths(effect: Pick<ScenarioEffect, 'baseline' | 'expect'>): string[] {
  return [...new Set([...Object.keys(effect.baseline), ...Object.keys(effect.expect)])]
}

/** Where a tenant stands for an effect: applied, at the baseline, or neither, with every path. */
export function effectState(
  effect: Pick<ScenarioEffect, 'baseline' | 'expect'>,
  tenant: Pick<TenantView, 'status' | 'settings'> | undefined,
): EffectEvaluation {
  const paths = effectPaths(effect).map((path): EffectPath => {
    const baseline = effect.baseline[path]
    const expect = effect.expect[path]
    const current = valueAt(tenant, path)
    const known = tenant !== undefined && current !== undefined

    return {
      path,
      baseline,
      expect,
      current,
      is:
        known && sameValue(current, expect) ? 'expect' : known && sameValue(current, baseline) ? 'baseline' : 'neither',
    }
  })

  const state =
    paths.length > 0 && paths.every((entry) => entry.is === 'expect')
      ? 'applied'
      : paths.length > 0 &&
          paths.every((entry) => sameValue(entry.current, entry.baseline) && entry.current !== undefined)
        ? 'baseline'
        : 'neither'

  return { state, paths }
}

/** After this long without the expected values, an effect says that the application has not noticed yet. */
export const effectLateAfterMs = 30_000

/**
 * What a tenant's card says about an effect:
 * - `idle`: nothing is playing, or the step was not sent yet;
 * - `waiting`: the step is done and the application has not shown it yet;
 * - `noticed`: every path equals `expect` (`seconds` after the step, when the player saw it happen);
 * - `late`: still not there `effectLateAfterMs` after the step;
 * - `restoring`: the run is being put back, or was, and the application has not shown that yet;
 * - `restored`: the run is being put back, or was, and every path is at the baseline again;
 * - `untouched`: a tenant of `unchanged`, which keeps its values. The card sets it; `effectMark` never answers it.
 */
export type EffectMarkState = 'idle' | 'waiting' | 'noticed' | 'late' | 'restoring' | 'restored' | 'untouched'

export interface EffectMark {
  state: EffectMarkState
  /** Of `noticed`: how long after its step the application showed the effect. */
  seconds?: number
}

export interface EffectMarkInput {
  /** `effectState(effect, tenant)` of the tenant's current view. */
  evaluation: Pick<EffectEvaluation, 'state'>
  /** The state of the run that is followed; undefined when none is. */
  runState?: RunState
  /** When the effect's step was done (`apply.at` of the run's step, in milliseconds); undefined before that. */
  stepDoneAt?: number
  /** The time of the backends now, in milliseconds: never the visitor's clock alone. */
  now: number
  /** When the player first saw the effect applied, in the same time; without it `noticed` has no seconds. */
  noticedAt?: number
}

/**
 * The mark of an effect on a tenant, from the tenant's view and the run. Pure: the player feeds it. It reads the
 * tenant as it is now, so a reload, a late arrival and another visitor's run all get the same mark.
 */
export function effectMark(input: EffectMarkInput): EffectMark {
  const { evaluation, runState, stepDoneAt, now, noticedAt } = input

  if (runState === undefined || stepDoneAt === undefined) {
    return { state: 'idle' }
  }

  // A run that is put back, or failed after this step: the way leads to the baseline, and nothing is late on it.
  if (runState === 'Restoring' || runState === 'Restored' || runState === 'Failed') {
    return { state: evaluation.state === 'baseline' ? 'restored' : 'restoring' }
  }

  if (evaluation.state === 'applied') {
    return noticedAt === undefined
      ? { state: 'noticed' }
      : { state: 'noticed', seconds: Math.max(0, Math.round((noticedAt - stepDoneAt) / 1000)) }
  }

  return { state: now - stepDoneAt >= effectLateAfterMs ? 'late' : 'waiting' }
}
