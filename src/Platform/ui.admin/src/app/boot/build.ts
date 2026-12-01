// The build this tab runs, and the build an index.html describes, so a tab can tell that a newer one is deployed
// (424-367).

export interface BuildInfo {
  /** The version of package.json of the build. */
  version: string
  /** The hashed entry of the build; undefined without a built index.html (the dev server, the unit tests). */
  fingerprint?: string
}

/** The name of the meta tag of index.html with the version (build/app-version.ts). */
const versionMetaName = '2s-admin-version'

/**
 * The fingerprint of an index.html: the module scripts and stylesheets it loads from assets/, sorted. Vite names them
 * by their content, and the name of the entry follows the chunks and the CSS it imports, the lazy pages' too, so a new
 * bundle has a new fingerprint and a redeployment of the same bundle keeps it. The modulepreload links are left out:
 * their hashes reach the entry's.
 */
export function buildFingerprint(root: ParentNode, base: string = import.meta.env.BASE_URL): string | undefined {
  const assets = `${base.endsWith('/') ? base : `${base}/`}assets/`
  const paths = [
    ...[...root.querySelectorAll<HTMLScriptElement>('script[type="module"][src]')].map((script) =>
      script.getAttribute('src'),
    ),
    ...[...root.querySelectorAll<HTMLLinkElement>('link[rel="stylesheet"][href]')].map((link) =>
      link.getAttribute('href'),
    ),
  ]
    .map((value) => pathOf(value))
    .filter((path): path is string => path !== undefined && path.startsWith(assets))

  return paths.length ? [...new Set(paths)].toSorted().join('\n') : undefined
}

/** The version a built index.html names. */
export function buildVersion(root: ParentNode): string | undefined {
  const content = root.querySelector(`meta[name="${versionMetaName}"]`)?.getAttribute('content')?.trim()
  return content || undefined
}

/**
 * The build an index.html describes. The HTML goes into a <template>, whose content is inert: no script runs and no
 * stylesheet loads, in a browser or in happy-dom (which would fetch the stylesheets of a DOMParser document).
 */
export function parseBuild(html: string): Partial<BuildInfo> {
  const template = document.createElement('template')
  template.innerHTML = html
  return { version: buildVersion(template.content), fingerprint: buildFingerprint(template.content) }
}

/** The path of an address of this origin; another origin (an extension, say) is no part of the build. */
function pathOf(value: string | null): string | undefined {
  if (!value) {
    return undefined
  }
  try {
    const url = new URL(value, location.href)
    return url.origin === location.origin ? url.pathname : undefined
  } catch {
    return undefined
  }
}

/**
 * The build of this tab. Read once, when the module is evaluated: the module is in the static import graph of main.ts,
 * so this runs before the app starts, and before Vite's preload helper adds the stylesheets of lazy pages to the head.
 */
export const runningBuild: BuildInfo = {
  version: __APP_VERSION__,
  fingerprint: typeof document === 'undefined' ? undefined : buildFingerprint(document),
}
