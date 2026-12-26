// Work whose result several parts of the page wait for, such as the download of a file or the reading of a video: it is
// done once for all of them, and the last results are kept, because a comparison and the player open the same recordings
// again and again. No DOM, so Node's test runner checks it.
const Megabyte = 1024 * 1024

// load(item, { signal, onProgress }) gives a result with its size in bytes, such as a Blob. A load that nobody waits for
// any more is aborted, a failed one is not kept, at most parallel run at a time, and finished ones are kept up to limit
// bytes, the last used ones.
export function createShared({ load, limit = 400 * Megabyte, parallel = 4 }) {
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
      const result = await load(entry.item, { signal: entry.controller.signal, onProgress: share => entry.listeners.forEach(tell => tell(share)) })
      entry.size = result.size
      entry.done = true
      entry.resolve(result)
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
    const entry = { key, item, size: 0, done: false, waiting: 0, listeners: new Set(), controller: new AbortController() }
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
    // The result of the item, whose key names its content; aborting the signal only ends this wait. onProgress is told
    // the share that is done, for a load that tells it.
    async get(key, item, { signal, onProgress } = {}) {
      signal?.throwIfAborted()
      let entry = entries.get(key)
      if (entry) {
        entries.delete(key)
        entries.set(key, entry)
      } else {
        entry = start(key, item)
      }

      entry.waiting++
      if (onProgress) {
        entry.listeners.add(onProgress)
      }

      let stop = null
      const aborted = new Promise((_, reject) => {
        stop = () => reject(signal.reason)
        signal?.addEventListener('abort', stop, { once: true })
      })
      try {
        return await (signal ? Promise.race([entry.promise, aborted]) : entry.promise)
      } finally {
        signal?.removeEventListener('abort', stop)
        entry.listeners.delete(onProgress)
        leave(entry)
      }
    },
  }
}
