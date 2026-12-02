import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { nextTick } from 'vue'
import { idleAfterMs, pauseBannerId, useActivityStore } from '@/stores/activity'
import { useBannerStore } from '@/stores/banners'

// The pause of the updates (spec 5.5, "Pause"): the page is hidden, the visitor pressed Pause updates, or nothing
// moved for three minutes.

let hidden = false

// What a test attaches, it lets go of at its end: a store that is left listening would hear the next test's events.
const releases: (() => void)[] = []

/** A poller that depends on the activity; the returned function ends that before the test does. */
function attach(): () => void {
  const release = useActivityStore().attach()
  releases.push(release)
  return release
}

function setHidden(value: boolean): void {
  hidden = value
  document.dispatchEvent(new Event('visibilitychange'))
}

beforeEach(() => {
  vi.useFakeTimers()
  hidden = false
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => (hidden ? 'hidden' : 'visible') })
})

afterEach(() => {
  for (const release of releases.splice(0)) {
    release()
  }
  vi.useRealTimers()
  Reflect.deleteProperty(document, 'visibilityState')
})

const pauseBanner = () => useBannerStore().banners.find((banner) => banner.id === pauseBannerId)

describe('the activity of the visitor', () => {
  it('is there at the start, and nothing is watched before something polls', async () => {
    const listen = vi.spyOn(window, 'addEventListener')
    const activity = useActivityStore()

    expect(activity.active).toBe(true)
    expect(activity.paused).toBe(false)
    expect(listen).not.toHaveBeenCalled()

    // Without a poller nothing pauses, however long nothing moves.
    await vi.advanceTimersByTimeAsync(idleAfterMs * 2)
    expect(activity.active).toBe(true)
    expect(pauseBanner()).toBeUndefined()
  })

  it('pauses after three minutes without an event, with a banner that resumes with one click', async () => {
    expect(idleAfterMs).toBe(180_000)
    const activity = useActivityStore()
    attach()

    await vi.advanceTimersByTimeAsync(idleAfterMs - 1)
    expect(activity.active).toBe(true)
    expect(pauseBanner()).toBeUndefined()

    await vi.advanceTimersByTimeAsync(1)
    expect(activity.idle).toBe(true)
    expect(activity.paused).toBe(true)
    expect(activity.active).toBe(false)

    const banner = pauseBanner()!
    expect(banner.title).toBe('The exhibition paused')
    expect(banner.description).toBe(
      'Nothing moved for three minutes, so it stopped asking for updates and lets the applications sleep.',
    )
    expect(banner.actions!.map((action) => action.label)).toEqual(['Resume'])

    banner.actions![0]!.onClick!()
    await nextTick()

    expect(activity.active).toBe(true)
    expect(activity.idle).toBe(false)
    expect(pauseBanner()).toBeUndefined()

    // The three minutes start again at the click.
    await vi.advanceTimersByTimeAsync(idleAfterMs - 1)
    expect(activity.active).toBe(true)
    await vi.advanceTimersByTimeAsync(1)
    expect(activity.active).toBe(false)
  })

  it.each(['pointerdown', 'pointermove', 'keydown', 'wheel', 'scroll', 'touchstart'])(
    'takes a %s event as the visitor being there',
    async (type) => {
      const activity = useActivityStore()
      attach()

      await vi.advanceTimersByTimeAsync(idleAfterMs - 1000)
      window.dispatchEvent(new Event(type))

      // Three minutes after the event, not after the start.
      await vi.advanceTimersByTimeAsync(idleAfterMs - 1)
      expect(activity.active).toBe(true)
      await vi.advanceTimersByTimeAsync(1)
      expect(activity.active).toBe(false)
    },
  )

  it('sees an event that a component stopped', async () => {
    const activity = useActivityStore()
    attach()
    const button = document.body.appendChild(document.createElement('button'))
    button.addEventListener('pointerdown', (event) => event.stopPropagation())

    await vi.advanceTimersByTimeAsync(idleAfterMs - 1000)
    button.dispatchEvent(new Event('pointerdown', { bubbles: true }))
    await vi.advanceTimersByTimeAsync(2000)

    expect(activity.active).toBe(true)
    button.remove()
  })

  it('stays paused when the pointer merely moves: only Resume wakes the applications', async () => {
    const activity = useActivityStore()
    attach()
    await vi.advanceTimersByTimeAsync(idleAfterMs)
    expect(activity.paused).toBe(true)

    window.dispatchEvent(new Event('pointermove'))
    window.dispatchEvent(new Event('keydown'))
    await vi.advanceTimersByTimeAsync(1000)

    expect(activity.paused).toBe(true)
    expect(pauseBanner()).toBeDefined()
  })

  it('pauses when the visitor presses Pause updates, and says so in its own words', async () => {
    const activity = useActivityStore()
    attach()

    activity.pause()
    await nextTick()

    expect(activity.userPaused).toBe(true)
    expect(activity.active).toBe(false)
    expect(pauseBanner()).toMatchObject({
      title: 'Updates are paused',
      description: 'The exhibition asks for nothing while paused, so the applications get to sleep.',
    })

    // The visitor's own pause does not end by itself, and not with the three minutes.
    window.dispatchEvent(new Event('pointermove'))
    await vi.advanceTimersByTimeAsync(idleAfterMs * 2)
    expect(activity.userPaused).toBe(true)

    activity.resume()
    await nextTick()

    expect(activity.active).toBe(true)
    expect(activity.paused).toBe(false)
    expect(pauseBanner()).toBeUndefined()
  })

  it('stops while the page is hidden and goes on by itself when it shows again, without a banner', async () => {
    const activity = useActivityStore()
    attach()

    setHidden(true)
    await nextTick()
    expect(activity.visible).toBe(false)
    expect(activity.active).toBe(false)
    expect(activity.paused).toBe(false)
    expect(pauseBanner()).toBeUndefined()

    setHidden(false)
    await nextTick()
    expect(activity.active).toBe(true)
  })

  it('is paused by the three minutes also while the page is hidden', async () => {
    const activity = useActivityStore()
    attach()

    setHidden(true)
    await vi.advanceTimersByTimeAsync(idleAfterMs)
    setHidden(false)
    await nextTick()

    expect(activity.visible).toBe(true)
    expect(activity.active).toBe(false)
    expect(pauseBanner()!.title).toBe('The exhibition paused')
  })

  it('counts its pollers, and lets go of everything with the last one', async () => {
    const stopListening = vi.spyOn(window, 'removeEventListener')
    const activity = useActivityStore()
    const first = attach()
    const second = attach()
    expect(activity.pollers).toBe(2)

    first()
    first()
    expect(activity.pollers).toBe(1)
    expect(stopListening).not.toHaveBeenCalled()

    await vi.advanceTimersByTimeAsync(idleAfterMs)
    expect(pauseBanner()).toBeDefined()

    second()
    await nextTick()

    expect(activity.pollers).toBe(0)
    expect(stopListening).toHaveBeenCalledTimes(6)
    // Nothing polls, so nothing is paused by the clock, and no banner talks about it.
    expect(activity.idle).toBe(false)
    expect(pauseBanner()).toBeUndefined()

    // The next page that polls starts with three fresh minutes.
    attach()
    await vi.advanceTimersByTimeAsync(idleAfterMs - 1)
    expect(activity.active).toBe(true)
  })

  it('keeps the pause of the visitor from one page to the next, and shows the banner again there', async () => {
    const activity = useActivityStore()
    const leave = attach()
    activity.pause()
    await nextTick()

    leave()
    await nextTick()
    expect(pauseBanner()).toBeUndefined()
    expect(activity.userPaused).toBe(true)

    attach()
    await nextTick()
    expect(pauseBanner()!.title).toBe('Updates are paused')
  })
})
