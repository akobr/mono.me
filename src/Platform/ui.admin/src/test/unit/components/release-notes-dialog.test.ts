import { afterEach, describe, expect, it } from 'vitest'
import type { AuthService } from '@/boot/auth'
import { setBootState } from '@/boot/state'
import ReleaseNotesDialog from '@/components/shell/ReleaseNotesDialog.vue'
import { useReleaseNotes } from '@/composables/useReleaseNotes'
import { applyDateFormat } from '@/utils/dates'
import { latestRelease } from '@/utils/release-notes'
import { mountInApp, settle } from '../../helpers'

// "What's new": the short release notes of the version of this build (424-367).
const releaseNotes = useReleaseNotes()

afterEach(() => {
  setBootState({ status: 'error', message: 'The application has not started yet.' })
  applyDateFormat('yyyy-mm-dd')
  releaseNotes.hide()
  document.body.innerHTML = ''
})

async function openDialog(release?: string) {
  setBootState({
    status: 'ready',
    auth: {} as AuthService,
    config: { apiBaseUrl: 'http://api.test/api', environmentName: 'production', release },
  })
  const view = mountInApp(ReleaseNotesDialog)
  releaseNotes.show()
  await settle()
  const dialog = document.body.querySelector<HTMLElement>('[role="dialog"]')
  return { ...view, dialog }
}

describe('the release notes dialog', () => {
  it('is closed until it is asked for', async () => {
    const view = mountInApp(ReleaseNotesDialog)
    await settle()

    expect(document.body.querySelector('[role="dialog"]')).toBeNull()
    view.host.unmount()
  })

  it('shows what is new in this version: the title, the day, the summary and the highlights', async () => {
    const { host, dialog } = await openDialog()

    expect(dialog?.querySelector('h2')?.textContent).toBe(`What's new in ${__APP_VERSION__}`)
    expect(latestRelease.version).toBe(__APP_VERSION__)
    expect(dialog?.textContent).toContain(`Released on ${latestRelease.date}`)
    expect(dialog?.textContent).not.toContain('build')
    expect(dialog?.querySelector('[data-release-notes] p')?.textContent).toBe(latestRelease.summary)
    const items = [...(dialog?.querySelectorAll('[data-release-notes] li') ?? [])].map((item) => item.textContent)
    expect(items).toEqual(latestRelease.highlights)
    host.unmount()
  })

  it('names the build of the deployment and writes the day in the date format of the user', async () => {
    applyDateFormat('dd.mm.yyyy')
    const { host, dialog } = await openDialog('3ff2298f4a0123456789abcdef0123456789abcd')

    const [year, month, day] = latestRelease.date.split('-')
    expect(dialog?.textContent).toContain(`Released on ${day}.${month}.${year} · build 3ff2298`)
    host.unmount()
  })

  it('links to the release notes of every version on 42for.net, in a new tab', async () => {
    const { host, dialog } = await openDialog()

    const link = [...(dialog?.querySelectorAll('a') ?? [])].find((anchor) => anchor.textContent?.includes('All release notes'))
    expect(link?.getAttribute('href')).toBe('https://42for.net/platform/release-notes')
    expect(link?.getAttribute('target')).toBe('_blank')
    host.unmount()
  })

  it('closes with the button of its header', async () => {
    const { host, dialog } = await openDialog()

    dialog?.querySelector<HTMLButtonElement>('button[aria-label="Close"]')?.click()
    await settle()
    expect(releaseNotes.open.value).toBe(false)
    host.unmount()
  })
})
