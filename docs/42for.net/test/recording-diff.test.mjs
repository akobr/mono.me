// The comparison of two recordings (public/tools/recording-player/recording-diff.js): npm test (node --test "test/*.test.mjs")
import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import {
  Tolerances,
  alike,
  align,
  changeAt,
  changesOf,
  difference,
  differenceMask,
  differencesOf,
  groupsOf,
  positionOf,
  runsOf,
  sampleStepMs,
  signatureOf,
  signatureSize,
  slopesAt,
  timesAt,
  toleranceOf,
} from '../public/tools/recording-player/recording-diff.js'

// A frame's cells, the same for the same name and unlike any other name's (most cells differ by far more than the
// thresholds).
function frame(name, cells = 400) {
  let seed = [...name].reduce((hash, character) => (hash * 31 + character.charCodeAt(0)) >>> 0, 7)
  const values = new Uint8Array(cells)
  for (let index = 0; index < cells; index++) {
    seed = (seed * 1103515245 + 12345) >>> 0
    values[index] = 20 + ((seed >>> 8) % 200)
  }

  return values
}

// The frame with `count` of its cells changed a lot: a small change of the picture.
function touched(name, count) {
  const values = frame(name).slice()
  for (let index = 0; index < count; index++) {
    values[index] = (values[index] + 100) % 256
  }

  return values
}

const frames = names => names.map(name => (typeof name === 'string' ? frame(name) : name))
const ops = steps => steps.map(step => step.op)

describe('signatures', () => {
  it('sizes the drawing and the grids by the video\'s aspect', () => {
    assert.deepEqual(signatureSize(1280, 800), { drawWidth: 320, drawHeight: 200, fineWidth: 160, fineHeight: 100, coarseWidth: 40, coarseHeight: 25 })
    assert.deepEqual(signatureSize(1920, 1080), { drawWidth: 320, drawHeight: 184, fineWidth: 160, fineHeight: 92, coarseWidth: 40, coarseHeight: 23 })
    assert.equal(signatureSize(0, 0).drawHeight, 200)
  })

  it('averages the luma over 2 × 2 (fine) and 8 × 8 pixels (coarse)', () => {
    const size = signatureSize(1280, 800)
    const rgba = new Uint8ClampedArray(size.drawWidth * size.drawHeight * 4)
    for (let y = 0; y < size.drawHeight; y++) {
      for (let x = 0; x < size.drawWidth; x++) {
        const at = 4 * (y * size.drawWidth + x)
        // The left half white, the right half black; one white pixel in the black half.
        const white = x < size.drawWidth / 2 || (x === 300 && y === 100)
        rgba.set(white ? [255, 255, 255, 255] : [0, 0, 0, 255], at)
      }
    }

    const { fine, coarse } = signatureOf(rgba, size)
    assert.equal(fine.length, 160 * 100)
    assert.equal(coarse.length, 40 * 25)
    assert.equal(fine[0], 255)
    assert.equal(fine[159], 0)
    assert.equal(fine[50 * 160 + 150], 64)
    assert.equal(coarse[0], 255)
    assert.equal(coarse[39], 0)
    assert.equal(coarse[12 * 40 + 37], 4)
  })

  it('measures the share of cells that differ by more than the threshold, and marks them', () => {
    const left = Uint8Array.from([10, 10, 10, 10])
    const right = Uint8Array.from([10, 30, 10, 50])
    assert.equal(difference(left, right, 16), 0.5)
    assert.equal(difference(left, right, 25), 0.25)
    assert.equal(difference(left, right, 16, 0.25), 0.25)
    assert.deepEqual([...differenceMask(left, right, 16)], [0, 1, 0, 1])
    assert.equal(alike(left, right, 40), true)
    assert.equal(alike(left, right, 16), false)
  })

  it('groups the repeated frames of a static screen', () => {
    const { ids, count } = groupsOf(frames(['a', 'a', 'b', 'b', 'b', 'a']))
    assert.deepEqual([...ids], [0, 0, 1, 1, 1, 2])
    assert.equal(count, 3)
  })
})

describe('align', () => {
  it('pairs equal recordings frame by frame', () => {
    const steps = align(frames(['a', 'b', 'c']), frames(['a', 'b', 'c']))
    assert.deepEqual(steps, [
      { older: 0, newer: 0, op: 'both' },
      { older: 1, newer: 1, op: 'both' },
      { older: 2, newer: 2, op: 'both' },
    ])
  })

  it('holds a frame where one recording waited longer, without a change', () => {
    const steps = align(frames(['a', 'b', 'c']), frames(['a', 'a', 'a', 'b', 'c', 'c']))
    assert.deepEqual(ops(steps), ['both', 'newer', 'newer', 'both', 'both', 'newer'])
    const values = differencesOf(steps, frames(['a', 'b', 'c']), frames(['a', 'a', 'a', 'b', 'c', 'c']))
    assert.deepEqual(changesOf(steps, values, Tolerances.normal, 100).changes, [])

    assert.deepEqual(ops(align(frames(['a', 'a', 'b', 'b', 'b']), frames(['a', 'b']))), ['both', 'older', 'both', 'older', 'older'])
  })

  it('finds new frames of the latest recording', () => {
    const older = frames(['a', 'b', 'c', 'd'])
    const newer = frames(['a', 'b', 'x', 'y', 'z', 'c', 'd'])
    const steps = align(older, newer)
    assert.deepEqual(ops(steps), ['both', 'both', 'new', 'new', 'new', 'both', 'both'])
    assert.deepEqual(steps[2], { older: 1, newer: 2, op: 'new' })
    const { labels, changes } = changesOf(steps, differencesOf(steps, older, newer), Tolerances.normal, 100)
    assert.deepEqual(labels, ['same', 'same', 'new', 'new', 'new', 'same', 'same'])
    assert.deepEqual(changes, [{ kind: 'new', start: 2, end: 5, older: null, newer: { startMs: 200, endMs: 500 }, olderAtMs: 100, newerAtMs: 200 }])
  })

  it('finds removed frames of the previous recording', () => {
    const older = frames(['a', 'b', 'x', 'y', 'z', 'c'])
    const newer = frames(['a', 'b', 'c'])
    const steps = align(older, newer)
    assert.deepEqual(ops(steps), ['both', 'both', 'removed', 'removed', 'removed', 'both'])
    const { changes } = changesOf(steps, differencesOf(steps, older, newer), Tolerances.normal, 100)
    assert.deepEqual(changes, [{ kind: 'removed', start: 2, end: 5, older: { startMs: 200, endMs: 500 }, newer: null, olderAtMs: 200, newerAtMs: 100 }])
  })

  it('pairs changed frames as modified, and a replaced run is one modified change', () => {
    const older = frames(['a', 'b', 'c', 'd', 'e'])
    const newer = [frame('a'), touched('b', 20), touched('c', 20), touched('d', 20), frame('e')]
    const steps = align(older, newer)
    assert.deepEqual(ops(steps), ['both', 'both', 'both', 'both', 'both'])
    const values = differencesOf(steps, older, newer)
    assert.equal(Math.round(values[1] * 1000) / 1000, 0.05)
    assert.deepEqual(changesOf(steps, values, Tolerances.normal, 100).changes.map(change => [change.kind, change.start, change.end]), [['modified', 1, 4]])

    const replaced = align(frames(['a', 'p', 'q', 'e']), frames(['a', 'x', 'y', 'z', 'e']))
    const { changes } = changesOf(replaced, differencesOf(replaced, frames(['a', 'p', 'q', 'e']), frames(['a', 'x', 'y', 'z', 'e'])), Tolerances.normal, 100)
    assert.equal(changes.length, 1)
    assert.equal(changes[0].kind, 'modified')
    assert.deepEqual([changes[0].older, changes[0].newer], [{ startMs: 100, endMs: 300 }, { startMs: 100, endMs: 400 }])
  })

  it('aligns an empty recording with gaps only', () => {
    assert.deepEqual(ops(align([], frames(['a', 'b']))), ['new', 'new'])
    assert.deepEqual(ops(align(frames(['a']), [])), ['removed'])
    assert.deepEqual(align([], []), [])
  })
})

describe('changesOf', () => {
  const pairs = count => Array.from({ length: count }, (_, index) => ({ older: index, newer: index, op: 'both' }))

  it('keeps a pair the same within the tolerance\'s share', () => {
    const steps = pairs(6)
    const values = Float32Array.from([0, 0.001, 0.001, 0.001, 0.001, 0])
    assert.equal(changesOf(steps, values, Tolerances.normal, 100).changes.length, 0)
    assert.deepEqual(changesOf(steps, values, Tolerances.strict, 100).changes.map(change => [change.start, change.end]), [[1, 5]])
  })

  it('merges changes at most 200 ms apart and drops those shorter than the shortest change', () => {
    const steps = pairs(20)
    const values = new Float32Array(20)
    // 2–3 changed, 4–5 the same (200 ms), 6 changed: one change; 12 alone: shorter than 300 ms.
    for (const index of [2, 3, 6, 12]) {
      values[index] = 0.1
    }

    const { labels, changes } = changesOf(steps, values, Tolerances.normal, 100)
    assert.deepEqual(changes.map(change => [change.kind, change.start, change.end]), [['modified', 2, 7]])
    assert.equal(labels[12], 'same')
    assert.deepEqual(labels.slice(2, 7), ['modified', 'modified', 'same', 'same', 'modified'])
    assert.deepEqual(changesOf(steps, values, Tolerances.strict, 100).changes.map(change => [change.start, change.end]), [[2, 7], [12, 13]])
  })

  it('names the tolerances, Normal for an unknown name', () => {
    assert.equal(toleranceOf('loose'), Tolerances.loose)
    assert.equal(toleranceOf('nonsense'), Tolerances.normal)
  })

  it('gives the runs of equal labels', () => {
    assert.deepEqual(runsOf(['same', 'same', 'new', 'modified', 'modified']), [
      { label: 'same', start: 0, end: 2 },
      { label: 'new', start: 2, end: 3 },
      { label: 'modified', start: 3, end: 5 },
    ])
  })
})

describe('the common clock', () => {
  const steps = [
    { older: 0, newer: 0, op: 'both' },
    { older: 1, newer: 1, op: 'both' },
    { older: 1, newer: 2, op: 'new' },
    { older: 1, newer: 3, op: 'new' },
    { older: 2, newer: 4, op: 'both' },
  ]

  it('gives the time of each recording at a position, between samples', () => {
    assert.deepEqual(timesAt(steps, 0, 100), { olderMs: 0, newerMs: 0 })
    assert.deepEqual(timesAt(steps, 0.5, 100), { olderMs: 50, newerMs: 50 })
    assert.deepEqual(timesAt(steps, 2.5, 100), { olderMs: 100, newerMs: 250 })
    assert.deepEqual(timesAt(steps, 99, 100), { olderMs: 200, newerMs: 400 })
    assert.deepEqual(timesAt([], 3, 100), { olderMs: 0, newerMs: 0 })
  })

  it('tells how fast each recording moves, 0 where it holds', () => {
    assert.deepEqual(slopesAt(steps, 2, 2), { older: 0.5, newer: 1 })
    assert.deepEqual(slopesAt(steps, 1, 2), { older: 0, newer: 1 })
  })

  it('finds the position of a recording\'s time', () => {
    assert.equal(positionOf(steps, 'newer', 300, 100), 3)
    assert.equal(positionOf(steps, 'older', 100, 100), 1)
    assert.equal(positionOf(steps, 'older', 200, 100), 4)
    assert.equal(positionOf([], 'older', 200, 100), 0)
  })

  it('finds the change at a position, or the next one', () => {
    const changes = [{ start: 2, end: 4 }, { start: 8, end: 9 }]
    assert.deepEqual(changeAt(changes, 0), { at: -1, next: 0 })
    assert.deepEqual(changeAt(changes, 3), { at: 0, next: 1 })
    assert.deepEqual(changeAt(changes, 5), { at: -1, next: 1 })
    assert.deepEqual(changeAt(changes, 9), { at: -1, next: 2 })
  })

  it('samples every 100 ms frame by frame, 250 ms by seeking, and longer for long recordings', () => {
    assert.equal(sampleStepMs([30_000, 20_000], true), 100)
    assert.equal(sampleStepMs([30_000, null], false), 250)
    assert.equal(sampleStepMs([300_000, 20_000], true), 200)
    assert.equal(sampleStepMs([Number.NaN], true), 100)
  })
})
