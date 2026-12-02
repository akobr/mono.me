import './assets/css/main.css'
import { createApp } from 'vue'
import { createPinia } from 'pinia'
import { VueQueryPlugin } from '@tanstack/vue-query'
import { z } from 'zod'
import ui from '@nuxt/ui/vue-plugin'
import App from './App.vue'
import { configureApi } from './boot/api'
import { loadAppConfig, setAppConfig, type AppConfig } from './boot/app-config'
import { createAuth, loadAuthConfiguration } from './boot/auth'
import { createQueryClient } from './boot/query'
import { createAppRouter } from './router'
import { useSessionStore, type AuthFactory } from './stores/session'

// The e2e mode (vite --mode e2e) serves the 2S API, the Director and the applications from MSW and signs in a fake
// visitor. The checks are static, so production builds drop the mock modules entirely.
const isMock = import.meta.env.MODE === 'e2e'

if (isMock) {
  const { startMockApi } = await import('./mock/browser')
  await startMockApi()
}

/** The configuration of the deployment: a file of the app's own origin, so the mount does not wait for a backend. */
async function configure(): Promise<AppConfig | undefined> {
  try {
    const config = await loadAppConfig()
    setAppConfig({ config })
    return config
  } catch (error) {
    setAppConfig({ error: error instanceof Error ? error.message : String(error) })
    return undefined
  }
}

const app = createApp(App)
// Zod would probe `new Function` for its JIT, which the production CSP (script-src 'self') reports as a violation.
z.config({ jitless: true })

app.use(createPinia())
const config = await configure()

// The SDK serves the three user calls of the session and the anonymous discovery.
const session = useSessionStore()
if (config) {
  configureApi(config, {
    // A visitor has no token, so their requests carry no Authorization header and nothing signs them in.
    getAccessToken: (options) => session.getAccessToken(options),
    onUnauthorized: () => session.expire(),
  })
}

app.use(VueQueryPlugin, { queryClient: createQueryClient() })
app.use(createAppRouter())
app.use(ui)
app.mount('#app')

// The sign-in boots behind the mounted app: the discovery of the 2S API, which may be asleep, then the AuthKit
// client. The applications and the scenarios do not wait for it, and work when it fails.
if (config) {
  // The mock asks for the discovery too, so its sign-in boots, and fails, the way the real one does.
  const factory: AuthFactory = isMock
    ? async () => {
        await loadAuthConfiguration(config)
        return (await import('./mock/auth')).createMockAuth()
      }
    : (hooks) => createAuth(config, hooks)
  void session.boot(factory)
}
