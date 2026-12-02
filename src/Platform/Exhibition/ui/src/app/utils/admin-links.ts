/**
 * Links into the admin UI. Every page of a view lives below `{adminUrl}/{organization}/{project}/{view}/`; the paths
 * of a scenario's `admin` entries and the links of a tenant are relative to it.
 */

/** A view of a project: the exhibition itself, or its stage. */
export interface AdminScope {
  organization: string
  project: string
  view: string
}

/** The view that the seed holds and nobody writes. */
export const exhibitionView = 'default'

/** The view that the applications read and the Director writes, until the Director names another (setStageView). */
export const defaultStageView = 'stage'

/** The page a link opens when it names none. */
export const adminHomePath = 'annotations'

/**
 * The address of a page of a view in the admin UI. `path` is relative to the view (`annotations`,
 * `modeling/compare?key=usg.acme.crm&to=default`); a leading slash is dropped. The names are encoded, the path is
 * kept as it is: it may carry a query.
 */
export function adminLink(adminUrl: string, scope: AdminScope, path: string = adminHomePath): string {
  const view = [scope.organization, scope.project, scope.view].map(encodeURIComponent).join('/')
  return `${adminUrl.replace(/\/+$/, '')}/${view}/${path.replace(/^\/+/, '')}`
}
