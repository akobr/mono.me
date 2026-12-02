import { z } from 'zod'

/**
 * The contract of the four application backends (spec 3.1 and 3.2) as Zod schemas, which are also the only source of
 * the TypeScript types. Objects of a fixed shape drop members they do not know, so a backend may add one; `settings`,
 * `state` and the result of an action are open, and each application's page types them with its own schema.
 */

/** A time of a backend: UTC in ISO 8601, with or without a fraction. */
export const isoTime = z.string().refine((value) => !Number.isNaN(Date.parse(value)), 'not a time')

/** The status of an AppUsage. Only an Active tenant takes actions. */
export const tenantStatuses = ['Active', 'Disabled', 'Scheduled', 'Expired'] as const
export const tenantStatusSchema = z.enum(tenantStatuses)
export type TenantStatus = z.infer<typeof tenantStatusSchema>

/** Why a read of the platform failed: one of the application's four codes and its fixed text. */
export const readErrorSchema = z.object({ code: z.string(), message: z.string() })

/**
 * How the application read the tenant's configuration. `stale` with an `error` is the last good snapshot after a
 * failed read; an `error` without a `version` is a tenant that was never read, and it has no settings.
 */
export const readSchema = z.object({
  version: z.number().nullable(),
  etag: z.string().nullable(),
  readAt: isoTime.nullable(),
  stale: z.boolean(),
  error: readErrorSchema.nullable(),
})
export type ReadView = z.infer<typeof readSchema>

/** The Application of the tenant. It has an url, a workspace or a license server; the others are absent. */
export const applicationSettingsSchema = z.object({
  name: z.string().optional(),
  version: z.string().optional(),
  url: z.string().optional(),
  workspace: z.string().optional(),
  licenseServer: z.string().optional(),
})

/** The brand of the tenant's Company. The backend sends `#RRGGBB` only; `brandFill` checks it again. */
export const brandingSettingsSchema = z.object({
  primaryColor: z.string(),
  tagline: z.string().optional(),
})

export const supportSettingsSchema = z.object({
  tier: z.string().optional(),
  responseMinutes: z.number().optional(),
})

/**
 * The settings every application has. An application's own schema starts from this shape:
 *
 *   export const crmSettingsSchema = z.object({ ...commonSettingsShape, tickets: ticketsSchema, seats: z.number().optional() })
 */
export const commonSettingsShape = {
  application: applicationSettingsSchema,
  branding: brandingSettingsSchema,
  support: supportSettingsSchema,
  features: z.array(z.string()),
}

/** The common settings with whatever else the application made of its configuration. */
export const commonSettingsSchema = z.looseObject(commonSettingsShape)
export type CommonSettings = z.infer<typeof commonSettingsSchema>

/**
 * The visitor's state in a tenant. `startedAt` is null until the first action of the session there. An
 * application's own schema starts from this shape:
 *
 *   export const crmStateSchema = z.object({ ...sessionStateShape, tickets: z.array(ticketSchema) })
 */
export const sessionStateShape = { startedAt: isoTime.nullable() }
export const sessionStateSchema = z.looseObject(sessionStateShape)
export type SessionState = z.infer<typeof sessionStateSchema>

/** A tenant, one shape for the four applications. Without a snapshot it has `read.error` and no `settings`. */
export const tenantSchema = z.object({
  key: z.string(),
  company: z.string(),
  application: z.string(),
  department: z.string(),
  title: z.string().nullable(),
  status: tenantStatusSchema,
  labels: z.array(z.string()),
  read: readSchema,
  settings: commonSettingsSchema.optional(),
  state: sessionStateSchema,
})
export type TenantView = z.infer<typeof tenantSchema>

/** A tenant with the settings and the state of one application's own schemas. */
export type TypedTenant<TSettings, TState> = Omit<TenantView, 'settings' | 'state'> & {
  settings?: TSettings
  state: TState
}

/** GET /api/tenants. `live`: the stage is live as the Director says it, so the application reads at its fast pace. */
export const tenantsAnswerSchema = z.object({
  tenants: z.array(tenantSchema),
  live: z.boolean(),
  now: isoTime,
})
export type TenantsAnswer = z.infer<typeof tenantsAnswerSchema>

/** GET /: answered without a read of the platform, so it wakes a sleeping application. */
export const appRootSchema = z.object({
  app: z.string(),
  solution: z.string().optional(),
  version: z.string(),
})
export type AppRoot = z.infer<typeof appRootSchema>

/** Where the stage is: the applications and the Director both name it. */
export const stageScopeSchema = z.object({
  organization: z.string(),
  project: z.string(),
  view: z.string(),
})
export type StageScope = z.infer<typeof stageScopeSchema>

/**
 * GET /api/app: the application, its Solution as the platform describes it, where it reads and how often.
 * `choices` are the fixed lists an application publishes (the canned messages of social); absent without any.
 */
export const appAnswerSchema = z.object({
  app: z.string(),
  solution: z.object({
    key: z.string(),
    title: z.string().nullable(),
    description: z.string().nullable(),
    values: z.unknown(),
  }),
  stage: stageScopeSchema,
  refresh: z.object({
    live: z.boolean(),
    liveConfigurationSeconds: z.number(),
    idleConfigurationSeconds: z.number(),
  }),
  choices: z.record(z.string(), z.unknown()).optional(),
  now: isoTime,
})
export type AppAnswer = z.infer<typeof appAnswerSchema>

/** GET /api/tenants/{key}/configuration: the resolved document as the application read it. */
export const configurationAnswerSchema = z.object({
  key: z.string(),
  version: z.number(),
  etag: z.string().nullable(),
  readAt: isoTime,
  stale: z.boolean(),
  content: z.unknown(),
  now: isoTime,
})
export type ConfigurationAnswer = z.infer<typeof configurationAnswerSchema>

/**
 * The answer of an action. A refusal is no error: the configuration said no (a quota, a feature that is off). Both
 * carry the visitor's state in the tenant after the action.
 */
export const actionAnswerSchema = z.discriminatedUnion('outcome', [
  z.object({ outcome: z.literal('Done'), result: z.unknown(), state: sessionStateSchema, now: isoTime }),
  z.object({ outcome: z.literal('Refused'), reason: z.string(), state: sessionStateSchema, now: isoTime }),
])
export type ActionAnswer = z.infer<typeof actionAnswerSchema>

/** The codes of the applications' problems. */
export const appErrorCodes = {
  tenantNotFound: 'TenantNotFound',
  tenantInactive: 'TenantInactive',
  invalidInput: 'InvalidInput',
  platformUnavailable: 'PlatformUnavailable',
  rateLimited: 'RateLimited',
} as const
