import { z } from 'zod'
import { appNames } from '@/utils/apps'
import { isoTime, stageScopeSchema } from './app-schemas'

/**
 * The contract of the Director (spec 4.1 to 4.3) as Zod schemas, which are also the only source of the TypeScript
 * types: the catalog of scenarios as it will be played, the stage, and a run with the record of every write.
 */

/** A call of the platform as a visitor sees it: never a header. `path` is below the API's base, without `/api`. */
export const writeRequestSchema = z.object({
  method: z.string(),
  path: z.string(),
  contentType: z.string().nullable(),
  body: z.unknown(),
})
export type WriteRequest = z.infer<typeof writeRequestSchema>

export const stepOutcomes = ['Accepted', 'Refused'] as const
export const stepOutcomeSchema = z.enum(stepOutcomes)
export type StepOutcome = z.infer<typeof stepOutcomeSchema>

/**
 * What the applications must show for a step: the values at paths of a tenant's `settings` (or `status`) before and
 * after, with the same paths in both. `unchanged` are tenants of the application that keep their values.
 */
export const effectSchema = z.object({
  app: z.enum(appNames),
  tenants: z.array(z.string()),
  baseline: z.record(z.string(), z.unknown()),
  expect: z.record(z.string(), z.unknown()),
  unchanged: z.array(z.string()),
  note: z.string(),
})
export type ScenarioEffect = z.infer<typeof effectSchema>

/** A step with the exact calls of its write. A Refused step has no restore and no effects. */
export const scenarioStepSchema = z.object({
  id: z.string(),
  title: z.string(),
  explain: z.string(),
  outcome: stepOutcomeSchema,
  apply: writeRequestSchema,
  restore: writeRequestSchema.nullable(),
  effects: z.array(effectSchema),
})
export type ScenarioStep = z.infer<typeof scenarioStepSchema>

/** A page of the admin UI that fits the scenario: a path below `{adminUrl}/{organization}/{project}/{view}/`. */
export const adminEntrySchema = z.object({ label: z.string(), path: z.string() })
export type AdminEntry = z.infer<typeof adminEntrySchema>

/** A scenario of the catalog. `unavailable` says in words why it cannot be started, and is null while it can. */
export const scenarioSchema = z.object({
  id: z.string(),
  title: z.string(),
  teaser: z.string(),
  story: z.string(),
  level: z.string(),
  summary: z.string(),
  holdSeconds: z.number(),
  available: z.boolean(),
  unavailable: z.string().nullable(),
  steps: z.array(scenarioStepSchema),
  admin: z.array(adminEntrySchema),
})
export type Scenario = z.infer<typeof scenarioSchema>

/** GET /api/scenarios: the catalog in its order; the first scenario is the one the wizard plays. */
export const scenariosAnswerSchema = z.object({
  stage: stageScopeSchema,
  scenarios: z.array(scenarioSchema),
  now: isoTime,
})
export type ScenariosAnswer = z.infer<typeof scenariosAnswerSchema>

/** What came back for a write. A status of 0 says that no answer came. `message` is only the 409 of a Refused step. */
export const writeResponseSchema = z.object({
  status: z.number(),
  code: z.string().nullable(),
  message: z.string().nullable(),
})

/** The record of a write of a run: what was sent, what came back at the last attempt, and how long that took. */
export const writeRecordSchema = z.object({
  request: writeRequestSchema,
  response: writeResponseSchema,
  durationMs: z.number(),
  attempts: z.number(),
  version: z.number().nullable(),
  at: isoTime,
})
export type WriteRecord = z.infer<typeof writeRecordSchema>

export const stepStates = ['Pending', 'Sending', 'Done', 'Failed'] as const
export const stepStateSchema = z.enum(stepStates)
export type StepState = z.infer<typeof stepStateSchema>

/** A step of a run. Done for a Refused step means that the platform refused it, as it should. */
export const runStepSchema = z.object({
  id: z.string(),
  outcome: stepOutcomeSchema,
  state: stepStateSchema,
  apply: writeRecordSchema.nullable(),
  restore: writeRecordSchema.nullable(),
})
export type RunStep = z.infer<typeof runStepSchema>

export const runStates = ['Applying', 'Applied', 'Restoring', 'Restored', 'Failed'] as const
export const runStateSchema = z.enum(runStates)
export type RunState = z.infer<typeof runStateSchema>

/** Why a run failed: the step (null when it was not a step), a code and a fixed text of the Director. */
export const runErrorSchema = z.object({
  step: z.string().nullable(),
  code: z.string(),
  message: z.string(),
})

/**
 * A run as the SPA follows it. Whose run it is, is not part of it: the SPA keeps the id that its own start returned.
 * `restoring` is true while restores are on their way.
 */
export const runSchema = z.object({
  id: z.string(),
  scenario: z.string(),
  state: runStateSchema,
  restoring: z.boolean(),
  startedAt: isoTime,
  appliedAt: isoTime.nullable(),
  restoresAt: isoTime.nullable(),
  restoredAt: isoTime.nullable(),
  error: runErrorSchema.nullable(),
  steps: z.array(runStepSchema),
})
export type RunView = z.infer<typeof runSchema>

export const stageStates = ['Preparing', 'Free', 'Busy'] as const
export const stageStateSchema = z.enum(stageStates)
export type StageState = z.infer<typeof stageStateSchema>

/**
 * GET /api/stage. `live` is true while the stage is Busy or Preparing, and until a minute after. A run leaves `run`
 * when it ended and is then the first of `recent` (five runs, the newest first).
 */
export const stageSchema = z.object({
  state: stageStateSchema,
  live: z.boolean(),
  run: runSchema.nullable(),
  recent: z.array(runSchema),
  now: isoTime,
})
export type StageView = z.infer<typeof stageSchema>

/** GET / of the Director. */
export const directorRootSchema = z.object({ app: z.string(), version: z.string() })
export type DirectorRoot = z.infer<typeof directorRootSchema>

/** The codes of the Director's problems. */
export const directorErrorCodes = {
  unauthorized: 'Unauthorized',
  invalidInput: 'InvalidInput',
  scenarioNotFound: 'ScenarioNotFound',
  stageBusy: 'StageBusy',
  scenarioUnavailable: 'ScenarioUnavailable',
  platformUnavailable: 'PlatformUnavailable',
  tooSoon: 'TooSoon',
  visitorLimit: 'VisitorLimit',
  scenarioLimit: 'ScenarioLimit',
  dailyLimit: 'DailyLimit',
  notYours: 'NotYours',
  runNotApplied: 'RunNotApplied',
  rateLimited: 'RateLimited',
} as const
