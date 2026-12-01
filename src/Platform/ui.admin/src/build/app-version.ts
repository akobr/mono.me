import { readFileSync } from 'node:fs'
import type { Plugin } from 'vite'

// The version of the admin UI is the version of its package.json, raised with each release and its notes (424-367).
// The build carries it twice: as __APP_VERSION__ in the bundle, for the footer and the release notes, and in a meta tag
// of index.html, from which a running tab reads the version of a newer deployment.

/** The name of the meta tag of index.html that holds the version. */
export const versionMetaName = '2s-admin-version'

const semanticVersion = /^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$/

/** The version of the admin UI: the version of package.json. */
export function readAppVersion(packageJsonPath: string): string {
  const { version } = JSON.parse(readFileSync(packageJsonPath, 'utf8')) as { version?: unknown }
  if (typeof version !== 'string' || !semanticVersion.test(version)) {
    throw new Error(`The version of ${packageJsonPath} must be a semantic version (major.minor.patch).`)
  }
  return version
}

/** Puts the version into the bundle (__APP_VERSION__) and into index.html (<meta name="2s-admin-version">). */
export function appVersion(version: string): Plugin {
  return {
    name: '2s-admin:app-version',
    config: () => ({ define: { __APP_VERSION__: JSON.stringify(version) } }),
    transformIndexHtml: () => [
      { tag: 'meta', attrs: { name: versionMetaName, content: version }, injectTo: 'head' },
    ],
  }
}
