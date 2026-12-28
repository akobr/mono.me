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
  assert.ok(onlyOrdered([[['a', 'b'], ['y', 'x']], [['b', 'a'], ['x', 'y']]], names), 'two lines that changed places')
  assert.ok(!onlyOrdered([[['a', 'b'], ['y', 'x']]], names), 'two names that changed places in one line')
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

test('another page, key or command is another action, and so is a field that is cleared', () => {
  const pairs = [
    [action('goto', 'page', '/projects/billing/keys'), action('goto', 'page', '/projects/billing/members')],
    [action('press', 'textbox "Name of the key"', 'Enter'), action('press', 'textbox "Name of the key"', 'Escape')],
    [action('run', 'the terminal', 'sform story get rst.common'), action('run', 'the terminal', 'sform story get rst.common --own')],
    [action('fill', 'textbox "Name of the key"', 'common'), action('fill', 'textbox "Name of the key"', '')],
  ]
  for (const [older, newer] of pairs) {
    const { rows: [row] } = compare([[older]], [[newer]])
    assert.deepEqual([changesOf(row), row.events[0].parts, row.status], [['changed'], ['value'], 'changed'], older.text)
  }
})

test('typed data in another field is another action', () => {
  const { rows: [row] } = compare([[action('fill', 'textbox "Name of the key"', 'common')]], [[action('fill', 'textbox "Name of the value"', 'common')]])
  assert.deepEqual([changesOf(row), row.events[0].parts], [['changed'], ['target']])
})

test('a number that a check reads counts, and a random id does not', () => {
  const shows = text => [check('text', `has the text "${text}"`, `"${text}"`)]
  for (const [older, newer] of [['RSA 3072 bits', 'RSA 4096 bits'], ['12345 of 20000 rows', '12346 of 20000 rows'], ['in 2026', 'in 2027']]) {
    const { rows: [row] } = compare([shows(older)], [shows(newer)])
    assert.deepEqual([changesOf(row), row.status], [['changed'], 'changed'], older)
  }

  for (const [older, newer] of [['Revision 5f7bc88e', 'Revision 0a1b2c3d'], ['Revision 12345678', 'Revision 87654321'], ['Revision 5f7b', 'Revision 0a1b']]) {
    const { rows: [row] } = compare([shows(older)], [shows(newer)])
    assert.deepEqual([changesOf(row), row.status], [['changed (generated)'], 'same'], older)
  }
})

test('other words before a generated name count in a check, unless typed data explain them', () => {
  const names = ['at-20261224-003420-knie-57bb-amet', 'at-20261226-101500-abcd-0400-vox']
  const shows = (words, name) => check('heading', `has the text "${words} (${name})"`, `"${words} (${name})"`)
  const { rows: [other] } = compare([[shows('Active key', names[0])]], [[shows('Deleted key', names[1])]])
  assert.deepEqual([changesOf(other), other.status], [['changed'], 'changed'])

  // The words may also stand in the target of a later check, as in the name of a dialog.
  const run = (words, name) => [action('fill', 'textbox "Name"', words), shows(words, name), check(`dialog "Remove ${words}"`, 'is visible')]
  const { rows: [typed] } = compare([run('Veritatis quia', names[0])], [run('Laborum sed', names[1])])
  assert.deepEqual([changesOf(typed), typed.status], [['changed (data)', 'changed (follows)', 'changed (follows)'], 'same'])
})

test('two generated names that change places between an action and a check count', () => {
  const names = { a: ['at-20261224-003420-knie-57bb-amet', 'at-20261224-003420-knie-11aa-ut'], b: ['at-20261226-101500-abcd-0400-vox', 'at-20261226-101500-abcd-22bb-qui'] }
  const run = ([one, two], clicked, shown) => [action('goto', `/keys/${one}`), action('goto', `/values/${two}`), action('click', `row "${clicked}"`), check('heading', `has the text "${shown}"`, shown)]
  const { rows: [row] } = compare([run(names.a, ...names.a)], [run(names.b, names.b[1], names.b[0])])
  assert.deepEqual(changesOf(row), ['kept', 'kept', 'changed (name)', 'changed (name)'])
  assert.equal(row.status, 'changed')
})

test('the wrong generated name counts also in an event with another random value', () => {
  const names = { a: ['at-20261224-003420-knie-57bb-amet', 'at-20261224-003420-knie-11aa-ut'], b: ['at-20261226-101500-abcd-0400-vox', 'at-20261226-101500-abcd-22bb-qui'] }
  const run = ([one, two], shown, id) => [action('goto', `/keys/${one}`), action('goto', `/values/${two}`), check('row', `contains "${shown} at ${id}"`, `${shown} at ${id}`)]
  const { rows: [right] } = compare([run(names.a, names.a[0], '5f7bc88e')], [run(names.b, names.b[0], '0a1b2c3d')])
  assert.deepEqual([changesOf(right), right.status], [['kept', 'kept', 'changed (generated)'], 'same'])
  const { rows: [wrong] } = compare([run(names.a, names.a[0], '5f7bc88e')], [run(names.b, names.b[1], '0a1b2c3d')])
  assert.deepEqual([changesOf(wrong), wrong.status], [['kept', 'kept', 'changed (name)'], 'changed'])
  assert.ok(wrong.events[2].parts.includes('name'))
})

test('a check that passed and now fails is one changed event', () => {
  const visible = passed => ({ ...check('button "Create"', 'is visible'), passed })
  const newer = timelineOf([[visible(false)]], { outcome: 'Failed' })
  newer.steps[0].outcome = 'Failed'
  const { rows: [row], counts } = compareRecordings(recordingOf(timelineOf([[visible(true)]])), recordingOf(newer))
  assert.deepEqual([changesOf(row), row.events[0].parts, row.events[0].why], [['changed'], ['outcome'], undefined])
  assert.deepEqual([row.status, row.outcome, counts.changed, counts.notReached], ['changed', true, 1, 0])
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

test('what was not reached after a new check that failed is not removed either', () => {
  const [a, b, c] = ['one', 'two', 'three'].map(name => action('click', `button "${name}"`))
  const newer = timelineOf([[a, { ...check('dialog', 'has no matches'), passed: false }]], { outcome: 'Failed' })
  newer.steps[0].outcome = 'Failed'
  const { rows: [row] } = compareRecordings(recordingOf(timelineOf([[a, b, c]])), recordingOf(newer))
  assert.deepEqual(changesOf(row).sort(), ['added', 'kept', 'removed (not-reached)', 'removed (not-reached)'])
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

test('a title of a timeline is no other one than that of an output model, which holds placeholders', () => {
  const output = title => ({ steps: [{ index: 1, caseStep: 1, title, observations: { page: { kind: 'aria', aria: ['- text: a'] } } }] })
  const timeline = timelineOf([[action('click', 'a')]])
  timeline.steps[0].title = 'Open acme/billing'
  const statusOf = (older, newer) => compareRecordings({ ...recordingOf(null), output: output(older) }, recordingOf(timeline, { output: output(newer) })).rows.map(({ status, title }) => [status, title])
  assert.deepEqual(statusOf('Open <organization>/<project>', 'Open <organization>/<project>'), [['same', false]])
  assert.deepEqual(statusOf('Open the members', 'Open <organization>/<project>'), [['changed', true]])
})

test('the steps that are only in an output model have no times, nor has the preparation before them', () => {
  const output = { steps: [{ index: 1, caseStep: 1, title: 'Step 1', observations: {} }] }
  const withoutSteps = { outcome: 'Passed', video: { durationMs: 5000 }, steps: [], events: [action('goto', 'home')] }
  for (const timeline of [null, withoutSteps]) {
    const { rows } = compareRecordings(recordingOf(timeline, { output }), recordingOf({ ...timelineOf([[action('click', 'a')]]), events: [action('goto', 'home')] }))
    assert.deepEqual(rows.map(({ older }) => [older.index, older.startMs, older.endMs]), [[0, null, null], [1, null, null]])
  }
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

test('the steps that a recording borrows are one after the other, also when it did things in another order', () => {
  const at = (event, startMs) => ({ ...event, startMs })
  const [first, second, third] = ['First', 'Second', 'Third'].map(name => action('click', `button "${name}"`))
  const bare = { outcome: 'Passed', video: { durationMs: 4000 }, steps: [], events: [at(second, 1000), at(first, 2000), at(third, 3000)] }
  const { rows } = compareRecordings(recordingOf(bare), recordingOf(timelineOf([[first], [second], [third]])))
  const times = rows.filter(({ older }) => older).map(({ older }) => [older.startMs, older.endMs])
  assert.ok(times.every(([from, to], index) => from <= to && from >= (times[index - 1]?.[1] ?? 0)), JSON.stringify(times))
  const inside = rows.flatMap(({ older, events }) => events.filter(event => event.older).map(event => [older.startMs, event.older.startMs, older.endMs]))
  assert.deepEqual(inside.map(([, ms]) => ms).sort(), [1000, 2000, 3000])
  assert.ok(inside.every(([from, ms, to]) => from <= ms && ms <= to), JSON.stringify(inside))
})

test('the lines around a change are lines that did not change', () => {
  const page = (first, toast, last) => ({ steps: [{ index: 1, caseStep: 1, title: 'Step 1', observations: { page: { kind: 'aria', aria: ['- heading "Keys"', `- text: ${first}`, '- region "Notifications (F8)":', '  - list:', `    - listitem: ${toast}`, `- text: ${last}`, '- button "New"'] } } }] })
  const at = output => recordingOf(timelineOf([[]]), { output })
  const { rows: [row] } = compareRecordings(at(page('Owner Ann', 'Saved', 'Three keys')), at(page('Created by Bob', 'Published', 'Nothing is selected')))
  const { blocks } = row.output
  const changed = new Set(blocks.flatMap(({ removed, added }) => [...removed, ...added]))
  assert.ok(blocks.length > 1)
  assert.deepEqual(blocks.flatMap(({ before, after }) => [...before, ...after]).filter(line => changed.has(line)), [])
  assert.ok(blocks.some(({ before }) => before.includes('- heading "Keys"')) && blocks.some(({ after }) => after.includes('- button "New"')))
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

test('an input model without the facts of its run or the value of its model is compared too', () => {
  const lacking = { ...inputOf({ model: { name: 'large', hash: 'a' } }), run: undefined }
  const [older, newer] = [recordingOf(null, { input: lacking }), recordingOf(null, { input: inputOf({ model: { name: 'large', hash: 'b', value: 1 } }) })]
  for (const [left, right, change] of [[older, newer, 'added'], [newer, older, 'removed']]) {
    const row = compareInputs(left, right, new Map()).find(({ label }) => label === 'Declared model')
    assert.deepEqual(row.lines.filter(line => line.text === '1'), [{ change, text: '1' }])
  }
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

test('the profile, the device and the outcome are rows', () => {
  const run = (device, outcome) => ({ outcome, test: { method: 'Test' }, run: { device }, steps: [] })
  const rows = compareInputs(
    recordingOf(run('Pixel 9', 'Passed'), { input: inputOf() }),
    recordingOf(run('iPhone 17', 'Failed'), { input: inputOf({}, { profile: 'dev' }) }),
    new Map(),
  )
  assert.deepEqual(rows.map(({ label, older, newer, muted }) => [label, older, newer, muted]), [
    ['Profile', 'mock', 'dev', false],
    ['Device', 'Pixel 9', 'iPhone 17', false],
    ['Outcome', 'Passed', 'Failed', false],
  ])
})

test('a declared model of one side alone is a row without lines', () => {
  const model = { name: 'large', hash: 'a', value: { a: 1 } }
  const [row, ...others] = compareInputs(recordingOf(null, { input: inputOf({ model }) }), recordingOf(null), new Map())
  assert.deepEqual([row.label, row.older, row.newer, row.lines, others], ['Declared model', 'large', null, null, []])
})

test('a placeholder that both tests have is no other one of the older test', () => {
  const rowsOf = (older, newer) => compareInputs(recordingOf(null, { input: inputOf({ placeholders: older }) }), recordingOf(null, { input: inputOf({ placeholders: newer }) }), new Map())
    .map(({ label, older, newer }) => [label, older, newer])
  assert.deepEqual(rowsOf({ '<first>': 'alpha', '<second>': 'beta' }, { '<second>': 'alpha' }), [['Placeholder <second>', 'beta', 'alpha'], ['Placeholders', '<first>', null]])
  assert.deepEqual(rowsOf({ '<first>': 'alpha', '<second>': 'beta' }, { '<second>': 'alpha', '<third>': 'alpha' }), [['Placeholder <second>', 'beta', 'alpha'], ['Placeholder', '<first>', '<third>']])
})

test('the placeholders that differ are muted rows', () => {
  const rows = compareInputs(
    recordingOf(null, { input: inputOf({ placeholders: { '<rst>': 'rst.common', '<kv>': 'press-1', '<old>': 'gone', '<home>': 'C:\\work\\a', '<project>': 'billing' } }) }),
    recordingOf(null, { input: inputOf({ placeholders: { '<key>': 'rst.common', '<kv>': 'press-2', '<new>': 'fresh', '<home>': '/home/b', '<project>': 'billing' } }) }),
    new Map(),
  )
  assert.deepEqual(rows.map(({ label, older, newer, muted }) => [label, older, newer, muted]), [
    ['Placeholder <kv>', 'press-1', 'press-2', true],
    ['Placeholder', '<rst>', '<key>', true],
    ['Placeholders', '<old>', '<new>', true],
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
