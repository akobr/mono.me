// @vitest-environment node
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'
import { latestRelease, releaseNotesUrl } from '@/utils/release-notes'

// A release raises the version of package.json, replaces latestRelease and adds its section to the release notes on
// 42for.net (424-367): this test fails when one of them is forgotten.
const root = new URL('../../../', import.meta.url)
const readJson = (file: string) => JSON.parse(readFileSync(new URL(file, root), 'utf8'))
const releaseNotesPage = fileURLToPath(new URL('../../../../docs/42for.net/platform/release-notes.md', root))

describe('the release notes of this version', () => {
  it('are those of the version of the build, of package.json and of package-lock.json', () => {
    const lock = readJson('package-lock.json')

    expect(latestRelease.version).toBe(__APP_VERSION__)
    expect(readJson('package.json').version).toBe(latestRelease.version)
    expect(lock.version).toBe(latestRelease.version)
    expect(lock.packages[''].version).toBe(latestRelease.version)
  })

  it('name a real day of release', () => {
    expect(latestRelease.date).toMatch(/^\d{4}-\d{2}-\d{2}$/)
    expect(new Date(`${latestRelease.date}T00:00:00Z`).toISOString().slice(0, 10)).toBe(latestRelease.date)
  })

  it('stay short: a summary and one to six highlights', () => {
    expect(latestRelease.summary.trim()).not.toBe('')
    expect(latestRelease.summary.length).toBeLessThanOrEqual(300)
    expect(latestRelease.highlights.length).toBeGreaterThanOrEqual(1)
    expect(latestRelease.highlights.length).toBeLessThanOrEqual(6)
    for (const highlight of latestRelease.highlights) {
      expect(highlight.trim()).not.toBe('')
      expect(highlight.length).toBeLessThanOrEqual(200)
    }
  })

  it('have their section on the release notes page of 42for.net, which the dialog links to', () => {
    const page = readFileSync(releaseNotesPage, 'utf8')
    const anchor = `v${latestRelease.version.replaceAll('.', '-')}`
    const heading = new RegExp(`^## ${latestRelease.version.replaceAll('.', '\\.')} \\{#${anchor}\\}$`, 'm')

    expect(page).toMatch(heading)
    // The newest version comes first.
    expect(page.match(/^## .+$/m)?.[0]).toBe(`## ${latestRelease.version} {#${anchor}}`)
    expect(releaseNotesUrl).toBe('https://42for.net/platform/release-notes')
  })
})
