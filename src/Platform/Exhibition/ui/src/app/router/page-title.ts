import { nextTick } from 'vue'
import type { RouteLocationNormalized, Router } from 'vue-router'
import { appCards, appTexts, isAppName } from '@/utils/apps'
import { stepNames, stepOf } from '@/utils/wizard'

/** The name of the app: the end of every title. */
export const appTitle = '2S Exhibition'

/** An id as the catalog writes one. Anything else of an address stays out of the title. */
const scenarioId = /^[a-z0-9]+(?:-[a-z0-9]+)*$/

/** The part of a route that names its page. The parameters and the query are text of the address: untrusted. */
export interface TitledRoute {
  name?: RouteLocationNormalized['name'] | null
  params: Readonly<Record<string, unknown>>
  query: Readonly<Record<string, unknown>>
}

/**
 * What a page is called, from its address alone, so the title is right before a backend answered. A name of the
 * address is untrusted: an application is named only when it is one of the four, a scenario only by an id that
 * reads like one. The steps of the wizard are named as steps, because two of them share their names with pages.
 */
export function pageName(to: TitledRoute): string | undefined {
  const { app, id } = to.params

  switch (to.name) {
    case '/':
      return `Wizard: ${stepNames[stepOf(to.query.step)]}`
    case '/apps/':
      return 'Applications'
    case '/apps/[app]':
      return isAppName(app) ? appCards[app].title : appTexts.notFound.title
    case '/scenarios/':
      return 'Scenarios'
    case '/scenarios/[id]':
      return typeof id === 'string' && scenarioId.test(id) ? `Scenario ${id}` : 'Scenario'
    case '/callback':
      return 'Signing in'
    case '/[...path]':
      return 'Page not found'
    default:
      return undefined
  }
}

/** The title of the document for a page: "LooneyCAD · 2S Exhibition". */
export function pageTitle(to: TitledRoute): string {
  const name = pageName(to)
  return name === undefined ? appTitle : `${name} · ${appTitle}`
}

/**
 * Tells a visitor that the page changed, which a single-page app does not do by itself. Every page gets its own
 * title: a tab, a history entry and a bookmark say where they lead, and a screen reader can ask for it. And when the
 * visitor goes from one page to another, the focus moves to the page (`<main id="main">` of the layout), so a
 * screen reader and a keyboard go on from its start and not from a link that is gone.
 *
 * The first page moves no focus: the browser reads it as it loads. A change of the query alone (a step of the
 * wizard, a tenant) is still the same page, which moves the focus itself.
 */
export function followPages(router: Router): void {
  router.afterEach((to, from, failure) => {
    // A navigation that did not happen leaves the page, its title and the focus as they are.
    if (failure) {
      return
    }

    document.title = pageTitle(to)

    if (from.matched.length > 0 && to.path !== from.path) {
      // After the new page is drawn. It keeps its scroll position: that is the router's to decide.
      void nextTick(() => document.getElementById('main')?.focus({ preventScroll: true }))
    }
  })
}
