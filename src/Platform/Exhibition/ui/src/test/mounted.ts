/** What a test mounted, so the setup can unmount it: a component left mounted keeps reacting to the next test's stores. */
const mounted = new Set<{ unmount: () => void }>()

export function track<T extends { unmount: () => void }>(wrapper: T): T {
  mounted.add(wrapper)
  return wrapper
}

export function unmountAll(): void {
  for (const wrapper of mounted) {
    try {
      wrapper.unmount()
    } catch {
      // a test unmounted it itself
    }
  }
  mounted.clear()
}
