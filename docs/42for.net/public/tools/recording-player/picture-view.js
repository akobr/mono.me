// The pictures of a comparison on the page: how far they are read, the two stills of the chosen step with what differs
// in them, the marks on the time line, and the same cells marked over the videos. picture-compare.js finds what differs;
// from which share on that counts is the viewer's choice.
import { Sides } from './compare-clock.js'
import { byId, element } from './dom.js'
import { openPictures, readFrames } from './frames.js'
import { stepsWithToasts } from './output-compare.js'
import { comparePictures, endsOf, objectionToPictures } from './picture-compare.js'
import { formatTime } from './recording-set.js'
import { createShared } from './shared.js'

// Why the picture of a step is not compared, by the reason of picture-compare.js and the sides that have it.
const inRecordings = (sides, both) => `in ${sides.length === 2 ? both : `the ${sides[0]} recording`}`
const Missing = {
  moving: sides => `No settled picture was found at the end of the step ${inRecordings(sides, 'either recording')}: the page was moving until the next step began.`,
  white: sides => `The page is white at the end of the step ${inRecordings(sides, 'both recordings')}.`,
  over: sides => `The video ends before the step does ${inRecordings(sides, 'both recordings')}.`,
}

// The colour of the cells that differ: red, green, blue and alpha.
const Tint = [234, 88, 12, 130]

// The videos that were read, for every comparison that needs them, each by its file object: another file of the viewer may
// have its name and its size.
const readings = createShared({ load: ({ file, ends }, options) => readFrames(file, { ...options, ends }), limit: 200 * 1024 * 1024, parallel: 2 })

// A share in percent as a reader wants it: "12 %", "3.4 %".
export function percent(share) {
  const value = share * 100
  return value > 0 && value < 0.05 ? 'less than 0.1 %' : `${value >= 9.95 ? Math.round(value) : Number(value.toFixed(1))} %`
}

// Marks the cells on a canvas over a picture, which the browser stretches to it; null marks nothing.
function paint(canvas, grid, cells) {
  if (!cells) {
    canvas.hidden = true
    return
  }

  Object.assign(canvas, { width: grid.width, height: grid.height })
  const context = canvas.getContext('2d')
  const image = context.createImageData(grid.width, grid.height)
  for (const [index, differs] of cells.entries()) {
    if (differs) {
      image.data.set(Tint, index * 4)
    }
  }

  context.putImageData(image, 0, 0)
  canvas.hidden = false
}

// The view. settings has threshold (percent) and highlight; onChange() says that the pictures of the rows are others.
export function createPictureView({ settings, onChange }) {
  const dialog = byId('picture-large')
  // The rows, the clock, the pictures of both files, what comparePictures found, the changes above the threshold and the
  // row on the screen.
  let shown = null
  let drawn = 0

  // The text is a status, which is read out each time it is written: only another one is, never the same per frame.
  const tell = (text, share = null) => {
    if (byId('compare-pictures').textContent !== text) {
      byId('compare-pictures').textContent = text
    }

    byId('compare-reading').hidden = share === null
    byId('compare-reading').value = share ?? 0
  }

  const threshold = () => settings.threshold / 100
  const stillOf = index => shown?.found?.stills.get(index) ?? null
  const cellsShown = still => (settings.highlight ? still?.cells ?? null : null)

  // What the threshold makes of the pictures: the mark of each row, the count and the marks of the time line.
  function judge() {
    const { rows, clock, found } = shown
    for (const [index, { share }] of found.stills) {
      const counts = share !== null && share > threshold()
      const mark = share === null ? { text: 'no settled picture', muted: true } : counts ? { text: `picture ${percent(share)}` } : null
      rows[index].picture = { counts, marks: mark ? [mark] : [] }
    }

    const compared = [...found.stills.values()].filter(({ share }) => share !== null)
    const count = compared.filter(({ share }) => share > threshold()).length
    const missing = found.stills.size - compared.length
    const rest = missing === 0 ? '' : `; ${missing} more ${missing === 1 ? 'step has' : 'steps have'} no settled picture`
    tell(`The picture differs at the end of ${count} of ${compared.length} ${compared.length === 1 ? 'step' : 'steps'}${rest}.`)
    shown.changes = found.changesAbove(threshold())
    byId('compare-marks').replaceChildren(...shown.changes.map(change => {
      const start = clock.startOf(change.index)
      const [least, most] = [start, start + clock.lengthOf(change.index)]
      const at = (end, pick) => Math.min(most, Math.max(least, pick(...Sides.map(side => clock.positionOf(side, change[side][end])))))
      const [from, to] = [at(0, Math.min), at(1, Math.max)]
      const mark = element('span', { class: 'mark' })
      mark.style.left = `${(from / clock.length) * 100}%`
      mark.style.width = `${(Math.max(0, to - from) / clock.length) * 100}%`
      return mark
    }))
    onChange()
  }

  function describe(still) {
    if (still.share === null) {
      return Object.entries(Missing)
        .map(([why, sentence]) => [sentence, Sides.filter(side => still.why[side] === why)])
        .filter(([, sides]) => sides.length > 0)
        .map(([sentence, sides]) => sentence(sides))
        .join(' ')
    }

    if (still.share === 0) {
      return still.hasToast ? 'Nothing differs outside the notification, which is not compared.' : 'Nothing in the picture differs.'
    }

    return `${percent(still.share)} of the picture differs${still.share > threshold() ? '.' : `, which does not count: it is not more than ${settings.threshold} %.`}`
  }

  async function drawStills(still) {
    const turn = ++drawn
    const { pictures, found } = shown
    for (const side of Sides) {
      byId(`still-${side}`).classList.add('drawing')
      paint(byId(`still-tint-${side}`), found.grid, null)
    }

    await Promise.all(Sides.map(async side => {
      if (still[side] === null) {
        return
      }

      try {
        await pictures[side].draw(byId(`still-picture-${side}`), still[side])
        if (turn === drawn) {
          byId(`still-${side}`).classList.remove('drawing')
          paint(byId(`still-tint-${side}`), found.grid, cellsShown(still))
        }
      } catch {
        // The picture stays empty; what differs is said above it.
      }
    }))
  }

  const timeOf = side => byId(`video-${side}`).currentTime * 1000

  // The changes that are marked over the videos. Together only those of the row on the screen are: one video can already be
  // in the next row, at a picture that the other one does not show yet. Where the row starts, a video can still be in a
  // change of a row before, which is marked too while the other one shows a change of that row or of this one. On their
  // own each video can be in another row.
  function changesOnScreen() {
    if (!settings.together) {
      return shown.changes
    }

    const reached = shown.changes.filter(change => change.index <= shown.row)
    const isInOne = side => reached.some(({ [side]: [from, to] }) => timeOf(side) >= from && timeOf(side) < to)
    return Sides.every(isInOne) ? reached : reached.filter(change => change.index === shown.row)
  }

  // Marks what differs over the video of a side at its time.
  function follow(side, ms) {
    const cells = shown && settings.highlight ? shown.found.cellsAt(changesOnScreen(), side, ms) : null
    paint(byId(`tint-${side}`), shown?.found.grid, cells)
  }

  // The stills of a row, or none for one that only one recording has.
  function showRow(index) {
    if (!shown) {
      return
    }

    shown.row = index
    // Videos that stand still do not ask for their marks.
    for (const side of Sides) {
      follow(side, timeOf(side))
    }

    const still = stillOf(index)
    byId('compare-picture').hidden = !still
    if (!still) {
      drawn++
      return
    }

    byId('picture-text').textContent = describe(still)
    for (const side of Sides) {
      byId(`still-of-${side}`).hidden = still[side] === null
      byId(`still-text-${side}`).textContent = still[side] === null ? '' : `${side === 'older' ? 'Older' : 'Newer'} at ${formatTime(still[side])}`
    }

    drawStills(still)
  }

  // ---- One picture, large ----

  function flip(side) {
    for (const each of Sides) {
      byId(`large-${each}`).hidden = each !== side
      byId(`large-show-${each}`).setAttribute('aria-pressed', String(each === side))
    }
  }

  function enlarge(side) {
    const { found, row } = shown
    const still = stillOf(row)
    // Until a side is drawn, its canvas has the picture of the step before.
    if (Sides.some(each => still[each] !== null && byId(`still-${each}`).classList.contains('drawing'))) {
      return
    }

    byId('large-title').textContent = shown.nameOf(row)
    for (const each of Sides) {
      const from = byId(`still-picture-${each}`)
      const to = byId(`large-${each}`)
      byId(`large-show-${each}`).disabled = still[each] === null
      Object.assign(to, { width: from.width, height: from.height })
      to.getContext('2d').drawImage(from, 0, 0)
    }

    paint(byId('large-tint'), found.grid, cellsShown(still))
    flip(side)
    dialog.showModal()
  }

  for (const side of Sides) {
    byId(`still-${side}`).addEventListener('click', () => enlarge(side))
    byId(`large-show-${side}`).addEventListener('click', () => flip(side))
  }

  byId('large-close').addEventListener('click', () => dialog.close())

  const view = {
    // Whether a picture is shown large, which takes the keys then.
    get isLarge() {
      return dialog.open
    },

    // The arrows change between the two sides at the same place.
    press(key) {
      const side = { ArrowLeft: 'older', ArrowRight: 'newer' }[key]
      if (side && !byId(`large-show-${side}`).disabled) {
        flip(side)
      }

      return Boolean(side)
    },

    // Reads the videos (files by side) of a comparison and compares their pictures; sides has the two recordings and
    // their entries. nameOf(index) names a row.
    async read({ rows, clock, sides, files, row, nameOf }, { signal }) {
      view.clear()
      const recordings = Object.fromEntries(Sides.map(side => [side, { ...sides[side].recording, video: files[side] }]))
      const objection = objectionToPictures(recordings)
      for (const id of ['compare-threshold-label', 'compare-highlight-label', 'compare-marks', 'compare-lane']) {
        byId(id).hidden = Boolean(objection)
      }

      if (objection) {
        tell(`The pictures are not compared: ${objection}`)
        return
      }

      // Ends both readings: when the viewer leaves, and when one of them fails.
      const reading = new AbortController()
      const stop = () => reading.abort(signal.reason)
      signal.addEventListener('abort', stop)
      try {
        signal.throwIfAborted()
        const done = { older: 0, newer: 0 }
        tell('Reading the pictures…', 0)
        const frames = await Promise.all(Sides.map(side => readings.get(files[side], { file: files[side], ends: endsOf(recordings[side].rows) }, {
          signal: reading.signal,
          onProgress(share) {
            if (!reading.signal.aborted) {
              done[side] = share
              tell('Reading the pictures…', (done.older + done.newer) / 2)
            }
          },
        }).catch(error => {
          throw new Error(`the ${side} video cannot be read.`, { cause: error })
        })))
        signal.throwIfAborted()
        const found = comparePictures(rows, Object.fromEntries(Sides.map((side, index) => {
          const { timeline, rows: steps, output } = recordings[side]
          return [side, { frames: frames[index], timeline, rows: steps, toasts: stepsWithToasts(output) }]
        })))
        shown = { rows, clock, found, nameOf, changes: [], row: null, pictures: Object.fromEntries(Sides.map(side => [side, openPictures(files[side])])) }
        judge()
        showRow(row())
      } catch (error) {
        reading.abort()
        if (!signal.aborted) {
          tell(`The pictures are not compared: ${error.message}`)
        }
      } finally {
        signal.removeEventListener('abort', stop)
      }
    },

    showRow,
    follow,

    // The viewer chose another threshold, or whether to mark what differs.
    apply() {
      if (shown) {
        judge()
        const still = stillOf(shown.row)
        if (still) {
          byId('picture-text').textContent = describe(still)
          for (const side of Sides) {
            if (!byId(`still-${side}`).classList.contains('drawing')) {
              paint(byId(`still-tint-${side}`), shown.found.grid, cellsShown(still))
            }
          }
        }
      }
    },

    clear() {
      for (const side of Sides) {
        shown?.pictures[side].close()
        byId(`tint-${side}`).hidden = true
      }

      shown = null
      drawn++
      if (dialog.open) {
        dialog.close()
      }

      tell('')
      byId('compare-picture').hidden = true
      byId('compare-marks').replaceChildren()
    },
  }
  return view
}
