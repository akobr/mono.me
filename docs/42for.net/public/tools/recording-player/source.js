// The client of the local helper (tools/recording-player-server.mjs): the projects, cases and recording sets of Testiny
// or of a recording store, and the files of a set. The files are downloaded once for everybody who waits for them, and
// the newest of them are kept, because a comparison and the player open the same recordings again and again.
import { classify, rawPathOf, sourceOf } from './recording-set.js'

const Megabyte = 1024 * 1024

// Shared downloads: load(item, signal) gives a Blob. A download that nobody waits for any more is aborted, a failed one
// is not kept, at most parallel run at a time, and finished ones are kept up to limit bytes, the last used ones.
export function createDownloads({ load, limit = 400 * Megabyte, parallel = 4 }) {
  const entries = new Map()
  const queue = []
  let running = 0

  function drop(entry) {
    if (entries.get(entry.key) === entry) {
      entries.delete(entry.key)
    }
  }

  function shrink() {
    let kept = [...entries.values()].reduce((sum, entry) => sum + entry.size, 0)
    for (const entry of [...entries.values()]) {
      if (kept <= limit) {
        return
      }

      if (entry.size > 0) {
        kept -= entry.size
        drop(entry)
      }
    }
  }

  async function run(entry) {
    running++
    try {
      const blob = await load(entry.item, entry.controller.signal)
      entry.size = blob.size
      entry.done = true
      entry.resolve(blob)
      shrink()
    } catch (error) {
      drop(entry)
      entry.reject(error)
    } finally {
      running--
      next()
    }
  }

  function next() {
    while (running < parallel && queue.length > 0) {
      run(queue.shift())
    }
  }

  function start(key, item) {
    const entry = { key, item, size: 0, done: false, waiting: 0, controller: new AbortController() }
    entry.promise = new Promise((resolve, reject) => Object.assign(entry, { resolve, reject }))
    // Every waiter handles the failure itself; without one left there is nobody to tell.
    entry.promise.catch(() => {})
    entries.set(key, entry)
    queue.push(entry)
    next()
    return entry
  }

  function leave(entry) {
    entry.waiting--
    if (entry.waiting === 0 && !entry.done) {
      drop(entry)
      const queued = queue.indexOf(entry)
      if (queued >= 0) {
        queue.splice(queued, 1)
      }

      entry.controller.abort()
    }
  }

  return {
    // The Blob of the item, whose key names its content; aborting the signal only ends this wait.
    async get(key, item, { signal } = {}) {
      signal?.throwIfAborted()
      let entry = entries.get(key)
      if (entry) {
        entries.delete(key)
        entries.set(key, entry)
      } else {
        entry = start(key, item)
      }

      entry.waiting++
      let stop = null
      const aborted = new Promise((_, reject) => {
        stop = () => reject(signal.reason)
        signal?.addEventListener('abort', stop, { once: true })
      })
      try {
        return await (signal ? Promise.race([entry.promise, aborted]) : entry.promise)
      } finally {
        signal?.removeEventListener('abort', stop)
        leave(entry)
      }
    },
  }
}

export function createSource({ fetch: get, limit, parallel } = {}) {
  let found = null
  const downloads = createDownloads({
    limit,
    parallel,
    async load({ path, name }, signal) {
      const response = await get(path, { signal })
      if (!response.ok) {
        throw new Error(`${name} could not be downloaded (${response.status}).`)
      }

      return response.blob()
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
    async fileOf(caseId, file, { signal } = {}) {
      const path = rawPathOf(found, caseId, file)
      const key = found.store ? `${path}|${file.size}|${file.modified}` : path
      return new File([await downloads.get(key, { path, name: file.name }, { signal })], file.name)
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
