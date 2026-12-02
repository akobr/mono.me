import { tenantsAnswerSchema, type TenantsAnswer, type TenantView } from '@/api/app-schemas'
import { scenariosAnswerSchema, stageSchema, type RunView, type Scenario, type StageView } from '@/api/director-schemas'
import cadTenants from '@/mock/fixtures/cad.tenants.json'
import crmTenants from '@/mock/fixtures/crm.tenants.json'
import hrTenants from '@/mock/fixtures/hr.tenants.json'
import scenariosFixture from '@/mock/fixtures/scenarios.json'
import socialTenants from '@/mock/fixtures/social.tenants.json'
import stageFixture from '@/mock/fixtures/stage.json'
import type { AppName } from '@/utils/apps'

/**
 * Answers of the backends for a test, made from the fixtures of app/mock/fixtures, which are their real answers.
 * Each call gives a fresh copy, so a test changes it as it likes.
 */

const tenantFixtures: Record<AppName, unknown> = {
  cad: cadTenants,
  crm: crmTenants,
  hr: hrTenants,
  social: socialTenants,
}

const iso = (milliseconds: number) => new Date(milliseconds).toISOString().replace('.000Z', 'Z')

/** The settings of a tenant as a test changes them: any path, any value. */
// eslint-disable-next-line @typescript-eslint/no-explicit-any
export type LooseSettings = Record<string, any>

/** A tenant with its settings open for a change. */
export type LooseTenant = Omit<TenantView, 'settings'> & { settings: LooseSettings }

/**
 * GET /api/tenants of an application at its baseline, read at `at` (the clock of the test by default). `change`
 * edits the copy: `tenantsOf('crm', (tenants) => { tenants[0]!.settings.tickets.prefix = 'KABOOM' })`.
 */
export function tenantsOf(
  app: AppName,
  change?: (tenants: LooseTenant[], answer: TenantsAnswer) => void,
  at: number = Date.now(),
): TenantsAnswer {
  const answer = tenantsAnswerSchema.parse(structuredClone(tenantFixtures[app]))
  answer.now = iso(at)
  for (const tenant of answer.tenants) {
    tenant.read.readAt = iso(at)
  }
  change?.(answer.tenants as LooseTenant[], answer)
  return answer
}

/** One tenant of an application at its baseline. */
export function tenantOf(app: AppName, key: string, change?: (tenant: LooseTenant) => void): TenantView {
  const tenant = tenantsOf(app).tenants.find((entry) => entry.key === key)
  if (!tenant) {
    throw new Error(`The fixture of ${app} has no tenant ${key}.`)
  }
  change?.(tenant as LooseTenant)
  return tenant
}

/** The catalog of the Director. */
export const catalog = (): Scenario[] => scenariosAnswerSchema.parse(structuredClone(scenariosFixture)).scenarios

/** A scenario of the catalog. */
export function scenarioOf(id: string): Scenario {
  const scenario = catalog().find((entry) => entry.id === id)
  if (!scenario) {
    throw new Error(`The catalog has no scenario ${id}.`)
  }
  return scenario
}

/** GET /api/stage: free, never played, at `at`. `change` edits it. */
export function stageOf(change?: (stage: StageView) => void, at: number = Date.now()): StageView {
  const stage: StageView = { state: 'Free', live: false, run: null, recent: [], now: iso(at) }
  change?.(stage)
  return stage
}

/** The finished run of the fixture stage.json (kaboom, Restored), with what a test changes. */
export function runOf(change: Partial<RunView> = {}): RunView {
  return { ...stageSchema.parse(structuredClone(stageFixture)).recent[0]!, ...change }
}
