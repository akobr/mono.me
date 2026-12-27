// The stills and the changes of two recordings, on videos made of a few screens: node --test "test/*.test.mjs".
import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { stepsWithToasts } from '../public/tools/recording-player/output-compare.js'
import { clockOf, comparePictures, objectionToPictures } from '../public/tools/recording-player/picture-compare.js'
import { areaOf } from '../public/tools/recording-player/picture-diff.js'
import { compareRecordings } from '../public/tools/recording-player/recording-compare.js'
import { stepsOf } from '../public/tools/recording-player/recording-set.js'
import { click, outputOf, timelineOf, visible } from './browser/support/recordings.mjs'

const Grid = { width: 160, height: 100 }
const FrameMs = 40
const LabelMs = 800

function paint(base, ...boxes) {
  const cells = base.slice()
  for (const [x, y, width, height, value] of boxes) {
    areaOf(Grid, { x, y, width, height }).forEach((isInside, index) => {
      cells[index] = isInside ? value : cells[index]
    })
  }

  return cells
}

const White = new Uint8Array(Grid.width * Grid.height).fill(255)
const Page = paint(White, [0, 0, 0.15, 0.9, 200], [0.2, 0.1, 0.6, 0.05, 60])
const List = paint(Page, [0.2, 0.3, 0.6, 0.2, 120])
const Dialog = paint(Page, [0.3, 0.3, 0.4, 0.4, 90])

const Cursor = [0.5, 0.5, 0.03, 0.05, 0]

// A video of the timeline: its scenes, { fromMs, cells } each, and the labels of its actions offsetMs away from them, with
// the cursor that the recorder moves to their targets when it is asked for.
function videoOf(timeline, scenes, { offsetMs = 0, hasCursor = false } = {}) {
  const actions = [...timeline.events, ...timeline.steps.flatMap(step => step.events)].filter(event => event.kind === 'action' && event.name !== 'goto')
  const { durationMs } = timeline.video
  const drawn = new Map()
  const frames = { grid: Grid, times: [], cells: [], durationMs }
  for (let ms = 0; ms < durationMs; ms += FrameMs) {
    const { cells } = scenes.findLast(({ fromMs }) => fromMs <= ms)
    const isLabelled = actions.some(({ startMs }) => ms >= startMs + offsetMs && ms < startMs + offsetMs + LabelMs)
    const key = `${scenes.findIndex(scene => scene.cells === cells)} ${isLabelled}`
    drawn.set(key, drawn.get(key) ?? (isLabelled ? paint(cells, [0, 0.94, 1, 0.06, 127], ...(hasCursor ? [Cursor] : [])) : cells))
    frames.times.push(ms)
    frames.cells.push(drawn.get(key))
  }

  return frames
}

const Steps = [
  { title: 'Open the list', ms: 3000, events: [click('link "List"'), visible('table')] },
  { title: 'Open the dialog', ms: 3000, events: [click('button "New"'), visible('dialog')] },
]
const Older = timelineOf({ steps: Steps })
const Newer = timelineOf({ steps: Steps })
const scenes = (list = List, dialog = Dialog) => [{ fromMs: 0, cells: Page }, { fromMs: 1500, cells: list }, { fromMs: 4500, cells: dialog }]

function compared({ older = Older, newer = Newer, olderFrames = videoOf(older, scenes()), newerFrames = videoOf(newer, scenes()), toasts = new Set() } = {}) {
  const { rows } = compareRecordings({ timeline: older, input: null, output: null }, { timeline: newer, input: null, output: null })
  const side = (timeline, frames) => ({ frames, timeline, rows: stepsOf(timeline), toasts })
  return { rows, ...comparePictures(rows, { older: side(older, olderFrames), newer: side(newer, newerFrames) }) }
}

const shares = ({ rows, stills }) => rows.map((_, index) => stills.get(index)?.share ?? null)

describe('the clock of a video', () => {
  const timeline = timelineOf({ steps: [{ title: 'Two', ms: 4000, events: [click('a'), click('b')] }] })
  const [first, second] = timeline.steps[0].events.map(event => event.startMs)

  it('is moved by the labels, evenly between two of them', () => {
    const toVideo = clockOf(timeline, [first + 100, second - 300])
    assert.deepEqual([toVideo(0), toVideo(first), toVideo((first + second) / 2), toVideo(second), toVideo(second + 500)], [100, first + 100, (first + second) / 2 - 100, second - 300, second + 200])
  })

  it('takes the nearest label of each action, and none that is too far', () => {
    assert.equal(clockOf(timeline, [first - 200, first + 50, second])(first), first + 50)
    assert.equal(clockOf(timeline, [first + 950])(first), first)
  })

  it('is the clock of the timeline without a label', () => {
    assert.equal(clockOf(timeline, [])(1234), 1234)
    assert.equal(clockOf({}, [100])(1234), 1234)
  })
})

describe('the stills of the steps', () => {
  it('are the settled pictures at their ends, with the share that differs', () => {
    const changed = paint(List, [0.2, 0.6, 0.1, 0.1, 60])
    const result = compared({ newerFrames: videoOf(Newer, scenes(changed)) })
    assert.deepEqual(shares(result), [0, 0.01, 0])
    const still = result.stills.get(1)
    assert.equal(still.cells.reduce((sum, value) => sum + value), 160)
    assert.ok(still.older > 3500 && still.older < 4020, `${still.older}`)
  })

  it('do not come from the next step when the clocks are apart', () => {
    for (const offsetMs of [-700, 700]) {
      const moved = scenes().map((scene, index) => ({ ...scene, fromMs: index === 0 ? 0 : scene.fromMs + offsetMs }))
      assert.deepEqual(shares(compared({ newerFrames: videoOf(Newer, moved, { offsetMs }) })), [0, 0, 0], `${offsetMs}`)
    }
  })

  // The first step ends at 4000 ms, and the first frame with the cursor of the next action is the one of 4040.
  const Last = 4000

  it('are found when the page stood still for only a moment before the cursor of the next action', () => {
    const moving = videoOf(Newer, scenes(), { hasCursor: true })
    moving.cells = moving.cells.map((cells, index) => (moving.times[index] > 1000 && moving.times[index] < Last - 120 ? paint(cells, [0.2 + (index % 10) / 20, 0.6, 0.1, 0.1, 60]) : cells))
    const result = compared({ newerFrames: moving })
    assert.deepEqual(shares(result), [0, 0, 0])
    assert.equal(result.stills.get(1).newer, Last)
  })

  it('show the page after the last action took effect, also when that was just before the end', () => {
    const late = [{ fromMs: 0, cells: Page }, { fromMs: Last - 80, cells: List }, { fromMs: 4500, cells: Dialog }]
    const result = compared({ newerFrames: videoOf(Newer, late) })
    assert.deepEqual(shares(result), [0, 0, 0], 'no false difference')
    const other = [{ fromMs: 0, cells: Page }, { fromMs: Last - 80, cells: Dialog }]
    assert.ok(shares(compared({ olderFrames: videoOf(Older, [{ fromMs: 0, cells: Page }, { fromMs: 4500, cells: Dialog }]), newerFrames: videoOf(Newer, other) }))[1] > 0.1, 'no missed one')
  })

  it('are not the last frame, in which the recorder has scrolled to the next target', () => {
    const scrolled = { fromMs: Last, cells: paint(White, [0.2, 0.7, 0.6, 0.2, 120]) }
    const settled = compared({ newerFrames: videoOf(Newer, [...scenes().slice(0, 2), scrolled, scenes()[2]]) })
    assert.deepEqual(shares(settled), [0, 0, 0])
    assert.equal(settled.stills.get(1).newer, Last - 80, 'the frame before the scrolling is not settled either')
    const late = videoOf(Newer, [scenes()[0], { fromMs: Last - 80, cells: List }, scrolled, scenes()[2]])
    assert.deepEqual(shares(compared({ newerFrames: late })), [0, 0, 0])
  })

  it('end with the first action of the next step, not where that step begins', () => {
    const waiting = structuredClone(Newer)
    Object.assign(waiting.steps[1].events[0], { startMs: 5000, endMs: 5080 })
    const late = [{ fromMs: 0, cells: Page }, { fromMs: 4400, cells: List }, { fromMs: 5500, cells: Dialog }]
    assert.deepEqual(shares(compared({ newer: waiting, newerFrames: videoOf(waiting, late) })), [0, 0, 0])
  })

  it('leave out the label of an action that only one of them still shows', () => {
    const quick = timelineOf({ steps: [{ ...Steps[0], ms: 500 }, Steps[1]] })
    const at = [{ fromMs: 0, cells: Page }, { fromMs: 1100, cells: List }, { fromMs: 2000, cells: Dialog }]
    assert.deepEqual(shares(compared({ older: quick, olderFrames: videoOf(quick, at) })), [0, 0, 0])
  })

  it('leave out a label that fades out, too', () => {
    // Something small begins to turn while the label of the newer one fades, so the page stands still for the last time
    // in the first moment of that.
    const gone = Newer.steps[0].events[0].startMs + LabelMs
    const newerFrames = videoOf(Newer, scenes())
    newerFrames.cells = newerFrames.cells.map((cells, index) => {
      const ms = newerFrames.times[index] - gone
      const isTurning = ms >= 80 && newerFrames.times[index] < Last
      const boxes = [...(isTurning ? [[0.4 + 0.025 * (index % 4), 0.6, 0.025, 0.04, 0]] : []), ...(ms >= 0 && ms < 160 ? [[0, 0.94, 1, 0.06, 208 + ms / 4]] : [])]
      return boxes.length > 0 ? paint(cells, ...boxes) : cells
    })
    const result = compared({ newerFrames })
    assert.ok(result.stills.get(1).newer < gone + 80, `${result.stills.get(1).newer}`)
    assert.deepEqual(shares(result), [0, 0, 0])
  })

  it('leave out the corner of the notifications in a step that ends with one', () => {
    const withToast = paint(List, [0.75, 0.85, 0.25, 0.1, 60])
    const newerFrames = videoOf(Newer, scenes(withToast))
    assert.ok(shares(compared({ newerFrames }))[1] > 0.02)
    assert.equal(shares(compared({ newerFrames, toasts: new Set([1]) }))[1], 0)
  })

  it('are missing where a page never settles, or ends white, and say why', () => {
    const moving = videoOf(Newer, scenes())
    moving.cells = moving.cells.map((cells, index) => (moving.times[index] > 1000 && moving.times[index] < 4000 ? paint(cells, [0.2 + (index % 10) / 20, 0.6, 0.1, 0.1, 60]) : cells))
    const result = compared({ newerFrames: moving })
    assert.equal(result.stills.get(1).newer, null)
    assert.equal(result.stills.get(1).share, null)
    assert.ok(result.stills.get(1).older > 0)
    assert.deepEqual(result.stills.get(1).why, { older: null, newer: 'moving' })
    const white = compared({ newerFrames: videoOf(Newer, scenes(White)) }).stills.get(1)
    assert.equal(white.newer, null)
    assert.deepEqual(white.why, { older: null, newer: 'white' })
  })

  it('are those of a page with only a few words too', () => {
    const [thanks, wrong] = [[0.05, 0.05, 0.1, 0.05, 40], [0.05, 0.05, 0.3, 0.05, 40]].map(words => scenes(paint(White, words)))
    assert.deepEqual(shares(compared({ olderFrames: videoOf(Older, thanks), newerFrames: videoOf(Newer, wrong) })), [0, 0.01, 0])
  })

  it('are missing from the step in which a video that was cut ends', () => {
    const whole = videoOf(Newer, scenes())
    const kept = whole.times.filter(ms => ms <= 4400)
    const cut = { ...whole, times: kept, cells: whole.cells.slice(0, kept.length), durationMs: 4400, isCut: true }
    const result = compared({ newerFrames: cut })
    assert.deepEqual(shares(result), [0, 0, null])
    assert.deepEqual(result.stills.get(2).why, { older: null, newer: 'over' })
    assert.deepEqual(result.changesAbove(0.01), [], 'its last picture is not that of the rest')
  })

  it('are not the white of the page that the next step opens', () => {
    const reload = { title: 'Reload', ms: 3000, events: [{ ...click('the page'), name: 'goto' }, visible('table')] }
    const [older, newer] = [timelineOf({ steps: [Steps[0], reload] }), timelineOf({ steps: [Steps[0], reload] })]
    const reloaded = whiteFrom => [{ fromMs: 0, cells: Page }, { fromMs: 1500, cells: List }, { fromMs: whiteFrom, cells: White }, { fromMs: 4500, cells: List }]
    const result = compared({ older, newer, olderFrames: videoOf(older, reloaded(4000)), newerFrames: videoOf(newer, reloaded(3600)) })
    assert.deepEqual(shares(result), [0, 0, 0])
    assert.ok(result.stills.get(1).newer < 3600, `${result.stills.get(1).newer}`)
  })

  it('are of the same step also when it has another number', () => {
    const newer = timelineOf({ steps: [{ title: 'Choose the kind of machine', ms: 2000, events: [click('radio "Press"'), visible('group "Press"')] }, ...Steps] })
    const newerFrames = videoOf(newer, [{ fromMs: 0, cells: Page }, { fromMs: 1500, cells: paint(Page, [0.4, 0.5, 0.1, 0.4, 0]) }, { fromMs: 3500, cells: List }, { fromMs: 6500, cells: Dialog }])
    const result = compared({ newer, newerFrames })
    assert.deepEqual(result.rows.map(row => row.status), ['same', 'added', 'same', 'same'])
    assert.deepEqual(shares(result), [0, null, 0, 0])
    assert.equal(result.stills.has(1), false)
  })
})

describe('what differs while they play', () => {
  const changed = paint(List, [0.2, 0.6, 0.2, 0.1, 60])

  it('is a stretch of the step in which it is, on each video', () => {
    const slow = timelineOf({ steps: [{ ...Steps[0], ms: 5000 }, Steps[1]] })
    const olderFrames = videoOf(Older, [{ fromMs: 0, cells: Page }, { fromMs: 1500, cells: List }, { fromMs: 4200, cells: Dialog }])
    const newerFrames = videoOf(slow, [{ fromMs: 0, cells: Page }, { fromMs: 1500, cells: changed }, { fromMs: 6200, cells: Dialog }])
    const result = compared({ newer: slow, olderFrames, newerFrames })
    const changes = result.changesAbove(0.01)
    assert.equal(changes.length, 1)
    assert.equal(changes[0].index, 1)
    for (const [side, from, to] of [['older', 1500, 4000], ['newer', 1500, 6000]]) {
      assert.ok(Math.abs(changes[0][side][0] - from) <= 150 && Math.abs(changes[0][side][1] - to) <= 150, `${side} ${changes[0][side]}`)
    }

    assert.equal(result.cellsAt(changes, 'newer', 1200), null)
    assert.notEqual(result.cellsAt(changes, 'newer', changes[0].newer[0] - 24), null, 'one picture before it')
    assert.equal(result.cellsAt(changes, 'newer', 5000).reduce((sum, value) => sum + value), 320)
    assert.deepEqual(result.changesAbove(0.03), [], 'nothing differs by more than 3 %')
  })

  it('ends with its step, and goes on as one of the next step', () => {
    const [older, newer] = [1, 2].map(() => timelineOf({ steps: [{ ...Steps[0], ms: 2950 }, Steps[1]] }))
    const always = [{ fromMs: 0, cells: Page }, { fromMs: 1500, cells: changed }, { fromMs: 4500, cells: paint(Dialog, [0.2, 0.75, 0.2, 0.1, 60]) }]
    const [first, second, ...rest] = compared({ older, newer, newerFrames: videoOf(newer, always) }).changesAbove(0.01)
    assert.deepEqual([first.index, second.index, rest.length], [1, 2, 0])
    assert.deepEqual([first.older[1], first.newer[1]], [second.older[0], second.newer[0]])
  })

  it('is no page that one of them opened a moment before its step and the other one after', () => {
    const at = fromMs => [{ fromMs: 0, cells: Page }, { fromMs: 1500, cells: List }, { fromMs, cells: Dialog }]
    assert.deepEqual(compared({ olderFrames: videoOf(Older, at(3800)), newerFrames: videoOf(Newer, at(4600)) }).changesAbove(0.01), [])
  })

  it('is no transition that was caught at another moment', () => {
    const late = [{ fromMs: 0, cells: Page }, { fromMs: 1500, cells: changed }, { fromMs: 1800, cells: List }, { fromMs: 4500, cells: Dialog }]
    assert.deepEqual(compared({ newerFrames: videoOf(Newer, late) }).changesAbove(0.01), [])
  })
})

describe('recordings whose pictures are not compared', () => {
  const recording = { video: {}, timeline: Older, log: null }

  it('are those without a video or the steps of a timeline, and those of a terminal', () => {
    assert.equal(objectionToPictures({ older: recording, newer: recording }), null)
    assert.match(objectionToPictures({ older: recording, newer: { ...recording, video: null } }), /video is missing/)
    assert.match(objectionToPictures({ older: { ...recording, timeline: null }, newer: recording }), /without the steps of a timeline/)
    assert.match(objectionToPictures({ older: { ...recording, log: '$ sform' }, newer: recording }), /terminal.*Its logs are below\.$/)
    const terminal = timelineOf({ preparation: { ms: 0, events: [] }, steps: [{ title: 'Run', events: [{ ...click('the terminal'), name: 'run' }] }] })
    assert.match(objectionToPictures({ older: { ...recording, timeline: terminal }, newer: recording }), /terminal.*always differ\.$/, 'without a log there is none below')
  })

  it('are those whose steps only the output model has, not those that have none', () => {
    const bare = { ...recording, timeline: timelineOf({ steps: [] }) }
    const modelled = { ...bare, output: outputOf(Newer, {}) }
    assert.match(objectionToPictures({ older: recording, newer: modelled }), /without the steps of a timeline/)
    assert.match(objectionToPictures({ older: modelled, newer: recording }), /without the steps of a timeline/)
    assert.equal(objectionToPictures({ older: bare, newer: bare }), null)
  })

  it('are not those of a page that is only looked at', () => {
    const checks = timelineOf({ preparation: { ms: 0, events: [] }, steps: [{ title: 'Look', events: [visible('table')] }] })
    assert.equal(objectionToPictures({ older: { ...recording, timeline: checks }, newer: { ...recording, timeline: checks } }), null)
  })

  it('are those of two proportions', () => {
    const phone = { ...videoOf(Newer, scenes()), grid: { width: 160, height: 346 } }
    assert.throws(() => compared({ newerFrames: phone }), /other proportions/)
  })
})

describe('steps that end with a notification', () => {
  it('are known from the output model, not from an empty region', () => {
    const output = outputOf(Older, {
      0: ['- region "Notifications (F8)":', '  - list'],
      1: ['- region "Notifications (F8)":', '  - list:', '    - listitem:', '      - text: Saved', '- main'],
      2: ['- main', '- region "Machines":', '  - list:', '    - listitem: One'],
    })
    assert.deepEqual(stepsWithToasts(output), new Set([1]))
    assert.deepEqual(stepsWithToasts(null), new Set())
  })
})
