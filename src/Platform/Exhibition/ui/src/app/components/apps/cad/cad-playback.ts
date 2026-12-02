import { computed, onScopeDispose, ref, shallowRef, watch, type ComputedRef, type Ref } from 'vue'
import { usePreferredReducedMotion } from '@vueuse/core'
import type { SimulationResult } from './cad-schemas'
import { frameAt, lastFrame, planOf, type LedgeFrame, type LedgePlan } from './cad-simulation'

/** True while the visitor asked the system for less motion. */
export function useReducedMotion(): ComputedRef<boolean> {
  const preference = usePreferredReducedMotion()
  return computed(() => preference.value === 'reduce')
}

/** The playback of one simulation on the ledge. */
export interface LedgePlayback {
  /** The simulation on screen: playing, or at its last frame. Undefined before the first one and after `clear`. */
  readonly plan: Readonly<Ref<LedgePlan | undefined>>
  /** The frame of now; undefined without a plan. */
  readonly frame: ComputedRef<LedgeFrame | undefined>
  readonly playing: Readonly<Ref<boolean>>
  /** Plays a result from its start. With reduced motion it stands at its last frame at once. */
  play(result: SimulationResult): void
  /** Jumps to the last frame. */
  skip(): void
  /** Takes the simulation off the screen. */
  clear(): void
}

/**
 * Plays the answer of a simulation, frame by frame. The time comes only from the time stamps that the browser gives
 * its animation frames: a tab in the background gets none, and the scene goes on where the clock is when it shows
 * again. A test hands in frames of its own the same way.
 */
export function useLedgePlayback(reduced: Readonly<Ref<boolean>>): LedgePlayback {
  const plan = shallowRef<LedgePlan>()
  const elapsed = ref(0)
  const playing = ref(false)

  let request: number | undefined
  let startedAt: number | undefined

  function cancel(): void {
    if (request !== undefined) {
      cancelAnimationFrame(request)
      request = undefined
    }
    startedAt = undefined
  }

  function tick(timestamp: number): void {
    request = undefined
    const current = plan.value
    if (!current || !playing.value) {
      return
    }

    startedAt ??= timestamp
    elapsed.value = Math.min(timestamp - startedAt, current.totalMs)

    if (elapsed.value >= current.totalMs) {
      playing.value = false
      startedAt = undefined
    } else {
      request = requestAnimationFrame(tick)
    }
  }

  function skip(): void {
    cancel()
    elapsed.value = plan.value?.totalMs ?? 0
    playing.value = false
  }

  function play(result: SimulationResult): void {
    cancel()
    plan.value = planOf(result)
    elapsed.value = 0

    if (reduced.value) {
      skip()
      return
    }
    playing.value = true
    request = requestAnimationFrame(tick)
  }

  function clear(): void {
    cancel()
    plan.value = undefined
    elapsed.value = 0
    playing.value = false
  }

  // The visitor asked for less motion while a part was in the air: it is at its end at once.
  watch(reduced, (on) => {
    if (on && playing.value) {
      skip()
    }
  })

  onScopeDispose(cancel)

  const frame = computed(() => {
    const current = plan.value
    if (!current) {
      return undefined
    }
    return playing.value ? frameAt(current, elapsed.value) : lastFrame(current)
  })

  return { plan, frame, playing, play, skip, clear }
}
