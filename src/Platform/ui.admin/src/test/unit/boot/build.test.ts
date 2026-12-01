import { describe, expect, it } from 'vitest'
import { buildFingerprint, buildVersion, parseBuild, runningBuild } from '@/boot/build'

// The build of a tab and of a deployed index.html, so a tab can tell that a newer build is deployed (424-367).

/** The head of a built index.html, as Vite writes it. */
const builtIndex = ({ entry = 'index-B3uN_4dJ', css = 'index-Cff94I6c', version = '1.2.3' } = {}) => `<!doctype html>
<html lang="en">
  <head>
    <meta charset="UTF-8" />
    <link rel="icon" type="image/png" sizes="32x32" href="/favicon-32x32.png" />
    <title>2S Admin</title>
    <script src="/theme-init.js"></script>
    <script type="module" crossorigin src="/assets/${entry}.js"></script>
    <link rel="modulepreload" crossorigin href="/assets/runtime-core.esm-bundler-DC3Tigql.js">
    <link rel="modulepreload" crossorigin href="/assets/Button-B3oJ1j23.js">
    <link rel="stylesheet" crossorigin href="/assets/${css}.css">
    <meta name="2s-admin-version" content="${version}">
  </head>
  <body>
    <div id="app" class="isolate"></div>
  </body>
</html>`

/** A document fragment with the given head, as the tests of a live document need. */
function fragment(html: string): DocumentFragment {
  const template = document.createElement('template')
  template.innerHTML = html
  return template.content
}

describe('buildFingerprint', () => {
  it('lists the module scripts and stylesheets of assets/, sorted, without the preloads, scripts and icons', () => {
    expect(buildFingerprint(fragment(builtIndex()), '/')).toBe('/assets/index-B3uN_4dJ.js\n/assets/index-Cff94I6c.css')
  })

  it('changes with the entry and with the stylesheet, and stays for the same bundle', () => {
    const base = buildFingerprint(fragment(builtIndex()), '/')
    expect(buildFingerprint(fragment(builtIndex()), '/')).toBe(base)
    expect(buildFingerprint(fragment(builtIndex({ version: '9.9.9' })), '/')).toBe(base)
    expect(buildFingerprint(fragment(builtIndex({ entry: 'index-Other123' })), '/')).not.toBe(base)
    expect(buildFingerprint(fragment(builtIndex({ css: 'index-Other123' })), '/')).not.toBe(base)
  })

  it('has none on the dev server, whose entry is the source', () => {
    const dev = '<script type="module" src="/@vite/client"></script><script type="module" src="/app/main.ts"></script>'
    expect(buildFingerprint(fragment(dev), '/')).toBeUndefined()
    expect(buildFingerprint(fragment('<p>Captive portal</p>'), '/')).toBeUndefined()
  })

  it('takes the assets of the base the app is served from', () => {
    const html =
      '<script type="module" src="/admin/assets/index-A.js"></script><link rel="stylesheet" href="/assets/x.css">'
    expect(buildFingerprint(fragment(html), '/admin/')).toBe('/admin/assets/index-A.js')
    expect(buildFingerprint(fragment(html), '/admin')).toBe('/admin/assets/index-A.js')
  })

  it('reads absolute and relative addresses as their paths, once each', () => {
    const html = `<script type="module" src="${location.origin}/assets/index-A.js"></script>
      <script type="module" src="assets/index-A.js"></script>`
    expect(buildFingerprint(fragment(html), '/')).toBe('/assets/index-A.js')
  })

  it('leaves out the addresses of another origin, such as those of an extension', () => {
    const html = `<script type="module" src="/assets/index-A.js"></script>
      <script type="module" src="chrome-extension://abcdef/assets/inpage-B.js"></script>
      <link rel="stylesheet" href="https://cdn.example.com/assets/x.css">`
    expect(buildFingerprint(fragment(html), '/')).toBe('/assets/index-A.js')
  })
})

describe('buildVersion', () => {
  it('reads the meta tag of the version', () => {
    expect(buildVersion(fragment(builtIndex({ version: ' 2.0.0 ' })))).toBe('2.0.0')
  })

  it('has none without the tag or with an empty one', () => {
    expect(buildVersion(fragment('<title>x</title>'))).toBeUndefined()
    expect(buildVersion(fragment('<meta name="2s-admin-version" content="">'))).toBeUndefined()
  })
})

describe('parseBuild', () => {
  it('reads the version and the fingerprint of a whole index.html', () => {
    expect(parseBuild(builtIndex({ version: '0.2.0' }))).toEqual({
      version: '0.2.0',
      fingerprint: '/assets/index-B3uN_4dJ.js\n/assets/index-Cff94I6c.css',
    })
  })

  it('reads nothing from a page that is not a build', () => {
    expect(parseBuild('{"apiBaseUrl":"/api"}')).toEqual({ version: undefined, fingerprint: undefined })
  })
})

describe('runningBuild', () => {
  it('has the version of the bundle, and no fingerprint without a built index.html', () => {
    expect(runningBuild).toEqual({ version: __APP_VERSION__, fingerprint: undefined })
  })
})
