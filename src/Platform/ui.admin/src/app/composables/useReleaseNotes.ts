import { ref } from 'vue'

const open = ref(false)

/** The dialog "What's new": the short release notes of this version (424-367). */
export function useReleaseNotes() {
  return {
    open,
    show: () => (open.value = true),
    hide: () => (open.value = false),
  }
}
