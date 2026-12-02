import type { CadSettings, CadState, SimulationResult } from '@/components/apps/cad/cad-schemas'
import { defineMockActions } from '../apps'

/**
 * The one action of the mock LooneyCAD: a drop off the ledge, by the rules of the real application
 * (Apps.Cad/src/LedgeSimulation.cs) in a few lines. The worker holds a part whose kind is on its list and that
 * weighs enough, for its hang time; then, or at once, the part falls where there is gravity and drifts off where
 * there is none. So a run of the mock Director (hang-time, gravity-on) changes the next drop as the real one does.
 */

/** What LooneyCAD knows of its parts: the table of Apps.Cad/src/PartCatalog.cs. Any other part is light and other. */
const parts: Record<string, { kind: string; weightKg: number }> = {
  'anvil-1t': { kind: 'anvil', weightKg: 1000 },
  'anvil-10t': { kind: 'anvil', weightKg: 10_000 },
  'anvil-100t': { kind: 'anvil', weightKg: 100_000 },
  'grand-piano': { kind: 'piano', weightKg: 480 },
  safe: { kind: 'safe', weightKg: 900 },
  // Just add water. Until then it is a pebble in a box.
  'dehydrated-boulder': { kind: 'boulder', weightKg: 2 },
}

/** The ledge is 20 meters high: the height is half the gravity times the square of the time. */
const ledgeHeightMeters = 20
/** A fall of ages still fits the application's 32 bits. */
const longestFallMs = 2_147_483_647
/** How many drops of a session a tenant keeps. */
const keptSimulations = 5

/** The four verdicts of the application, word for word. */
export const mockVerdicts = {
  heldThenFell: 'The worker held it over the ledge, then let go. Gravity did the rest.',
  heldThenDrifted: 'The worker held it over the ledge, then let go. Nothing pulled, so it drifted off.',
  fellAtOnce: 'The worker took no notice of it. It fell at once, like in a physics book.',
  driftedAtOnce: 'The worker took no notice of it, and nothing pulled. It drifted off the ledge.',
} as const

/** A drop of a part with the tenant's settings of the moment. */
export function mockDrop(name: string, settings: CadSettings): SimulationResult {
  const part = Object.hasOwn(parts, name) ? parts[name]! : { kind: 'other', weightKg: 1 }
  const scan = settings.job?.scan

  const suspended =
    scan?.objects !== undefined && scan.objects.includes(part.kind) && part.weightKg >= (scan.minWeightKg ?? 0)
  const gravity = settings.simulation?.gravity ?? 0
  const falls = gravity > 0

  return {
    part: name,
    kind: part.kind,
    weightKg: part.weightKg,
    suspended,
    hangTimeMs: suspended ? Math.max(0, settings.job?.suspend?.hangTimeMs ?? 0) : 0,
    falls,
    ...(falls
      ? { fallMs: Math.min(longestFallMs, Math.round(Math.sqrt((2 * ledgeHeightMeters) / gravity) * 1000)) }
      : {}),
    drawing: {
      ...(settings.rendering?.style === undefined ? {} : { style: settings.rendering.style }),
      outlines: settings.rendering?.outlines ?? false,
      speedLines: settings.rendering?.speedLines ?? false,
    },
    verdict: suspended
      ? falls
        ? mockVerdicts.heldThenFell
        : mockVerdicts.heldThenDrifted
      : falls
        ? mockVerdicts.fellAtOnce
        : mockVerdicts.driftedAtOnce,
  }
}

export default defineMockActions<CadSettings, CadState>('cad', {
  simulations: ({ settings, state, body, done, invalid }) => {
    // The part of the list, not the text that came: an exact match, as the application asks.
    const part = (settings.catalogParts ?? []).find((entry) => entry === body.part)
    if (part === undefined) {
      return invalid("A simulation takes a part: one of catalogParts of this tenant's settings.")
    }

    const result = mockDrop(part, settings)
    return done(result, {
      ...state,
      simulations: [...(state.simulations ?? []).slice(-(keptSimulations - 1)), result],
    })
  },
})
