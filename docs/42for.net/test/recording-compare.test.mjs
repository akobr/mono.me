// What the shared vectors do not show: the transcript, the input, and the older recording that the page takes by itself.
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { objectionsTo, olderOf } from '../public/tools/recording-player/compare-base.js'
import { alignByScore, isAlike, lcs, mapNames, onlyOrdered, replaceAll, similarity } from '../public/tools/recording-player/comparison-text.js'
import { compareInputs, lineDiff } from '../public/tools/recording-player/input-compare.js'
import { compareRecordings, MutedReasons } from '../public/tools/recording-player/recording-compare.js'

const action = (name, target, value = null) => ({ kind: 'action', name, target, value, text: value === null ? `${name} ${target}` : `${name} ${target} with "${value}"`, startMs: 0 })
const check = (target, text, expected = null) => ({ kind: 'verification', name: 'toHaveText', target, expected, text: `${target} ${text}`, startMs: 0 })
const timelineOf = (steps, more = {}) => ({ outcome: 'Passed', ...more, steps: steps.map((events, index) => ({ index: index + 1, caseStep: index + 1, title: `Step ${index + 1}`, expected: 'It works.', startMs: index * 1000, endMs: index * 1000 + 800, outcome: 'Passed', events })) })
const recordingOf = (timeline, more = {}) => ({ timeline, input: null, output: null, variant: null, ...more })
const compare = (older, newer) => compareRecordings(recordingOf(timelineOf(older)), recordingOf(timelineOf(newer)))
const changesOf = row => row.events.map(({ change, why }) => (why ? `${change} (${why})` : change))

test('the longest common subsequence keeps the order', () => {
  assert.deepEqual(lcs(['a', 'b', 'c', 'd'], ['a', 'x', 'c', 'd']), [[0, 0], [2, 2], [3, 3]])
  assert.deepEqual(lcs([], ['a']), [])
  assert.deepEqual(lcs(['a'], ['a', 'a']), [[0, 0]])
})

test('the likeness of texts counts their words, and a placeholder is one word', () => {
  assert.equal(similarity('Click "Create"', 'click "create"'), 1)
  assert.equal(similarity('', ''), 1)
  assert.equal(similarity('one two', 'three four'), 0)
  assert.equal(similarity('open <prj> now', 'open <kv> now'), 4 / 6)
})

test('a quick look at the words never answers otherwise than the likeness', () => {
  const texts = ['', 'one', 'one two three four five', 'five four three two one', 'one two three four six', 'one two three four five six seven', 'one one one one']
  for (const left of texts) {
    for (const right of texts) {
      for (const threshold of [0.5, 0.8, 1]) {
        assert.equal(isAlike(left, right, threshold), similarity(left, right) >= threshold, `${left} | ${right} | ${threshold}`)
      }
    }
  }
})

test('the best pairing is the best on the whole, not the first good one', () => {
  const scores = [[0.8, 0.9], [0, 0.8]]
  assert.deepEqual(alignByScore(2, 2, (row, column) => scores[row][column], 0.5), [[0, 0], [1, 1]])
  assert.deepEqual(alignByScore(1, 2, (_, column) => [0.4, 0.5][column], 0.5), [[0, 1]])
})

test('the names of two recordings are mapped one to one by the most votes', () => {
  const names = mapNames([[['a'], ['x']], [['b'], ['x']], [['a'], ['x']], [['b'], ['y']]])
  assert.deepEqual([...names], [['a', 'x'], ['b', 'y']])
  assert.ok(onlyOrdered([[['a'], ['y']], [['b'], ['x']]], names))
  assert.ok(!onlyOrdered([[['a'], ['y']]], names))
  assert.equal(replaceAll('a.b and ab', new Map([['a', 'x'], ['ab', 'z']])), 'x.b xnd z')
})

test('an event that happens again and again is one', () => {
  const poll = check('row "a"', 'is visible')
  const { rows } = compare([[poll, poll, poll]], [[poll]])
  assert.deepEqual(changesOf(rows[0]), ['kept'])
  assert.equal(rows[0].events[0].older.count, 3)
  assert.equal(rows[0].status, 'same')
})

test('a changed event says what changed of it', () => {
  const { rows: [row], counts } = compare([[check('dialog "Save it now"', 'has the text "One"', '"One"')]], [[check('dialog "Save it now"', 'has the text "Two"', '"Two"')]])
  assert.equal(row.status, 'changed')
  assert.deepEqual(row.events[0].parts, ['value'])
  assert.deepEqual(counts, { changed: 1, added: 0, removed: 0, moved: 0, replaced: 0, notReached: 0, same: 0 })
})

test('an event at another place of its step is moved', () => {
  const [a, b, c] = ['a', 'b', 'c'].map(name => action('click', `button "${name}${name}${name}"`))
  const { rows: [row] } = compare([[a, b, c]], [[b, c, a]])
  assert.deepEqual(changesOf(row), ['kept', 'kept', 'moved'])
  assert.equal(row.status, 'changed')
})

test('other test data and what follows from them do not count', () => {
  const run = (name, id) => [action('fill', 'textbox "Name"', name), check('heading', `has the text "${name}"`, `"${name}"`), check('cell "Revision"', `contains "${id}"`, `"${id}"`)]
  const { rows: [row] } = compare([run('Veritatis', '5f7bc88e')], [run('Laborum', '0a1b2c3d')])
  assert.deepEqual(changesOf(row), ['changed (data)', 'changed (follows)', 'changed (generated)'])
  assert.ok(row.events.every(item => MutedReasons.has(item.why)))
  assert.equal(row.status, 'same')

  // "1" became "2" in the name; that explains the check of the name, and not another row number.
  const { rows: [numbered] } = compare([[action('fill', 'textbox "Name"', 'press-1'), check('row 1', 'has the text "press-1"')]], [[action('fill', 'textbox "Name"', 'press-2'), check('row 1', 'has the text "press-2"')]])
  assert.deepEqual(changesOf(numbered), ['changed (data)', 'changed (follows)'])
})

test('a check of the wrong one of two generated names counts, and another order of them does not', () => {
  const names = { a: ['at-20261224-003420-knie-57bb-amet', 'at-20261224-003420-knie-11aa-ut'], b: ['at-20261226-101500-abcd-0400-vox', 'at-20261226-101500-abcd-22bb-qui'] }
  const run = ([one, two], ...shown) => [action('goto', one), action('goto', two), ...shown.map((name, index) => check(`row (#${index + 1})`, `has the text "${name}"`, name))]
  const wrong = compare([run(names.a, ...names.a)], [run(names.b, names.b[0], names.b[0])])
  assert.deepEqual(changesOf(wrong.rows[0]), ['kept', 'kept', 'kept', 'changed (name)'])
  assert.equal(wrong.rows[0].status, 'changed')

  const ordered = compare([run(names.a, ...names.a)], [run(names.b, names.b[1], names.b[0])])
  assert.deepEqual(changesOf(ordered.rows[0]), ['kept', 'kept', 'changed (order)', 'changed (order)'])
  assert.equal(ordered.rows[0].status, 'same')
})

test('what a failed step did not reach is not removed', () => {
  const [a, b, c] = ['one', 'two', 'three'].map(name => action('click', `button "${name}"`))
  const older = timelineOf([[a, b, c], [c]])
  const newer = timelineOf([[a, b]], { outcome: 'Failed' })
  newer.steps[0].outcome = 'Failed'
  const { rows, counts } = compareRecordings(recordingOf(older), recordingOf(newer))
  assert.deepEqual(changesOf(rows[0]), ['kept', 'kept', 'removed (not-reached)'])
  assert.deepEqual([rows[0].status, rows[0].outcome, rows[1].status], ['changed', true, 'not-reached'])
  assert.equal(counts.notReached, 1)
})

test('two recordings without steps are one row, the whole test', () => {
  const bare = events => ({ outcome: 'Passed', video: { durationMs: 5000 }, steps: [], events })
  const { rows, borrowed, notices } = compareRecordings(recordingOf(bare([action('click', 'a')])), recordingOf(bare([action('click', 'a'), action('click', 'something else')])))
  assert.deepEqual(rows.map(row => [row.key, row.status]), [['preparation', 'changed']])
  assert.equal(borrowed, null)
  assert.deepEqual(notices.filter(({ code }) => code === 'no-steps').map(({ side }) => side), ['older', 'newer'])
})

test('a recording without a timeline is compared by its models, and its transcript is not', () => {
  const output = text => ({ steps: [{ index: 1, caseStep: 1, title: 'Step 1', observations: { page: { kind: 'aria', aria: [text] } } }] })
  const { rows, notices, counts } = compareRecordings({ ...recordingOf(null), output: output('- text: a') }, recordingOf(timelineOf([[action('click', 'a')]]), { output: output('- text: b') }))
  assert.deepEqual(notices.map(({ code, side }) => `${code}:${side}`), ['no-timeline:older', 'no-input:older', 'no-input:newer'])
  assert.deepEqual([rows[0].status, rows[0].expected, rows[0].events], ['changed', false, []])
  assert.equal(counts.changed, 1)
})

test('two recordings with nothing to read have no rows and say so', () => {
  const { rows, notices } = compareRecordings(recordingOf(null), recordingOf(null))
  assert.deepEqual(rows, [])
  assert.equal(notices.length, 6)
})

test('the steps of a recording without any follow each other in time', () => {
  const at = (event, startMs) => ({ ...event, startMs })
  const bare = { outcome: 'Passed', video: { durationMs: 9000 }, steps: [], events: [at(action('goto', 'home'), 0), at(action('click', 'button "First"'), 2000), at(action('click', 'button "Second"'), 5000)] }
  const narrated = { ...timelineOf([[action('click', 'button "First"')], [action('click', 'button "Second"')]]), events: [action('goto', 'home')] }
  const { rows, borrowed } = compareRecordings(recordingOf(bare), recordingOf(narrated))
  assert.equal(borrowed, 'older')
  assert.deepEqual(rows.map(({ older }) => [older.index, older.startMs, older.endMs]), [[null, 0, 2000], [null, 2000, 5000], [null, 5000, 9000]])
})

// ---- The input ----

const inputOf = (more = {}, run = {}) => ({ test: { method: 'Test' }, model: null, placeholders: {}, run: { runId: 'r', seed: 1, testSeed: 1, profile: 'mock', target: 'http://a', user: '<user>', project: 'billing', ...run }, ...more })

test('the same input has no rows, whatever the run and its user', () => {
  assert.deepEqual(compareInputs(recordingOf(null, { input: inputOf() }), recordingOf(null, { input: inputOf({}, { runId: 'other', user: 'two@example.com' }) }), new Map()), [])
})

test('a declared model shows its changed lines, a new one all of them', () => {
  const model = value => ({ model: { name: 'large', hash: JSON.stringify(value), value } })
  const [row] = compareInputs(recordingOf(null, { input: inputOf(model({ a: 1, b: 2 })) }), recordingOf(null, { input: inputOf(model({ a: 1, b: 3 })) }), new Map())
  assert.equal(row.label, 'Declared model')
  assert.deepEqual(row.lines.filter(line => line.change !== 'kept'), [{ change: 'removed', text: '  "b": 2' }, { change: 'added', text: '  "b": 3' }])
  const [fresh] = compareInputs(recordingOf(null, { input: inputOf() }), recordingOf(null, { input: inputOf(model({ a: 1 })) }), new Map())
  assert.deepEqual([fresh.older, fresh.newer, fresh.lines.map(line => line.change)], [null, 'large', ['added', 'added', 'added']])
})

test('the target, its names, the browser and the layout are rows', () => {
  const run = (browser, width) => ({ outcome: 'Passed', test: { method: 'Test' }, run: { browser, viewport: { width, height: 900 } }, steps: [] })
  const rows = compareInputs(
    { timeline: run('chromium', 1440), input: inputOf(), output: { layout: 'desktop', steps: [] }, variant: null },
    { timeline: run('firefox', 390), input: inputOf({}, { target: 'http://b', project: 'crm' }), output: { layout: 'phone', steps: [] }, variant: 'small' },
    new Map(),
  )
  assert.deepEqual(rows.map(({ label, older, newer }) => [label, older, newer]), [
    ['Variant', null, 'small'],
    ['Target', 'http://a', 'http://b'],
    ['Browser', 'chromium', 'firefox'],
    ['Viewport', '1440 × 900', '390 × 900'],
    ['Layout', 'desktop', 'phone'],
    ['Project', 'billing', 'crm'],
  ])
})

test('the lines around a change, and a gap between two', () => {
  const lines = Array.from({ length: 20 }, (_, index) => `line ${index}`)
  const changed = lines.map((line, index) => ([2, 15].includes(index) ? `${line}!` : line))
  const diff = lineDiff(lines, changed, 1)
  assert.deepEqual(diff.map(line => line && `${line.change[0]} ${line.text}`), ['k line 1', 'r line 2', 'a line 2!', 'k line 3', null, 'k line 14', 'r line 15', 'a line 15!', 'k line 16'])
  assert.deepEqual(lineDiff(lines, lines), [])
})

// ---- The older recording ----

function candidate(commit, day, { variant = null, branch = 'main', pullRequest = '', layout = 'desktop', startedAt = `2026-12-${day}T10:00:00Z`, files = true } = {}) {
  const set = { commit, date: `2026-12-${day}`, variant, reads: 0 }
  set.read = async () => {
    set.reads++
    return files && { timeline: { run: { commit: `${commit}0000`, branch, pullRequest, startedAt } }, output: layout && { layout, steps: [] } }
  }
  return set
}

const newerOf = async set => ({ ...set, ...(await set.read()) })

test('the newest older recording of the same variant and layout is the base', async () => {
  const newer = await newerOf(candidate('ccccccc', '26', { branch: 'feat/one', pullRequest: '7' }))
  const sets = [candidate('ccccccc', '26'), candidate('bbbbbbb', '25', { branch: 'feat/one' }), candidate('bbbbbb1', '25', { pullRequest: '7', branch: 'other' }), candidate('bbbbbb2', '25', { layout: 'phone' }), candidate('bbbbbb3', '24', { variant: 'large' }), candidate('aaaaaaa', '20'), candidate('aaaaaa1', '10')]
  const base = await olderOf(newer, sets)
  assert.equal(base.set, sets[5])
  assert.deepEqual(base.objections, [])
  assert.deepEqual(sets.map(set => set.reads), [0, 1, 1, 1, 0, 1, 0], 'only what can be the base is read, and nothing after it')
})

test('a variant takes the recording without one, and says so', async () => {
  const base = await olderOf(await newerOf(candidate('ccccccc', '26', { variant: 'large' })), [candidate('bbbbbbb', '25', { variant: 'small' }), candidate('aaaaaaa', '20')])
  assert.deepEqual([base.set.commit, base.objections], ['aaaaaaa', ['variant']])
})

test('any older recording is better than none, with what speaks against it', async () => {
  const newer = await newerOf(candidate('ccccccc', '26', { branch: 'feat/one' }))
  assert.deepEqual((await olderOf(newer, [candidate('bbbbbbb', '25', { branch: 'feat/one' })])).objections, ['branch'])
  assert.deepEqual((await olderOf(newer, [candidate('ccccccc', '25', { layout: 'phone' })])).objections, ['layout', 'commit'])
  assert.equal(await olderOf(newer, []), null)
})

test('a recording that started later, or has no timeline, is no base', async () => {
  const newer = await newerOf(candidate('ccccccc', '26'))
  const sets = [candidate('ddddddd', '27'), candidate('eeeeeee', '26', { startedAt: '2026-12-26T12:00:00Z' }), candidate('bbbbbbb', '25', { files: false })]
  assert.equal(await olderOf(newer, sets), null)
  assert.equal(sets[0].reads, 0)
  assert.equal((await olderOf(newer, [...sets, candidate('fffffff', '26', { startedAt: '2026-12-26T08:00:00Z' })])).set.commit, 'fffffff')
})

test('a layout or a branch that a recording does not tell is no objection', () => {
  const run = (branch, layout) => ({ timeline: { run: { branch } }, output: layout && { layout } })
  assert.deepEqual(objectionsTo(run('main', null), run('main', 'phone')), [])
  assert.deepEqual(objectionsTo(run(null, 'phone'), run(null, 'phone')), [])
  assert.deepEqual(objectionsTo(run('feat/one', 'desktop'), run('feat/one', 'phone')), ['layout', 'branch'])
})
