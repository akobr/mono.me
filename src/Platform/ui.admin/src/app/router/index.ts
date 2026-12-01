import { createRouter, createWebHistory, type Router } from 'vue-router'
import { handleHotUpdate, routes } from 'vue-router/auto-routes'
import { runningBuild } from '@/boot/build'
import { installChunkErrorRecovery } from './chunk-errors'
import { installAuthGuard } from './guards/auth'
import { installContextGuard } from './guards/context'
import { installPageMemoryGuard } from './guards/page-memory'
import { installTelemetryGuard } from './guards/telemetry'

/** Routes come from app/pages (Vue Router 5 file-based routing); guards run in registration order. */
export function createAppRouter(): Router {
  const router = createRouter({ history: createWebHistory(import.meta.env.BASE_URL), routes })

  installAuthGuard(router)
  installContextGuard(router)
  installPageMemoryGuard(router)
  installTelemetryGuard(router)
  // After a deployment the lazy pages of the old build are gone (424-367). Only in a built app: on the dev server a page
  // with a compile error fails as a chunk too, and Vite shows its own overlay.
  if (runningBuild.fingerprint) {
    installChunkErrorRecovery(router)
  }

  if (import.meta.hot) {
    handleHotUpdate(router)
  }

  return router
}
