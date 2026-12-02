import { onScopeDispose, ref, type Ref } from 'vue'

/**
 * A number that moves once per interval while the calling component lives. A computed that reads it runs again with
 * every tick, which is how a text such as "read 4 s ago" or the countdown of a hold stays right:
 *
 *   const tick = useTick()
 *   const ago = computed(() => (tick.value, formatAgo(feed.serverNow()! - readAt)))
 */
export function useTick(milliseconds = 1000): Readonly<Ref<number>> {
  const tick = ref(0)
  const timer = setInterval(() => {
    tick.value++
  }, milliseconds)

  onScopeDispose(() => clearInterval(timer))
  return tick
}
