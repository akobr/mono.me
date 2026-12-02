import { computed, ref, watch } from 'vue'
import { defineStore } from 'pinia'
import { useBannerStore } from '@/stores/banners'
import { steadyNow } from '@/utils/server-clock'
import { pauseTexts } from '@/utils/shell-texts'

/** After this long without a pointer, key, wheel, scroll or touch event the exhibition pauses its updates. */
export const idleAfterMs = 3 * 60_000

/** The id of the pause banner in the banner store. */
export const pauseBannerId = 'paused'

// What counts as the visitor being there. Capturing, so a component that stops an event does not hide it.
const activityEvents = ['pointerdown', 'pointermove', 'keydown', 'wheel', 'scroll', 'touchstart'] as const

/**
 * Whether the exhibition may ask its backends for updates (spec 5.5, "Pause"). It may while the page is visible, the
 * visitor did not press Pause updates, and something moved in the last three minutes. Every poller attaches itself
 * and stops while `active` is false, so an idle exhibition lets the applications scale to zero.
 *
 * A hidden page resumes by itself when it shows again. A pause by the visitor or by the three minutes shows a banner
 * and ends with one click on Resume: a pointer that merely moves does not wake five services.
 */
export const useActivityStore = defineStore('activity', () => {
  const banners = useBannerStore()

  const visible = ref(typeof document === 'undefined' || document.visibilityState !== 'hidden')
  /** The visitor pressed Pause updates. */
  const userPaused = ref(false)
  /** Three minutes went by without an event. */
  const idle = ref(false)
  /** How many pollers depend on the activity. Without one nothing is watched and nothing pauses. */
  const pollers = ref(0)

  const paused = computed(() => userPaused.value || idle.value)
  const active = computed(() => visible.value && !paused.value)

  let lastEventAt = steadyNow()
  let idleTimer: ReturnType<typeof setTimeout> | undefined

  const onEvent = () => {
    lastEventAt = steadyNow()
  }

  const onVisibility = () => {
    visible.value = document.visibilityState !== 'hidden'
  }

  function clearIdleTimer(): void {
    clearTimeout(idleTimer)
    idleTimer = undefined
  }

  /** One timer, armed for the moment the last event turns three minutes old; an event only moves a number. */
  function armIdleTimer(): void {
    clearIdleTimer()
    if (pollers.value === 0 || idle.value) {
      return
    }

    const wait = Math.max(0, idleAfterMs - (steadyNow() - lastEventAt))
    idleTimer = setTimeout(() => {
      if (steadyNow() - lastEventAt >= idleAfterMs) {
        idle.value = true
        idleTimer = undefined
      } else {
        armIdleTimer()
      }
    }, wait)
  }

  function listen(on: boolean): void {
    for (const type of activityEvents) {
      if (on) {
        window.addEventListener(type, onEvent, { capture: true, passive: true })
      } else {
        window.removeEventListener(type, onEvent, { capture: true })
      }
    }

    if (on) {
      document.addEventListener('visibilitychange', onVisibility)
      onVisibility()
    } else {
      document.removeEventListener('visibilitychange', onVisibility)
    }
  }

  /**
   * A poller starts to depend on the activity; the returned function ends that. Opening a page that polls counts as
   * an event, so the three minutes start there.
   */
  function attach(): () => void {
    pollers.value++
    if (pollers.value === 1) {
      lastEventAt = steadyNow()
      listen(true)
      armIdleTimer()
    }

    let attached = true
    return () => {
      if (!attached) {
        return
      }
      attached = false
      pollers.value--

      if (pollers.value === 0) {
        listen(false)
        clearIdleTimer()
        // Nothing polls, so nothing is paused by the clock; the visitor's own pause stays their choice.
        idle.value = false
      }
    }
  }

  /** Pause updates: the visitor's own pause. */
  function pause(): void {
    userPaused.value = true
  }

  /** Resume: ends both kinds of pause, and the three minutes start again. */
  function resume(): void {
    userPaused.value = false
    idle.value = false
    lastEventAt = steadyNow()
    armIdleTimer()
  }

  // The banner says why nothing updates, and resumes with one click. It shows only while something would poll.
  watch(
    [paused, idle, pollers],
    () => {
      if (!paused.value || pollers.value === 0) {
        banners.hide(pauseBannerId)
        return
      }

      const texts = userPaused.value ? pauseTexts.user : pauseTexts.idle
      banners.show({
        id: pauseBannerId,
        title: texts.title,
        description: texts.description,
        icon: userPaused.value ? 'i-lucide-circle-pause' : 'i-lucide-moon',
        actions: [{ label: pauseTexts.resume, onClick: resume }],
      })
    },
    { immediate: true },
  )

  return { visible, userPaused, idle, paused, active, pollers, attach, pause, resume }
})
