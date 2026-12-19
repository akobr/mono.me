// The comparison of two recordings, without the page: the signature of a frame, the difference of two frames, the
// alignment of two recordings that ran at different speeds, the verdict of each aligned step, the changes, and the
// common clock of the two videos. No DOM and no network, so Node's test runner checks it
// (docs/42for.net/test/recording-diff.test.mjs).
//
// The older recording is "older" (the previous one), the newer "newer" (the latest), in every name here.

// A frame is drawn this wide (its height keeps the video's aspect, a multiple of 8) and averaged down to its grids.
export const DrawWidth = 320

// The luma difference (0–255) above which a cell of a grid counts as changed: the fine grid for the verdicts and the
// highlight, the coarse grid for the alignment. An area average leaves the encoder's noise well below these.
export const FineThreshold = 24
export const CoarseThreshold = 16

// The alignment's costs, in shares of the coarse grid: a frame without a counterpart (new or removed) costs GapCost, so
// a pair of frames more different than that is rather a removal and an insertion; a hold (one recording shows the same
// frame longer) costs its difference plus HoldCost, so equal timing is preferred.
export const GapCost = 0.15
export const HoldCost = 0.004

// Changes at most this far apart are one change.
export const MergeMs = 200

// The tolerances: the share of the fine grid that may differ in a pair of frames still the same, and the shortest
// change kept (a caret or a transition caught at another moment is shorter).
export const Tolerances = Object.freeze({
  strict: Object.freeze({ label: 'Strict', share: 0.0005, shortestMs: 100 }),
  normal: Object.freeze({ label: 'Normal', share: 0.002, shortestMs: 300 }),
  loose: Object.freeze({ label: 'Loose', share: 0.01, shortestMs: 500 }),
})

// The sizes of the drawing and of the two grids for a video of the given size.
export function signatureSize(width, height) {
  const ratio = width > 0 && height > 0 ? height / width : 10 / 16
  const drawHeight = Math.max(8, Math.round((DrawWidth * ratio) / 8) * 8)
  return {
    drawWidth: DrawWidth,
    drawHeight,
    fineWidth: DrawWidth / 2,
    fineHeight: drawHeight / 2,
    coarseWidth: DrawWidth / 8,
    coarseHeight: drawHeight / 8,
  }
}

// The signature of a frame drawn at the size's drawWidth × drawHeight (RGBA, as getImageData gives it): its luma averaged
// over 2 × 2 pixels (fine) and over 8 × 8 pixels (coarse).
export function signatureOf(rgba, size) {
  const { drawWidth, drawHeight, fineWidth, fineHeight, coarseWidth, coarseHeight } = size
  const luma = new Uint16Array(drawWidth * drawHeight)
  for (let pixel = 0, at = 0; pixel < luma.length; pixel++, at += 4) {
    luma[pixel] = (77 * rgba[at] + 150 * rgba[at + 1] + 29 * rgba[at + 2]) >> 8
  }

  const fine = new Uint8Array(fineWidth * fineHeight)
  for (let y = 0; y < fineHeight; y++) {
    const top = 2 * y * drawWidth
    for (let x = 0; x < fineWidth; x++) {
      const at = top + 2 * x
      fine[y * fineWidth + x] = (luma[at] + luma[at + 1] + luma[at + drawWidth] + luma[at + drawWidth + 1] + 2) >> 2
    }
  }

  const coarse = new Uint8Array(coarseWidth * coarseHeight)
  for (let y = 0; y < coarseHeight; y++) {
    for (let x = 0; x < coarseWidth; x++) {
      let sum = 0
      for (let dy = 0; dy < 4; dy++) {
        const row = (4 * y + dy) * fineWidth + 4 * x
        sum += fine[row] + fine[row + 1] + fine[row + 2] + fine[row + 3]
      }

      coarse[y * coarseWidth + x] = (sum + 8) >> 4
    }
  }

  return { fine, coarse }
}

// The share of cells that differ by more than the threshold; at most limit (it stops counting there).
export function difference(left, right, threshold, limit = 1) {
  const length = Math.min(left.length, right.length)
  if (length === 0) {
    return 0
  }

  const most = limit * length
  let count = 0
  for (let index = 0; index < length; index++) {
    const delta = left[index] - right[index]
    if (delta > threshold || delta < -threshold) {
      if (++count > most) {
        return limit
      }
    }
  }

  return count / length
}

// The cells that differ by more than the threshold, 1 each.
export function differenceMask(left, right, threshold = FineThreshold) {
  const length = Math.min(left.length, right.length)
  const mask = new Uint8Array(length)
  for (let index = 0; index < length; index++) {
    const delta = left[index] - right[index]
    mask[index] = delta > threshold || delta < -threshold ? 1 : 0
  }

  return mask
}

// Whether no cell differs by more than the threshold.
export function alike(left, right, threshold) {
  const length = Math.min(left.length, right.length)
  for (let index = 0; index < length; index++) {
    const delta = left[index] - right[index]
    if (delta > threshold || delta < -threshold) {
      return false
    }
  }

  return true
}

// The frames of a recording grouped by sameness: each frame's group, a new group where a frame differs from the
// previous group's first frame. Static screens repeat, and the alignment computes each pair of groups once.
export function groupsOf(signatures, threshold = CoarseThreshold) {
  const ids = new Int32Array(signatures.length)
  let first = 0
  let next = 0
  for (let index = 0; index < signatures.length; index++) {
    if (index === 0 || !alike(signatures[index], signatures[first], threshold)) {
      first = index
      ids[index] = index === 0 ? 0 : ++next
    } else {
      ids[index] = next
    }
  }

  return { ids, count: signatures.length === 0 ? 0 : next + 1 }
}

const Infinite = Number.POSITIVE_INFINITY
const Match = 0
const Removal = 1
const Insertion = 2

// The alignment of two recordings by their coarse signatures (one per sample): the steps of their common clock, each
// { older, newer, op }, where op is
//   'both'    both move on to the next sample (a pair of frames),
//   'older'   the older moves on and the newer holds its frame (a pair: the newer showed it longer),
//   'newer'   the newer moves on and the older holds,
//   'removed' a frame of the older without a counterpart (the newer holds the frame before),
//   'new'     a frame of the newer without a counterpart (the older holds the frame before).
// Every sample of each recording is in at least one step, in order.
export function align(older, newer, { gap = GapCost, hold = HoldCost, threshold = CoarseThreshold } = {}) {
  const rows = older.length
  const columns = newer.length
  const width = columns + 1
  const olderGroups = groupsOf(older, threshold)
  const newerGroups = groupsOf(newer, threshold)
  const cached = olderGroups.count * newerGroups.count <= 8_000_000
  const costs = cached ? new Float32Array(olderGroups.count * newerGroups.count).fill(-1) : null
  const limit = Math.min(1, 2 * gap)
  const cost = (row, column) => {
    if (!cached) {
      return difference(older[row], newer[column], threshold, limit)
    }

    const key = olderGroups.ids[row] * newerGroups.count + newerGroups.ids[column]
    if (costs[key] < 0) {
      costs[key] = difference(older[row], newer[column], threshold, limit)
    }

    return costs[key]
  }

  // Three states per cell: the last step paired a frame of each (match), left out a frame of the older (removal) or
  // of the newer (insertion). Two rows of costs, and the way back of every cell.
  let previous = [new Float64Array(width), new Float64Array(width), new Float64Array(width)]
  let current = [new Float64Array(width), new Float64Array(width), new Float64Array(width)]
  const back = [new Uint8Array((rows + 1) * width), new Uint8Array((rows + 1) * width), new Uint8Array((rows + 1) * width)]
  const best = (match, removal, insertion) => (match <= removal && match <= insertion ? Match : removal <= insertion ? Removal : Insertion)

  for (let row = 0; row <= rows; row++) {
    const [match, removal, insertion] = current
    for (let column = 0; column <= columns; column++) {
      const cell = row * width + column
      if (row === 0 && column === 0) {
        match[0] = 0
        removal[0] = Infinite
        insertion[0] = Infinite
        continue
      }

      // A frame of the older left out: from the cell above, in any state.
      if (row > 0) {
        const from = best(previous[0][column], previous[1][column], previous[2][column])
        removal[column] = gap + previous[from][column]
        back[Removal][cell] = from
      } else {
        removal[column] = Infinite
      }

      // A frame of the newer left out: from the cell on the left, in any state.
      if (column > 0) {
        const from = best(match[column - 1], removal[column - 1], insertion[column - 1])
        insertion[column] = gap + current[from][column - 1]
        back[Insertion][cell] = from
      } else {
        insertion[column] = Infinite
      }

      if (row === 0 || column === 0) {
        match[column] = Infinite
        continue
      }

      // A pair: after any state on the diagonal, or holding the newer's frame (from a match above) or the older's
      // (from a match on the left).
      const diagonalFrom = best(previous[0][column - 1], previous[1][column - 1], previous[2][column - 1])
      let way = diagonalFrom
      let before = previous[diagonalFrom][column - 1]
      const holdNewer = previous[0][column] + hold
      if (holdNewer < before) {
        way = 3
        before = holdNewer
      }

      const holdOlder = match[column - 1] + hold
      if (holdOlder < before) {
        way = 4
        before = holdOlder
      }

      match[column] = before + cost(row - 1, column - 1)
      back[Match][cell] = way
    }

    ;[previous, current] = [current, previous]
  }

  // The way back from the last cell (its costs are in previous after the last swap).
  const steps = []
  let row = rows
  let column = columns
  let state = best(previous[0][columns], previous[1][columns], previous[2][columns])
  while (row > 0 || column > 0) {
    const cell = row * width + column
    const way = back[state][cell]
    if (state === Match) {
      if (way <= 2) {
        steps.push({ older: row - 1, newer: column - 1, op: 'both' })
        row--
        column--
        state = way
      } else if (way === 3) {
        steps.push({ older: row - 1, newer: column - 1, op: 'older' })
        row--
      } else {
        steps.push({ older: row - 1, newer: column - 1, op: 'newer' })
        column--
      }
    } else if (state === Removal) {
      steps.push({ older: row - 1, newer: Math.max(0, column - 1), op: 'removed' })
      row--
      state = way
    } else {
      steps.push({ older: Math.max(0, row - 1), newer: column - 1, op: 'new' })
      column--
      state = way
    }
  }

  return steps.reverse()
}

const isPair = step => step.op !== 'new' && step.op !== 'removed'

// The fine difference of each step's pair of frames (NaN for a frame without a counterpart).
export function differencesOf(steps, olderFine, newerFine, threshold = FineThreshold) {
  const values = new Float32Array(steps.length)
  steps.forEach((step, index) => {
    values[index] = isPair(step) ? difference(olderFine[step.older], newerFine[step.newer], threshold) : Number.NaN
  })

  return values
}

// The tolerance of its name, Normal for any other.
export function toleranceOf(name) {
  return Tolerances[name] ?? Tolerances.normal
}

// The verdict of each step ('same', 'modified', 'new', 'removed') and the changes, with the tolerance:
//   a pair is the same when at most the tolerance's share of its fine grid differs;
//   runs of other steps at most MergeMs apart are one change; a change with fewer such steps than the tolerance's
//   shortest change is dropped, and its steps count as the same;
//   a change is 'new' when it has only new steps, 'removed' when only removed ones, else 'modified';
//   each change has its range in each recording ({ startMs, endMs }, null when it has no frame of that recording) and
//   the time each recording shows at its start (olderAtMs, newerAtMs).
export function changesOf(steps, values, tolerance, stepMs) {
  const { share, shortestMs } = tolerance
  const raw = steps.map((step, index) => (step.op === 'new' ? 'new' : step.op === 'removed' ? 'removed' : values[index] > share ? 'modified' : 'same'))
  const labels = raw.map(() => 'same')
  const mergeSteps = Math.max(0, Math.round(MergeMs / stepMs))
  const shortestSteps = Math.max(1, Math.ceil(shortestMs / stepMs - 1e-9))
  const changes = []
  let index = 0
  while (index < raw.length) {
    if (raw[index] === 'same') {
      index++
      continue
    }

    const start = index
    let end = index + 1
    let next = end
    while (next < raw.length) {
      if (raw[next] !== 'same') {
        end = ++next
        continue
      }

      let same = next
      while (same < raw.length && raw[same] === 'same') {
        same++
      }

      if (same < raw.length && same - next <= mergeSteps) {
        next = same
      } else {
        break
      }
    }

    const kinds = new Set(raw.slice(start, end).filter(label => label !== 'same'))
    const count = raw.slice(start, end).filter(label => label !== 'same').length
    if (count >= shortestSteps) {
      for (let at = start; at < end; at++) {
        labels[at] = raw[at]
      }

      const span = side => {
        const own = steps.slice(start, end).filter(step => (side === 'older' ? step.op !== 'new' : step.op !== 'removed')).map(step => step[side])
        return own.length === 0 ? null : { startMs: Math.min(...own) * stepMs, endMs: (Math.max(...own) + 1) * stepMs }
      }

      changes.push({
        kind: kinds.size === 1 && kinds.has('new') ? 'new' : kinds.size === 1 && kinds.has('removed') ? 'removed' : 'modified',
        start,
        end,
        older: span('older'),
        newer: span('newer'),
        olderAtMs: steps[start].older * stepMs,
        newerAtMs: steps[start].newer * stepMs,
      })
    }

    index = end
  }

  return { labels, changes }
}

// The runs of equal labels: { label, start, end } (end exclusive), for the lanes of the timeline.
export function runsOf(labels) {
  const runs = []
  for (let index = 0; index < labels.length; index++) {
    const last = runs.at(-1)
    if (last && last.label === labels[index]) {
      last.end = index + 1
    } else {
      runs.push({ label: labels[index], start: index, end: index + 1 })
    }
  }

  return runs
}

// The times of the two recordings at a position of the common clock (a step index, may be fractional): what each
// shows there, in ms, between its samples.
export function timesAt(steps, position, stepMs) {
  if (steps.length === 0) {
    return { olderMs: 0, newerMs: 0 }
  }

  const clamped = Math.min(Math.max(0, position), steps.length - 1)
  const index = Math.floor(clamped)
  const fraction = clamped - index
  const here = steps[index]
  const next = steps[Math.min(index + 1, steps.length - 1)]
  return {
    olderMs: (here.older + fraction * (next.older - here.older)) * stepMs,
    newerMs: (here.newer + fraction * (next.newer - here.newer)) * stepMs,
  }
}

// How fast each recording moves at a step of the common clock, 0 (it holds) to 1 (it plays), over the next steps.
export function slopesAt(steps, index, window = 5) {
  if (steps.length < 2) {
    return { older: 0, newer: 0 }
  }

  const from = Math.min(Math.max(0, Math.floor(index)), steps.length - 1)
  const to = Math.min(from + window, steps.length - 1)
  const span = Math.max(1, to - from)
  return {
    older: (steps[to].older - steps[from].older) / span,
    newer: (steps[to].newer - steps[from].newer) / span,
  }
}

// The first step of the common clock where the recording ('older' or 'newer') shows its time (ms), or is past it.
export function positionOf(steps, side, ms, stepMs) {
  const sample = Math.max(0, Math.round(ms / stepMs))
  let low = 0
  let high = steps.length - 1
  if (high < 0) {
    return 0
  }

  while (low < high) {
    const middle = (low + high) >> 1
    if (steps[middle][side] < sample) {
      low = middle + 1
    } else {
      high = middle
    }
  }

  return low
}

// The change at a position of the common clock, or the index of the next one: { at, next } (at -1 when the position
// is in no change; next is changes.length when none follows).
export function changeAt(changes, position) {
  let next = changes.length
  for (let index = 0; index < changes.length; index++) {
    if (position >= changes[index].start && position < changes[index].end) {
      return { at: index, next: index + 1 }
    }

    if (changes[index].start > position) {
      next = index
      break
    }
  }

  return { at: -1, next }
}

// The sample step for two recordings: 100 ms when both decode frame by frame, 250 ms when one is seeked; longer for
// long recordings, so neither has more than maxSamples.
export function sampleStepMs(durationsMs, frameByFrame, maxSamples = 1500) {
  const longest = Math.max(0, ...durationsMs.filter(Number.isFinite))
  const base = frameByFrame ? 100 : 250
  return Math.max(base, Math.ceil(longest / maxSamples / 50) * 50)
}
