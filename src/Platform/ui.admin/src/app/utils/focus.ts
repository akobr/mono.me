import { nextTick } from 'vue'

/**
 * Gives the focus back to an element that lost it by being disabled for a while: a button that shows loading is
 * disabled. A dialog opened next then finds it, and returns the focus to it. A focus that moved elsewhere stays there.
 */
export async function returnFocus(element: Element | null): Promise<void> {
  await nextTick()
  if (document.activeElement === document.body && element instanceof HTMLElement) {
    element.focus()
  }
}
