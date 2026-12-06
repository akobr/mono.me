import { describe, expect, it } from 'vitest'
import { buildNavigation, type NavigationContext } from '@/utils/navigation'
import { typeMeta } from '@/utils/annotation-key'
import { shortcutGroups } from '@/composables/useShortcutsHelp'

// Templates, Schemas, Export & Import, Deleted and Compare views are the tabs of one Modeling entry (424-38).
describe('Modeling entry', () => {
  const sections = (projectRole: NavigationContext['projectRole']) =>
    buildNavigation({ org: 'acme', project: 'billing', view: 'staging', projectRole, orgRole: 'None' })
  const viewItems = (projectRole: NavigationContext['projectRole']) => sections(projectRole)[0]!.items
  const modeling = (projectRole: NavigationContext['projectRole']) =>
    viewItems(projectRole).find((item) => item.label === 'Modeling')

  it.each(['Owner', 'Contributor', 'Reader'] as const)('ends the view section of %s with Modeling', (role) => {
    expect(viewItems(role).map((item) => item.label)).toEqual([
      'Annotations',
      'Configurations',
      'Values store',
      'Graph',
      'Modeling',
    ])
  })

  it('opens the Modeling page with the puzzle icon and lists the tabs of a Contributor in order', () => {
    const base = '/acme/billing/staging/modeling'

    expect(modeling('Contributor')).toEqual({
      label: 'Modeling',
      icon: 'i-lucide-puzzle',
      to: base,
      editRole: 'Contributor',
      tabs: [
        { label: 'Schemas', icon: 'i-lucide-braces', to: `${base}/schemas` },
        { label: 'Templates', icon: 'i-lucide-layout-template', to: `${base}/templates` },
        { label: 'Deleted', icon: 'i-lucide-archive-restore', to: `${base}/deleted` },
        { label: 'Compare views', icon: 'i-lucide-git-compare', to: `${base}/compare` },
      ],
      locked: false,
    })
  })

  // Export & Import needs the Administrator role (424-66), so the command palette lists it from Administrator up. A
  // Reader browses the four others read-only (424-272).
  it.each([
    ['Reader', ['Schemas', 'Templates', 'Deleted', 'Compare views']],
    ['Contributor', ['Schemas', 'Templates', 'Deleted', 'Compare views']],
    ['ContributorWithSecrets', ['Schemas', 'Templates', 'Deleted', 'Compare views']],
    ['Administrator', ['Schemas', 'Templates', 'Export & Import', 'Deleted', 'Compare views']],
    ['Owner', ['Schemas', 'Templates', 'Export & Import', 'Deleted', 'Compare views']],
  ] as const)('lists the tabs of Modeling that %s sees', (role, tabs) => {
    expect(modeling(role)?.tabs?.map((tab) => tab.label)).toEqual(tabs)
  })

  it('links Export & Import to its tab for an Administrator', () => {
    expect(modeling('Administrator')?.tabs).toContainEqual({
      label: 'Export & Import',
      icon: 'i-lucide-arrow-down-up',
      to: '/acme/billing/staging/modeling/export-import',
    })
  })

  // The lock of a Reader's Modeling is the read-only one of Annotations, so the sidebar's tooltip says "Read-only for
  // your role", and the command palette lists its tabs (424-272).
  it('is shown to a reader, locked as read-only, with the four tabs a Reader browses', () => {
    const base = '/acme/billing/staging/modeling'

    expect(modeling('Reader')).toMatchObject({ locked: true, editRole: 'Contributor' })
    expect(modeling('Reader')).not.toHaveProperty('lockedHint')
    expect(modeling('Reader')?.tabs).toEqual([
      { label: 'Schemas', icon: 'i-lucide-braces', to: `${base}/schemas` },
      { label: 'Templates', icon: 'i-lucide-layout-template', to: `${base}/templates` },
      { label: 'Deleted', icon: 'i-lucide-archive-restore', to: `${base}/deleted` },
      { label: 'Compare views', icon: 'i-lucide-git-compare', to: `${base}/compare` },
    ])
    expect(modeling('Contributor')).toMatchObject({ locked: false })
    expect(modeling('Owner')).toMatchObject({ locked: false })
  })

  it.each(['Owner', 'Contributor', 'Reader'] as const)('has no entry for a page that became a tab, for %s', (role) => {
    const paths = sections(role).flatMap((section) => section.items.map((item) => item.to))

    for (const moved of ['templates', 'schemas', 'compare', 'export-import', 'deleted']) {
      expect(paths.filter((path) => path.startsWith(`/acme/billing/staging/${moved}`))).toEqual([])
    }
  })

  it('keeps the shortcuts of the tabs, with unique keys', () => {
    const goTo = shortcutGroups.find((group) => group.title === 'Go to')!.shortcuts
    // g t, g s and g e open the tabs, which keep the names of the pages
    expect(goTo).toContainEqual({ keys: ['G', 'T'], description: 'Templates' })
    expect(goTo).toContainEqual({ keys: ['G', 'S'], description: 'Schemas' })
    expect(goTo).toContainEqual({ keys: ['G', 'E'], description: 'Export & Import' })
    // no other shortcut uses the same keys
    const keys = shortcutGroups.flatMap((group) => group.shortcuts.map((shortcut) => shortcut.keys.join('+')))
    expect(new Set(keys).size).toBe(keys.length)
  })
})

const entries = () =>
  buildNavigation({
    org: 'acme',
    project: 'billing',
    view: 'default',
    projectRole: 'Owner',
    orgRole: 'Owner',
  }).flatMap((section) => section.items)

describe('navigation icons', () => {
  it('does not use the icon of an annotation type for an entry', () => {
    const items = entries()
    const typeIcons = Object.values(typeMeta).map((meta) => meta.icon)

    expect(items.find((item) => item.label === 'Machines')).toMatchObject({ icon: 'i-lucide-computer' })
    expect(items.filter((item) => typeIcons.includes(item.icon))).toEqual([])
  })
})

describe('values store', () => {
  it('names the key values of a view Values store, with the vault icon', () => {
    const items = entries()

    expect(items.find((item) => item.label === 'Values store')).toMatchObject({
      icon: 'i-lucide-vault',
      to: '/acme/billing/default/key-values',
      editRole: 'Contributor',
    })
    expect(items.find((item) => item.label === 'Key values')).toBeUndefined()
  })
})

describe('project section', () => {
  const projectEntries = (projectRole: 'Owner' | 'Administrator' | 'Contributor' | 'Reader') =>
    buildNavigation({ org: 'acme', project: 'billing', view: 'default', projectRole, orgRole: 'None' })
      .find((section) => section.id === 'project')!
      .items.map((item) => item.label)

  it.each([
    ['Owner', ['Views', 'Members', 'Machines', 'Settings', 'Monitor']],
    ['Administrator', ['Views', 'Members', 'Machines', 'Settings', 'Monitor']],
    ['Contributor', ['Views', 'Machines', 'Settings']],
    ['Reader', ['Views', 'Settings']],
  ] as const)('shows %s the merged pages only', (role, labels) => {
    expect(projectEntries(role)).toEqual(labels)
  })

  it('combines Usage and Audit into Monitor, with the activity icon', () => {
    expect(entries().find((item) => item.label === 'Monitor')).toMatchObject({
      icon: 'i-lucide-activity',
      to: '/acme/billing/monitor',
      minRole: 'Administrator',
    })
  })

  // The organization's Audit is an entry of its own section (424-263), so only the project section is checked.
  it('has no entry for a page that another one took over', () => {
    const paths = buildNavigation({
      org: 'acme',
      project: 'billing',
      view: 'default',
      projectRole: 'Owner',
      orgRole: 'Owner',
    })
      .filter((section) => section.id !== 'org')
      .flatMap((section) => section.items.map((item) => item.to.split('/').at(-1)))

    for (const moved of ['invitations', 'certificates', 'secrets', 'audit', 'usage']) {
      expect(paths).not.toContain(moved)
    }
  })
})

describe('organization section', () => {
  const organizationEntries = (orgRole: 'Owner' | 'Administrator' | 'Contributor' | 'Reader' | 'None') =>
    buildNavigation({ org: 'acme', projectRole: 'None', orgRole })
      .find((section) => section.id === 'org')!
      .items.map((item) => item.label)

  it.each([
    ['Owner', ['Overview', 'Members', 'Audit', 'Organization settings']],
    ['Administrator', ['Overview', 'Members', 'Audit']],
    ['Contributor', ['Overview']],
    ['Reader', ['Overview']],
    ['None', ['Overview']],
  ] as const)('shows %s the entries of their role', (role, labels) => {
    expect(organizationEntries(role)).toEqual(labels)
  })

  it('opens the settings of the organization last, for Owners, under a name no other entry has', () => {
    const owner = buildNavigation({
      org: 'acme',
      project: 'billing',
      view: 'default',
      projectRole: 'Owner',
      orgRole: 'Owner',
    })
    const settings = owner.find((section) => section.id === 'org')!.items.at(-1)
    expect(settings).toEqual({
      label: 'Organization settings',
      icon: 'i-lucide-sliders-horizontal',
      to: '/acme/settings',
      minRole: 'Owner',
      locked: false,
    })
    const labels = owner.flatMap((section) => section.items.map((item) => item.label))
    expect(labels.filter((label) => label === 'Settings')).toHaveLength(1)
  })

  it('opens the access audit of the organization after Members, for Administrators', () => {
    expect(entries().find((item) => item.to === '/acme/audit')).toEqual({
      label: 'Audit',
      icon: 'i-lucide-scroll-text',
      to: '/acme/audit',
      minRole: 'Administrator',
      locked: false,
    })
  })
})
