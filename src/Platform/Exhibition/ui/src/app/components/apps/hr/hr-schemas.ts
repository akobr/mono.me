import { z } from 'zod'
import { commonSettingsShape, sessionStateShape } from '@/api/app-schemas'

/**
 * The contract of the application "hr" (spec 3.4): what ToonDayHR and HammockHR make of a tenant's configuration,
 * what a visitor did in a tenant, and what the two actions answer. A setting that the configuration does not have
 * is absent, so every such member is optional: a schema that does not fit hides the whole application.
 */

/** hr.leave: the base days of the Solution, the bonus days of the Application or AppUsage, and their total. */
const leaveSchema = z.object({
  baseDays: z.number().optional(),
  bonusDays: z.number().optional(),
  totalDays: z.number().optional(),
  carryOver: z.boolean().optional(),
})

/** hr.payroll. Only HammockHR says how a bonus arrives. */
const payrollSchema = z.object({
  cycle: z.string().optional(),
  payday: z.number().optional(),
  currency: z.string().optional(),
  bonusDelivery: z.string().optional(),
})

const reviewsSchema = z.object({ frequency: z.string().optional() })

/** hr.onboarding. The days may be a fraction: HammockHR takes half a day. */
const onboardingSchema = z.object({
  checklist: z.array(z.string()),
  durationDays: z.number().optional(),
})

/** hr.survivalTracking, of ToonDayHR only: how many lives an employee has, and when the channel hears of a loss. */
const survivalSchema = z.object({
  enabled: z.boolean().optional(),
  livesPerEmployee: z.number().optional(),
  resetCycle: z.string().optional(),
  alertAfterLosses: z.number().optional(),
  alertChannel: z.string().optional(),
})

/** hr.reconstitution, of ToonDayHR only: how an employee is put back together, and how often a day. */
const reconstitutionSchema = z.object({
  methods: z.array(z.string()),
  maxPerDay: z.number().optional(),
  requiresForm: z.string().optional(),
})

/** hr.relocation, of HammockHR only. */
const relocationSchema = z.object({
  package: z.string().optional(),
  includes: z.array(z.string()),
  quarterlyTarget: z.number().optional(),
})

/** hr.dressCode, of HammockHR only. */
const dressCodeSchema = z.object({
  default: z.string().optional(),
  neckties: z.string().optional(),
  shoes: z.string().optional(),
})

export const hrSettingsSchema = z.object({
  ...commonSettingsShape,
  leave: leaveSchema,
  payroll: payrollSchema,
  reviews: reviewsSchema,
  onboarding: onboardingSchema,
  survival: survivalSchema.optional(),
  reconstitution: reconstitutionSchema.optional(),
  relocation: relocationSchema.optional(),
  dressCode: dressCodeSchema.optional(),
  riskProfile: z.string().optional(),
  seats: z.number().optional(),
})
export type HrSettings = z.infer<typeof hrSettingsSchema>

/** An employee of a tenant's roster. The name and the role are fixed in the application; the counts are the visitor's. */
const employeeSchema = z.object({
  id: z.string(),
  name: z.string(),
  role: z.string(),
  livesLost: z.number(),
  leaveDaysTaken: z.number(),
})
export type HrEmployee = z.infer<typeof employeeSchema>

/** The roster of four, also before the first action, and how many employees were put back together this session. */
export const hrStateSchema = z.object({
  ...sessionStateShape,
  employees: z.array(employeeSchema),
  reconstitutionsToday: z.number(),
})
export type HrState = z.infer<typeof hrStateSchema>

/**
 * The result of POST …/incidents. The channel comes only with an alert; the method and the form only where the
 * tenant's configuration has them.
 */
export const incidentResultSchema = z.object({
  employee: z.string(),
  name: z.string(),
  livesLost: z.number(),
  livesLeft: z.number(),
  alert: z.boolean(),
  alertChannel: z.string().optional(),
  method: z.string().optional(),
  form: z.string().optional(),
  message: z.string(),
})
export type IncidentResult = z.infer<typeof incidentResultSchema>

/** The result of POST …/leave-requests: an approved request, and where the employee stands against the total. */
export const leaveResultSchema = z.object({
  employee: z.string(),
  name: z.string(),
  days: z.number(),
  leaveDaysTaken: z.number(),
  leaveDaysLeft: z.number(),
  totalDays: z.number(),
  message: z.string(),
})
export type LeaveResult = z.infer<typeof leaveResultSchema>

/** The names of the two actions, as the application routes them. */
export const hrActions = { incidents: 'incidents', leaveRequests: 'leave-requests' } as const
