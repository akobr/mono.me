// The client of the local helper and its downloads: node --test "test/*.test.mjs".
import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { fileOf, noticesOf, readRecording } from '../public/tools/recording-player/recording.js'
import { createShared } from '../public/tools/recording-player/shared.js'
import { createSource } from '../public/tools/recording-player/source.js'

const turn = () => new Promise(done => setImmediate(done))

// Downloads whose loads the test ends itself: loads[n].end(blob) or .fail(error).
function downloads(options) {
  const loads = []
  const load = (item, { signal, onProgress }) => new Promise((end, fail) => {
    loads.push({ item, signal, onProgress, end, fail })
    signal.addEventListener('abort', () => fail(signal.reason))
  })
  return { loads, ...createShared({ load, ...options }) }
}

describe('shared downloads', () => {
  it('loads a file once for everybody who waits for it, and keeps it', async () => {
    const { get, loads } = downloads()
    const waiting = [get('a', 1), get('a', 1)]
    assert.equal(loads.length, 1)
    const blob = new Blob(['video'])
    loads[0].end(blob)
    assert.deepEqual(await Promise.all(waiting), [blob, blob])
    assert.equal(await get('a', 1), blob)
    assert.equal(loads.length, 1)
  })

  it('goes on while one of its waiters is there, and ends with the last', async () => {
    const { get, loads } = downloads()
    const [first, second] = [new AbortController(), new AbortController()]
    const waits = [first, second].map(({ signal }) => get('a', 1, { signal }))
    first.abort()
    await assert.rejects(waits[0], { name: 'AbortError' })
    assert.equal(loads[0].signal.aborted, false)
    second.abort()
    await assert.rejects(waits[1], { name: 'AbortError' })
    assert.equal(loads[0].signal.aborted, true)

    const again = get('a', 1)
    assert.equal(loads.length, 2, 'an aborted download is not kept')
    loads[1].end(new Blob(['x']))
    await again
  })

  it('tells everybody who waits how far it is', async () => {
    const { get, loads } = downloads()
    const told = []
    const waits = ['first', 'second'].map(name => get('a', 1, { onProgress: share => told.push(`${name} ${share}`) }))
    loads[0].onProgress(0.5)
    loads[0].end(new Blob(['x']))
    await Promise.all(waits)
    loads[0].onProgress(1)
    assert.deepEqual(told, ['first 0.5', 'second 0.5'])
  })

  it('does not keep a failed one', async () => {
    const { get, loads } = downloads()
    const failed = get('a', 1)
    loads[0].fail(new Error('502'))
    await assert.rejects(failed, /502/)
    const again = get('a', 1)
    loads[1].end(new Blob(['x']))
    assert.equal((await again).size, 1)
  })

  it('runs four at a time, and drops one nobody waits for from the queue', async () => {
    const { get, loads } = downloads()
    const queued = new AbortController()
    const waits = ['a', 'b', 'c', 'd'].map(key => get(key, key))
    const given = get('e', 'e', { signal: queued.signal })
    const last = get('f', 'f')
    assert.deepEqual(loads.map(load => load.item), ['a', 'b', 'c', 'd'])
    queued.abort()
    await assert.rejects(given, { name: 'AbortError' })
    loads[1].end(new Blob(['x']))
    await waits[1]
    await turn()
    assert.deepEqual(loads.map(load => load.item), ['a', 'b', 'c', 'd', 'f'])
    loads.forEach(load => load.end(new Blob(['x'])))
    await Promise.all([...waits, last])
  })

  it('keeps the last used files within its limit', async () => {
    const { get, loads } = downloads({ limit: 10 })
    const load = async key => {
      const count = loads.length
      const wait = get(key, key)
      loads[count]?.end(new Blob(['1234']))
      await wait
      return loads.length > count
    }
    assert.deepEqual([await load('a'), await load('b'), await load('a'), await load('c')], [true, true, false, true])
    assert.deepEqual([await load('a'), await load('b')], [false, true], 'b was used longest ago')
  })
})

describe('the client of the helper', () => {
  // A helper with the answers by their paths; every asked path is kept.
  function helper(answers) {
    const asked = []
    const source = createSource({
      fetch: async (path, { signal } = {}) => {
        signal?.throwIfAborted()
        asked.push(path)
        const body = answers[path]
        return new Response(typeof body === 'string' ? body : JSON.stringify(body ?? { error: 'not found' }), { status: body === undefined ? 404 : 200 })
      },
    })
    return { asked, source }
  }

  it('downloads the known files of a set when they are read, and each once', async () => {
    const base = 'case-12-20261224-3e91e25'
    const listed = { base, files: ['webm', 'timeline.json', 'cast', 'vtt'].map(suffix => ({ name: `${base}.${suffix}`, size: 3, modified: 7 })) }
    const raw = suffix => `/store/raw/12/${base}.${suffix}`
    const { asked, source } = helper({
      '/source': { kind: 'folder', name: 'recordings' },
      [raw('timeline.json')]: JSON.stringify({ schema: '42.ui-automation.timeline.v1', steps: [{ index: 1, title: 'Open', startMs: 0, endMs: 5 }], video: { durationMs: 9 } }),
      [raw('vtt')]: 'WEBVTT',
    })
    await source.connect()
    const set = source.recordingSet('12', listed)
    const recording = await readRecording(set)
    await readRecording(set)
    assert.deepEqual(asked, ['/source', raw('timeline.json'), raw('vtt')])
    assert.deepEqual([recording.rows.length, recording.captions, recording.durationMs], [1, 'WEBVTT', 9])
    assert.deepEqual(noticesOf(recording), [])
    await assert.rejects(fileOf(recording.video), /case-12-20261224-3e91e25\.webm could not be downloaded \(404\)/)

    // Another file under the same name one day.
    const newer = source.recordingSet('12', { base, files: listed.files.map(file => ({ ...file, modified: 8 })) })
    await readRecording(newer)
    assert.equal(asked.length, 6)

    // The object of a file tells whether it is still the same one.
    const [first, again, other] = await Promise.all([set, source.recordingSet('12', listed), newer].map(item => fileOf(item.captions)))
    assert.deepEqual([first === again, first === other, first.name], [true, false, `${base}.vtt`])
  })

  it('names a file it cannot read, and reads the rest', async () => {
    const file = (name, content) => ({ name, file: new File([content], name) })
    const recording = await readRecording({ base: 'recording', timeline: file('timeline.json', '{'), chapters: file('chapters.vtt', 'WEBVTT\n\n00:00.000 --> 00:01.000\nStep 1 · Open') })
    assert.deepEqual(recording.problems, ['timeline.json: The timeline is not JSON.'])
    assert.equal(recording.rows[0].title, 'Open')
    assert.equal(noticesOf(recording).length, 3)

    const odd = await readRecording({ base: 'recording', timeline: file('timeline.json', '{ "schema": "42.ui-automation.timeline.v1", "steps": [null] }'), chapters: file('chapters.vtt', 'WEBVTT\n\n00:00.000 --> 00:01.000\nStep 1 · Open') })
    assert.deepEqual([odd.problems, odd.timeline, odd.rows[0].title], [['timeline.json: The timeline has a step or an event without its data.'], null, 'Open'])
  })

  it('ends a reading with its signal', async () => {
    const stop = new AbortController()
    const reading = readRecording({ base: 'x', log: { name: 'x.log', load: ({ signal }) => new Promise((_, fail) => signal.addEventListener('abort', () => fail(signal.reason))) } }, { signal: stop.signal })
    stop.abort()
    await assert.rejects(reading, { name: 'AbortError' })
  })

  it('finds a case by its exact id, whatever its letters', async () => {
    const { source } = helper({ '/source': { kind: 'folder' }, '/store/cases?q=sch-typ-06': [{ id: 'SCH-TYP-061' }, { id: 'SCH-TYP-06' }] })
    await source.connect()
    assert.equal((await source.caseOf(null, 'sch-typ-06')).id, 'SCH-TYP-06')
  })
})
