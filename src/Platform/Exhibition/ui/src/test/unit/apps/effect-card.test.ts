import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope, onScopeDispose, ref } from 'vue'
import type { VueWrapper } from '@vue/test-utils'
import type { TenantsAnswer } from '@/api/app-schemas'
import type { RunView, Scenario, ScenarioEffect, StageView } from '@/api/director-schemas'
import TenantEffectCard from '@/components/apps/TenantEffectCard.vue'
import { useScenarioEffects, type ScenarioEffects } from '@/composables/useScenarioEffects'
import { useStageStore } from '@/stores/stage'
import type { EffectMark } from '@/utils/effects'
import { runOf, scenarioOf, stageOf, tenantOf, tenantsOf } from '../../answers'
import { fakeBackends, json, type FakeBackends } from '../../backends'
import { mountInApp } from '../../helpers'

// The compact tenant card of the scenario player (spec 5.6, "The effect") and the composable that makes the cards
// of a whole scenario.

const rocketSkates = 'exe.acme.crm.rocket-skates'
const tunnelPainting = 'exe.acme.crm.tunnel-painting'
const lairForce = 'exe.globex.crm.talent-acquisition'

const kaboom = (): ScenarioEffect => scenarioOf('kaboom').steps[0]!.effects[0]!

const applied = () =>
  tenantOf('crm', rocketSkates, (tenant) => {
    tenant.settings.tickets.prefix = 'KABOOM'
    tenant.settings.tickets.numberFormat = 'KABOOM-000000'
  })

describe('the compact tenant card', () => {
  const open = (props: Record<string, unknown>) =>
    mountInApp(TenantEffectCard, { props: { app: 'crm', tenantKey: rocketSkates, effect: kaboom(), ...props } })

  const card = (host: VueWrapper) => host.find('[data-test="tenant-effect"]')
  const mark = (host: VueWrapper) => host.find('[data-test="effect-mark"]').text()
  const row = (host: VueWrapper, path: string) => host.find(`[data-path="${path}"]`)

  it('shows the band of the tenant and every watched path with its value', async () => {
    const { host } = await open({ tenant: tenantOf('crm', rocketSkates) })

    expect(card(host).attributes()).toMatchObject({
      'data-app': 'crm',
      'data-tenant': rocketSkates,
      'data-mark': 'idle',
    })
    const band = host.find('[data-test="tenant-band"]')
    expect(band.attributes('data-brand')).toBe('#e8412c')
    expect(band.find('h3').text()).toBe('BoomDesk for Rocket Skates')
    expect(band.text()).toContain('Acme Corp · Rocket Skates')
    expect(band.text()).toContain('BoomDesk, version 3.14.0')
    expect(band.find('[data-test="tenant-status"]').text()).toBe('Active')

    expect(host.findAll('[data-path]').map((entry) => entry.attributes('data-path'))).toEqual([
      'tickets.prefix',
      'tickets.numberFormat',
    ])
    expect(row(host, 'tickets.prefix').find('[data-test="value"]').text()).toBe('BOOM')
    expect(row(host, 'tickets.prefix').attributes('data-is')).toBe('baseline')
    // Nothing plays: the card says where the tenant stands by itself.
    expect(mark(host)).toBe('At the baseline')
    expect(host.find('a').attributes('href')).toBe(`/apps/crm?tenant=${rocketSkates}`)
    expect(host.find('a').text()).toBe('Open BoomDesk')
  })

  it('takes the level of its heading from the page that shows it', async () => {
    const { host } = await open({ tenant: tenantOf('crm', rocketSkates), as: 'h4' })

    expect(host.find('[data-test="tenant-band"] h4').exists()).toBe(true)
    expect(host.find('h3').exists()).toBe(false)
  })

  it('waits for the application to notice, and says what it will show', async () => {
    const { host } = await open({ tenant: tenantOf('crm', rocketSkates), mark: { state: 'waiting' } })

    expect(card(host).attributes('data-mark')).toBe('waiting')
    expect(mark(host)).toBe('Waiting for BoomDesk to notice')
    expect(row(host, 'tickets.prefix').text()).toContain('will be KABOOM')
    expect(host.find('[data-test="effect-read"]').exists()).toBe(false)
  })

  it('marks every value that is the expected one, with the baseline as the old value', async () => {
    const { host } = await open({ tenant: applied(), mark: { state: 'noticed', seconds: 4 } satisfies EffectMark })

    expect(mark(host)).toBe('Noticed after 4 s')
    expect(row(host, 'tickets.prefix').attributes('data-is')).toBe('expect')
    expect(row(host, 'tickets.prefix').find('[data-test="value"]').text()).toBe('KABOOM')
    expect(row(host, 'tickets.prefix').find('[data-test="was"]').text()).toBe('changed, was BOOM')
    expect(row(host, 'tickets.numberFormat').find('[data-test="was"]').text()).toBe('changed, was BOOM-000000')
  })

  it('is noticed without a time for a visitor who did not see it happen', async () => {
    const { host } = await open({ tenant: applied(), mark: { state: 'noticed' } })

    expect(mark(host)).toBe('Noticed')
    expect(row(host, 'tickets.prefix').find('[data-test="was"]').text()).toBe('changed, was BOOM')
  })

  it('says that the application has not noticed yet, with how it last read the platform', async () => {
    const tenant = tenantOf('crm', rocketSkates)
    const now = Date.parse(tenant.read.readAt!) + 12_000
    const { host } = await open({ tenant, mark: { state: 'late' }, now })

    expect(card(host).attributes('data-mark')).toBe('late')
    expect(mark(host)).toBe('BoomDesk has not noticed yet')
    expect(host.find('[data-test="effect-read"]').text()).toBe('It last read the platform 12 s ago.')
  })

  it('names a failed read as the reason of a late effect', async () => {
    const stale = tenantOf('crm', rocketSkates, (tenant) => {
      tenant.read.stale = true
      tenant.read.error = { code: 'PlatformUnavailable', message: 'The platform did not answer.' }
    })
    const { host } = await open({ tenant: stale, mark: { state: 'late' }, now: Date.now() })

    expect(host.find('[data-test="effect-read"]').text()).toBe('Its last read of the platform failed.')
  })

  it('goes back, and is back at the baseline', async () => {
    const going = await open({ tenant: applied(), mark: { state: 'restoring' } })
    expect(mark(going.host)).toBe('Going back to the baseline')
    // The tenant still shows the change, and the card shows the tenant.
    expect(row(going.host, 'tickets.prefix').find('[data-test="value"]').text()).toBe('KABOOM')

    const back = await open({ tenant: tenantOf('crm', rocketSkates), mark: { state: 'restored' } })
    expect(mark(back.host)).toBe('Back at the baseline')
    expect(row(back.host, 'tickets.prefix').text()).not.toContain('will be')
  })

  it('shows a tenant that the effect leaves alone as untouched, with its own values', async () => {
    const { host } = await open({
      tenantKey: lairForce,
      tenant: tenantOf('crm', lairForce),
      mark: { state: 'waiting' },
    })

    expect(card(host).attributes('data-mark')).toBe('untouched')
    expect(mark(host)).toBe('Untouched')
    expect(host.find('[data-test="tenant-band"]').attributes('data-brand')).toBe('#7a2bd1')
    expect(row(host, 'tickets.prefix').find('[data-test="value"]').text()).toBe('HIRE')
    expect(row(host, 'tickets.prefix').attributes('data-is')).toBe('untouched')
    // The baseline of the effect is that of the tenants it changes: it is not held against this one.
    expect(host.text()).not.toContain('BOOM')
    expect(host.find('a').text()).toBe('Open LairForce CRM')
  })

  it('says where a tenant stands that is neither here nor there', async () => {
    const odd = tenantOf('crm', rocketSkates, (tenant) => {
      tenant.settings.tickets.prefix = 'BANG'
    })
    const { host } = await open({ tenant: odd })

    expect(mark(host)).toBe('Off the baseline')
    expect(row(host, 'tickets.prefix').attributes('data-is')).toBe('neither')
    expect(row(host, 'tickets.prefix').text()).toContain('baseline BOOM')

    const changed = await open({ tenant: applied() })
    expect(mark(changed.host)).toBe('Changed')
  })

  it('shows the status of the tenant as a watched value, and on the band', async () => {
    const effect = scenarioOf('contract-over').steps[0]!.effects[0]!
    const disabled = tenantOf('crm', rocketSkates, (tenant) => {
      tenant.status = 'Disabled'
    })
    const { host } = await open({ effect, tenant: disabled, mark: { state: 'noticed' } })

    expect(row(host, 'status').find('[data-test="value"]').text()).toBe('Disabled')
    expect(row(host, 'status').find('[data-test="was"]').text()).toBe('changed, was Active')
    expect(host.find('[data-test="tenant-status"]').text()).toBe('Disabled')
  })

  it('turns its band with the brand color, and shows the color as a value only as text', async () => {
    const effect = scenarioOf('rebrand-acme').steps[0]!.effects.find((entry) => entry.app === 'crm')!
    const teal = tenantOf('crm', rocketSkates, (tenant) => {
      tenant.settings.branding.primaryColor = '#0E8A7D'
    })
    const { host } = await open({ effect, tenant: teal, mark: { state: 'noticed' } })

    expect(host.find('[data-test="tenant-band"]').attributes('data-brand')).toBe('#0e8a7d')
    const value = row(host, 'branding.primaryColor').find('[data-test="value"]')
    expect(value.text()).toBe('#0E8A7D')
    expect(value.attributes('style')).toBeUndefined()
  })

  it('says that the application has not answered yet, under the key of the tenant', async () => {
    const { host } = await open({ tenant: undefined, answered: false })

    expect(host.find('[data-test="tenant-band"]').exists()).toBe(false)
    expect(host.find('[data-test="tenant-title"]').text()).toBe(rocketSkates)
    expect(host.find('[data-test="effect-absent"]').text()).toBe('BoomDesk and LairForce CRM has not answered yet.')
    expect(host.find('[data-test="effect-mark"]').exists()).toBe(false)
    expect(host.find('[data-path]').exists()).toBe(false)
  })

  it('says that the application has no such tenant, and that a tenant was not read', async () => {
    const missing = await open({ tenant: undefined })
    expect(missing.host.find('[data-test="effect-absent"]').text()).toBe(
      'BoomDesk and LairForce CRM has no such tenant right now.',
    )

    const unread = tenantOf('crm', rocketSkates, (tenant) => {
      delete (tenant as { settings?: unknown }).settings
      tenant.read = {
        version: null,
        etag: null,
        readAt: null,
        stale: false,
        error: { code: 'PlatformUnavailable', message: 'No.' },
      }
    })
    const never = await open({ tenant: unread, mark: { state: 'late' } })
    expect(never.host.find('[data-test="effect-absent"]').text()).toBe(
      'BoomDesk and LairForce CRM has not read this tenant yet.',
    )
    expect(never.host.find('[data-test="tenant-band"]').attributes('data-brand')).toBe('neutral')
  })
})

describe('the effects of a scenario', () => {
  const crm = 'http://crm.test'
  const director = 'http://director.test'
  const t0 = Date.parse('2026-12-01T10:00:00Z')

  let backend: FakeBackends
  let tenants: () => TenantsAnswer
  let stage: () => StageView
  const scopes: ReturnType<typeof effectScope>[] = []

  async function flush(): Promise<void> {
    for (let round = 0; round < 5; round++) {
      await vi.advanceTimersByTimeAsync(0)
    }
  }
  const advance = (milliseconds: number) => vi.advanceTimersByTimeAsync(milliseconds)

  const changedTenants = () =>
    tenantsOf('crm', (all) => {
      for (const tenant of all.slice(0, 2)) {
        tenant.settings.tickets.prefix = 'KABOOM'
        tenant.settings.tickets.numberFormat = 'KABOOM-000000'
      }
    })

  /** The run of kaboom as the Director tells it at a moment of its life. */
  function run(state: RunView['state'], stepDoneAt?: number): RunView {
    const recorded = runOf().steps[0]!
    return runOf({
      id: 'run-0007',
      state,
      restoring: state === 'Restoring',
      startedAt: new Date(t0).toISOString(),
      appliedAt: stepDoneAt === undefined ? null : new Date(stepDoneAt).toISOString(),
      restoresAt: null,
      restoredAt: null,
      steps: [
        stepDoneAt === undefined
          ? { id: 'prefix', outcome: 'Accepted', state: 'Sending', apply: null, restore: null }
          : { ...recorded, apply: { ...recorded.apply!, at: new Date(stepDoneAt).toISOString() }, restore: null },
      ],
    })
  }

  /** The composable in a component's stead, with the stage watched as the player does. */
  async function effectsOf(
    scenario: Scenario | undefined,
    followed: () => RunView | undefined,
  ): Promise<ScenarioEffects> {
    const scope = effectScope()
    scopes.push(scope)
    const effects = scope.run(() => {
      onScopeDispose(useStageStore().attach())
      return useScenarioEffects(() => scenario, followed)
    })!
    await flush()
    return effects
  }

  const marks = (effects: ScenarioEffects) =>
    Object.fromEntries(effects.cards.value.map((card) => [card.tenantKey.split('.').at(-1), card.mark]))

  beforeEach(() => {
    vi.useFakeTimers({ now: t0 })
    backend = fakeBackends()
    tenants = () => tenantsOf('crm')
    stage = () => stageOf()
    backend.get(`${crm}/`, () => json({ app: 'crm', version: '0.10.0' }))
    backend.get(`${crm}/api/app`, () => json({}, 503))
    backend.get(`${crm}/api/tenants`, () => json(tenants()))
    backend.get(`${director}/api/stage`, () => json(stage()))
  })

  afterEach(() => {
    for (const scope of scopes.splice(0)) {
      scope.stop()
    }
    vi.useRealTimers()
  })

  it('wakes and watches the applications that the effects name, and opens Start once each answered', async () => {
    const scope = effectScope()
    scopes.push(scope)
    const scenario = ref<Scenario>()
    const effects = scope.run(() => useScenarioEffects(scenario, () => undefined))!
    await flush()

    expect(effects.apps.value).toEqual([])
    expect(effects.ready.value).toBe(false)
    expect(effects.cards.value).toEqual([])
    expect(backend.calls).toEqual([])

    scenario.value = scenarioOf('kaboom')
    expect(effects.ready.value).toBe(false)
    await flush()

    expect(effects.apps.value).toEqual(['crm'])
    expect(backend.count(`GET ${crm}/`)).toBe(1)
    expect(effects.ready.value).toBe(true)
  })

  it('names every application of a scenario once, in the order of its effects', async () => {
    for (const app of ['cad', 'hr']) {
      backend.get(`http://${app}.test/`, () => json({ app, version: '0.10.0' }))
      backend.get(`http://${app}.test/api/app`, () => json({}, 503))
      backend.get(`http://${app}.test/api/tenants`, () => json(tenantsOf(app as 'cad' | 'hr')))
    }

    const effects = await effectsOf(scenarioOf('rebrand-acme'), () => undefined)

    expect(effects.apps.value).toEqual(['cad', 'crm', 'hr'])
    expect(effects.ready.value).toBe(true)
    expect(effects.groups.value.map((group) => [group.effect.app, group.cards.length])).toEqual([
      ['cad', 1],
      ['crm', 3],
      ['hr', 4],
    ])
  })

  it('gives every changed and every untouched tenant of an effect as a card, with the group of its effect', async () => {
    const effects = await effectsOf(scenarioOf('kaboom'), () => undefined)

    expect(effects.groups.value).toHaveLength(1)
    const [group] = effects.groups.value
    expect(group).toMatchObject({ id: 'prefix:0', stepId: 'prefix', effect: { app: 'crm' } })
    expect(group!.effect.note).toContain('LairForce')
    expect(effects.cards.value.map((card) => [card.id, card.untouched, card.answered, card.tenant?.title])).toEqual([
      [`prefix:crm:${rocketSkates}`, false, true, 'BoomDesk for Rocket Skates'],
      [`prefix:crm:${tunnelPainting}`, false, true, 'BoomDesk for Tunnel Painting R&D'],
      [`prefix:crm:${lairForce}`, true, true, 'LairForce CRM for Talent Acquisition'],
    ])
    expect(marks(effects)).toEqual({
      'rocket-skates': { state: 'idle' },
      'tunnel-painting': { state: 'idle' },
      'talent-acquisition': { state: 'untouched' },
    })
    expect(effects.changedCount.value).toBe(0)
    expect(effects.cards.value[0]!.now).toBe(t0)
  })

  it('follows a run from waiting to noticed, with the seconds it took, and back to the baseline', async () => {
    let followed: RunView | undefined
    const current = ref(0)
    const effects = await effectsOf(scenarioOf('kaboom'), () => (void current.value, followed))
    const follow = (next: RunView | undefined) => {
      followed = next
      current.value++
    }

    // The run started; its step is not done yet.
    follow(run('Applying'))
    await flush()
    expect(marks(effects)['rocket-skates']).toEqual({ state: 'idle' })

    // The step is done at 0.6 s; the application has not read the platform since.
    follow(run('Applied', t0 + 600))
    await advance(1000)
    expect(marks(effects)).toEqual({
      'rocket-skates': { state: 'waiting' },
      'tunnel-painting': { state: 'waiting' },
      'talent-acquisition': { state: 'untouched' },
    })
    expect(effects.changedCount.value).toBe(0)

    // Its next poll, ten seconds after the first, brings the new values.
    tenants = changedTenants
    await advance(9000)
    await flush()
    expect(marks(effects)).toEqual({
      'rocket-skates': { state: 'noticed', seconds: 9 },
      'tunnel-painting': { state: 'noticed', seconds: 9 },
      'talent-acquisition': { state: 'untouched' },
    })
    // Two values in each of the two Departments.
    expect(effects.changedCount.value).toBe(4)

    // Put back: the application still shows the change, then the baseline.
    follow(run('Restoring', t0 + 600))
    await flush()
    expect(marks(effects)['rocket-skates']).toEqual({ state: 'restoring' })

    tenants = () => tenantsOf('crm')
    follow(run('Restored', t0 + 600))
    await advance(10_000)
    await flush()
    expect(marks(effects)['rocket-skates']).toEqual({ state: 'restored' })
    expect(effects.changedCount.value).toBe(0)
  })

  it('says after thirty seconds that the application has not noticed yet', async () => {
    const effects = await effectsOf(scenarioOf('kaboom'), () => run('Applied', t0 + 600))

    await advance(30_000)
    expect(marks(effects)['rocket-skates']).toEqual({ state: 'waiting' })

    await advance(1000)
    expect(marks(effects)['rocket-skates']).toEqual({ state: 'late' })
    // The time of the application goes to the card, for "read 12 s ago".
    expect(effects.cards.value[0]!.now).toBe(t0 + 31_000)
  })

  it('has no time for an effect that was already there when the visitor arrived', async () => {
    tenants = changedTenants
    const effects = await effectsOf(scenarioOf('kaboom'), () => run('Applied', t0 - 20_000))

    expect(marks(effects)['rocket-skates']).toEqual({ state: 'noticed' })
    expect(effects.changedCount.value).toBe(4)
  })

  it('takes the time of the Director for what is late, not the clock of the visitor', async () => {
    // The Director's clock is a year ahead of the visitor's; the step was done a second ago by the Director's.
    const directorNow = t0 + 365 * 24 * 60 * 60_000
    stage = () => stageOf(undefined, directorNow)

    const effects = await effectsOf(scenarioOf('kaboom'), () => run('Applied', directorNow - 1000))

    expect(marks(effects)['rocket-skates']).toEqual({ state: 'waiting' })
  })
})
