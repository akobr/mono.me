// The shared vectors of comparing two recordings, src/Libraries/Testing/conformance, through the page's modules. The
// .NET output report runs the same files (ComparisonConformanceTests of UI.Automation.Runtime).
import assert from 'node:assert/strict'
import { readdirSync, readFileSync } from 'node:fs'
import { test } from 'node:test'
import { Rules } from '../public/tools/recording-player/comparison-rules.js'
import { normalizerOf } from '../public/tools/recording-player/comparison-text.js'
import { compareRecordings } from '../public/tools/recording-player/recording-compare.js'

const suite = new URL('../../../src/Libraries/Testing/conformance/', import.meta.url)
const read = path => JSON.parse(readFileSync(new URL(path, suite), 'utf8'))

const recordingOf = ({ timeline = null, input = null, output = null, variant = null }) => ({ timeline, input, output, variant })

function readSet(name) {
  const files = readdirSync(new URL(`recordings/${name}/`, suite))
  const part = kind => (files.includes(`${name}.${kind}.json`) ? read(`recordings/${name}/${name}.${kind}.json`) : null)
  const input = part('input')
  return { timeline: part('timeline'), input, output: part('output'), variant: input?.test?.variant ?? null }
}

const indexOf = key => (key === 'preparation' ? 0 : Number(key.replace('older-', '').replace('step-', '')))
const howOf = row => (['same', 'changed'].includes(row.status) ? 'paired' : row.status)

// Only what says something: no null, no empty list, no default.
const dense = (value, defaults = {}) => Object.fromEntries(Object.entries(value).filter(([name, item]) => item !== null && item !== undefined && item !== defaults[name] && !(Array.isArray(item) && item.length === 0 && !['blocks', 'removed', 'added'].includes(name))))

const blockOf = ({ observation, previous, path, change, why, toast, counts, removed, added, alsoIn, nearlyIn }) => dense({ observation, previous, path, change, why, toast, counts, removed, added, alsoIn: alsoIn.map(indexOf), nearlyIn: nearlyIn.map(indexOf) }, { change: 'lines', toast: false, counts: true })

const outputOf = ({ page, blocks, again, cut }) => dense({
  page: page && dense({ ...page, again: page.again && indexOf(page.again) }),
  blocks: blocks.map(blockOf),
  again: again.map(({ from, near }) => dense({ from: indexOf(from), near }, { near: false })),
  cut,
})

// The counted differences of the output: a page, a block, and a step that is only in one recording, moved or replaced.
const countOf = ({ rows }) => rows.reduce((sum, { status, output, newer }) => sum
  + (['added', 'removed', 'moved'].includes(status) || (status === 'replaced' && newer) ? 1 : 0)
  + (output?.page && !output.page.again ? 1 : 0)
  + (output?.blocks.filter(block => block.counts).length ?? 0), 0)

function eventsOf(events) {
  const counts = {}
  for (const { change, why } of events.filter(item => item.change !== 'kept')) {
    const name = why ?? change
    counts[name] = (counts[name] ?? 0) + 1
  }

  return Object.keys(counts).length > 0 ? counts : null
}

// A comparison as comparisons.json writes it.
const comparisonOf = result => dense({
  borrowed: result.borrowed,
  code: result.code,
  notices: result.notices.map(({ code, side }) => `${code}:${side}`),
  inputs: result.inputs.map(({ label, older, newer, lines, muted }) => dense({ label, older, newer, lines: lines?.filter(line => line?.change !== 'kept').length, muted }, { muted: false })),
  rows: result.rows.map(row => dense({
    older: row.older && indexOf(row.older.index === null ? row.key : row.older.index === 0 ? 'preparation' : `step-${row.older.index}`),
    newer: row.newer && indexOf(row.key),
    status: row.status,
    differs: ['title', 'expected', 'outcome'].filter(name => row[name]),
    events: eventsOf(row.events),
    output: row.output && outputOf(row.output),
  })),
  counts: Object.fromEntries(Object.entries(result.counts).filter(([, count]) => count > 0)),
})

const Runners = {
  rules: ({ $schema, description, ...rules }) => {
    test('the rules of the page are the shared ones (node tools/comparison-rules.mjs writes them)', () => {
      assert.deepEqual(Rules, rules)
    })
  },
  normalize: ({ vectors }) => {
    for (const { name, input = null, run = null, named = true, text, expected, names = [] } of vectors) {
      test(`normalize: ${name}`, () => {
        const found = []
        assert.equal(normalizerOf({ timeline: run && { run }, input }, { named })(text, found), expected)
        assert.deepEqual(found, names)
      })
    }
  },
  steps: ({ vectors }) => {
    for (const { name, older, newer, rows } of vectors) {
      test(`steps: ${name}`, () => {
        const result = compareRecordings(recordingOf({ timeline: older }), recordingOf({ timeline: newer }))
        const found = result.rows.map(row => ({ older: row.older?.index ?? null, newer: row.newer?.index ?? null, how: howOf(row) }))
        assert.deepEqual(found.filter(row => row.older !== 0 || row.newer !== 0), rows.filter(row => row.older !== 0 || row.newer !== 0))
      })
    }
  },
  outputs: ({ vectors }) => {
    for (const { name, older, newer, rows, count } of vectors) {
      test(`outputs: ${name}`, () => {
        const result = compareRecordings(recordingOf(older), recordingOf(newer))
        assert.deepEqual(result.rows.filter(row => row.output).map(row => ({ step: indexOf(row.key), ...outputOf(row.output) })), rows)
        assert.equal(countOf(result), count)
      })
    }
  },
  comparisons: ({ vectors }) => {
    for (const { name, older, newer, expected } of vectors) {
      test(`comparisons: ${name}`, () => {
        assert.deepEqual(comparisonOf(compareRecordings(readSet(older), readSet(newer))), expected)
      })

      test(`comparisons: ${name}, with itself and the other way round`, () => {
        const [left, right] = [readSet(older), readSet(newer)]
        for (const side of [left, right]) {
          const same = compareRecordings(side, side)
          assert.ok(same.rows.every(row => row.status === 'same' && !row.output && row.events.every(item => item.change === 'kept')), 'a recording has no difference from itself')
          assert.deepEqual(same.inputs, [])
        }

        const [there, back] = [compareRecordings(left, right), compareRecordings(right, left)]
        assert.equal(back.counts.added, there.counts.removed)
        assert.equal(back.counts.removed, there.counts.added)
        assert.equal(back.counts.changed, there.counts.changed)
      })
    }
  },
}

for (const { path, kind } of read('suite.json').files) {
  assert.ok(Runners[kind], `${path} has the kind ${kind}, which this runner does not know`)
  Runners[kind](read(path))
}
