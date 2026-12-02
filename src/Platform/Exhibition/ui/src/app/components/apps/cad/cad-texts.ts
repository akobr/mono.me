import type { LedgeFrame } from './cad-simulation'
import type { SimulationResult } from './cad-schemas'
import { formatDuration, formatNumber, formatWeight } from './cad-simulation'

/**
 * Every text of LooneyCAD's page, and what the page knows of a part by its name: a friendly label and which drawing
 * stands for it. The kind and the weight of a part are the application's own, so they come only with a result.
 */

/** The drawings of the parts. A part that the page does not know is a crate. */
export type PartDrawing = 'anvil' | 'piano' | 'safe' | 'boulder' | 'crate'

export interface PartInfo {
  label: string
  drawing: PartDrawing
  /** How big the drawing is on the ledge; the hundred-ton anvil is the biggest. */
  scale: number
  /** What is painted on the part. */
  mark?: string
}

const knownParts: Record<string, PartInfo> = {
  'anvil-1t': { label: 'One-ton anvil', drawing: 'anvil', scale: 0.78, mark: '1 T' },
  'anvil-10t': { label: 'Ten-ton anvil', drawing: 'anvil', scale: 1, mark: '10 T' },
  'anvil-100t': { label: 'Hundred-ton anvil', drawing: 'anvil', scale: 1.24, mark: '100 T' },
  'grand-piano': { label: 'Grand piano', drawing: 'piano', scale: 1 },
  safe: { label: 'Safe', drawing: 'safe', scale: 1 },
  'dehydrated-boulder': { label: 'Dehydrated boulder', drawing: 'boulder', scale: 1 },
}

/** How tall each drawing is at scale 1, in the units of the scene: where the worker's claw takes hold. */
export const drawingHeights: Record<PartDrawing, number> = { anvil: 44, piano: 47, safe: 56, boulder: 18, crate: 44 }

/** What the page knows of a part of the catalog. An unknown part keeps its name and is drawn as a crate. */
export function partInfo(name: string): PartInfo {
  return Object.hasOwn(knownParts, name) ? knownParts[name]! : { label: name, drawing: 'crate', scale: 1 }
}

/** The only style this page can draw. Any other, or none, is drawn plain. */
export const celShaded = 'cel-shaded'

/** How the scene is drawn: what `rendering` of the tenant, or `drawing` of a result, comes to on this page. */
export interface LedgeLook {
  /** The style as the configuration names it. */
  style?: string
  /** The flat light and shade of a cel-shaded cartoon. */
  cel: boolean
  outlines: boolean
  speedLines: boolean
}

/** The look of the scene from `rendering` of the settings or `drawing` of a result. Nothing said is nothing drawn. */
export function lookOf(drawing: { style?: string; outlines?: boolean; speedLines?: boolean } | undefined): LedgeLook {
  return {
    style: drawing?.style,
    cel: drawing?.style === celShaded,
    outlines: drawing?.outlines ?? false,
    speedLines: drawing?.speedLines ?? false,
  }
}

/** A list in a sentence: "an anvil", "anvil or piano", "anvil, piano, safe or boulder". */
export function listOf(items: readonly string[], last = 'or'): string {
  return items.length < 2 ? items.join('') : `${items.slice(0, -1).join(', ')} ${last} ${items.at(-1)}`
}

/** What happened to a part, in a few words: for the list of the last drops and the line under the verdict. */
export function outcomeOf(result: SimulationResult): { held: string; end: string } {
  return {
    held: result.suspended ? `Held for ${formatDuration(result.hangTimeMs)}` : 'Not held',
    end: result.falls
      ? result.fallMs === undefined
        ? 'Fell'
        : `Fell in ${formatDuration(result.fallMs)}`
      : 'Drifted off',
  }
}

// Literal names: the icon bundle is built by scanning the source.
const gearIcons: Record<string, string> = {
  helmet: 'i-lucide-hard-hat',
  umbrella: 'i-lucide-umbrella',
  parachute: 'i-lucide-wind',
  "tiny 'help' sign": 'i-lucide-signpost',
}

/** The icon of a piece of safety gear; a shield for gear that the page does not know. */
export const gearIcon = (gear: string): string =>
  Object.hasOwn(gearIcons, gear) ? gearIcons[gear]! : 'i-lucide-shield-check'

export const cadTexts = {
  ledge: {
    title: 'The ledge',
    lead: 'Pick a part and drop it off the ledge. The configuration decides the rest.',
    pick: 'Pick a part',
    catalog: 'The catalog of this tenant:',
    noParts: 'The catalog of this tenant is empty, so there is nothing to drop.',
    /** Under a part that was dropped before: what the application said it is. */
    known: (result: Pick<SimulationResult, 'kind' | 'weightKg'>) => `${result.kind}, ${formatWeight(result.weightKg)}`,
    weighs: 'A part says what it is and what it weighs once it was dropped.',
    drop: 'Drop it',
    skip: 'Skip to the end',
    decides: {
      heading: 'What decides a drop',
      holds: 'Whether the worker holds it',
      long: 'For how long',
      falls: 'Whether it then falls',
      drawn: 'How the scene is drawn',
    },
  },
  dials: {
    gravity: {
      label: 'Gravity',
      unit: 'm/s²',
      off: 'Off: a part drifts away',
      on: 'On: a part falls',
      missing: 'Not set: a part drifts away',
    },
    hang: {
      label: 'Hang time',
      note: 'How long the worker holds a part',
      missing: 'The worker has no hang time',
    },
  },
  scene: {
    /** The accessible names of the scene. */
    empty: 'A mesa with a ledge. Nothing waits on the ledge, and the worker stands by.',
    idle: (part: string) => `A mesa with a ledge. The ${part} waits on the ledge, and the worker stands by.`,
    asking: (part: string) => `The ${part} sits at the edge of the ledge.`,
    playing: (part: string) => `The ${part} is off the ledge. The outcome follows below.`,
    ended: (part: string, end: string) => `The ${part} left the ledge. ${end}.`,
    drawn: {
      cel: 'cel-shaded',
      plain: 'plain',
      /** Why the scene is plain: another style than the one this page knows, or none. */
      other: (style: string) => `this page draws only ${celShaded}, and the style is "${style}"`,
      none: 'the tenant names no style',
      outlines: { on: 'with outlines', off: 'without outlines' },
      speedLines: { on: 'with speed lines', off: 'without speed lines' },
    },
  },
  /** The small sign in the scene while a drop plays. */
  sign: {
    edge: 'Asking LooneyCAD',
    step: 'Off the ledge',
    hang: 'The worker holds it',
    notice: 'The worker takes no notice',
    release: 'The worker lets go',
    fall: 'Falling',
    landed: 'Landed',
    drift: 'Nothing pulls. It drifts off.',
    gone: 'Gone',
  } satisfies Partial<Record<LedgeFrame['phase'], string>>,
  /** The captions of the three still frames. */
  stills: {
    label: 'The drop in three pictures',
    picture: (number: number) => `Picture ${number} of 3`,
    holds: (time: string) => `The worker holds it for ${time}.`,
    letsGo: 'Then the worker lets go.',
    offTheLedge: 'The part goes off the ledge.',
    noNotice: 'The worker takes no notice.',
    falls: (time?: string) =>
      time === undefined ? 'It falls to the canyon floor.' : `It falls for ${time} and lands.`,
    drifts: 'Nothing pulls. It drifts off.',
  },
  verdict: {
    heading: 'LooneyCAD says',
    empty: 'Nothing dropped yet. Pick a part and let it go.',
    asking: 'Asking LooneyCAD what happens.',
    playing: 'The simulation is playing.',
    /** A time that the scene played shorter than it is. */
    shortened: (what: 'hang' | 'fall', real: string, shown: string) =>
      `The ${what} is ${real} in the simulation. The scene shows it in ${shown}.`,
  },
  inactive: {
    title: 'No drops right now',
    refuses: (status: string) =>
      `LooneyCAD drops nothing for this tenant while it is ${status.toLowerCase()}. With this configuration it would do this:`,
    parts: 'The parts it would take',
  },
  history: {
    heading: 'The last five drops',
    empty: 'No drops yet in this session.',
    airborne: 'In the air',
    again: 'Play again',
    againOf: (part: string, held: string, end: string) => `Play again: ${part}. ${held}. ${end}.`,
  },
  worker: {
    title: 'The worker',
    lead: 'GravitySuspensionWorker, the JobInstance of this tenant. It decides what hangs, and for how long.',
    missing:
      'LooneyCAD has not read the JobInstance of the worker. Until it does, nobody holds anything over this ledge.',
    scans: 'Scans for',
    minWeight: 'Weighing at least',
    interval: 'Looks every',
    holds: 'Holds for',
    until: 'Or until',
    onTimeout: 'When the time is up',
    nothing: 'nothing',
  },
  physics: {
    title: 'Physics',
    lead: 'What pulls on a part, and from when.',
    missing: 'The configuration of this tenant says nothing about physics.',
    gravity: 'Gravity of the simulation',
    policy: 'Gravity, by policy',
    delay: 'Gravity waits for',
    delayNote: 'The delay of the Department. The worker binds its hang time to it.',
    units: 'Units',
    unitsNote: 'The simulation counts in meters all the same.',
    friction: 'Friction',
    integrity: 'Structural integrity',
    on: 'on',
    off: 'off',
  },
  inventory: {
    title: 'Anvil stock',
    lead: 'What the warehouse of the Department holds.',
    missing: 'The configuration of this tenant says nothing about an inventory.',
    stock: 'In stock',
    reorder: 'Reorder at',
    tons: (value: string) => `${value} t`,
    meter: 'Anvil stock against the reorder level',
    meterText: (stock: string, reorder: string) => `${stock} in stock, reorder at ${reorder}`,
    fine: 'Well stocked. Nobody orders anvils today.',
    low: 'At the reorder level. Time to order anvils.',
    marker: 'reorder',
  },
  safety: {
    title: 'Safety gear',
    lead: 'What a person wears near the ledge.',
    missing: 'The configuration of this tenant says nothing about safety.',
    hazard: 'Hazard level',
    gear: 'Mandatory gear',
    none: 'None. Good luck.',
  },
  decidedBy: 'Decided by',
  changed: 'changed',
  was: (old: string) => `was ${old}`,
  notSet: 'not set',
} as const

/** The gravity of the simulation with its unit: "0 m/s²", "9.81 m/s²". */
export const gravityText = (gravity: number): string => `${formatNumber(gravity)} ${cadTexts.dials.gravity.unit}`

/** What a gravity does to a part, in a few words. None, and one below zero, pull nothing: the application's rule. */
export function gravityNote(gravity: number | undefined): string {
  const texts = cadTexts.dials.gravity
  return gravity === undefined ? texts.missing : gravity > 0 ? texts.on : texts.off
}

/** The anvil stock against its reorder level, as the bar draws it. */
export interface StockLevel {
  stock: number
  reorder: number
  /** The right end of the bar: the larger of the two, and never nothing. */
  max: number
  stockPercent: number
  reorderPercent: number
  /** The stock is at the reorder level or under it. */
  low: boolean
}

/** The bar of the inventory. Undefined while either number is missing or is no amount. */
export function stockOf(
  inventory: { anvilStockTons?: number; reorderAtTons?: number } | undefined,
): StockLevel | undefined {
  const stock = inventory?.anvilStockTons
  const reorder = inventory?.reorderAtTons
  if (stock === undefined || reorder === undefined || !(stock >= 0) || !(reorder >= 0)) {
    return undefined
  }
  if (!Number.isFinite(stock) || !Number.isFinite(reorder)) {
    return undefined
  }

  const max = Math.max(stock, reorder, 1)
  return {
    stock,
    reorder,
    max,
    stockPercent: (stock / max) * 100,
    reorderPercent: (reorder / max) * 100,
    low: stock <= reorder,
  }
}

/** How the scene is drawn, in one line: "cel-shaded, with outlines, with speed lines". */
export function drawnLine(look: { style?: string; outlines: boolean; speedLines: boolean }): string {
  const texts = cadTexts.scene.drawn
  const style =
    look.style === celShaded
      ? texts.cel
      : `${texts.plain} (${look.style === undefined ? texts.none : texts.other(look.style)})`

  return [
    style,
    look.outlines ? texts.outlines.on : texts.outlines.off,
    look.speedLines ? texts.speedLines.on : texts.speedLines.off,
  ].join(', ')
}

/**
 * What the worker would do with a part, in one sentence, from the settings alone: for a tenant that takes no work
 * now, and for the cards.
 */
export function forecastOf(settings: {
  job?: { scan?: { objects?: readonly string[]; minWeightKg?: number }; suspend?: { hangTimeMs?: number } }
  simulation?: { gravity?: number }
}): string {
  const kinds = settings.job?.scan?.objects ?? []
  const weight = settings.job?.scan?.minWeightKg
  const hang = settings.job?.suspend?.hangTimeMs
  const falls = (settings.simulation?.gravity ?? 0) > 0

  const end = falls ? 'Then gravity takes the part.' : 'Then the part drifts off, because nothing pulls.'
  if (kinds.length === 0) {
    return `The worker holds nothing. ${falls ? 'A part falls at once.' : 'A part drifts off at once, because nothing pulls.'}`
  }

  const what = `The worker holds ${prefixed(listOf(kinds))}${weight === undefined ? '' : ` of ${formatWeight(weight)} or more`}`
  return `${what} for ${hang === undefined ? 'no time at all' : formatDuration(hang)}, then lets go. ${end}`
}

/** "an anvil, piano or safe": the article of the first word. */
function prefixed(list: string): string {
  return `${/^[aeiou]/i.test(list) ? 'an' : 'a'} ${list}`
}
