import { z } from 'zod'
import { commonSettingsShape, isoTime, sessionStateShape } from '@/api/app-schemas'

/**
 * The contract of the CRM application (spec 3.3) as Zod schemas: what it makes of a tenant's configuration, what a
 * visitor did in a tenant, and what its two actions answer. A member that the tenant's Application does not have is
 * absent, never null: BoomDesk has `customers`, LairForce CRM has `ransom` and `threats`.
 */

/** How a tenant's desk numbers, routes and answers its tickets. */
export const crmTicketSettingsSchema = z.object({
  prefix: z.string().optional(),
  /** `BOOM-000000`: the last run of zeros is the counter. */
  numberFormat: z.string().optional(),
  /** What a ticket can be about: the ticket categories of BoomDesk, the stages of a candidate in LairForce CRM. */
  categories: z.array(z.string()),
  queue: z.string().optional(),
  escalateTo: z.string().optional(),
  /** Always there: the application says `normal` where the configuration says nothing. */
  priority: z.string(),
  autoCloseAfterMinutes: z.number().optional(),
  autoReply: z.string().optional(),
  digest: z.string().optional(),
})
export type CrmTicketSettings = z.infer<typeof crmTicketSettingsSchema>

export const crmSettingsSchema = z.object({
  ...commonSettingsShape,
  tickets: crmTicketSettingsSchema,
  /** BoomDesk only. */
  customers: z
    .object({ singleCustomerMode: z.boolean().optional(), customerOfRecord: z.string().optional() })
    .optional(),
  /** LairForce CRM only. The amount is beyond 32 bits; a JSON number carries it. */
  ransom: z.object({ currency: z.string().optional(), defaultAmount: z.number().optional() }).optional(),
  /** LairForce CRM only. */
  threats: z.object({ tectonicDisruption: z.boolean() }).optional(),
  seats: z.number().optional(),
})
export type CrmSettings = z.infer<typeof crmSettingsSchema>

/** A ticket as the visitor's state keeps it. */
export const crmTicketSchema = z.object({
  number: z.string(),
  category: z.string(),
  priority: z.string(),
  createdAt: isoTime,
})
export type CrmTicket = z.infer<typeof crmTicketSchema>

/** The last ten tickets of the session in the tenant, the oldest first. */
export const crmStateSchema = z.object({ ...sessionStateShape, tickets: z.array(crmTicketSchema) })
export type CrmState = z.infer<typeof crmStateSchema>

/**
 * The result of `tickets`: the new ticket and what the configuration decided for it. The queue, the person it
 * escalates to, the minutes to respond and the automatic reply are absent where the tenant has none.
 */
export const ticketResultSchema = z.object({
  number: z.string(),
  category: z.string(),
  priority: z.string(),
  queue: z.string().optional(),
  escalateTo: z.string().optional(),
  respondWithinMinutes: z.number().optional(),
  autoReply: z.string().optional(),
})
export type TicketResult = z.infer<typeof ticketResultSchema>

/** The result of `tectonic-disruption`. It is canned: nothing moves but the text. */
export const tectonicResultSchema = z.object({
  magnitude: z.number(),
  platesMovedCentimeters: z.number(),
  message: z.string(),
})
export type TectonicResult = z.infer<typeof tectonicResultSchema>

/** The names of the two actions, as the routes of the application have them. */
export const crmActions = { tickets: 'tickets', tectonics: 'tectonic-disruption' } as const
