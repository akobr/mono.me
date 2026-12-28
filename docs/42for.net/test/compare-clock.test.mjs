import assert from 'node:assert/strict'
import { test } from 'node:test'
import { createClock } from '../public/tools/recording-player/compare-clock.js'
import { compareRecordings } from '../public/tools/recording-player/recording-compare.js'
import { open, outputOf, timelineOf } from './browser/support/recordings.mjs'

const step = (startMs, endMs) => ({ startMs, endMs })
const kept = (older, newer, change = 'kept') => ({ change, older: { startMs: older }, newer: { startMs: newer } })
const row = (older, newer, events = []) => ({ older, newer, events })

test('a row takes as long as the slower side needs, and the faster one is slowed down', () => {
  const clock = createClock([row(step(0, 1000), step(0, 2000)), row(step(1000, 4000), step(2000, 3000))], { older: 4000, newer: 3000 })
  assert.equal(clock.isTimed, true)
  assert.equal(clock.length, 5000)
  assert.deepEqual([clock.startOf(0), clock.startOf(1), clock.lengthOf(0), clock.lengthOf(1)], [0, 2000, 2000, 3000])
  assert.deepEqual(clock.timesAt(1000), { older: 500, newer: 1000 })
  assert.deepEqual(clock.ratesAt(1000), { older: 0.5, newer: 1 })
  assert.deepEqual(clock.timesAt(3500), { older: 2500, newer: 2500 })
  assert.deepEqual(clock.timesAt(9999), { older: 4000, newer: 3000 })
  assert.deepEqual([clock.rowAt(0), clock.rowAt(1999), clock.rowAt(2000), clock.rowAt(5000)], [0, 0, 1, 1])
})

test('the events of both hold the sides together', () => {
  const events = [kept(1000, 200), kept(1100, 250), kept(1500, 1200, 'changed'), { change: 'added', older: null, newer: { startMs: 1300 } }]
  const clock = createClock([row(step(0, 2000), step(0, 2000), events)], { older: 2000, newer: 2000 })
  // 1000 and 200 ms, then 500 and 1000 ms (the second event is too near to the first one), then 500 and 800 ms.
  assert.equal(clock.length, 1000 + 1000 + 800)
  assert.deepEqual(clock.timesAt(1000), { older: 1000, newer: 200 })
  assert.deepEqual(clock.timesAt(1500), { older: 1250, newer: 700 })
  assert.deepEqual(clock.timesAt(2000), { older: 1500, newer: 1200 })
})

test('an event that runs back, or out of its step, holds nothing', () => {
  const clock = createClock([row(step(0, 1000), step(0, 1000), [kept(900, 400), kept(500, 800), kept(1500, 900)])], { older: 1000, newer: 1000 })
  assert.equal(clock.length, 900 + 600)
})

test('in a row of one side the other one waits', () => {
  const clock = createClock([row(step(0, 1000), step(0, 1000)), row(null, step(1000, 3000)), row(step(1000, 1500), null), row(step(1500, 2000), step(3000, 4000))], { older: 2000, newer: 4000 })
  assert.equal(clock.length, 1000 + 2000 + 500 + 1000)
  assert.deepEqual(clock.timesAt(2000), { older: 1000, newer: 2000 })
  assert.deepEqual(clock.ratesAt(2000), { older: 0, newer: 1 })
  assert.deepEqual(clock.timesAt(3250), { older: 1250, newer: 3000 })
  assert.deepEqual(clock.ratesAt(3250), { older: 1, newer: 0 })
  assert.equal(clock.positionOf('older', 1000), 3000, 'where the older one goes on, not where it waits')
  assert.equal(clock.positionOf('newer', 3500), 4000)
  assert.equal(clock.positionOf('older', 99999), clock.length)
})

test('a moved step plays with its counterpart, so the older time jumps', () => {
  const clock = createClock([row(step(1000, 2000), step(0, 1000)), row(step(0, 1000), step(1000, 2000)), row(step(2000, 3000), step(2000, 3000))], { older: 3000, newer: 3000 })
  assert.equal(clock.timesAt(500).older, 1500)
  assert.equal(clock.timesAt(1500).older, 500)
  assert.equal(clock.positionOf('older', 500), 1500)
  assert.equal(clock.positionOf('older', 1500), 500)
})

test('the last step lasts until the end of its recording, also when it moved', () => {
  const clock = createClock([row(step(1000, 1500), step(0, 1000)), row(step(0, 1000), step(1000, 1200))], { older: 4000, newer: 2500 })
  assert.equal(clock.lengthOf(0), 3000)
  assert.deepEqual(clock.timesAt(clock.length), { older: 1000, newer: 2500 })
})

test('a row in which no time passes can still be reached', () => {
  const clock = createClock([row(step(0, 1000), step(0, 1000)), row(step(1000, 1000), null), row(step(1000, 2000), step(1000, 2000))], { older: 2000, newer: 2000 })
  assert.equal(clock.rowAt(clock.startOf(1)), 1)
  assert.equal(clock.rowAt(clock.startOf(2)), 2)
})

test('without the times of one side both play from their starts, and the rows are where the other one has them', () => {
  const unknown = { startMs: null, endMs: null }
  const clock = createClock([row(unknown, step(0, 1000)), row(unknown, null), row(unknown, step(1000, 2000))], { older: 5000, newer: 2000 })
  assert.equal(clock.isTimed, false)
  assert.equal(clock.length, 5000)
  assert.deepEqual([clock.startOf(0), clock.startOf(1), clock.startOf(2)], [0, null, 1000])
  assert.deepEqual([clock.lengthOf(0), clock.lengthOf(1)], [1000, 0])
  assert.equal(clock.rowAt(1500), 2)
  assert.deepEqual(clock.timesAt(3000), { older: 3000, newer: 2000 })
  assert.deepEqual(clock.ratesAt(3000), { older: 1, newer: 0 })
})

test('without the times of the newer side a step that moved is where the older one has it', () => {
  const unknown = { startMs: null, endMs: null }
  const clock = createClock([row(step(0, 1000), unknown), row(step(2000, 3000), unknown), row(step(1000, 2000), unknown)], { older: 3000, newer: 3000 })
  assert.deepEqual([0, 1, 2].map(index => [clock.startOf(index), clock.lengthOf(index)]), [[0, 1000], [2000, 1000], [1000, 1000]])
  assert.deepEqual([500, 1500, 2500, 3000].map(clock.rowAt), [0, 2, 1, 1])
})

test('steps that start together stand in the order in which they ran', () => {
  const at = (index, startMs, endMs) => ({ index, startMs, endMs })
  // The older recording had the step that took no time before the one that lasts until its end; the newer one has it after.
  const clock = createClock([row(at(2, 1000, 1500), at(1, 0, 1000)), row(at(1, 1000, 1000), at(2, 1000, 1000))], { older: 3000, newer: 1000 })
  assert.equal(clock.lengthOf(0), 2000)
  assert.deepEqual(clock.timesAt(1000), { older: 2000, newer: 500 })

  const unknown = { startMs: null, endMs: null }
  const alone = createClock([row(at(2, 0, 1000), unknown), row(at(1, 0, 0), unknown)], { older: 1000, newer: 0 })
  assert.deepEqual([0, 500, 1000].map(alone.rowAt), [0, 0, 0])
})

test('the rows of a comparison have no times on a side whose timeline does not tell them', () => {
  const recordingOf = (...ms) => {
    const timeline = timelineOf({ preparation: { ms: 1000, events: [open('machines')] }, steps: ms.map((ms, index) => ({ title: `Step ${index + 1}`, ms })) })
    return { timeline, input: null, output: outputOf(timeline, {}), variant: null }
  }
  const [older, newer] = [recordingOf(1000, 1000, 1500), recordingOf(1000, 2000, 1500)]
  const lengths = { older: 4500, newer: 5500 }
  const without = recording => ({ ...recording, timeline: null })
  const withoutSteps = recording => ({ ...recording, timeline: { ...recording.timeline, steps: [] } })
  const [olderStarts, newerStarts, none] = [[0, 1000, 2000, 3000], [0, 1000, 2000, 4000], [null, null, null, null]]
  const cases = {
    'the older one has no timeline': [without(older), newer, newerStarts],
    'the newer one has no timeline': [older, without(newer), olderStarts],
    'neither has a timeline': [without(older), without(newer), none],
    'the older timeline has no steps': [withoutSteps(older), newer, newerStarts],
    'the newer timeline has no steps': [older, withoutSteps(newer), olderStarts],
    'neither timeline has steps': [withoutSteps(older), withoutSteps(newer), none],
  }
  for (const [name, [left, right, starts]] of Object.entries(cases)) {
    const { rows } = compareRecordings(left, right)
    const clock = createClock(rows, lengths)
    assert.equal(clock.isTimed, false, name)
    assert.equal(clock.length, 5500, name)
    assert.deepEqual(rows.map((_, index) => clock.startOf(index)), starts, name)
    assert.deepEqual(clock.timesAt(2000), { older: 2000, newer: 2000 }, name)
    assert.deepEqual(clock.timesAt(5000), { older: 4500, newer: 5000 }, name)
  }

  assert.equal(createClock(compareRecordings(older, newer).rows, lengths).isTimed, true)
})

test('without any times there is still a clock', () => {
  const clock = createClock([], { older: 0, newer: 0 })
  assert.equal(clock.length, 0)
  assert.deepEqual(clock.timesAt(10), { older: 0, newer: 0 })
  assert.deepEqual(clock.ratesAt(0), { older: 0, newer: 0 })
  assert.deepEqual([clock.rowAt(0), clock.positionOf('older', 100)], [-1, 0])
  assert.deepEqual(createClock([], { older: 1000, newer: 3000 }).timesAt(2000), { older: 1000, newer: 2000 })
})
