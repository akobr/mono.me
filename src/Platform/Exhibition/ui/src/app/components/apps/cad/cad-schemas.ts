import { z } from 'zod'
import { commonSettingsShape, sessionStateShape } from '@/api/app-schemas'

/**
 * The contract of the CAD application (spec 3.5) as Zod schemas: what LooneyCAD makes of a tenant's configuration
 * and of the JobInstance of its worker, what a visitor did in a tenant, and what a simulation answers. Every member
 * but the catalog of parts is absent, never null, where the documents do not have it.
 */

/** `cad.simulation` of the tenant. The gravity may have a fraction: 0 at the baseline, 9.81 with gravity on. */
export const cadSimulationSettingsSchema = z.object({
  gravity: z.number().optional(),
  friction: z.boolean().optional(),
  structuralIntegrity: z.string().optional(),
  looseObjectScan: z.boolean().optional(),
  ledgeDetectionCm: z.number().optional(),
})

/** `cad.rendering` of the tenant: how the scene of the ledge is drawn. */
export const cadRenderingSettingsSchema = z.object({
  engine: z.string().optional(),
  maxSamples: z.number().optional(),
  outlines: z.boolean().optional(),
  style: z.string().optional(),
  speedLines: z.boolean().optional(),
})

/**
 * `job` of the tenant's JobInstance of the GravitySuspensionWorker, which is a document of its own. The whole
 * member is absent while the application has not read that document: then nothing is held.
 */
export const cadJobSettingsSchema = z.object({
  scan: z
    .object({
      /** The kinds of object that the worker holds. */
      objects: z.array(z.string()).optional(),
      minWeightKg: z.number().optional(),
      intervalSeconds: z.number().optional(),
    })
    .optional(),
  suspend: z
    .object({
      until: z.string().optional(),
      /** How long a held part hangs. Bound to `physics.gravityDelayMs` of the Department. */
      hangTimeMs: z.number().optional(),
    })
    .optional(),
  onTimeout: z.string().optional(),
})
export type CadJobSettings = z.infer<typeof cadJobSettingsSchema>

export const cadSettingsSchema = z.object({
  ...commonSettingsShape,
  units: z.string().optional(),
  precisionMm: z.number().optional(),
  simulation: cadSimulationSettingsSchema.optional(),
  rendering: cadRenderingSettingsSchema.optional(),
  exportFormats: z.array(z.string()).optional(),
  /** Always a list: a simulation takes its part from it. Empty without one in the document. */
  catalogParts: z.array(z.string()),
  projects: z.array(z.string()).optional(),
  collaboration: z.object({ maxEditors: z.number().optional() }).optional(),
  /** `physics` of the Department. The gravity here is a word ("optional"), not a number. */
  physics: z.object({ gravity: z.string().optional(), gravityDelayMs: z.number().optional() }).optional(),
  inventory: z.object({ anvilStockTons: z.number().optional(), reorderAtTons: z.number().optional() }).optional(),
  safety: z.object({ hazardLevel: z.string().optional(), mandatoryGear: z.array(z.string()).optional() }).optional(),
  job: cadJobSettingsSchema.optional(),
})
export type CadSettings = z.infer<typeof cadSettingsSchema>

/** How a simulation is drawn, from `cad.rendering` at the time of the drop. */
export const cadDrawingSchema = z.object({
  style: z.string().optional(),
  outlines: z.boolean(),
  speedLines: z.boolean(),
})
export type CadDrawing = z.infer<typeof cadDrawingSchema>

/**
 * The result of `simulations`: what happened to a part that was dropped off the ledge. `hangTimeMs` is 0 for a part
 * that the worker did not hold; `fallMs` is there only when the part falls. The application answers at once and
 * never waits: the page plays the times.
 */
export const simulationResultSchema = z.object({
  part: z.string(),
  /** `anvil`, `piano`, `safe`, `boulder` or `other`: what the worker's scan asks. */
  kind: z.string(),
  weightKg: z.number(),
  suspended: z.boolean(),
  hangTimeMs: z.number(),
  falls: z.boolean(),
  fallMs: z.number().optional(),
  drawing: cadDrawingSchema,
  /** One of four fixed sentences of the application. */
  verdict: z.string(),
})
export type SimulationResult = z.infer<typeof simulationResultSchema>

/** The last five simulations of the session in the tenant, the oldest first, each as it was answered. */
export const cadStateSchema = z.object({ ...sessionStateShape, simulations: z.array(simulationResultSchema) })
export type CadState = z.infer<typeof cadStateSchema>

/** The name of the one action, as the route of the application has it. */
export const cadActions = { simulations: 'simulations' } as const
