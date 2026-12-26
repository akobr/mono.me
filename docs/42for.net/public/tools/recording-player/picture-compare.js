// What two recordings show differently: a still of the end of each step that both have, the share of it that differs,
// and the stretches that differ while they play. The recorder draws a label over the picture while it acts, which tells
// when each action happened on the video, whose clock is not quite that of the timeline. No DOM, so Node's test runner
// checks it.
import { frameAt } from './frames.js'
import { stepKeyOf } from './recording-set.js'
import { alignPictures, areaOf, differingCells, runsOf, shareOf } from './picture-diff.js'

const Sides = ['older', 'newer']

// Where the recorder draws the label of an action: the last 48 of the 800 rows.
const LabelArea = { x: 0, y: 0.94, width: 1, height: 0.06 }

// The place in the label that has no text, below it in the middle, and the greys it can have there.
const LabelProbe = { y: 0.985, from: 0.44, to: 0.56, darkest: 90, brightest: 200, share: 0.85 }

// A label belongs to an action that began at most this long before or after it.
const LabelSlackMs = 900

// Where an application of the usual kind shows its notifications, which come and go: the lower right corner, or the
// lower edge of a picture that is higher than wide.
const toastArea = ({ width, height }) => (height > width ? { x: 0, y: 0.8, width: 1, height: 0.2 } : { x: 0.7, y: 0.8, width: 0.3, height: 0.2 })

// A picture is settled when it is that of a moment ago and of the next frame, but for this share of it.
const SettledShare = 0.0005
const SettledMs = 120

// A step's picture may be a little earlier than its last action's end, by the frame that the clock is off.
const FrameMs = 40

// A page that is still white has nothing to show.
const Blank = { brightness: 248, share: 0.985 }

// While they play: the pictures are aligned at this pace, for at most so many of a step, and with so much of what comes
// before and after it, because the two do not change to the next step at quite the same time.
const SampleMs = 100
const MostSamples = 1500
const SlackMs = 500

// A stretch that differs for less than this is a transition that was caught at another moment, and two that are nearer
// than this are one.
const ShortestMs = 500
const GapMs = 200

const shareWhere = (cells, test) => cells.reduce((count, value, index) => count + (test(value, index) ? 1 : 0), 0) / cells.length

// What does not change for a picture object is asked once.
function remember(ask) {
  const known = new WeakMap()
  return cells => {
    if (!known.has(cells)) {
      known.set(cells, ask(cells))
    }

    return known.get(cells)
  }
}

// Whether a picture shows the label of an action.
function hasLabel(cells, { width, height }) {
  const row = Math.floor(LabelProbe.y * height) * width
  const probe = cells.subarray(row + Math.floor(LabelProbe.from * width), row + Math.ceil(LabelProbe.to * width))
  return shareWhere(probe, value => value > LabelProbe.darkest && value < LabelProbe.brightest) >= LabelProbe.share
}

const eventsOf = timeline => [...timeline.events ?? [], ...(timeline.steps ?? []).flatMap(step => step.events ?? [])]

// The clock of a video: a function from the times of its timeline to those of its pictures. Each action with a label
// tells how far the two are apart at its start, and between two actions the distance changes evenly. Without a label the
// times are taken as they are.
export function clockOf(timeline, labelStarts) {
  const anchors = []
  let next = 0
  for (const { startMs } of eventsOf(timeline).filter(event => event.kind === 'action' && event.name !== 'goto')) {
    const near = labelStarts.map((ms, index) => ({ index, off: ms - startMs })).slice(next).filter(({ off }) => Math.abs(off) < LabelSlackMs)
    if (near.length > 0) {
      const { index, off } = near.reduce((best, item) => (Math.abs(item.off) < Math.abs(best.off) ? item : best))
      anchors.push({ at: startMs, off })
      next = index + 1
    }
  }

  return ms => {
    const after = anchors.findIndex(anchor => ms <= anchor.at)
    if (anchors.length === 0) {
      return ms
    }

    if (after <= 0) {
      return ms + anchors.at(after).off
    }

    const [from, to] = [anchors[after - 1], anchors[after]]
    return ms + from.off + ((ms - from.at) / (to.at - from.at || 1)) * (to.off - from.off)
  }
}

// One recording as its pictures: where each of its steps is on the video, and the still of its end.
function createSide({ frames, timeline, rows, toasts }) {
  const { grid, times, cells } = frames
  const [labelArea, corner] = [areaOf(grid, LabelArea), areaOf(grid, toastArea(grid))]
  const isLabelled = remember(picture => hasLabel(picture, grid))
  const isBlank = remember(picture => shareWhere(picture, (value, index) => value > Blank.brightness || labelArea[index]) > Blank.share)
  const toVideo = clockOf(timeline, times.filter((_, index) => isLabelled(cells[index]) && !(index > 0 && isLabelled(cells[index - 1]))))
  const isStill = (from, to) => shareOf(cells[from], cells[to], [labelArea, corner]) <= SettledShare
  const isSettled = index => times[index] >= SettledMs
    && isStill(frameAt(frames, times[index] - SettledMs), index)
    && isStill(index, Math.min(index + 1, cells.length - 1))
  const at = step => rows.findIndex(row => row.key === stepKeyOf(step))
  const side = {
    frames,
    isLabelled: index => isLabelled(cells[index]),
    has: step => at(step) >= 0,
    hasToast: step => toasts.has(step),

    // From when to when a step is on the video.
    rangeOf(step) {
      const row = at(step)
      return [Math.max(0, toVideo(rows[row].startMs)), row + 1 < rows.length ? toVideo(rows[row + 1].startMs) : frames.durationMs]
    },

    // The last settled picture of a step after its last action, as the index of its frame, or null; what was on the
    // screen before the page went white is not how the step ended, unless it went white for the page that the next step
    // opens, which is a moment before that step on the timeline. The picture may still have the label of the last
    // action, whose place is left out of the comparison.
    stillOf(step) {
      const [row, next] = [rows[at(step)], rows[at(step) + 1]]
      const lastAction = row.events.findLast(event => !event.isVerification)
      const first = next?.events[0]
      const until = !next ? Infinity : toVideo(first && !first.isVerification ? first.startMs : row.endMs)
      const from = toVideo(lastAction ? lastAction.endMs : row.startMs) - 2 * FrameMs
      let index = frameAt(frames, until)
      while (index > 0 && times[index] >= until) {
        index--
      }

      while (first?.name === 'goto' && times[index] >= from && isBlank(cells[index])) {
        index--
      }

      for (; index >= 0 && times[index] >= from && !isBlank(cells[index]); index--) {
        if (isSettled(index)) {
          return index
        }
      }

      return null
    },
  }
  return { ...side, areas: { label: labelArea, corner } }
}

// What of the picture is no part of the comparison: the place of a label that one of the two shows, and the corner of
// the notifications in a step that ends with one.
const leftOutOf = (sides, indexes, hasToast) => [
  Sides.some(side => sides[side].isLabelled(indexes[side])) ? sides.newer.areas.label : null,
  hasToast ? sides.newer.areas.corner : null,
].filter(Boolean)

// Why the pictures of two recordings, { video, timeline, log } each, are not compared, or null.
export function objectionToPictures({ older, newer }) {
  const both = [older, newer]
  const isTerminal = ({ log, timeline }) => Boolean(log) || (eventsOf(timeline).length > 0 && eventsOf(timeline).filter(event => event.kind === 'action').every(event => event.target === 'the terminal'))
  if (both.some(recording => !recording.video)) {
    return 'a video is missing.'
  }

  if (both.some(recording => !recording.timeline)) {
    return 'without a timeline it is not known where the steps are on a video.'
  }

  return both.some(isTerminal) ? 'a terminal scrolls, so its pictures always differ. Its logs are below.' : null
}

// The pictures of the rows of compareRecordings. A side is { frames (of readFrames), timeline, rows (the steps of the
// recording), toasts (the indexes of the steps that end with a notification) }.
export function comparePictures(rows, { older, newer }) {
  const { width, height } = older.frames.grid
  if (width !== newer.frames.grid.width || height !== newer.frames.grid.height) {
    throw new Error('the two videos have other proportions.')
  }

  const sides = { older: createSide(older), newer: createSide(newer) }
  const paired = rows.map((row, index) => ({ row, index })).filter(({ row }) => Sides.every(side => row[side] && row[side].index !== null && sides[side].has(row[side].index)))
  const cellsAt = (side, index) => sides[side].frames.cells[index]
  const differing = (indexes, hasToast, compare) => compare(cellsAt('older', indexes.older), cellsAt('newer', indexes.newer), leftOutOf(sides, indexes, hasToast))
  const hasToast = row => Sides.some(side => sides[side].hasToast(row[side].index))

  // By the index of a row: { older, newer (ms of the stills), share, cells }, with share null when a side has no still.
  const stills = new Map(paired.map(({ row, index }) => {
    const indexes = { older: sides.older.stillOf(row.older.index), newer: sides.newer.stillOf(row.newer.index) }
    const times = Object.fromEntries(Sides.map(side => [side, indexes[side] === null ? null : sides[side].frames.times[indexes[side]]]))
    return [index, Sides.some(side => indexes[side] === null)
      ? { ...times, share: null, cells: null }
      : { ...times, share: differing(indexes, hasToast(row), shareOf), cells: differing(indexes, hasToast(row), differingCells) }]
  }))

  // The pairs of pictures of a row while both play, at the same state of the page, with the share that differs.
  function playedPairs({ row, index }) {
    const ranges = Object.fromEntries(Sides.map(side => [side, sides[side].rangeOf(row[side].index)]))
    const longest = Math.max(...Sides.map(side => ranges[side][1] - ranges[side][0]))
    const stepMs = Math.max(SampleMs, Math.ceil(longest / MostSamples / SampleMs) * SampleMs)
    const samples = Object.fromEntries(Sides.map(side => {
      const [from, to] = ranges[side]
      const { durationMs } = sides[side].frames
      const times = []
      for (let ms = Math.max(0, from - SlackMs); ms < Math.min(durationMs, to + SlackMs); ms += stepMs) {
        times.push({ ms, frame: frameAt(sides[side].frames, ms) })
      }

      return [side, times]
    }))
    const isInside = (side, { ms }) => ms >= ranges[side][0] && ms < ranges[side][1]
    const pairs = alignPictures(samples.older.map(({ frame }) => cellsAt('older', frame)), samples.newer.map(({ frame }) => cellsAt('newer', frame)), older.frames.grid)
      .map(([o, n]) => ({ older: samples.older[o], newer: samples.newer[n] }))
      .filter(pair => Sides.some(side => isInside(side, pair[side])))
      .map(pair => ({ ...pair, share: differing({ older: pair.older.frame, newer: pair.newer.frame }, hasToast(row), shareOf) }))
    return { row, index, ranges, stepMs, pairs }
  }

  const played = paired.map(playedPairs)
  return {
    grid: older.frames.grid,
    stills,

    // The stretches in which more than the share of the picture differs while they play: { row, older, newer } with
    // [from, to] of each side in ms of its video.
    changesAbove(share) {
      return played.flatMap(({ row, index, ranges, stepMs, pairs }) => runsOf(pairs.map(pair => pair.share > share), { gap: Math.round(GapMs / stepMs), least: Math.ceil(ShortestMs / stepMs) })
        .map(([first, last]) => ({
          index,
          pairs: pairs.slice(first, last + 1),
          hasToast: hasToast(row),
          ...Object.fromEntries(Sides.map(side => [side, [pairs[first][side].ms, pairs[last][side].ms + stepMs].map(ms => Math.min(ranges[side][1], Math.max(ranges[side][0], ms)))])),
        })))
    },

    // The cells that differ in the picture of a side at a time of its video, null where none of the changes is.
    cellsAt(changes, side, ms) {
      const change = changes.find(({ [side]: [from, to] }) => ms >= from && ms < to)
      if (!change) {
        return null
      }

      const other = side === 'older' ? 'newer' : 'older'
      const pair = change.pairs.findLast(item => item[side].ms <= ms) ?? change.pairs[0]
      return differing({ [side]: frameAt(sides[side].frames, ms), [other]: pair[other].frame }, change.hasToast, differingCells)
    },
  }
}
