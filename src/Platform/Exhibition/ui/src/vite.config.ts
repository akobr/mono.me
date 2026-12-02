import { realpathSync } from 'node:fs'
import { fileURLToPath, URL } from 'node:url'
import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import VueRouter from 'vue-router/vite'
import ui from '@nuxt/ui/vite'
import vueDevTools from 'vite-plugin-vue-devtools'
import { mockServiceWorker } from './build/mock-service-worker.ts'
import { sdkFreshness } from './build/sdk-freshness.ts'

// The real path of the project. Vite gives modules their real paths, so through a junction or symlink (such as
// C:/Users/me/work -> D:/work) the router plugin, which resolves the pages from the working directory, would match no
// page and leave definePage() in the bundle ("definePage is not defined" at run time).
const root = realpathSync.native(fileURLToPath(new URL('.', import.meta.url)))

export default defineConfig(({ command, mode }) => ({
  plugins: [
    // Vue Router 5 file-based routing; must come before vue().
    VueRouter({ root, routesFolder: 'app/pages', dts: 'app/typed-router.d.ts' }),
    vue(),
    ui({
      ui: {
        colors: { primary: 'purple', neutral: 'zinc' },
        // Nuxt UI draws a solid button at 75 % of its color while the pointer is on it. On the dark theme that
        // leaves the label of a primary one at 4.1:1, under the 4.5:1 of WCAG AA. 85 % keeps it readable in both
        // themes and still shows that the pointer is there. Every solid primary button of the app gets it here.
        button: {
          compoundVariants: [
            { color: 'primary', variant: 'solid', class: 'hover:bg-primary/85 active:bg-primary/85' },
            // The focus ring has the accent color (main.css). On a filled button it needs a gap to show at all.
            { variant: 'solid', class: 'focus-visible:outline-2 focus-visible:outline-offset-2' },
          ],
        },
      },
      autoImport: { dirs: ['app/composables', 'app/stores'], dts: 'app/auto-imports.d.ts' },
      components: { dirs: ['app/components'], dts: 'app/components.d.ts' },
      // Bundle the lucide icons used in the source, so no request goes to the Iconify API (CSP connect-src).
      // TypeScript files are scanned too: the icons of the applications and the wizard are defined there.
      icon: { clientBundle: { scan: { globInclude: ['app/**/*.{vue,ts}'] } } },
    }),
    command === 'serve' && mode === 'development' && vueDevTools(),
    mode === 'e2e' && mockServiceWorker(),
    sdkFreshness(),
  ],
  resolve: { alias: { '@': fileURLToPath(new URL('./app', import.meta.url)) } },
  // The dev server pre-bundles the dependencies it finds by crawling from index.html. The pages sit behind the
  // virtual vue-router/auto-routes module and the components are auto-imported, so the crawl would miss most of
  // the app, and every page that imports a new package would re-optimize the dependencies and reload the app.
  optimizeDeps: {
    entries: ['index.html', 'app/**/*.{vue,ts}', '!app/**/*.d.ts'],
    // Imported only by the generated routes.
    include: ['vue-router/experimental'],
  },
  build: {
    target: 'es2022',
    sourcemap: true,
    // Fonts stay files: inlined data: fonts would need font-src data: in the CSP.
    assetsInlineLimit: (file) => (/\.(woff2?|ttf|otf)$/.test(file) ? false : undefined),
  },
}))
