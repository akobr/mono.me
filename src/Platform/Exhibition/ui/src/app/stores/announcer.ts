import { ref } from 'vue'
import { defineStore } from 'pinia'

/** How long a sentence stays in the live region. A screen reader takes it when it appears; this only tidies up. */
export const announcementLifetimeMs = 8000

/** A sentence in the live region. */
export interface Announcement {
  id: number
  text: string
}

/**
 * What a screen reader is told about a change that a sighted visitor sees as a mark (spec 5.7): one sentence per
 * poll and application, such as "3 values changed in BoomDesk." ChangeAnnouncer in the layout holds the polite live
 * region. Times that tick ("read 4 s ago") stay outside it: they would talk without end.
 */
export const useAnnouncerStore = defineStore('announcer', () => {
  /**
   * The sentences that are in the region now, the oldest first. Each is its own element there, so two applications
   * that change in the same moment are both read, and the same sentence twice is read twice.
   */
  const messages = ref<readonly Announcement[]>([])
  let last = 0

  /** Says the sentence once. */
  function announce(text: string): void {
    const id = ++last
    messages.value = [...messages.value, { id, text }]
    setTimeout(() => {
      messages.value = messages.value.filter((message) => message.id !== id)
    }, announcementLifetimeMs)
  }

  return { messages, announce }
})
