/**
 * The four applications of the exhibition, one per Solution of Fourth Wall Software, and what the wizard and the
 * applications page say about each: what it is, who uses it, and one thing to try. The names are the keys of
 * `apps` in /app-config.json and the last segment of /apps/[app].
 */

export const appNames = ['cad', 'crm', 'hr', 'social'] as const

export type AppName = (typeof appNames)[number]

export const isAppName = (value: unknown): value is AppName =>
  typeof value === 'string' && (appNames as readonly string[]).includes(value)

export interface AppInfo {
  name: AppName
  /** The Solution's Applications, as the companies know them. */
  title: string
  /** The Solution of Fourth Wall Software. */
  solution: string
  /** A literal name: the client bundle holds only the icons its scan finds in the sources. */
  icon: string
  what: string
  who: string
  tryIt: string
}

export const appCards: Record<AppName, AppInfo> = {
  cad: {
    name: 'cad',
    title: 'LooneyCAD',
    solution: 'CAD',
    icon: 'i-lucide-drafting-compass',
    what: 'A 3D modeling suite that treats gravity as a setting.',
    who: 'Acme Corp, in Anvil Logistics.',
    tryIt: 'Drop an anvil off the ledge and see how long it hangs.',
  },
  crm: {
    name: 'crm',
    title: 'BoomDesk and LairForce CRM',
    solution: 'CRM',
    icon: 'i-lucide-ticket',
    what: 'One CRM, sold twice: a ticket desk for product incidents, and a tracker of world leaders and ransoms.',
    who: 'Acme Corp in Rocket Skates and Tunnel Painting, Globex in Talent Acquisition.',
    tryIt: 'Open a ticket and read its number.',
  },
  hr: {
    name: 'hr',
    title: 'ToonDayHR and HammockHR',
    solution: 'HR',
    icon: 'i-lucide-heart-pulse',
    what: 'One HR system, sold twice: survival tracking for toons, relocation packages for everyone else.',
    who: 'Three Departments of Acme Corp, and Talent Acquisition of Globex.',
    tryIt: 'Report an incident and count the lives that are left.',
  },
  social: {
    name: 'social',
    title: 'ScorpioSlack',
    solution: 'Social',
    icon: 'i-lucide-messages-square',
    what: 'Internal messaging where team-building GIFs sit next to a takeover countdown.',
    who: 'Globex, in Doomsday Device UX and Talent Acquisition.',
    tryIt: 'Post GIFs until the daily quota says no.',
  },
}

/** The cards in the order of `appNames`. */
export const appCardList: readonly AppInfo[] = appNames.map((name) => appCards[name])

export const appTexts = {
  heading: 'The applications',
  lead: 'Four small applications run on the configuration of the exhibition. Each one reads the platform and does what its configuration says.',
  labels: { what: 'What it is', who: 'Who uses it', tryIt: 'One thing to try' },
  open: (card: Pick<AppInfo, 'title'>) => `Open ${card.title}`,
  notFound: {
    title: 'No such application',
    description: (name: string) => `The exhibition has no application named "${name}". It has four others.`,
    back: 'All applications',
  },
} as const

/** The path of an application's page. */
export const appPath = (name: AppName) => `/apps/${name}`
