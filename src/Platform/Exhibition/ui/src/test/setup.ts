import { afterEach, beforeEach } from 'vitest'
import { nextTick } from 'vue'
import { createPinia, setActivePinia } from 'pinia'
import { configureStoryteller } from '@42for.net/2splatform.sdk'
import { setAppConfig } from '@/boot/app-config'
import { testConfig } from './config'
import { unmountAll } from './mounted'

// Every test starts with fresh stores, empty storage, the test configuration and an SDK pointing at the MSW test
// origin. A test of the session's wiring configures the SDK again with configureApi.
beforeEach(() => {
  setActivePinia(createPinia())
  setAppConfig({ config: testConfig })
  configureStoryteller({ baseUrl: testConfig.apiBaseUrl, getAccessToken: () => 'test-token' })
})

afterEach(async () => {
  unmountAll()
  // Let watchers flush their writes before the storage is cleared.
  await nextTick()
  // Tests in the node environment (test/unit/build) have no Web Storage.
  globalThis.localStorage?.clear()
  globalThis.sessionStorage?.clear()
})
