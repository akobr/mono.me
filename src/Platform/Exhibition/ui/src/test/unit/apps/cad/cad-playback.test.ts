import { afterEach, describe, expect, it, vi } from 'vitest'
import { effectScope, ref, type EffectScope } from 'vue'
import { useLedgePlayback, type LedgePlayback } from '@/components/apps/cad/cad-playback'
import type { SimulationResult } from '@/components/apps/cad/cad-schemas'
import { ledgeScene, planOf } from '@/components/apps/cad/cad-simulation'
import { useFrames } from './frames'

// The playback of a simulation: the scene moves only with the frames that the browser hands out, ends at its last
// frame, and stands there at once for a visitor who asked for less motion.

const result = (change: Partial<SimulationResult> = {}): SimulationResult => ({
  part: 'anvil-10t',
  kind: 'anvil',
  weightKg: 10_000,
  suspended: true,
  hangTimeMs: 3000,
  falls: true,
  fallMs: 2019,
  drawing: { style: 'cel-shaded', outlines: true, speedLines: true },
  verdict: 'The worker held it over the ledge, then let go. Gravity did the rest.',
  ...change,
})

let scope: EffectScope | undefined

function playbackOf(reduced = ref(false)): { playback: LedgePlayback; reduced: typeof reduced } {
  scope = effectScope()
  return { playback: scope.run(() => useLedgePlayback(reduced))!, reduced }
}

afterEach(() => {
  scope?.stop()
  scope = undefined
  vi.unstubAllGlobals()
})

describe('the playback of a drop', () => {
  it('shows nothing before the first drop', () => {
    useFrames()
    const { playback } = playbackOf()

    expect(playback.plan.value).toBeUndefined()
    expect(playback.frame.value).toBeUndefined()
    expect(playback.playing.value).toBe(false)
  })

  it('plays the answer phase by phase, by the clock of the frames', async () => {
    const frames = useFrames()
    const { playback } = playbackOf()

    playback.play(result())
    expect(playback.playing.value).toBe(true)
    expect(playback.frame.value).toMatchObject({ phase: 'step', x: ledgeScene.restX })

    // Past the step: the worker holds the part, and the countdown runs.
    await frames.run(1550)
    expect(playback.frame.value).toMatchObject({ phase: 'hang', held: true, worker: 'holding' })
    expect(playback.frame.value!.remainingMs).toBeCloseTo(2000, -1)

    // The three seconds are up, and a moment later it falls.
    await frames.run(2000 + 400 + 1000)
    expect(playback.frame.value).toMatchObject({ phase: 'fall', held: false })
    expect(playback.playing.value).toBe(true)

    await frames.run(1019 + 900 + 50)
    expect(playback.playing.value).toBe(false)
    expect(playback.frame.value).toMatchObject({ phase: 'landed', landed: true, y: ledgeScene.floorY })
    // Nothing asks for another frame once the scene stands.
    expect(frames.waiting).toBe(0)
  })

  it('takes exactly as long as the plan says', async () => {
    const frames = useFrames()
    const { playback } = playbackOf()
    const total = planOf(result()).totalMs

    playback.play(result())
    await frames.run(total - 20)
    expect(playback.playing.value).toBe(true)

    await frames.run(40)
    expect(playback.playing.value).toBe(false)
  })

  it('skips to the last frame', async () => {
    const frames = useFrames()
    const { playback } = playbackOf()

    playback.play(result({ falls: false, fallMs: undefined }))
    await frames.run(800)
    playback.skip()

    expect(playback.playing.value).toBe(false)
    expect(playback.frame.value).toMatchObject({ phase: 'gone', opacity: 0 })
    expect(frames.waiting).toBe(0)
    // The plan stays: the page still knows what was played.
    expect(playback.plan.value?.result.part).toBe('anvil-10t')
  })

  it('starts anew with the next answer, and leaves the one before', async () => {
    const frames = useFrames()
    const { playback } = playbackOf()

    playback.play(result())
    await frames.run(2000)
    playback.play(result({ part: 'safe', suspended: false, hangTimeMs: 0 }))

    expect(playback.plan.value?.result.part).toBe('safe')
    expect(playback.frame.value).toMatchObject({ phase: 'step', x: ledgeScene.restX })
    // One scene asks for frames, not two.
    expect(frames.waiting).toBe(1)

    await frames.run(700)
    expect(playback.frame.value).toMatchObject({ phase: 'notice', worker: 'ignoring' })
  })

  it('takes the drop off the screen', async () => {
    const frames = useFrames()
    const { playback } = playbackOf()

    playback.play(result())
    await frames.run(500)
    playback.clear()

    expect(playback.plan.value).toBeUndefined()
    expect(playback.frame.value).toBeUndefined()
    expect(playback.playing.value).toBe(false)
    expect(frames.waiting).toBe(0)
  })

  it('goes on where the clock is after a tab was in the background', async () => {
    const frames = useFrames()
    const { playback } = playbackOf()

    playback.play(result())
    await frames.run(600)
    // No frames for a long while, then one: the scene is where the time is, at its end.
    await frames.run(60_000, 60_000)

    expect(playback.playing.value).toBe(false)
    expect(playback.frame.value).toMatchObject({ phase: 'landed' })
  })

  it('asks for no more frames once its component is gone', async () => {
    const frames = useFrames()
    const { playback } = playbackOf()

    playback.play(result())
    await frames.run(300)
    scope!.stop()

    expect(frames.waiting).toBe(0)
  })
})

describe('the playback with less motion', () => {
  it('stands at the last frame at once, without a single animation frame', () => {
    const frames = useFrames()
    const { playback } = playbackOf(ref(true))

    playback.play(result())

    expect(playback.playing.value).toBe(false)
    expect(playback.frame.value).toMatchObject({ phase: 'landed', landed: true })
    expect(playback.plan.value?.fall).toEqual({ realMs: 2019, shownMs: 2019, capped: false })
    expect(frames.waiting).toBe(0)
  })

  it('ends a drop in the air when the visitor asks for less motion meanwhile', async () => {
    const frames = useFrames()
    const { playback, reduced } = playbackOf()

    playback.play(result())
    await frames.run(1200)
    expect(playback.playing.value).toBe(true)

    reduced.value = true
    await frames.run(0)

    expect(playback.playing.value).toBe(false)
    expect(playback.frame.value).toMatchObject({ phase: 'landed' })
    expect(frames.waiting).toBe(0)
  })
})
