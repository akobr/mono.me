import { describe, expect, it } from 'vitest'
import type { SimulationResult } from '@/components/apps/cad/cad-schemas'
import {
  edgeFrame,
  fallCapMs,
  formatCountdown,
  formatDuration,
  formatNumber,
  formatWeight,
  frameAt,
  hangCapMs,
  idleFrame,
  lastFrame,
  ledgeScene,
  planOf,
  shorten,
  stillFrames,
} from '@/components/apps/cad/cad-simulation'

// How the answer of a simulation becomes a scene: the plan of its phases, and the frame of any moment. The times
// of the application are played as they are, up to a cap, and the real numbers stay in the plan.

const drawing = { style: 'cel-shaded', outlines: true, speedLines: true }

const result = (change: Partial<SimulationResult> = {}): SimulationResult => ({
  part: 'anvil-1t',
  kind: 'anvil',
  weightKg: 1000,
  suspended: true,
  hangTimeMs: 3000,
  falls: false,
  drawing,
  verdict: 'The worker held it over the ledge, then let go. Nothing pulled, so it drifted off.',
  ...change,
})

const heldThenDrifted = result()
const heldThenFell = result({ falls: true, fallMs: 2019 })
const fellAtOnce = result({ suspended: false, hangTimeMs: 0, falls: true, fallMs: 2019 })
const driftedAtOnce = result({ suspended: false, hangTimeMs: 0 })

const phases = (plan: ReturnType<typeof planOf>) => plan.segments.map((segment) => segment.phase)
const startOf = (plan: ReturnType<typeof planOf>, phase: string) =>
  plan.segments.find((segment) => segment.phase === phase)!.startMs
const lengthOf = (plan: ReturnType<typeof planOf>, phase: string) =>
  plan.segments.find((segment) => segment.phase === phase)!.durationMs

describe('a time on screen', () => {
  it('is itself up to the cap, and the cap beyond it', () => {
    expect(shorten(3000, hangCapMs)).toEqual({ realMs: 3000, shownMs: 3000, capped: false })
    expect(shorten(12_000, hangCapMs)).toEqual({ realMs: 12_000, shownMs: 12_000, capped: false })
    expect(shorten(20_000, hangCapMs)).toEqual({ realMs: 20_000, shownMs: 12_000, capped: true })
  })

  it('is never shorter than its floor, which does not count as shortened', () => {
    expect(shorten(10, fallCapMs, 250)).toEqual({ realMs: 10, shownMs: 250, capped: false })
  })

  it('is nothing for a number that is no time', () => {
    expect(shorten(-5, hangCapMs)).toEqual({ realMs: 0, shownMs: 0, capped: false })
    expect(shorten(Number.NaN, hangCapMs)).toEqual({ realMs: 0, shownMs: 0, capped: false })
    expect(shorten(Number.POSITIVE_INFINITY, hangCapMs)).toEqual({ realMs: 0, shownMs: 0, capped: false })
  })
})

describe('the plan of a simulation', () => {
  it('hangs for the hang time, lets go, and drifts off where nothing pulls', () => {
    const plan = planOf(heldThenDrifted)

    expect(phases(plan)).toEqual(['step', 'hang', 'release', 'drift'])
    expect(lengthOf(plan, 'hang')).toBe(3000)
    expect(plan.hang).toEqual({ realMs: 3000, shownMs: 3000, capped: false })
    expect(plan.fall).toBeUndefined()
    expect(plan.totalMs).toBe(plan.segments.reduce((sum, segment) => sum + segment.durationMs, 0))
  })

  it('hangs, lets go, falls for the time of the fall and lands', () => {
    const plan = planOf(heldThenFell)

    expect(phases(plan)).toEqual(['step', 'hang', 'release', 'fall', 'landed'])
    expect(lengthOf(plan, 'fall')).toBe(2019)
    expect(plan.fall).toEqual({ realMs: 2019, shownMs: 2019, capped: false })
  })

  it('has no hang for a part that the worker takes no notice of', () => {
    expect(phases(planOf(fellAtOnce))).toEqual(['step', 'notice', 'fall', 'landed'])
    expect(phases(planOf(driftedAtOnce))).toEqual(['step', 'notice', 'drift'])
    expect(planOf(fellAtOnce).hang).toBeUndefined()
  })

  it('plays the eight seconds of hang-time in full', () => {
    const plan = planOf(result({ hangTimeMs: 8000 }))

    expect(lengthOf(plan, 'hang')).toBe(8000)
    expect(plan.hang?.capped).toBe(false)
  })

  it('shortens a hang of more than twelve seconds and a fall of more than six, and keeps the real numbers', () => {
    const plan = planOf(result({ hangTimeMs: 60_000, falls: true, fallMs: 200_000 }))

    expect(lengthOf(plan, 'hang')).toBe(12_000)
    expect(lengthOf(plan, 'fall')).toBe(6000)
    expect(plan.hang).toEqual({ realMs: 60_000, shownMs: 12_000, capped: true })
    expect(plan.fall).toEqual({ realMs: 200_000, shownMs: 6000, capped: true })
  })

  it('lets go at once when the worker holds a part for no time at all', () => {
    const plan = planOf(result({ hangTimeMs: 0 }))

    expect(phases(plan)).toEqual(['step', 'release', 'drift'])
    expect(plan.hang).toEqual({ realMs: 0, shownMs: 0, capped: false })
  })

  it('does not blink through a fall of next to no time, and plays two seconds for one without a time', () => {
    expect(lengthOf(planOf(result({ falls: true, fallMs: 12 })), 'fall')).toBe(250)
    expect(lengthOf(planOf(result({ falls: true })), 'fall')).toBe(2000)
  })

  it('puts the phases on one time line', () => {
    const plan = planOf(heldThenFell)

    let expected = 0
    for (const segment of plan.segments) {
      expect(segment.startMs).toBe(expected)
      expected += segment.durationMs
    }
    expect(plan.totalMs).toBe(expected)
  })
})

describe('the frame of a moment', () => {
  it('starts on the ledge and hops off its edge', () => {
    const plan = planOf(heldThenDrifted)
    const first = frameAt(plan, 0)
    const middle = frameAt(plan, lengthOf(plan, 'step') / 2)

    expect(first).toMatchObject({ phase: 'step', x: ledgeScene.restX, y: ledgeScene.ledgeY, held: false })
    expect(middle.x).toBeGreaterThan(ledgeScene.restX)
    expect(middle.x).toBeLessThan(ledgeScene.airX)
    // A hop: over the line of the ledge on its way.
    expect(middle.y).toBeLessThan(ledgeScene.ledgeY)
  })

  it('hangs in the air beside the ledge while the worker holds it, and counts the real time down', () => {
    const plan = planOf(heldThenDrifted)
    const start = startOf(plan, 'hang')
    const early = frameAt(plan, start + 300)
    const late = frameAt(plan, start + 2700)

    for (const frame of [early, late]) {
      expect(frame).toMatchObject({ phase: 'hang', x: ledgeScene.airX, held: true, worker: 'holding', speed: 0 })
      // It only bobs on the cable.
      expect(Math.abs(frame.y - ledgeScene.ledgeY)).toBeLessThanOrEqual(3)
    }
    expect(early.remainingMs).toBeCloseTo(2700)
    expect(late.remainingMs).toBeCloseTo(300)
    expect(late.progress).toBeCloseTo(0.9)
  })

  it('counts a shortened hang down by its real time', () => {
    const plan = planOf(result({ hangTimeMs: 60_000 }))
    const half = frameAt(plan, startOf(plan, 'hang') + 6000)

    expect(half.phase).toBe('hang')
    expect(half.remainingMs).toBeCloseTo(30_000)
  })

  it('lets go: the cable is off and the worker has released the part', () => {
    const plan = planOf(heldThenFell)
    const frame = frameAt(plan, startOf(plan, 'release') + 100)

    expect(frame).toMatchObject({ phase: 'release', held: false, worker: 'released', x: ledgeScene.airX })
  })

  it('shows a worker that takes no notice of a part it does not hold', () => {
    const plan = planOf(fellAtOnce)
    const frame = frameAt(plan, startOf(plan, 'notice') + 100)

    expect(frame).toMatchObject({ phase: 'notice', held: false, worker: 'ignoring', y: ledgeScene.ledgeY })
  })

  it('falls from rest: slowly first, then fast, with speed lines that grow, down to the canyon floor', () => {
    const plan = planOf(heldThenFell)
    const start = startOf(plan, 'fall')
    const quarter = frameAt(plan, start + 2019 / 4)
    const half = frameAt(plan, start + 2019 / 2)
    const almost = frameAt(plan, start + 2018)
    const way = ledgeScene.floorY - ledgeScene.ledgeY

    expect(quarter.phase).toBe('fall')
    expect(quarter.y - ledgeScene.ledgeY).toBeCloseTo(way / 16, 0)
    expect(half.y - ledgeScene.ledgeY).toBeCloseTo(way / 4, 0)
    expect(almost.y).toBeCloseTo(ledgeScene.floorY, 0)
    expect(quarter.speed).toBeGreaterThan(0)
    expect(half.speed).toBeGreaterThan(quarter.speed)
    expect(almost.speed).toBeLessThanOrEqual(1)
    expect(half.remainingMs).toBeCloseTo(2019 / 2)
    expect(half.worker).toBe('released')
    expect(frameAt(planOf(fellAtOnce), startOf(planOf(fellAtOnce), 'fall') + 500).worker).toBe('ignoring')
  })

  it('lands with a puff that spreads and fades, and is pressed flat for a moment', () => {
    const plan = planOf(heldThenFell)
    const start = startOf(plan, 'landed')
    const hit = frameAt(plan, start + 150)
    const settled = frameAt(plan, start + 880)

    expect(hit).toMatchObject({ phase: 'landed', landed: true, y: ledgeScene.floorY, x: ledgeScene.airX, speed: 0 })
    expect(hit.puff).toBeGreaterThan(0)
    expect(hit.squash).toBeGreaterThan(0.5)
    expect(settled.puff).toBeGreaterThan(hit.puff!)
    expect(settled.squash).toBeCloseTo(0, 1)
  })

  it('drifts gently up and out of the picture where nothing pulls', () => {
    const plan = planOf(heldThenDrifted)
    const start = startOf(plan, 'drift')
    const length = lengthOf(plan, 'drift')
    const early = frameAt(plan, start + length * 0.25)
    const late = frameAt(plan, start + length * 0.95)

    expect(early).toMatchObject({ phase: 'drift', speed: 0, held: false, opacity: 1, landed: false })
    expect(early.x).toBeGreaterThan(ledgeScene.airX)
    expect(early.y).toBeLessThan(ledgeScene.ledgeY)
    expect(late.x).toBeGreaterThan(early.x)
    expect(late.y).toBeLessThan(early.y)
    // It fades as it leaves.
    expect(late.opacity).toBeLessThan(1)
    // Gently: it takes its time, more than a fall at 9.81 does.
    expect(length).toBeGreaterThan(2019)
  })

  it('stands at its last frame from the end on: on the floor, or gone', () => {
    const fell = planOf(heldThenFell)
    const drifted = planOf(heldThenDrifted)

    expect(frameAt(fell, fell.totalMs)).toEqual(lastFrame(fell))
    expect(frameAt(fell, fell.totalMs + 60_000)).toEqual(lastFrame(fell))
    expect(lastFrame(fell)).toMatchObject({ phase: 'landed', landed: true, y: ledgeScene.floorY, opacity: 1 })
    expect(lastFrame(fell).puff).toBeUndefined()
    expect(lastFrame(drifted)).toMatchObject({ phase: 'gone', opacity: 0, landed: false })
    expect(lastFrame(drifted).x).toBeGreaterThan(ledgeScene.width)
    expect(frameAt(drifted, Number.NaN)).toEqual(lastFrame(drifted))
  })

  it('takes a time before the start as the start', () => {
    const plan = planOf(heldThenDrifted)

    expect(frameAt(plan, -50)).toEqual(frameAt(plan, 0))
  })

  it('has a part waiting on the ledge, and at its edge while the application is asked', () => {
    expect(idleFrame).toMatchObject({ phase: 'idle', x: ledgeScene.restX, y: ledgeScene.ledgeY, worker: 'waiting' })
    expect(edgeFrame).toMatchObject({ phase: 'edge', x: ledgeScene.edgeX, y: ledgeScene.ledgeY, held: false })
  })
})

describe('the three still frames of a drop', () => {
  it('are holds, lets go and falls for a part that the worker held and gravity took', () => {
    const [holds, letsGo, ending] = stillFrames(planOf(heldThenFell))

    expect(holds).toMatchObject({ phase: 'hang', held: true, worker: 'holding', x: ledgeScene.airX })
    expect(letsGo).toMatchObject({ phase: 'release', held: false, worker: 'released', x: ledgeScene.airX })
    expect(ending).toMatchObject({ phase: 'landed', landed: true, y: ledgeScene.floorY })
    // The dust of the landing stands still in the last picture.
    expect(ending.puff).toBeGreaterThan(0)
  })

  it('end with the part on its way out where nothing pulls: an empty sky would say nothing', () => {
    const [, , ending] = stillFrames(planOf(heldThenDrifted))

    expect(ending.phase).toBe('drift')
    expect(ending.opacity).toBe(1)
    expect(ending.x).toBeGreaterThan(ledgeScene.airX)
    expect(ending.x).toBeLessThan(ledgeScene.width)
    expect(ending.y).toBeGreaterThan(0)
  })

  it('are the edge, no notice and the ending for a part that nobody held', () => {
    const [first, second, ending] = stillFrames(planOf(fellAtOnce))

    expect(first).toEqual(edgeFrame)
    expect(second).toMatchObject({ phase: 'notice', held: false, worker: 'ignoring', x: ledgeScene.airX })
    expect(ending.landed).toBe(true)
    expect(stillFrames(planOf(driftedAtOnce))[2].phase).toBe('drift')
  })
})

describe('the numbers as they read', () => {
  it('writes a span of time in milliseconds under a second, and in seconds from there', () => {
    expect(formatDuration(0)).toBe('0 ms')
    expect(formatDuration(450)).toBe('450 ms')
    expect(formatDuration(3000)).toBe('3 s')
    expect(formatDuration(8000)).toBe('8 s')
    expect(formatDuration(2019)).toBe('2.02 s')
    expect(formatDuration(200_000)).toBe('200 s')
    expect(formatDuration(2_147_483_647)).toBe('2,147,484 s')
  })

  it('counts down in tenths of a second, and never below zero', () => {
    expect(formatCountdown(2449)).toBe('2.4 s')
    expect(formatCountdown(8000)).toBe('8.0 s')
    expect(formatCountdown(-10)).toBe('0.0 s')
    expect(formatCountdown(150_000)).toBe('150 s')
  })

  it('writes a weight with its unit and a number as it is', () => {
    expect(formatWeight(1000)).toBe('1,000 kg')
    expect(formatWeight(2)).toBe('2 kg')
    expect(formatNumber(9.81)).toBe('9.81')
    expect(formatNumber(980)).toBe('980')
    expect(formatNumber(0)).toBe('0')
  })
})
