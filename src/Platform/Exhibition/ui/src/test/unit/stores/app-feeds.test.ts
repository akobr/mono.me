import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope, ref } from 'vue'
import { createPinia, setActivePinia } from 'pinia'
import type { TenantsAnswer } from '@/api/app-schemas'
import { useAppFeeds, useAppTenants } from '@/composables/useAppTenants'
import crmApp from '@/mock/fixtures/crm.app.json'
import { useActivityStore } from '@/stores/activity'
import { useAnnouncerStore } from '@/stores/announcer'
import {
  tenantsLivePollMs,
  tenantsPollMs,
  useAppFeedStore,
  wakeGiveUpAfterMs,
  wakeRetryMs,
  wakeSlowAfterMs,
  type AppFeed,
} from '@/stores/app-feeds'
import { useBannerStore } from '@/stores/banners'
import { useStageStore } from '@/stores/stage'
import type { AppName } from '@/utils/apps'
import { stageOf, tenantsOf } from '../../answers'
import { deferred, fakeBackends, json, networkFailure, never, problem, type FakeBackends } from '../../backends'

// The tenants of one application (spec 5.5: "Polling", "Pause", "Waking up", "429", and the marks of "What the
// platform says"), with the clock in the hands of the test.

const crm = 'http://crm.test'
const director = 'http://director.test'
const rocketSkates = 'exe.acme.crm.rocket-skates'
const lairForce = 'exe.globex.crm.talent-acquisition'

const root = `GET ${crm}/`
const tenantsRoute = `GET ${crm}/api/tenants`
const appRoute = `GET ${crm}/api/app`

let backend: FakeBackends
/** What GET /api/tenants of crm answers at the next poll. */
let answer: () => TenantsAnswer

/** Lets what is due happen: watchers, answers that came, and what follows from them. */
async function flush(): Promise<void> {
  for (let round = 0; round < 5; round++) {
    await vi.advanceTimersByTimeAsync(0)
  }
}

const advance = (milliseconds: number) => vi.advanceTimersByTimeAsync(milliseconds)

const kaboom = () =>
  tenantsOf('crm', (tenants) => {
    for (const tenant of tenants.slice(0, 2)) {
      tenant.settings.tickets.prefix = 'KABOOM'
      tenant.settings.tickets.numberFormat = 'KABOOM-000000'
    }
  })

// What a test watches, it lets go of at its end: a feed that is left watching would answer the events of the next test.
const releases: (() => void)[] = []
const watch = (feed: AppFeed) => void releases.push(feed.watch())

/** The feed of crm with one watcher, after its first answer. */
async function watched(): Promise<AppFeed> {
  const feed = useAppFeedStore().feed('crm')
  watch(feed)
  await flush()
  return feed
}

beforeEach(() => {
  vi.useFakeTimers({ now: Date.parse('2026-12-01T10:00:00Z') })
  backend = fakeBackends()
  answer = () => tenantsOf('crm')
  backend.get(`${crm}/`, () => json({ app: 'crm', solution: 'rst.crm', version: '0.10.0' }))
  backend.get(`${crm}/api/app`, () => json(crmApp))
  backend.get(`${crm}/api/tenants`, () => json(answer()))
})

afterEach(() => {
  for (const release of releases.splice(0)) {
    release()
  }
  vi.useRealTimers()
})

describe('waking an application up', () => {
  it('wakes it first, then asks for its tenants, and once for the application itself', async () => {
    const feed = useAppFeedStore().feed('crm')
    expect(feed.phase.value).toBe('idle')
    expect(backend.calls).toEqual([])

    watch(feed)
    await flush()

    expect(backend.calls.map((call) => `${call.method} ${call.url}`)).toEqual([root, appRoute, tenantsRoute])
    expect(feed.phase.value).toBe('ready')
    expect(feed.ready.value).toBe(true)
    expect(feed.tenants.value.map((tenant) => tenant.key)).toEqual([
      rocketSkates,
      'exe.acme.crm.tunnel-painting',
      lairForce,
    ])
    expect(feed.tenant(rocketSkates)!.title).toBe('BoomDesk for Rocket Skates')
    expect(feed.tenant('exe.acme.crm.nowhere')).toBeUndefined()
    expect(feed.info.value!.solution.title).toBe('CRM')
  })

  it('says that it is waking up from two seconds without an answer', async () => {
    expect(wakeSlowAfterMs).toBe(2000)
    const knock = deferred()
    backend.get(`${crm}/`, () => knock.promise)
    const feed = useAppFeedStore().feed('crm')
    watch(feed)
    await flush()

    expect(feed.phase.value).toBe('loading')
    await advance(wakeSlowAfterMs - 1)
    expect(feed.phase.value).toBe('loading')
    expect(feed.slow.value).toBe(false)

    await advance(1)
    expect(feed.phase.value).toBe('waking')
    expect(feed.slow.value).toBe(true)
    expect(backend.count(tenantsRoute)).toBe(0)

    // Half a minute later it is up.
    await advance(28_000)
    knock.resolve(json({ app: 'crm', version: '0.10.0' }))
    await flush()

    expect(feed.phase.value).toBe('ready')
    expect(feed.slow.value).toBe(false)
    expect(backend.count(root)).toBe(1)
  })

  it('cannot be reached after a minute, and Retry starts over', async () => {
    expect(wakeGiveUpAfterMs).toBe(60_000)
    backend.get(`${crm}/`, never)
    const feed = useAppFeedStore().feed('crm')
    watch(feed)
    await flush()

    await advance(wakeGiveUpAfterMs - 1)
    expect(feed.phase.value).toBe('waking')

    await advance(1)
    await flush()
    expect(feed.phase.value).toBe('unreachable')
    expect(backend.count(tenantsRoute)).toBe(0)

    // It stays that way until the visitor asks again.
    await advance(60_000)
    expect(backend.count(root)).toBe(1)

    backend.get(`${crm}/`, () => json({ app: 'crm', version: '0.10.0' }))
    feed.retry()
    await flush()

    expect(feed.phase.value).toBe('ready')
    expect(backend.count(root)).toBe(2)
  })

  it('ends the pause of the three minutes when the visitor presses Retry', async () => {
    backend.get(`${crm}/`, never)
    const feed = useAppFeedStore().feed('crm')
    watch(feed)
    await flush()
    await advance(180_000)
    expect(feed.phase.value).toBe('unreachable')
    expect(useActivityStore().paused).toBe(true)

    backend.get(`${crm}/`, () => json({ app: 'crm', version: '0.10.0' }))
    feed.retry()
    await flush()

    expect(useActivityStore().paused).toBe(false)
    expect(feed.phase.value).toBe('ready')
  })

  it('knocks again every two seconds while the door gives no answer at all', async () => {
    expect(wakeRetryMs).toBe(2000)
    let knocks = 0
    backend.get(`${crm}/`, () => (++knocks < 3 ? networkFailure() : json({ app: 'crm', version: '0.10.0' })))
    const feed = useAppFeedStore().feed('crm')
    watch(feed)
    await flush()

    expect(backend.count(root)).toBe(1)
    await advance(wakeRetryMs)
    expect(backend.count(root)).toBe(2)
    expect(feed.phase.value).toBe('waking')

    await advance(wakeRetryMs)
    await flush()
    expect(backend.count(root)).toBe(3)
    expect(feed.phase.value).toBe('ready')
  })

  it('knocks again after a 502 of the ingress, and takes any other answer as a service that is up', async () => {
    let knocks = 0
    backend.get(`${crm}/`, () =>
      ++knocks === 1 ? new Response('Bad Gateway', { status: 502 }) : problem(404, 'NotFound', 'Nothing lives here.'),
    )
    const feed = useAppFeedStore().feed('crm')
    watch(feed)
    await flush()
    expect(backend.count(tenantsRoute)).toBe(0)

    await advance(wakeRetryMs)
    await flush()

    expect(backend.count(root)).toBe(2)
    expect(feed.phase.value).toBe('ready')
  })

  it('has nothing to show when the application is awake and its tenants do not come, and keeps asking', async () => {
    backend.get(`${crm}/api/tenants`, () =>
      problem(503, 'PlatformUnavailable', 'The platform did not answer. The application keeps asking.'),
    )
    const feed = useAppFeedStore().feed('crm')
    watch(feed)
    await flush()

    expect(feed.phase.value).toBe('failed')
    expect(feed.ready.value).toBe(false)
    expect(feed.failure.value).toMatchObject({ status: 503, code: 'PlatformUnavailable' })

    backend.get(`${crm}/api/tenants`, () => json(answer()))
    await advance(tenantsPollMs)

    expect(feed.phase.value).toBe('ready')
    expect(feed.failure.value).toBeUndefined()
  })
})

describe('polling the tenants', () => {
  it('asks every ten seconds, and wakes the application only once', async () => {
    expect(tenantsPollMs).toBe(10_000)
    const feed = await watched()
    expect(backend.count(tenantsRoute)).toBe(1)
    expect(feed.live.value).toBe(false)

    await advance(tenantsPollMs - 1)
    expect(backend.count(tenantsRoute)).toBe(1)
    await advance(1)
    expect(backend.count(tenantsRoute)).toBe(2)
    await advance(tenantsPollMs)
    expect(backend.count(tenantsRoute)).toBe(3)

    expect(backend.count(root)).toBe(1)
    expect(backend.count(appRoute)).toBe(1)
  })

  it('asks every three seconds while the application says that a run is on stage', async () => {
    expect(tenantsLivePollMs).toBe(3000)
    answer = () => tenantsOf('crm', (_tenants, live) => void (live.live = true))
    const feed = await watched()
    expect(feed.live.value).toBe(true)

    await advance(tenantsLivePollMs)
    expect(backend.count(tenantsRoute)).toBe(2)
    await advance(tenantsLivePollMs)
    expect(backend.count(tenantsRoute)).toBe(3)

    // The run ended a minute ago: back to ten seconds.
    answer = () => tenantsOf('crm')
    await advance(tenantsLivePollMs)
    expect(backend.count(tenantsRoute)).toBe(4)
    expect(feed.live.value).toBe(false)

    await advance(tenantsLivePollMs)
    expect(backend.count(tenantsRoute)).toBe(4)
    await advance(tenantsPollMs - tenantsLivePollMs)
    expect(backend.count(tenantsRoute)).toBe(5)
  })

  it('learns from the stage that a run started, and does not sit out its ten seconds', async () => {
    let live = false
    backend.get(`${director}/api/stage`, () => json(stageOf((stage) => void (stage.live = live))))
    const stage = useStageStore()
    releases.push(stage.attach())
    const feed = await watched()
    expect(backend.count(tenantsRoute)).toBe(1)

    await advance(3000)
    expect(feed.live.value).toBe(false)
    expect(backend.count(tenantsRoute)).toBe(1)

    // The stage is asked every three seconds; its next answer says that a run is on.
    live = true
    await advance(3000)
    await flush()

    expect(stage.live).toBe(true)
    expect(feed.live.value).toBe(true)
    expect(backend.count(tenantsRoute)).toBe(2)

    // The application itself still says false; the stage keeps the fast pace.
    await advance(tenantsLivePollMs)
    expect(backend.count(tenantsRoute)).toBe(3)
  })

  it('stops while the visitor paused the updates, and wakes the application again at Resume', async () => {
    await watched()
    const activity = useActivityStore()

    activity.pause()
    await flush()
    await advance(60_000)
    expect(backend.count(tenantsRoute)).toBe(1)
    expect(backend.count(root)).toBe(1)

    activity.resume()
    await flush()

    // It may have gone to sleep meanwhile.
    expect(backend.count(root)).toBe(2)
    expect(backend.count(tenantsRoute)).toBe(2)
    await advance(tenantsPollMs)
    expect(backend.count(tenantsRoute)).toBe(3)
  })

  it('knows an answer of now from one of an earlier visit: the application may sleep again', async () => {
    // A page watched the application, got its answer and left.
    const feed = useAppFeedStore().feed('crm')
    expect(feed.fresh.value).toBe(false)
    const leave = feed.watch()
    await flush()
    expect(feed.fresh.value).toBe(true)
    leave()
    await flush()

    // Minutes later nobody has asked, so it scaled to zero. Another page watches it: its door takes its time.
    await advance(6 * 60_000)
    const knock = deferred()
    backend.get(`${crm}/`, () => knock.promise)
    watch(feed)
    await flush()

    // The answer of before still shows, and says nothing of now.
    expect(feed.ready.value).toBe(true)
    expect(feed.phase.value).toBe('ready')
    expect(feed.fresh.value).toBe(false)

    knock.resolve(json({ app: 'crm', solution: 'rst.crm', version: '0.10.0' }))
    await flush()
    expect(feed.fresh.value).toBe(true)
  })

  it('stays fresh through a pause, so Start can end the pause, and asks anew at Resume', async () => {
    const feed = await watched()
    const activity = useActivityStore()

    activity.pause()
    await flush()
    expect(feed.fresh.value).toBe(true)

    const knock = deferred()
    backend.get(`${crm}/`, () => knock.promise)
    activity.resume()
    await flush()
    expect(feed.fresh.value).toBe(false)

    knock.resolve(json({ app: 'crm', solution: 'rst.crm', version: '0.10.0' }))
    await flush()
    expect(feed.fresh.value).toBe(true)
  })

  it('stops after three minutes without an event, with the banner of the pause', async () => {
    const feed = await watched()

    await advance(180_000)
    const calls = backend.count(tenantsRoute)
    expect(calls).toBe(18)
    expect(useActivityStore().idle).toBe(true)
    expect(useBannerStore().banners.map((banner) => banner.id)).toEqual(['paused'])

    await advance(60_000)
    expect(backend.count(tenantsRoute)).toBe(calls)
    // What it showed stays on the page.
    expect(feed.phase.value).toBe('ready')
  })

  it('stops while the page is hidden, and goes on when it shows again', async () => {
    let hidden = false
    Object.defineProperty(document, 'visibilityState', {
      configurable: true,
      get: () => (hidden ? 'hidden' : 'visible'),
    })
    try {
      await watched()

      hidden = true
      document.dispatchEvent(new Event('visibilitychange'))
      await flush()
      await advance(60_000)
      expect(backend.count(tenantsRoute)).toBe(1)

      hidden = false
      document.dispatchEvent(new Event('visibilitychange'))
      await flush()
      expect(backend.count(tenantsRoute)).toBe(2)
    } finally {
      Reflect.deleteProperty(document, 'visibilityState')
    }
  })

  it('drops the answer of a poll that the pause overtook', async () => {
    const feed = await watched()
    const slow = deferred()
    backend.get(`${crm}/api/tenants`, () => slow.promise)
    await advance(tenantsPollMs)

    useActivityStore().pause()
    await flush()
    slow.resolve(json(kaboom()))
    await flush()

    expect(feed.tenant(rocketSkates)!.settings!.tickets).toMatchObject({ prefix: 'BOOM' })
  })

  it('keeps the last good answer when a poll fails, and marks it as such', async () => {
    const feed = await watched()
    backend.get(`${crm}/api/tenants`, networkFailure)

    await advance(tenantsPollMs)

    expect(feed.failure.value).toMatchObject({ status: 0, code: 'Unreachable' })
    expect(feed.phase.value).toBe('ready')
    expect(feed.tenants.value).toHaveLength(3)

    // It keeps its pace, and the next good answer clears the mark.
    backend.get(`${crm}/api/tenants`, () => json(answer()))
    await advance(tenantsPollMs)
    expect(feed.failure.value).toBeUndefined()
    expect(backend.count(tenantsRoute)).toBe(3)
  })

  it('waits as long as a 429 says, says so in a banner, and returns to its pace after a good answer', async () => {
    const feed = await watched()
    const banners = useBannerStore()
    backend.get(`${crm}/api/tenants`, () => problem(429, 'RateLimited', 'Slow down.', { retryAfterSeconds: 25 }))

    await advance(tenantsPollMs)

    expect(feed.waitSeconds.value).toBe(25)
    expect(banners.banners).toEqual([
      {
        id: 'limit-crm',
        title: 'BoomDesk and LairForce CRM asked for a breath',
        description: 'That was a lot of requests. The next update comes in 25 seconds.',
        icon: 'i-lucide-hourglass',
        color: 'warning',
      },
    ])
    expect(feed.tenants.value).toHaveLength(3)

    backend.get(`${crm}/api/tenants`, () => json(answer()))
    await advance(24_999)
    expect(backend.count(tenantsRoute)).toBe(2)

    await advance(1)
    expect(backend.count(tenantsRoute)).toBe(3)
    expect(feed.waitSeconds.value).toBeUndefined()
    expect(feed.failure.value).toBeUndefined()
    expect(banners.banners).toEqual([])

    await advance(tenantsPollMs)
    expect(backend.count(tenantsRoute)).toBe(4)
  })

  it('waits ten seconds at a 429 that names no time', async () => {
    const feed = await watched()
    backend.get(`${crm}/api/tenants`, () => problem(429, 'RateLimited', 'Slow down.'))

    await advance(tenantsPollMs)

    expect(feed.waitSeconds.value).toBe(10)
  })

  it('asks at once on demand', async () => {
    const feed = await watched()

    await advance(4000)
    await feed.refresh()
    expect(backend.count(tenantsRoute)).toBe(2)

    // The ten seconds start again at that answer.
    await advance(tenantsPollMs - 1)
    expect(backend.count(tenantsRoute)).toBe(2)
    await advance(1)
    expect(backend.count(tenantsRoute)).toBe(3)
  })

  it('is one poll for every component that watches the application, and ends with the last of them', async () => {
    const feeds = useAppFeedStore()
    const first = feeds.feed('crm').watch()
    const second = feeds.feed('crm').watch()
    await flush()
    expect(feeds.feed('crm')).toBe(feeds.feed('crm'))
    expect(feeds.all().map((feed) => feed.app)).toEqual(['crm'])
    expect(backend.count(tenantsRoute)).toBe(1)

    first()
    await advance(tenantsPollMs)
    expect(backend.count(tenantsRoute)).toBe(2)

    second()
    await flush()
    await advance(60_000)
    expect(backend.count(tenantsRoute)).toBe(2)
    expect(useActivityStore().pollers).toBe(0)
  })

  it('keeps the time of the application between its answers', async () => {
    answer = () => tenantsOf('crm', undefined, Date.parse('2031-05-05T05:05:05Z'))
    const feed = useAppFeedStore().feed('crm')
    expect(feed.serverNow()).toBeUndefined()
    watch(feed)
    await flush()

    // The visitor's clock says 2026; the application's says 2031, and that is the one that counts.
    expect(feed.serverNow()).toBe(Date.parse('2031-05-05T05:05:05Z'))
    await advance(4000)
    expect(feed.serverNow()).toBe(Date.parse('2031-05-05T05:05:09Z'))
  })
})

describe('what changed since the previous poll', () => {
  it('marks nothing at the first poll', async () => {
    answer = kaboom
    const feed = await watched()

    expect(feed.marks.value).toEqual({})
    expect(feed.marksOf(rocketSkates)).toEqual({})
    expect(feed.marksOf(undefined)).toEqual({})
    expect(useAnnouncerStore().messages).toEqual([])
  })

  it('marks a changed value for ten seconds, with the old value', async () => {
    const feed = await watched()
    answer = kaboom

    await advance(tenantsPollMs)

    expect(feed.marksOf(rocketSkates)).toMatchObject({
      'tickets.prefix': { path: 'tickets.prefix', old: 'BOOM', new: 'KABOOM' },
      'tickets.numberFormat': { path: 'tickets.numberFormat', old: 'BOOM-000000', new: 'KABOOM-000000' },
    })
    expect(Object.keys(feed.marksOf('exe.acme.crm.tunnel-painting'))).toEqual([
      'tickets.prefix',
      'tickets.numberFormat',
    ])
    expect(feed.marksOf(lairForce)).toEqual({})

    // The next poll changes nothing and takes no mark away; the ten seconds do.
    await advance(9999)
    expect(Object.keys(feed.marksOf(rocketSkates))).toHaveLength(2)
    await advance(2)
    expect(feed.marks.value).toEqual({})
  })

  it('announces one sentence per poll and application', async () => {
    await watched()
    const announcer = useAnnouncerStore()
    answer = () =>
      tenantsOf('crm', (tenants) => {
        tenants[0]!.settings.tickets.prefix = 'KABOOM'
        tenants[0]!.settings.tickets.numberFormat = 'KABOOM-000000'
        tenants[1]!.settings.tickets.prefix = 'KABOOM'
        tenants[2]!.settings.seats = 13
      })

    await advance(tenantsPollMs)

    expect(announcer.messages.map((message) => message.text)).toEqual([
      '3 values changed in BoomDesk, 1 in LairForce CRM.',
    ])

    // The same answer again is no news.
    await advance(tenantsPollMs)
    expect(announcer.messages.filter((message) => message.text.includes('changed'))).toHaveLength(0)
  })

  it('marks nothing at the first poll after a pause, and compares again from there', async () => {
    const feed = await watched()
    const activity = useActivityStore()
    activity.pause()
    await flush()

    answer = kaboom
    activity.resume()
    await flush()

    expect(feed.tenant(rocketSkates)!.settings!.tickets).toMatchObject({ prefix: 'KABOOM' })
    expect(feed.marks.value).toEqual({})
    expect(useAnnouncerStore().messages).toEqual([])

    answer = () => tenantsOf('crm', (tenants) => void (tenants[0]!.settings.tickets.prefix = 'BANG'))
    await advance(tenantsPollMs)

    expect(feed.marksOf(rocketSkates)['tickets.prefix']).toMatchObject({ old: 'KABOOM', new: 'BANG' })
  })

  it('marks the status of a tenant as the path "status"', async () => {
    const feed = await watched()
    answer = () => tenantsOf('crm', (tenants) => void (tenants[0]!.status = 'Disabled'))

    await advance(tenantsPollMs)

    expect(feed.marksOf(rocketSkates)).toMatchObject({ status: { old: 'Active', new: 'Disabled' } })
    expect(useAnnouncerStore().messages.map((message) => message.text)).toEqual(['1 value changed in BoomDesk.'])
  })

  it('does not mark every path of a tenant whose settings went away or came back', async () => {
    const feed = await watched()
    answer = () =>
      tenantsOf('crm', (tenants) => {
        const lost = tenants[0] as { settings?: unknown; read: { error: unknown } }
        delete lost.settings
        lost.read.error = { code: 'PlatformUnavailable', message: 'The platform did not answer.' }
      })

    await advance(tenantsPollMs)
    expect(feed.tenant(rocketSkates)!.settings).toBeUndefined()
    expect(feed.marks.value).toEqual({})

    answer = () => tenantsOf('crm')
    await advance(tenantsPollMs)
    expect(feed.marks.value).toEqual({})
  })
})

describe('the session of the visitor', () => {
  const started = { startedAt: '2026-12-01T09:59:00Z', tickets: [{ number: 'BOOM-000001' }] }

  it('says that it started anew when the application lost it', async () => {
    answer = () => tenantsOf('crm', (tenants) => void (tenants[0]!.state = started))
    const feed = await watched()
    expect(feed.restarted.value).toEqual([])

    // Twenty quiet minutes, or a restart: the application answers the empty state.
    answer = () => tenantsOf('crm')
    await advance(tenantsPollMs)
    expect(feed.restarted.value).toEqual([rocketSkates])

    feed.dismissRestarted(rocketSkates)
    expect(feed.restarted.value).toEqual([])

    // Once: an empty state after an empty state is nothing new.
    await advance(tenantsPollMs)
    expect(feed.restarted.value).toEqual([])
  })

  it('says so after a reload too: what the tab saw is kept with the tab', async () => {
    answer = () => tenantsOf('crm', (tenants) => void (tenants[0]!.state = started))
    await watched()

    setActivePinia(createPinia())
    answer = () => tenantsOf('crm')
    const feed = await watched()

    expect(feed.restarted.value).toEqual([rocketSkates])
  })

  it('says nothing for a tenant that the visitor never acted in', async () => {
    const feed = await watched()
    await advance(tenantsPollMs)

    expect(feed.restarted.value).toEqual([])
  })

  it('takes the state that an action answered at once', async () => {
    const feed = await watched()

    feed.setState(rocketSkates, started)

    expect(feed.tenant(rocketSkates)!.state).toEqual(started)
    expect(feed.tenant(lairForce)!.state.startedAt).toBeNull()
  })

  it('keeps the state of an action when a poll that was sent before it answers after it', async () => {
    const feed = await watched()
    const slow = deferred()
    backend.get(`${crm}/api/tenants`, () => slow.promise)
    await advance(tenantsPollMs)

    // The action answers while the poll is on its way; the poll then brings the state of before the action.
    feed.setState(rocketSkates, started)
    slow.resolve(json(tenantsOf('crm')))
    await flush()

    expect(feed.tenant(rocketSkates)!.state).toEqual(started)
    expect(feed.restarted.value).toEqual([])

    // A poll that was sent after the action is newer than it.
    const later = { ...started, tickets: [{ number: 'BOOM-000001' }, { number: 'BOOM-000002' }] }
    backend.get(`${crm}/api/tenants`, () => json(tenantsOf('crm', (tenants) => void (tenants[0]!.state = later))))
    await advance(tenantsPollMs)
    expect(feed.tenant(rocketSkates)!.state).toEqual(later)
  })
})

describe('the composables', () => {
  it('useAppTenants watches the application for as long as its component lives', async () => {
    const scope = effectScope()
    const feed = scope.run(() => useAppTenants('crm'))!
    await flush()
    expect(feed.phase.value).toBe('ready')
    expect(backend.count(tenantsRoute)).toBe(1)

    scope.stop()
    await flush()
    await advance(60_000)
    expect(backend.count(tenantsRoute)).toBe(1)
  })

  it('useAppFeeds watches a list that changes, and knows when every application answered', async () => {
    const hr = 'http://hr.test'
    const knock = deferred()
    backend.get(`${hr}/`, () => knock.promise)
    backend.get(`${hr}/api/app`, () => problem(503, 'PlatformUnavailable', 'Later.'))
    backend.get(`${hr}/api/tenants`, () => json(tenantsOf('hr')))

    const apps = ref<AppName[]>([])
    const scope = effectScope()
    const feeds = scope.run(() => useAppFeeds(apps))!
    await flush()
    // No application to wait for is no reason to open Start.
    expect(feeds.allReady.value).toBe(false)
    expect(backend.calls).toEqual([])

    apps.value = ['crm', 'hr', 'crm']
    await flush()
    expect(feeds.feeds.value.map((feed) => feed.app)).toEqual(['crm', 'hr'])
    expect(feeds.of('crm')!.ready.value).toBe(true)
    expect(feeds.of('hr')!.ready.value).toBe(false)
    expect(feeds.of('cad')).toBeUndefined()
    expect(feeds.allReady.value).toBe(false)

    knock.resolve(json({ app: 'hr', version: '0.10.0' }))
    await flush()
    expect(feeds.allReady.value).toBe(true)

    // An application that leaves the list is let go; the rest with the component.
    apps.value = ['hr']
    await flush()
    const crmCalls = backend.count(tenantsRoute)
    await advance(tenantsPollMs)
    expect(backend.count(tenantsRoute)).toBe(crmCalls)
    expect(backend.count(`GET ${hr}/api/tenants`)).toBe(2)

    scope.stop()
    await flush()
    await advance(60_000)
    expect(backend.count(`GET ${hr}/api/tenants`)).toBe(2)
  })

  it('useAppFeeds keeps the gate of Start closed for an application that only answered an earlier page', async () => {
    // The visitor looked at the application, and went on to pages that do not ask it.
    const before = effectScope()
    before.run(() => useAppTenants('crm'))
    await flush()
    before.stop()
    await flush()
    await advance(6 * 60_000)

    // A scenario's player watches it now. It sleeps, and its door takes its time.
    const knock = deferred()
    backend.get(`${crm}/`, () => knock.promise)
    const scope = effectScope()
    const feeds = scope.run(() => useAppFeeds(['crm']))!
    await flush()

    // Its answer of before still shows, and the gate stays closed: a run would play to a sleeping application.
    expect(feeds.of('crm')!.ready.value).toBe(true)
    expect(feeds.allReady.value).toBe(false)

    knock.resolve(json({ app: 'crm', solution: 'rst.crm', version: '0.10.0' }))
    await flush()
    expect(feeds.allReady.value).toBe(true)

    scope.stop()
    await flush()
  })
})
