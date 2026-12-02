import type { TenantStatus, TenantView } from '@/api/app-schemas'
import { appCards, type AppName } from './apps'

/**
 * How a tenant reads in a sentence. A tenant is an AppUsage: one Application of a Solution, used by one Department
 * of a Company. Its key has the three as segments (`exe.acme.crm.rocket-skates`).
 */

/** The two customers of Fourth Wall Software; any other Company reads as its key. */
const companyNames: Record<string, string> = { acme: 'Acme Corp', globex: 'Globex' }

const titleCase = (segment: string) =>
  segment
    .split('-')
    .map((word) => (word ? word[0]!.toUpperCase() + word.slice(1) : word))
    .join(' ')

export const companyName = (tenant: Pick<TenantView, 'company'>): string =>
  companyNames[tenant.company] ?? titleCase(tenant.company)

/** The Application of the tenant as its configuration names it; the application's own title without one. */
export function applicationName(tenant: Pick<TenantView, 'settings'>, app: AppName): string {
  return tenant.settings?.application.name ?? appCards[app].title
}

/**
 * The Department of the tenant. The annotation's title is "<Application> for <Department>" in the exhibition, and
 * says it better than the key ("Tunnel Painting R&D"); any other title leaves the key's segment.
 */
export function departmentName(tenant: Pick<TenantView, 'department' | 'title'>): string {
  const [, department] = tenant.title?.split(' for ') ?? []
  return department?.trim() || titleCase(tenant.department)
}

/** The tenant's own title, or its key when the annotation has none. */
export const tenantTitle = (tenant: Pick<TenantView, 'title' | 'key'>): string => tenant.title?.trim() || tenant.key

/** How a status shows: a literal icon (the icon bundle is built by scanning the source), and a sentence. */
export const statusInfo: Record<
  TenantStatus,
  { label: string; icon: string; sentence: (application: string) => string }
> = {
  Active: {
    label: 'Active',
    icon: 'i-lucide-circle-check',
    sentence: (application) => `${application} works for this Department.`,
  },
  Disabled: {
    label: 'Disabled',
    icon: 'i-lucide-ban',
    sentence: (application) =>
      `This AppUsage is disabled on the platform, so ${application} takes no work for this Department. It still reads its configuration.`,
  },
  Scheduled: {
    label: 'Scheduled',
    icon: 'i-lucide-calendar-clock',
    sentence: (application) =>
      `This AppUsage has not started yet, so ${application} takes no work for this Department until it does.`,
  },
  Expired: {
    label: 'Expired',
    icon: 'i-lucide-calendar-x',
    sentence: (application) =>
      `This AppUsage has expired on the platform, so ${application} takes no work for this Department anymore.`,
  },
}
