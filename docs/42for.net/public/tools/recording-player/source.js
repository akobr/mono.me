// The client of the local helper (tools/recording-player-server.mjs): the projects, cases and recording sets of Testiny
// or of a recording store, and the files of a set, which are downloaded once for everybody who waits for them: a file is
// one object as long as it is kept.
import { classify, rawPathOf, sourceOf } from './recording-set.js'
import { createShared } from './shared.js'

export function createSource({ fetch: get, limit, parallel } = {}) {
  let found = null
  const downloads = createShared({
    limit,
    parallel,
    async load({ path, name }, { signal }) {
      const response = await get(path, { signal })
      if (!response.ok) {
        throw new Error(`${name} could not be downloaded (${response.status}).`)
      }

      return new File([await response.blob()], name)
    },
  })

  async function ask(path, signal) {
    const response = await get(path, { headers: { Accept: 'application/json' }, signal })
    const body = await response.json().catch(() => ({}))
    if (!response.ok) {
      throw new Error(body.error ?? `The helper answered ${response.status}.`)
    }

    return body
  }

  const source = {
    // Whether the recordings are in a store, not in Testiny; false before connect.
    get store() {
      return found?.store ?? false
    },

    // The source as the page names it (sourceOf), or null for an answer that is none.
    async connect() {
      found = sourceOf(await ask('/source'))
      return found
    },

    // The projects of Testiny: { projects: [{ id, key, name }], named }.
    projects: () => ask('/testiny/status'),

    // The cases that match, { id, title } each; a store has no projects.
    findCases: (project, query, { signal } = {}) => ask(found.store
      ? `/store/cases?q=${encodeURIComponent(query)}`
      : `/testiny/cases?project=${encodeURIComponent(project)}&q=${encodeURIComponent(query)}`, signal),

    // The case with exactly this id (without regard to case), or null.
    async caseOf(project, id, { signal } = {}) {
      const cases = await source.findCases(project, found.store ? id : `TC-${id}`, { signal })
      return cases.find(item => String(item.id).toLowerCase() === String(id).toLowerCase()) ?? null
    },

    // The recording sets of a case, newest first: { base, date, commit, variant, files } each.
    setsOf: (project, caseId, { signal } = {}) => ask(found.store
      ? `/store/sets?case=${encodeURIComponent(caseId)}`
      : `/testiny/sets?project=${encodeURIComponent(project)}&case=${encodeURIComponent(caseId)}`, signal),

    // A file of a listed set. A store may hold another file under the same name one day, so its size and time count too.
    fileOf(caseId, file, { signal } = {}) {
      const path = rawPathOf(found, caseId, file)
      const key = found.store ? `${path}|${file.size}|${file.modified}` : path
      return downloads.get(key, { path, name: file.name }, { signal })
    },

    // A listed set as groupFiles gives the set of dropped files; each part is downloaded when it is read.
    recordingSet(caseId, listed) {
      const set = { base: listed.base }
      for (const file of listed.files) {
        const kind = classify(file.name)?.kind
        if (kind && !set[kind]) {
          set[kind] = { name: file.name, load: options => source.fileOf(caseId, file, options) }
        }
      }

      return set
    },
  }
  return source
}
