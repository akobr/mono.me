import type { SimulationResult } from './cad-schemas'

/**
 * How the answer of a simulation is played on the ledge. The application answers at once with the times; this file
 * turns them into a plan (which phase lasts how long on screen) and into the frame of any moment of it: where the
 * part is, whether the worker holds it, how strong the speed lines are. Everything here is a pure function of the
 * result and the time, so the scene, the still frames and the tests all read the same numbers.
 */

/** A hang longer than this is shortened on screen; the real number is still printed. */
export const hangCapMs = 12_000
/** A fall longer than this is shortened on screen: a gravity next to nothing makes a fall of minutes. */
export const fallCapMs = 6000
/** A fall shorter than this would be a blink. */
const fallFloorMs = 250

const stepMs = 550
const noticeMs = 300
const releaseMs = 400
const landedMs = 900
const driftMs = 3600

/** The scene in its own units (the view box of the drawing). */
export const ledgeScene = {
  width: 640,
  height: 420,
  /** The top of the ledge: where a part stands before it is dropped. */
  ledgeY: 150,
  /** Where a part waits on the ledge, and where it hangs in the air beside it. */
  restX: 258,
  edgeX: 286,
  airX: 372,
  /** The canyon floor, where a part lands. */
  floorY: 378,
} as const

/** The phases of a drop, in the order they can come. */
export type LedgePhase = 'step' | 'hang' | 'notice' | 'release' | 'fall' | 'landed' | 'drift' | 'gone'

/** A time of the simulation and how long it lasts on screen. */
export interface Shortened {
  realMs: number
  shownMs: number
  /** True when the time on screen is shorter than the real one. */
  capped: boolean
}

export interface LedgeSegment {
  phase: LedgePhase
  startMs: number
  durationMs: number
}

/** A simulation as it is played: its phases on a time line. */
export interface LedgePlan {
  result: SimulationResult
  /** The hang of a part that the worker holds. */
  hang?: Shortened
  /** The fall of a part that falls. */
  fall?: Shortened
  segments: LedgeSegment[]
  totalMs: number
}

/** What the worker is doing. */
export type WorkerMood = 'waiting' | 'holding' | 'released' | 'ignoring'

/** One moment of the scene. */
export interface LedgeFrame {
  /** `idle`: the part waits on the ledge. `edge`: it is asked about and sits at the edge. */
  phase: LedgePhase | 'idle' | 'edge'
  /** The middle of the part's bottom edge, in the units of the scene. */
  x: number
  y: number
  rotation: number
  opacity: number
  /** The worker's cable is on the part. */
  held: boolean
  worker: WorkerMood
  /** The strength of the speed lines, 0 to 1. */
  speed: number
  /** The puff of dust of a landing, 0 to 1; undefined without one. */
  puff?: number
  /** How flat the part is right after it landed, 0 to 1. */
  squash: number
  /** The part reached the canyon floor. */
  landed: boolean
  /** How far the phase is, 0 to 1. */
  progress: number
  /** The real time that is left of a hang or a fall. */
  remainingMs?: number
}

const still = { rotation: 0, opacity: 1, speed: 0, squash: 0, landed: false, progress: 0 } as const

/** The part waits on the ledge. */
export const idleFrame: LedgeFrame = {
  ...still,
  phase: 'idle',
  x: ledgeScene.restX,
  y: ledgeScene.ledgeY,
  held: false,
  worker: 'waiting',
}

/** The part sits at the edge while the application is asked. */
export const edgeFrame: LedgeFrame = { ...idleFrame, phase: 'edge', x: ledgeScene.edgeX }

const clamp = (value: number, low = 0, high = 1) => Math.min(high, Math.max(low, value))

/** A time as it is shown: itself up to the cap. Anything that is no time counts as none. */
export function shorten(realMs: number, capMs: number, floorMs = 0): Shortened {
  const real = Number.isFinite(realMs) ? Math.max(0, realMs) : 0
  const shownMs = clamp(real, Math.min(floorMs, capMs), capMs)
  return { realMs: real, shownMs, capped: real > capMs }
}

/** The plan of a simulation: off the ledge, a hang or none, then a fall with a landing or a drift. */
export function planOf(result: SimulationResult): LedgePlan {
  const hang = result.suspended ? shorten(result.hangTimeMs, hangCapMs) : undefined
  // A falling part without a time is the application's slip; two seconds is what 9.81 makes of the ledge.
  const fall = result.falls ? shorten(result.fallMs ?? 2000, fallCapMs, fallFloorMs) : undefined

  const phases: [LedgePhase, number][] = [['step', stepMs]]
  if (hang) {
    if (hang.shownMs > 0) {
      phases.push(['hang', hang.shownMs])
    }
    phases.push(['release', releaseMs])
  } else {
    phases.push(['notice', noticeMs])
  }
  if (fall) {
    phases.push(['fall', fall.shownMs], ['landed', landedMs])
  } else {
    phases.push(['drift', driftMs])
  }

  let startMs = 0
  const segments = phases.map(([phase, durationMs]): LedgeSegment => {
    const segment = { phase, startMs, durationMs }
    startMs += durationMs
    return segment
  })

  return { result, hang, fall, segments, totalMs: startMs }
}

/** The mood of the worker after the part left its reach. */
const afterwards = (plan: LedgePlan): WorkerMood => (plan.result.suspended ? 'released' : 'ignoring')

/** The last frame of a plan: the part on the canyon floor, or nothing where it drifted off. */
export function lastFrame(plan: LedgePlan): LedgeFrame {
  return plan.fall
    ? {
        ...still,
        phase: 'landed',
        x: ledgeScene.airX,
        y: ledgeScene.floorY,
        held: false,
        worker: afterwards(plan),
        landed: true,
        progress: 1,
      }
    : { ...frameOfDrift(plan, 1), phase: 'gone', opacity: 0 }
}

/** A part that nothing pulls leaves gently: up and to the right, turning a little, and fades at the end. */
function frameOfDrift(plan: LedgePlan, progress: number): LedgeFrame {
  const eased = progress ** 1.6
  return {
    ...still,
    phase: 'drift',
    x: ledgeScene.airX + 320 * eased,
    y: ledgeScene.ledgeY - 215 * eased - 6 * Math.sin(progress * Math.PI * 2),
    rotation: 55 * eased,
    opacity: progress < 0.8 ? 1 : 1 - (progress - 0.8) / 0.2,
    held: false,
    worker: afterwards(plan),
    progress,
  }
}

/** The frame of a plan at a time since its start. Past its end it is the last frame. */
export function frameAt(plan: LedgePlan, elapsedMs: number): LedgeFrame {
  if (!(elapsedMs < plan.totalMs)) {
    return lastFrame(plan)
  }

  const time = Math.max(0, elapsedMs)
  const segment = plan.segments.findLast((entry) => entry.startMs <= time) ?? plan.segments[0]!
  const inSegment = time - segment.startMs
  const progress = segment.durationMs > 0 ? clamp(inSegment / segment.durationMs) : 1
  const inAir = { ...still, x: ledgeScene.airX, y: ledgeScene.ledgeY, progress }

  switch (segment.phase) {
    case 'step': {
      // A small hop off the edge, slowing down as it gets there.
      const eased = 1 - (1 - progress) ** 3
      return {
        ...inAir,
        phase: 'step',
        x: ledgeScene.restX + (ledgeScene.airX - ledgeScene.restX) * eased,
        y: ledgeScene.ledgeY - 14 * Math.sin(progress * Math.PI),
        held: false,
        worker: 'waiting',
      }
    }
    case 'hang': {
      // It bobs on the cable. The countdown is the real time, however long the hang is on screen.
      const swing = Math.sin((inSegment / 1400) * Math.PI * 2)
      return {
        ...inAir,
        phase: 'hang',
        y: ledgeScene.ledgeY + 3 * swing,
        rotation: 1.5 * swing,
        held: true,
        worker: 'holding',
        remainingMs: plan.hang ? plan.hang.realMs * (1 - progress) : undefined,
      }
    }
    case 'notice':
      return { ...inAir, phase: 'notice', held: false, worker: 'ignoring' }
    case 'release':
      // The cable is off, and for a moment nothing happens.
      return { ...inAir, phase: 'release', y: ledgeScene.ledgeY + 2 * progress, held: false, worker: 'released' }
    case 'fall':
      return {
        ...inAir,
        phase: 'fall',
        // A fall from rest: the way grows with the square of the time.
        y: ledgeScene.ledgeY + (ledgeScene.floorY - ledgeScene.ledgeY) * progress ** 2,
        rotation: 3 * progress,
        held: false,
        worker: afterwards(plan),
        speed: 0.2 + 0.8 * progress,
        remainingMs: plan.fall ? plan.fall.realMs * (1 - progress) : undefined,
      }
    case 'landed':
      return {
        ...lastFrame(plan),
        progress,
        puff: progress,
        squash: Math.sin(clamp(progress * 3) * Math.PI),
      }
    default:
      return frameOfDrift(plan, progress)
  }
}

/**
 * The outcome as three still frames, for a visitor who asked for less motion: the worker holds, lets go, and the
 * part falls or drifts. A part that nobody held goes off the ledge, the worker takes no notice, and it falls or
 * drifts.
 */
export function stillFrames(plan: LedgePlan): [LedgeFrame, LedgeFrame, LedgeFrame] {
  const at = (phase: LedgePhase, progress: number): LedgeFrame => {
    const segment = plan.segments.find((entry) => entry.phase === phase)
    return segment ? frameAt(plan, segment.startMs + segment.durationMs * progress) : idleFrame
  }

  // A drift is shown on its way: the frame after it is an empty sky.
  const ending = plan.fall ? { ...lastFrame(plan), puff: 0.35 } : at('drift', 0.55)
  const inAir = { ...still, x: ledgeScene.airX, y: ledgeScene.ledgeY }

  return plan.result.suspended
    ? [
        { ...inAir, phase: 'hang', held: true, worker: 'holding' },
        { ...inAir, phase: 'release', held: false, worker: 'released' },
        ending,
      ]
    : [edgeFrame, { ...inAir, phase: 'notice', held: false, worker: 'ignoring' }, ending]
}

const whole = new Intl.NumberFormat('en-US', { maximumFractionDigits: 0 })
const exact = new Intl.NumberFormat('en-US', { maximumFractionDigits: 2 })
const tenths = new Intl.NumberFormat('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 1 })

/** A span of milliseconds as it reads: "450 ms", "3 s", "2.02 s", "200 s". */
export function formatDuration(milliseconds: number): string {
  if (milliseconds < 1000) {
    return `${whole.format(milliseconds)} ms`
  }
  const seconds = milliseconds / 1000
  return `${seconds >= 100 ? whole.format(seconds) : exact.format(seconds)} s`
}

/** The time left on a countdown: tenths of a second while they matter. */
export function formatCountdown(milliseconds: number): string {
  const seconds = Math.max(0, milliseconds) / 1000
  return `${seconds >= 100 ? whole.format(seconds) : tenths.format(seconds)} s`
}

/** A weight in kilograms: "1,000 kg". */
export const formatWeight = (kilograms: number): string => `${exact.format(kilograms)} kg`

/** A plain number of the settings: "980", "9.81". */
export const formatNumber = (value: number): string => exact.format(value)
