// @vitest-environment node
import { mkdtemp, rm, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { afterEach, describe, expect, it } from 'vitest'
import type { HtmlTagDescriptor, Plugin } from 'vite'
import { appVersion, readAppVersion, versionMetaName } from '../../../build/app-version.ts'

// The version of the admin UI is the version of its package.json (424-367).
const root = fileURLToPath(new URL('../../..', import.meta.url))
let folder: string | undefined

afterEach(async () => {
  if (folder) {
    await rm(folder, { recursive: true, force: true })
    folder = undefined
  }
})

async function packageJson(content: unknown): Promise<string> {
  folder ??= await mkdtemp(path.join(tmpdir(), 'app-version-'))
  const file = path.join(folder, 'package.json')
  await writeFile(file, JSON.stringify(content))
  return file
}

const call = <T>(hook: Plugin[keyof Plugin]) => (hook as unknown as () => T)()

describe('readAppVersion', () => {
  it('reads the version of the package.json of the admin UI', () => {
    expect(readAppVersion(path.join(root, 'package.json'))).toBe(__APP_VERSION__)
  })

  it.each(['1.2.3', '0.10.0', '2.0.0-beta.1', '1.0.0-rc-2'])('takes %s', async (version) => {
    expect(readAppVersion(await packageJson({ version }))).toBe(version)
  })

  it.each([undefined, 1, '', '1.2', 'v1.2.3', '1.2.3.4', '1.2.3+build'])('refuses %s', async (version) => {
    const file = await packageJson({ name: 'x', version })
    expect(() => readAppVersion(file)).toThrow(/must be a semantic version/)
  })
})

describe('the appVersion plugin', () => {
  it('defines __APP_VERSION__ for the bundle', () => {
    const plugin = appVersion('1.2.3')
    expect(call(plugin.config)).toEqual({ define: { __APP_VERSION__: '"1.2.3"' } })
  })

  it('puts the version into a meta tag of the head of index.html', () => {
    const plugin = appVersion('1.2.3')
    const tags = call<HtmlTagDescriptor[]>(plugin.transformIndexHtml)
    expect(tags).toEqual([{ tag: 'meta', attrs: { name: '2s-admin-version', content: '1.2.3' }, injectTo: 'head' }])
    expect(versionMetaName).toBe('2s-admin-version')
  })

  it('is defined in the unit tests through the Vite configuration', () => {
    expect(__APP_VERSION__).toMatch(/^\d+\.\d+\.\d+/)
  })
})
