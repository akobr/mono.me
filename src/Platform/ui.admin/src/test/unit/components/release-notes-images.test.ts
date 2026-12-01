import { afterEach, describe, expect, it, vi } from 'vitest'
import ReleaseNotesDialog from '@/components/shell/ReleaseNotesDialog.vue'
import { useReleaseNotes } from '@/composables/useReleaseNotes'
import { mountInApp, settle } from '../../helpers'

// A highlight of the release notes may show a picture under its sentence (424-367). The notes of this version have
// none, so the test gives the dialog notes with one.
vi.mock('@/utils/release-notes', async (importOriginal) => {
  const original = await importOriginal<typeof import('@/utils/release-notes')>()
  return {
    ...original,
    latestRelease: {
      ...original.latestRelease,
      highlights: [
        'A sentence without a picture.',
        { text: 'The graph has a legend.', image: '/assets/0.2.0-graph-abc123.png', alt: 'The graph with its legend' },
      ],
    },
  }
})

const releaseNotes = useReleaseNotes()

afterEach(() => {
  releaseNotes.hide()
  document.body.innerHTML = ''
})

describe('pictures in the release notes dialog', () => {
  it('shows the picture of a highlight under its sentence, lazily, with its text alternative', async () => {
    const view = mountInApp(ReleaseNotesDialog)
    releaseNotes.show()
    await settle()

    const items = [...document.body.querySelectorAll('[data-release-notes] li')]
    expect(items.map((item) => item.textContent?.trim())).toEqual([
      'A sentence without a picture.',
      'The graph has a legend.',
    ])
    expect(items[0]?.querySelector('img')).toBeNull()

    const image = items[1]?.querySelector('img')
    expect(image?.getAttribute('src')).toBe('/assets/0.2.0-graph-abc123.png')
    expect(image?.getAttribute('alt')).toBe('The graph with its legend')
    expect(image?.getAttribute('loading')).toBe('lazy')
    view.host.unmount()
  })

  it('opens the picture at full size in a new tab', async () => {
    const view = mountInApp(ReleaseNotesDialog)
    releaseNotes.show()
    await settle()

    const link = document.body.querySelector('[data-release-image]')
    expect(link?.getAttribute('href')).toBe('/assets/0.2.0-graph-abc123.png')
    expect(link?.getAttribute('target')).toBe('_blank')
    expect(link?.getAttribute('aria-label')).toBe('The graph with its legend (full size)')
    view.host.unmount()
  })
})
