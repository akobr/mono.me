import { createRouter, createWebHistory, type Router } from 'vue-router'
import { handleHotUpdate, routes } from 'vue-router/auto-routes'
import { followPages } from './page-title'

/**
 * Routes come from app/pages (Vue Router 5 file-based routing). There is no guard: every page is open to everyone,
 * and nothing redirects to a sign-in. After each navigation the page gets its title, and the focus when the page
 * changed (`followPages`).
 */
export function createAppRouter(): Router {
  const router = createRouter({
    history: createWebHistory(import.meta.env.BASE_URL),
    routes,
    // A new page starts at its top. A change of the query alone (a step of the wizard, a tenant) keeps the place:
    // the page moves the focus itself.
    scrollBehavior: (to, from, saved) => saved ?? (to.path === from.path ? undefined : { top: 0 }),
  })

  followPages(router)

  if (import.meta.hot) {
    handleHotUpdate(router)
  }

  return router
}
