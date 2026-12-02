import { nextTick } from 'vue'

/**
 * Runs an action whose controls are held while it is on its way. A held button is disabled, and a browser takes the
 * focus from a disabled element, so a keyboard would have to find the button again after every incident. This gives
 * the focus back once the action is over. It leaves the focus alone when the visitor moved it meanwhile, and when
 * the element is gone or still held.
 */
export async function keepingFocus<T>(action: () => Promise<T>): Promise<T> {
  const active = document.activeElement
  const focused = active instanceof HTMLElement && active !== document.body ? active : undefined

  try {
    return await action()
  } finally {
    if (focused) {
      // The controls are free again with the next render.
      await nextTick()
      const lost = document.activeElement === null || document.activeElement === document.body
      // A control that is still held takes no focus: the call does nothing then.
      if (lost && focused.isConnected) {
        focused.focus({ preventScroll: true })
      }
    }
  }
}
