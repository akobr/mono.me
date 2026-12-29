// Which two recordings the comparison takes, and what it says about them.
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { comparisonNotices, entryOf, guessText, loadComparison, pairToOffer } from '../public/tools/recording-player/compare-load.js'
import { compareRecordings } from '../public/tools/recording-player/recording-compare.js'
import { groupFiles } from '../public/tools/recording-player/recording-set.js'
import { click, filesOf, inputOf, outputOf, timelineOf, visible } from './browser/support/recordings.mjs'

const steps = [{ title: 'Delete the machine', expected: 'It is gone.', events: [click('button "Delete"'), visible('text "No machines"')] }]

// The entries of sets as the files of a drop give them, or as the helper lists them (isListed), whose files are loaded;
// reads collects the names of the files that were read.
function entriesOf(sets, reads = [], { isListed = false } = {}) {
  const files = sets.flatMap(({ folder = '', files }) => Object.entries(files).map(([name, content]) => ({ name, folder, file: { name, text: async () => (reads.push(name), content.toString()) } })))
  const partOf = part => (isListed && part.file ? { name: part.name, load: async () => part.file } : part)
  return groupFiles(files).map(set => entryOf(Object.fromEntries(Object.entries(set).map(([kind, part]) => [kind, partOf(part)]))))
}

const recorded = ({ date, commit, branch = 'main', startedAt = `${date}T10:00:00Z`, layout, video = Buffer.from('video'), without = [], variant = null, ...more }) => {
  const timeline = timelineOf({ steps, commit: `${commit}0000`, branch, startedAt, ...more })
  return filesOf({ caseId: more.caseId, date, commit, variant, video, timeline: without.includes('timeline') ? null : timeline, input: without.includes('input') ? null : inputOf(timeline, { variant }), output: without.includes('output') ? null : outputOf(timeline, {}, { layout, variant }) })
}
const first = recorded({ date: '2026-12-01', commit: 'aaaaaa1' })
const second = recorded({ date: '2026-12-10', commit: 'aaaaaa2' })
const third = recorded({ date: '2026-12-20', commit: 'aaaaaa3' })
const keyOf = set => set.base

test('the newest whole recording is compared with the newest older one', async () => {
  const reads = []
  const unfinished = recorded({ date: '2026-12-25', commit: 'aaaaaa4', video: null })
  const { newer, older, guess, result } = await loadComparison(entriesOf([first, second, third, unfinished], reads, { isListed: true }))
  assert.deepEqual([older.entry.key, newer.entry.key], [second.base, third.base])
  assert.deepEqual(guess, { objections: [] })
  assert.match(guessText(guess), /newest one before it with the same variant and layout/)
  assert.deepEqual(result.rows.map(row => row.status), ['same', 'same'])
  assert.deepEqual(reads.filter(name => name.startsWith(first.base)), [], 'nothing of the others is read')
  assert.deepEqual(reads.filter(name => name.endsWith('.webm')), [], 'no video is read before the comparison is shown')
})

test('two chosen recordings are compared whatever speaks against them', async () => {
  const { newer, older, guess } = await loadComparison(entriesOf([first, second, third]), { newer: keyOf(first), older: keyOf(third) })
  assert.deepEqual([older.entry.commit, newer.entry.commit, guess], ['aaaaaa3', 'aaaaaa1', null])
  assert.ok(comparisonNotices({ older, newer, result: { notices: [], borrowed: null } }).some(notice => notice.startsWith('The sides are swapped')))
})

test('a recording twice, a missing one, a single one and none are no comparison', async () => {
  const entries = entriesOf([first, second])
  assert.deepEqual(await loadComparison(entries, { newer: keyOf(first), older: keyOf(first) }), { problem: 'same', key: keyOf(first) })
  assert.deepEqual(await loadComparison(entries, { newer: keyOf(first), older: 'gone' }), { problem: 'missing', key: 'gone' })
  assert.deepEqual(await loadComparison(entries, { newer: keyOf(first) }), { problem: 'alone', key: keyOf(first) })
  assert.deepEqual(await loadComparison(entriesOf([first])), { problem: 'alone', key: keyOf(first) })
  assert.deepEqual(await loadComparison([]), { problem: 'empty', key: null })
})

test('a recording of another case is never the page\'s own choice', async () => {
  const other = recorded({ caseId: '13', date: '2026-12-10', commit: 'aaaaaa5', method: 'Other_Test' })
  assert.equal((await loadComparison(entriesOf([other, third]), { newer: keyOf(third) })).problem, 'alone')

  const comparison = await loadComparison(entriesOf([other, third]), { newer: keyOf(third), older: keyOf(other) })
  assert.match(comparisonNotices(comparison)[0], /two different cases/)
})

test('a case whose id is spelled in other letters is the same one', async () => {
  const [lower, upper] = [recorded({ caseId: 'sch-typ-06', date: '2026-12-10', commit: 'aaaaaa5' }), recorded({ caseId: 'SCH-TYP-06', date: '2026-12-20', commit: 'aaaaaa6' })]
  assert.equal((await loadComparison(entriesOf([lower, upper]))).older.entry.key, lower.base)
})

test('the input model tells the variant of a set whose output model cannot be read', async () => {
  const small = recorded({ date: '2026-12-10', commit: 'aaaaaa5', variant: 'small' })
  const large = recorded({ date: '2026-12-12', commit: 'aaaaaa6', variant: 'large' })
  const newer = recorded({ date: '2026-12-20', commit: 'aaaaaa7', variant: 'small' })
  // The names of the files of a run tell no variant.
  const sets = [small, large, newer].map(({ base, files }, index) => ({ folder: `run-${index}`, files: Object.fromEntries(Object.entries(files).map(([name, content]) => [name.endsWith('.webm') ? 'recording.webm' : name.slice(base.length + 1), name.endsWith('.output.json') && index < 2 ? Buffer.from('{ "schema": ') : content])) }))
  const { older, guess } = await loadComparison(entriesOf(sets), { newer: 'run-2/recording' })
  assert.deepEqual([older.entry.key, guess], ['run-0/recording', { objections: [] }])
})

// The two that are offered of some sets, the newer one first.
const offered = async (sets, reads) => (await pairToOffer(entriesOf(sets, reads))).map(entry => entry.key)

test('the two newest of some sets are those whose tests started last, whatever their names', async () => {
  const [morning, noon, evening] = [['fffffff', '08'], ['ccccccc', '12'], ['aaaaaa5', '20']].map(([commit, hour]) => recorded({ date: '2026-12-10', commit, startedAt: `2026-12-10T${hour}:00:00Z` }))
  assert.deepEqual(await offered([morning, noon, evening]), [evening, noon].map(keyOf))
})

test('a set without its timeline is as new as the day in its name', async () => {
  const unknown = date => recorded({ date, commit: 'ccccccc', without: ['timeline'] })
  assert.deepEqual(await offered([first, second, unknown('2026-12-20')]), [unknown('2026-12-20'), second].map(keyOf))
  assert.deepEqual(await offered([second, third, unknown('2026-12-05')]), [third, second].map(keyOf))
  assert.deepEqual(await offered([second, unknown('2026-12-10'), first]), [second, unknown('2026-12-10')].map(keyOf), 'of one day, the time of the other one tells more')

  const { older, guess } = await loadComparison(entriesOf([first, third, unknown('2026-12-10')]), { newer: keyOf(third) })
  assert.deepEqual([older.entry.key, guess], [keyOf(first), { objections: [] }], 'the page itself compares only with a timeline')

  const timeless = recorded({ date: '2026-12-15', commit: 'aaaaaa5', startedAt: null })
  assert.equal((await loadComparison(entriesOf([first, second, timeless, third]), { newer: keyOf(third) })).older.entry.key, keyOf(timeless), 'a timeline without its start')
})

test('the files of two runs, whose names tell nothing, belong together by their tests', async () => {
  const run = (folder, timeline) => ({ folder, files: { 'timeline.json': Buffer.from(JSON.stringify(timeline)), 'recording.webm': Buffer.from('video') } })
  const older = run('run-1', timelineOf({ steps, startedAt: '2026-12-01T10:00:00Z', commit: 'a'.repeat(40) }))
  const newer = run('run-2', timelineOf({ steps, startedAt: '2026-12-02T10:00:00Z', commit: 'b'.repeat(40) }))
  const other = run('run-1b', timelineOf({ steps, startedAt: '2026-12-01T11:00:00Z', commit: 'c'.repeat(40), method: 'Other', caseId: '99' }))
  const comparison = await loadComparison(entriesOf([older, newer, other]), { newer: 'run-2/recording' })
  assert.equal(comparison.older.entry.key, 'run-1/recording')
})

test('a timeline whose cases are no list tells no case', async () => {
  const [one, two] = ['2026-12-01', '2026-12-02'].map((date, index) => {
    const timeline = timelineOf({ steps, startedAt: `${date}T10:00:00Z`, commit: `${index}`.repeat(40), method: `Test_${index}` })
    return { folder: `run-${index}`, files: { 'timeline.json': Buffer.from(JSON.stringify({ ...timeline, test: { ...timeline.test, cases: index ? [null, { id: '12' }] : { id: '12' } } })), 'recording.webm': Buffer.from('video') } }
  })
  assert.equal((await loadComparison(entriesOf([one, two]), { newer: 'run-1/recording' })).problem, 'alone')
  assert.deepEqual(await offered([one, two]), ['run-1/recording', 'run-0/recording'])
})

// A run's artifacts of one test, in a folder of its own.
const artifacts = (folder, startedAt, { commit, variant = null, without = [], ...more }) => {
  const timeline = timelineOf({ steps, startedAt, commit: commit.repeat(40), ...more })
  const models = { 'input.json': inputOf(timeline, { variant }), 'output.json': outputOf(timeline, {}, { variant }) }
  const files = { 'timeline.json': timeline, 'recording.webm': 'video', ...models }
  return { folder, files: Object.fromEntries(Object.entries(files).filter(([name]) => !without.includes(name)).map(([name, content]) => [name, Buffer.from(JSON.stringify(content))])) }
}
const olderOfRun = async (...runs) => (await loadComparison(entriesOf(runs), { newer: 'run-current/recording' })).older?.entry.key ?? null

test('of dropped runs the last one before is taken, whatever the names of their folders', async () => {
  const current = artifacts('run-current', '2026-12-25T10:00:00Z', { commit: 'c' })
  const unknown = artifacts('run-m', '2026-12-24T12:00:00Z', { commit: 'd', without: ['timeline.json'] })
  assert.equal(await olderOfRun(artifacts('run-z', '2026-12-20T10:00:00Z', { commit: 'a' }), unknown, artifacts('run-a', '2026-12-24T10:00:00Z', { commit: 'b' }), current), 'run-a/recording')
  assert.equal(await olderOfRun(artifacts('run-z', '2026-12-20T10:00:00Z', { commit: 'a' }), artifacts('run-a', '2026-12-24T10:00:00Z', { commit: 'b' }), current), 'run-a/recording')
})

test('of dropped runs the two newest of one test are offered, which only their timelines tell', async () => {
  const runs = [['c-first', '01'], ['b-second', '02'], ['a-third', '03']].map(([folder, day]) => artifacts(folder, `2026-12-${day}T10:00:00Z`, { commit: day.at(-1) }))
  assert.deepEqual(await offered(runs), ['a-third/recording', 'b-second/recording'])
  assert.deepEqual(await offered(runs.toReversed()), ['a-third/recording', 'b-second/recording'])
})

test('of dropped runs with more tests two of the same one are offered', async () => {
  const other = { method: 'Another_Test', caseId: '13' }
  const run = (name, day, commit) => [artifacts(`${name}/one`, `2026-12-${day}T10:00:00Z`, { commit }), artifacts(`${name}/two`, `2026-12-${day}T10:01:00Z`, { commit, ...other })]
  assert.deepEqual(await offered([...run('run-1', '01', 'a'), ...run('run-2', '02', 'b')]), ['run-2/two/recording', 'run-1/two/recording'])

  const alone = artifacts('run-9', '2026-12-09T10:00:00Z', { commit: 'c', method: 'Third_Test', caseId: '14' })
  assert.deepEqual(await offered([alone, ...run('run-1', '01', 'a'), ...run('run-2', '02', 'b')]), ['run-2/two/recording', 'run-1/two/recording'], 'a test with one recording is passed over')

  const single = [['z', '01', '15'], ['y', '02', '16'], ['a', '28', '17']].map(([folder, day, caseId]) => artifacts(folder, `2026-12-${day}T10:00:00Z`, { commit: 'a', method: `Test_${caseId}`, caseId }))
  assert.deepEqual(await offered(single), ['y/recording', 'z/recording'], 'the first two of the list when no test has more than one')
})

test('the two that are offered are of one case, also when a test is of two', async () => {
  const run = (folder, day, ...ids) => {
    const { files } = artifacts(folder, `2026-12-${day}T10:00:00Z`, { commit: 'a', method: `Test_${folder}` })
    const timeline = JSON.parse(files['timeline.json'])
    timeline.test.cases = ids.map(id => ({ id }))
    return { folder, files: { ...files, 'timeline.json': Buffer.from(JSON.stringify(timeline)) } }
  }
  assert.deepEqual(await offered([run('z', '01', '12', '13'), run('y', '02', '12'), run('x', '03', '13')]), ['x/recording', 'z/recording'])
})

test('a newer run of a case is offered with its newest published set', async () => {
  assert.deepEqual(await offered([first, second, artifacts('run', '2026-12-26T10:00:00Z', { commit: 'd' })]), ['run/recording', keyOf(second)])
})

test('where the names tell all cases, only the timelines of one are read', async () => {
  const reads = []
  const other = recorded({ caseId: '13', date: '2026-12-25', commit: 'aaaaaa5', method: 'Other_Test' })
  assert.deepEqual(await offered([other, first, second], reads), [second, first].map(keyOf))
  assert.deepEqual(reads.toSorted(), [first, second].map(({ base }) => `${base}.timeline.json`))
  assert.deepEqual(await offered([other, first]), [other, first].map(keyOf))
  assert.deepEqual([await offered([first]), await offered([])], [[keyOf(first)], []])
})

test('a later choice ends the reading for the one that is offered', async () => {
  const later = new AbortController()
  const entries = entriesOf([artifacts('b', '2026-12-01T10:00:00Z', { commit: 'a' }), artifacts('a', '2026-12-02T10:00:00Z', { commit: 'b' })])
  const { file } = entries[0].set.timeline
  const { text } = file
  file.text = async () => (later.abort(), text())
  await assert.rejects(pairToOffer(entries, { signal: later.signal }), { name: 'AbortError' })
})

test('of dropped runs one of the same variant is taken, which only their models tell', async () => {
  const [number, type] = ['number', 'type'].map(variant => ({ variant, without: variant === 'type' ? ['output.json'] : [] }))
  const current = artifacts('run-current', '2026-12-25T10:00:00Z', { commit: 'c', variant: 'type' })
  const older = artifacts('run-a', '2026-12-20T10:00:00Z', { commit: 'a', ...type })
  assert.equal(await olderOfRun(older, artifacts('run-b', '2026-12-24T10:00:00Z', { commit: 'b', ...number }), current), 'run-a/recording')
  const { guess } = await loadComparison(entriesOf([artifacts('run-b', '2026-12-24T10:00:00Z', { commit: 'b', ...number }), current]), { newer: 'run-current/recording' })
  assert.deepEqual(guess, { objections: ['variant'] })
})

test('a run without its timeline has no older one that it is known to be of one case with', async () => {
  const [older, current] = [artifacts('run-a', '2026-12-20T10:00:00Z', { commit: 'a' }), artifacts('run-current', '2026-12-25T10:00:00Z', { commit: 'c', without: ['timeline.json'] })]
  assert.equal(await olderOfRun(older, current), null)
})

test('two runs whose timelines tell no test are not of one case', async () => {
  const unknown = (folder, startedAt, id) => {
    const run = artifacts(folder, startedAt, { commit: folder.at(-1) })
    const timeline = JSON.parse(run.files['timeline.json'])
    delete timeline.test.id
    timeline.test.cases = id ? [{ id }] : [{}]
    return { ...run, files: { ...run.files, 'timeline.json': Buffer.from(JSON.stringify(timeline)) } }
  }
  assert.equal(await olderOfRun(unknown('run-a', '2026-12-20T10:00:00Z', '13'), unknown('run-current', '2026-12-25T10:00:00Z', '12')), null)
  assert.equal(await olderOfRun(unknown('run-a', '2026-12-20T10:00:00Z'), unknown('run-current', '2026-12-25T10:00:00Z')), null)
  assert.equal(await olderOfRun(unknown('run-a', '2026-12-20T10:00:00Z', '12'), unknown('run-current', '2026-12-25T10:00:00Z', '12')), 'run-a/recording')
})

test('what speaks against the page\'s choice is told', async () => {
  const same = recorded({ date: '2026-12-10', commit: 'aaaaaa3', branch: 'feat/x' })
  const phone = recorded({ date: '2026-12-12', commit: 'aaaaaa6', layout: 'phone' })
  assert.deepEqual((await loadComparison(entriesOf([same, third]))).guess, { objections: ['commit'] })
  assert.deepEqual((await loadComparison(entriesOf([phone, third]))).guess, { objections: ['layout'] })
  const capital = recorded({ date: '2026-12-10', commit: 'AAAAAA3' })
  assert.deepEqual((await loadComparison(entriesOf([capital, third]))).guess, { objections: ['commit'] })
  assert.equal(guessText({ objections: ['variant', 'commit'] }), 'The page chose the older recording, because the case has no better one: its test has other data (another variant) and it is of the same commit.')
})

test('what a side does not have is named, and the rest is compared', async () => {
  const bare = recorded({ date: '2026-12-10', commit: 'aaaaaa7', without: ['timeline', 'input'] })
  const comparison = await loadComparison(entriesOf([bare, third]), { newer: keyOf(third), older: keyOf(bare) })
  assert.deepEqual(comparisonNotices(comparison), [
    'The older recording does not have a timeline: the steps are paired by their numbers, and their expected results and transcripts are not compared.',
    'The older recording does not have an input model: what the tests were given is only compared as far as the timelines tell.',
  ])

  const broken = recorded({ date: '2026-12-10', commit: 'aaaaaa8', video: null })
  broken.files[`${broken.base}.output.json`] = Buffer.from('{')
  const notices = comparisonNotices(await loadComparison(entriesOf([broken, third])))
  assert.match(notices.at(-1), /^The older recording: case-12-20261210-aaaaaa8\.output\.json: .*JSON/)
  assert.ok(notices.includes('The older recording does not have an output model: what the product showed is not compared.'))
  assert.ok(notices.includes('The older recording does not have a video: the rest is compared.'))
})

test('a test that was not narrated yet borrows the steps', async () => {
  const flat = timelineOf({ steps: [], commit: 'aaaaaa9', startedAt: '2026-12-10T10:00:00Z', preparation: { ms: 2000, events: steps[0].events } })
  const comparison = await loadComparison(entriesOf([filesOf({ date: '2026-12-10', commit: 'aaaaaa9', timeline: flat }), third]))
  assert.equal(comparison.result.borrowed, 'older')
  assert.ok(comparisonNotices(comparison).includes('The older recording has no steps: its events are put to the steps of the other one.'))
})

test('a later choice ends the reading', async () => {
  const controller = new AbortController()
  const entries = entriesOf([first, second])
  const loading = loadComparison(entries, {}, { signal: controller.signal })
  controller.abort()
  await assert.rejects(loading, { name: 'AbortError' })
})

test('another page at the end of a step is a change of the step, but only once', () => {
  const timeline = timelineOf({ steps: [...steps, { title: 'Read the page', events: [visible('text "No machines"')] }] })
  const pages = url => ({ 1: { url, lines: ['- main'] }, 2: { url, lines: ['- main'] } })
  const side = url => ({ timeline, input: inputOf(timeline), output: outputOf(timeline, pages(url)), variant: null })
  const { rows, counts } = compareRecordings(side('/a'), side('/b'))
  assert.deepEqual(rows.map(row => row.status), ['same', 'changed', 'same'])
  assert.deepEqual([counts.changed, counts.same], [1, 2])
})
