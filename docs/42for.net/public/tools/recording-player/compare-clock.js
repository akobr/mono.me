// The one clock of two compared recordings: the rows of their comparison one after the other, each as long as the slower
// side needs for it. Inside a row that both have, the events of both hold the sides together: between two of them the
// faster side is slowed down. In a row of one side the other one waits. Positions are milliseconds of this clock. It
// needs the timelines only, no video, and no DOM, so Node's test runner checks it.
export const Sides = ['older', 'newer']

// Two events nearer than this do not hold the sides apart: the pace would jump for nothing.
const AnchorGapMs = 250

// A row in which no time passes on either side, still to be reached.
const EmptyRowMs = 100

// The events that both sides have in the same order, by their times: [older ms, newer ms] each.
const anchorsOf = row => row.events
  .filter(({ change, older, newer }) => (change === 'kept' || change === 'changed') && older && newer)
  .map(({ older, newer }) => [older.startMs, newer.startMs])

// The order in which a recording had two of its steps: one that took no time starts together with the next one.
const byTime = (left, right) => left.startMs - right.startMs || (left.index ?? 0) - (right.index ?? 0)

// The clock of the rows of compareRecordings; lengths are those of the two recordings in ms, 0 for an unknown one.
export function createClock(rows, lengths) {
  const isTimed = Sides.every(side => rows.some(row => Number.isFinite(row[side]?.startMs)))
  // { from, to } on the clock, and [from, to] of each side; one that waits has the same time twice.
  const segments = []
  const starts = []
  // The rows whose time is known, one after the other. They are so on the clock of both; where only one side has times, a
  // step that moved stands elsewhere among them.
  let inTime = []
  let length = 0
  const add = (older, newer, atLeast = 0) => {
    const ms = Math.max(older[1] - older[0], newer[1] - newer[0], atLeast)
    if (ms > 0) {
      segments.push({ from: length, to: length + ms, older, newer })
      length += ms
    }
  }

  if (isTimed) {
    const lastOf = side => rows.map(row => row[side]).filter(Boolean).sort(byTime).at(-1)
    const last = { older: lastOf('older'), newer: lastOf('newer') }
    const rangeOf = (side, step) => [step.startMs, Math.max(step.startMs, step.endMs, step === last[side] ? lengths[side] : 0)]
    const waiting = { older: 0, newer: 0 }
    for (const row of rows) {
      starts.push(length)
      const range = Object.fromEntries(Sides.map(side => [side, row[side] ? rangeOf(side, row[side]) : [waiting[side], waiting[side]]]))
      let at = [range.older[0], range.newer[0]]
      for (const next of row.older && row.newer ? anchorsOf(row) : []) {
        const isInside = Sides.every((side, index) => next[index] >= at[index] && next[index] <= range[side][1])
        if (isInside && next.some((ms, index) => ms - at[index] >= AnchorGapMs)) {
          add([at[0], next[0]], [at[1], next[1]])
          at = next
        }
      }

      add([at[0], range.older[1]], [at[1], range.newer[1]], length === starts.at(-1) ? EmptyRowMs : 0)
      waiting.older = range.older[1]
      waiting.newer = range.newer[1]
    }

    inTime = starts.map((_, index) => index)
  } else {
    // The steps of a side are not known on its video: both just play from their starts, and the shorter one waits at its
    // end. The rows are where the side that knows its times has them.
    const known = Sides.find(side => rows.some(row => Number.isFinite(row[side]?.startMs)))
    starts.push(...rows.map(row => row[known]?.startMs ?? null))
    inTime = rows.map((_, index) => index).filter(index => starts[index] !== null).sort((left, right) => byTime(rows[left][known], rows[right][known]))
    const total = { older: lengths.older || 0, newer: lengths.newer || 0 }
    if (known) {
      total[known] = Math.max(total[known], ...rows.map(row => row[known]?.endMs ?? 0))
    }

    const both = Math.min(total.older, total.newer)
    add([0, both], [0, both])
    add([both, total.older], [both, total.newer])
  }

  const segmentAt = position => segments.find(segment => position < segment.to) ?? segments.at(-1) ?? { from: 0, to: 1, older: [0, 0], newer: [0, 0] }
  const clock = {
    // Whether the steps of both recordings are known on the clock.
    isTimed,
    length,

    // Where a row starts, null for one whose time is not known, and how long it takes.
    startOf: index => starts[index] ?? null,
    lengthOf(index) {
      const at = inTime.indexOf(index)
      return at < 0 ? 0 : (starts[inTime[at + 1]] ?? length) - starts[index]
    },

    // The row at a position, -1 for none.
    rowAt: position => inTime.findLast(index => starts[index] <= position) ?? -1,

    // The times of both recordings, { older, newer } in ms.
    timesAt(position) {
      const { from, to, ...sides } = segmentAt(position)
      const share = Math.min(1, Math.max(0, (position - from) / (to - from)))
      return Object.fromEntries(Sides.map(side => [side, sides[side][0] + (sides[side][1] - sides[side][0]) * share]))
    },

    // The pace of each recording, 1 for its own and 0 while it waits.
    ratesAt(position) {
      const { from, to, ...sides } = segmentAt(position)
      return Object.fromEntries(Sides.map(side => [side, (sides[side][1] - sides[side][0]) / (to - from)]))
    },

    // The position at which a recording is at the time, never one where it waits.
    positionOf(side, ms) {
      const moving = segments.filter(segment => segment[side][1] > segment[side][0])
      const segment = moving.find(({ [side]: [from, to] }) => ms >= from && ms < to) ?? moving.filter(({ [side]: [from] }) => ms >= from).at(-1) ?? moving[0]
      if (!segment) {
        return 0
      }

      const [from, to] = segment[side]
      return segment.from + (segment.to - segment.from) * Math.min(1, Math.max(0, (ms - from) / (to - from)))
    },
  }
  return clock
}
