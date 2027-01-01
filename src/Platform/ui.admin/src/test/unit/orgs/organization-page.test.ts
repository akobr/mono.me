import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { createApp, type SetupContext } from 'vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { useToast } from '@nuxt/ui/composables'
import type { AccountRole } from '@42for.net/2splatform.sdk'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, mockUser, resetDb, saveDb, type MockDb, type MockScenario } from '@/mock/db'
import OrganizationPage from '@/pages/[org]/index.vue'
import { useContextStore } from '@/stores/context'
import { formatDate } from '@/utils/dates'
import { mountScreen, setShowNotOffered, settle } from '../../helpers'

// The overview of an organization (424-458): its type, its plan with a line per feature, and the switch of a personal
// organization to a commercial one, against the mock API.

// the navbar needs the dashboard shell
vi.mock('@/components/shell/AppNavbar.vue', async () => {
  const vue = await import('vue')
  return {
    default: {
      name: 'AppNavbar',
      setup:
        (_: unknown, { slots }: SetupContext) =>
        () =>
          vue.h('header', slots.right?.()),
    },
  }
})

const server = setupServer(...mockHandlers)
let requests: string[] = []
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'bypass' })
  server.events.on('request:start', ({ request }) => {
    requests.push(`${request.method} ${new URL(request.url).pathname.replace(/^\/api\/v1/, '')}`)
  })
})
const mounted: { host: { unmount: () => void } }[] = []
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  document.body.innerHTML = ''
  createApp({}).runWithContext(() => useToast().clear())
  server.resetHandlers()
  setShowNotOffered(undefined)
  requests = []
})
afterAll(() => server.close())

async function mountOrganization(org: string, change?: (db: MockDb) => void, scenario: MockScenario = 'default') {
  const db = resetDb(scenario)
  change?.(db)
  saveDb(db)
  requests = []
  const view = await mountScreen(
    OrganizationPage,
    {},
    { path: `/${org}`, account: loadDb().account, scope: { org, project: '', view: '' } },
  )
  mounted.push(view)
  useContextStore().set({ org })
  await settle(6)
  return view
}

const personal = (db: MockDb) => {
  db.accessPoints.acme!.Type = 'Personal'
  db.personalOrganization = 'acme'
}
const setRole = (db: MockDb, key: string, role: AccountRole) => {
  db.accessPoints[key]!.AccessMap![mockUser.id] = role
  db.account!.AccessMap![key] = role
}

const text = (element: Element | null | undefined) => (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim()
const badges = () => [...(document.body.querySelector('h1')?.parentElement?.children ?? [])].slice(2).map(text)
const section = () =>
  [...document.body.querySelectorAll('h2')]
    .find((heading) => /^(Plan and features|Features)$/.test(text(heading)))
    ?.closest('section')
/** The paragraphs of the section around its lines. */
const notes = () => [...(section()?.querySelectorAll('p') ?? [])].filter((entry) => !entry.closest('li')).map(text)
const lines = () =>
  Object.fromEntries(
    [...(section()?.querySelectorAll('li') ?? [])].map((item) => [
      text(item.querySelector('span')),
      [...item.querySelectorAll('[data-slot="base"], p')].map(text).join(' | '),
    ]),
  )
const button = (label: string, root: ParentNode | null = document.body) =>
  [...(root?.querySelectorAll('button') ?? [])].find((candidate) => text(candidate) === label)
const dialog = () => document.body.querySelector<HTMLElement>('[role="dialog"]')
const eventually = (assertion: () => void) => vi.waitFor(assertion, { timeout: 5_000 })

describe('the type of an organization on its overview', () => {
  it('is a badge next to its name, and a commercial one has no switch', async () => {
    await mountOrganization('acme')
    await eventually(() => expect(badges()).toEqual(['Commercial', 'Owner']))
    expect(button('Switch to commercial')).toBeUndefined()
    expect(requests).toContain('GET /access/points/acme/features')
  })

  it('is read with a project for a member of projects only', async () => {
    await mountOrganization('northwind')
    await eventually(() => expect(badges()).toEqual(['Commercial', 'Member of some projects']))
    expect(requests).toContain('GET /access/points/northwind.portal/features')
  })

  it('is left out, with the plan, while the API does not know it', async () => {
    server.use(http.get('*/api/v1/access/points/:key/features', () => new HttpResponse(null, { status: 404 })))
    await mountOrganization('acme')
    await eventually(() => expect(requests).toContain('GET /access/points/acme/features'))
    await settle()
    expect(badges()).toEqual(['Owner'])
    expect(section()).toBeUndefined()
    expect(document.body.textContent).toContain('billing')
  })
})

describe('the plan and the features', () => {
  it('say what the plan includes, what was added and what is missing', async () => {
    await mountOrganization('gatherly', undefined, 'showcase')
    await eventually(() => expect(text(section())).toContain('Plan: Starter'))
    const plan = loadDb().plans!.gatherly!
    const lastDay = formatDate(new Date(Date.parse(plan.IntroducedAt) + 60 * 86_400_000))
    expect(lines()).toEqual({
      'Machines with an API key': 'Included',
      'Machines with client credentials': 'Included',
      'Federated machines': 'Included',
      'Machines with a certificate': `Not in the plan | Existing machines work until ${lastDay}.`,
      'HSM secrets': `Add-on | Ends on ${formatDate(new Date(plan.AddOns!.Hsm!.ExpiresAt!))}.`,
      'BYOK secrets': 'Not in the plan',
      'HYOK secrets': 'Not in the plan',
      'External secret stores': 'Not offered',
      'Single sign-on': 'Not offered',
    })
    expect(text(section())).toContain('To change the plan or to add a feature, ask the operator of the platform.')
  })

  it('name the end of the plan, and what can be added to it', async () => {
    await mountOrganization('ledgerline', undefined, 'showcase')
    const end = `Ends on ${formatDate(new Date(loadDb().plans!.ledgerline!.ExpiresAt!))}.`
    await eventually(() => expect(notes()).toContain('Plan: Business'))
    expect(notes()).toContain(end)
    expect(lines()['HSM secrets']).toBe('Not in the plan | Can be added.')
    expect(lines()['BYOK secrets']).toBe(`Included | ${end}`)
  })

  it.each([
    ['LastKnown', "The plan can't be read now, so the last known one decides."],
    [
      'Unknown',
      "The plan can't be read now. Until it can, anything new follows the free plan, and what exists keeps working.",
    ],
  ] as const)('say in plain words that the plan is %s', async (state, note) => {
    await mountOrganization('acme', (db) => {
      db.plans = { acme: { Plan: 'CommercialBusiness', State: state, IntroducedAt: new Date().toISOString() } }
    })
    await eventually(() => expect(text(section())).toContain(note))
  })

  it('leave out what the deployment does not offer when it hides that, and keep what the plan lacks', async () => {
    setShowNotOffered(false)
    await mountOrganization('gatherly', undefined, 'showcase')
    await eventually(() => expect(text(section())).toContain('Plan: Starter'))

    expect(Object.keys(lines())).toEqual([
      'Machines with an API key',
      'Machines with client credentials',
      'Federated machines',
      'Machines with a certificate',
      'HSM secrets',
      'BYOK secrets',
      'HYOK secrets',
    ])
    expect(lines()['BYOK secrets']).toBe('Not in the plan')
  })

  it('are only the features where no plan decides', async () => {
    await mountOrganization('acme')
    await eventually(() => expect(text(section()?.querySelector('h2'))).toBe('Features'))
    expect(text(section())).toContain('No plan limits this organization')
    expect(lines()['HYOK secrets']).toBe('Available')
  })
})

describe('the switch to commercial', () => {
  it('asks first, and then shows the new type and plan', async () => {
    await mountOrganization('acme', (db) => {
      personal(db)
      db.plans = { acme: { Plan: 'PersonalPlus', IntroducedAt: new Date().toISOString() } }
    })
    await eventually(() => expect(badges()).toEqual(['Personal', 'Owner']))
    expect(text(section())).toContain('Plan: Plus')

    button('Switch to commercial')!.click()
    await eventually(() => expect(dialog()).toBeTruthy())
    expect(text(dialog())).toContain('acme becomes a commercial organization.')
    expect(text(dialog())).toContain(
      'Its personal plan ends. Then it has the free commercial plan, until the operator of the platform gives it another one.',
    )
    // the free plan of a commercial organization includes less than the one of a personal organization
    expect(text(dialog())).toContain(
      'That plan can include less: nothing new can use what is missing, and machines of a missing kind, for example federated machines, stop working after a while.',
    )
    expect(text(dialog())).toContain(
      'Only the operator of the platform can change a commercial organization back to a personal one.',
    )
    expect(requests).not.toContain('PUT /access/points/acme/type')

    button('Switch to commercial', dialog())!.click()
    await eventually(() => expect(badges()).toEqual(['Commercial', 'Owner']))
    await eventually(() => expect(text(section())).toContain('Plan: Free'))
    expect(requests).toContain('PUT /access/points/acme/type')
    expect(document.body.textContent).toContain('acme is a commercial organization now')
    expect(button('Switch to commercial')).toBeUndefined()
    // the focused button is gone, so the name of the organization takes the focus
    await eventually(() => expect(document.activeElement).toBe(document.body.querySelector('h1')))
  })

  it('leaves the focus alone when somebody else made the organization commercial', async () => {
    const { queryClient } = await mountOrganization('acme', personal)
    await eventually(() => expect(badges()).toEqual(['Personal', 'Owner']))
    const db = loadDb()
    db.accessPoints.acme!.Type = 'Commercial'
    saveDb(db)
    await queryClient.invalidateQueries()
    await eventually(() => expect(badges()).toEqual(['Commercial', 'Owner']))
    await settle()
    expect(document.activeElement).toBe(document.body)
  })

  it('says nothing about plans where no plan decides', async () => {
    await mountOrganization('acme', personal)
    await eventually(() => expect(button('Switch to commercial')).toBeTruthy())
    button('Switch to commercial')!.click()
    await eventually(() => expect(dialog()).toBeTruthy())
    expect(text(dialog())).toContain('acme becomes a commercial organization.')
    expect(text(dialog())).not.toContain('personal plan ends')
    expect(text(dialog())).not.toContain('free commercial plan')
  })

  const lost = 'The API did not answer; the organization may be commercial already'

  it('claims nothing when the API gives no answer, also when the type can not be read again', async () => {
    await mountOrganization('acme', personal)
    await eventually(() => expect(button('Switch to commercial')).toBeTruthy())
    server.use(
      http.put('*/api/v1/access/points/:key/type', () => HttpResponse.error()),
      http.get('*/api/v1/access/points/:key/features', () => HttpResponse.error()),
    )
    button('Switch to commercial')!.click()
    await eventually(() => expect(dialog()).toBeTruthy())
    button('Switch to commercial', dialog())!.click()

    // the page can't tell the type now, so the switch is gone, and the toast stays
    await eventually(() => expect(badges()).toEqual(['Owner']))
    expect(document.body.textContent).toContain(lost)
    expect(document.body.textContent).not.toContain('The organization is still personal')
    expect(dialog()).toBeNull()
    await eventually(() => expect(document.activeElement).toBe(document.body.querySelector('h1')))
  })

  it('can be sent again when the lost one changed nothing', async () => {
    await mountOrganization('acme', personal)
    await eventually(() => expect(button('Switch to commercial')).toBeTruthy())
    server.use(http.put('*/api/v1/access/points/:key/type', () => HttpResponse.error(), { once: true }))
    button('Switch to commercial')!.click()
    await eventually(() => expect(dialog()).toBeTruthy())
    button('Switch to commercial', dialog())!.click()
    await eventually(() => expect(document.body.textContent).toContain(lost))
    await eventually(() => expect(dialog()).toBeNull())
    expect(badges()).toEqual(['Personal', 'Owner'])

    button('Switch to commercial')!.click()
    await eventually(() => expect(dialog()).toBeTruthy())
    expect(dialog()?.querySelector('[role="alert"]')).toBeNull()
    button('Switch to commercial', dialog())!.click()
    await eventually(() => expect(badges()).toEqual(['Commercial', 'Owner']))
  })

  it('keeps the confirmation open with the reason when the API refuses it', async () => {
    await mountOrganization('acme', personal)
    await eventually(() => expect(button('Switch to commercial')).toBeTruthy())
    server.use(
      http.put('*/api/v1/access/points/:key/type', () =>
        HttpResponse.json({ Message: 'Try again later.', ErrorCode: 'Conflict' }, { status: 409 }),
      ),
    )
    button('Switch to commercial')!.click()
    await eventually(() => expect(dialog()).toBeTruthy())
    button('Switch to commercial', dialog())!.click()
    await eventually(() => expect(text(dialog()?.querySelector('[role="alert"]'))).toContain('Try again later.'))
    expect(text(dialog()?.querySelector('[role="alert"]'))).toContain('The organization is still personal')
    expect(badges()).toEqual(['Personal', 'Owner'])
  })

  it('sends a private person to the account page first', async () => {
    await mountOrganization('acme', (db) => {
      personal(db)
      db.account!.SignedUpAs = 'Consumer'
    })
    await eventually(() =>
      expect(document.body.textContent?.replaceAll(/\s+/g, ' ')).toContain(
        'You signed up as a private person, so first switch your account to business.',
      ),
    )
    expect(document.body.querySelector('a[href="/account"]')).toBeTruthy()
    expect(button('Switch to commercial')).toBeUndefined()
  })

  it('is only for an Owner of the organization', async () => {
    await mountOrganization('acme', (db) => {
      personal(db)
      setRole(db, 'acme', 'Administrator')
    })
    await eventually(() => expect(badges()).toEqual(['Personal', 'Administrator']))
    expect(button('Switch to commercial')).toBeUndefined()
    expect(document.body.querySelector('a[href="/account"]')).toBeNull()
  })
})
