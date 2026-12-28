// How much two pictures of a recording differ: each is reduced to the brightness of a grid of cells, 160 of them across,
// which leaves the noise of the video's compression below the threshold. And how two stretches of video that ran at
// different speeds go together. No DOM and no network, so Node's test runner checks it.

// The difference in brightness (0 to 255) from which a cell counts as another one.
export const CellThreshold = 24

const Columns = 160

// The place in the label of an action that has no text, below it in the middle, and the greys it can have there.
const LabelProbe = { y: 0.985, from: 0.44, to: 0.56, darkest: 90, brightest: 200, share: 0.85 }

// Stretches are aligned by a coarser grid, 4 × 4 cells in one, with a threshold of its own.
const Coarse = 4
const CoarseThreshold = 16

// What it costs that one video holds its picture while the other one moves on, in shares of the grid: little, so a pace
// that is alike is preferred.
const HoldCost = 0.004

// The grid of a picture of this size, as high as its proportions make it.
export const gridOf = (width, height) => ({ width: Columns, height: Math.max(1, Math.round((Columns * height) / width)) })

// The cells of a picture whose brightness is in one plane, as a decoder gives it: stride bytes per row, from 16 to 235
// unless isFullRange.
export function cellsOfPlane(plane, { width, height, offset = 0, stride = width, isFullRange = false }, grid) {
  const cells = new Uint8Array(grid.width * grid.height)
  const columns = Array.from({ length: grid.width + 1 }, (_, x) => Math.floor((x * width) / grid.width))
  const [black, range] = isFullRange ? [0, 255] : [16, 219]
  for (let y = 0; y < grid.height; y++) {
    const top = Math.floor((y * height) / grid.height)
    const bottom = Math.max(top + 1, Math.floor(((y + 1) * height) / grid.height))
    for (let x = 0; x < grid.width; x++) {
      const left = columns[x]
      const right = Math.max(left + 1, columns[x + 1])
      let sum = 0
      for (let row = top; row < bottom; row++) {
        const start = offset + row * stride
        for (let at = start + left; at < start + right; at++) {
          sum += plane[at]
        }
      }

      const mean = sum / ((bottom - top) * (right - left))
      cells[y * grid.width + x] = Math.min(255, Math.max(0, Math.round(((mean - black) * 255) / range)))
    }
  }

  return cells
}

// The cells of a picture as a canvas gives it: red, green, blue and alpha of each pixel. Their brightness is that of BT.709,
// by which a browser reads the plane of a recording, so a picture that was decoded and one that was drawn are alike.
export function cellsOfPixels(pixels, { width, height }, grid) {
  const plane = new Uint8Array(width * height)
  for (let index = 0, at = 0; index < plane.length; index++, at += 4) {
    plane[index] = (54 * pixels[at] + 183 * pixels[at + 1] + 19 * pixels[at + 2]) >> 8
  }

  return cellsOfPlane(plane, { width, height, isFullRange: true }, grid)
}

// The cells of a part of the picture, { x, y, width, height } in shares of it: 1 inside, 0 outside.
export function areaOf(grid, { x, y, width, height }) {
  const area = new Uint8Array(grid.width * grid.height)
  const [left, right] = [x, x + width].map(share => Math.round(share * grid.width))
  for (let row = Math.round(y * grid.height); row < Math.round((y + height) * grid.height); row++) {
    area.fill(1, row * grid.width + left, row * grid.width + right)
  }

  return area
}

// Whether a picture shows the label that the recorder draws over it for an action.
export function hasLabel(cells, { width, height }) {
  const row = Math.floor(LabelProbe.y * height) * width
  const probe = cells.subarray(row + Math.floor(LabelProbe.from * width), row + Math.ceil(LabelProbe.to * width))
  return probe.filter(value => value > LabelProbe.darkest && value < LabelProbe.brightest).length >= LabelProbe.share * probe.length
}

// The cells that differ, 1 each, without those of the areas that are left out.
export function differingCells(older, newer, leftOut = [], threshold = CellThreshold) {
  const differing = new Uint8Array(older.length)
  for (let index = 0; index < older.length; index++) {
    differing[index] = Math.abs(older[index] - newer[index]) > threshold && !leftOut.some(area => area[index]) ? 1 : 0
  }

  return differing
}

// The share of the picture that differs, 0 to 1.
export function shareOf(older, newer, leftOut = [], threshold = CellThreshold) {
  if (older === newer) {
    return 0
  }

  const isWhole = leftOut.length === 0
  let count = 0
  for (let index = 0; index < older.length; index++) {
    if (Math.abs(older[index] - newer[index]) > threshold && (isWhole || !leftOut.some(area => area[index]))) {
      count++
    }
  }

  return count / older.length
}

// Whether two pictures are the same but for the noise of the compression.
export const isSamePicture = (left, right, noise) => left === right || left.every((value, index) => Math.abs(value - right[index]) <= noise)

function coarseOf(cells, grid) {
  const [width, height] = [Math.ceil(grid.width / Coarse), Math.ceil(grid.height / Coarse)]
  const coarse = new Uint8Array(width * height)
  for (let y = 0; y < height; y++) {
    const rows = Math.min(Coarse, grid.height - Coarse * y)
    for (let x = 0; x < width; x++) {
      const columns = Math.min(Coarse, grid.width - Coarse * x)
      let sum = 0
      for (let row = 0; row < rows; row++) {
        for (let column = 0; column < columns; column++) {
          sum += cells[(Coarse * y + row) * grid.width + Coarse * x + column]
        }
      }

      coarse[y * width + x] = sum / (rows * columns)
    }
  }

  return coarse
}

// The pictures of a stretch by what they show: the group of each, another one where a picture is not that of the group
// before. A screen stands still most of the time, and what moves on it often goes round, so each pair of groups is
// compared once.
function groupsOf(pictures, grid) {
  const groups = []
  const known = new Map()
  let [last, group] = [null, -1]
  const of = pictures.map(cells => {
    if (cells !== last) {
      const coarse = coarseOf(cells, grid)
      if (group < 0 || !isSamePicture(coarse, groups[group], CoarseThreshold)) {
        const key = coarse.join()
        if (!known.has(key)) {
          known.set(key, groups.push(coarse) - 1)
        }

        group = known.get(key)
      }

      last = cells
    }

    return group
  })
  return { groups, of }
}

const [Both, OlderOnly, NewerOnly] = [0, 1, 2]

// Which pictures of two stretches go together, in order: [older, newer] indexes, where a side that stands still keeps
// its index. Every picture of both is in at least one pair.
export function alignPictures(older, newer, grid) {
  if (older.length === 0 || newer.length === 0) {
    return []
  }

  const [left, right] = [groupsOf(older, grid), groupsOf(newer, grid)]
  const costs = left.groups.map(a => right.groups.map(b => shareOf(a, b, [], CoarseThreshold)))
  const width = newer.length
  const ways = new Uint8Array(older.length * width)
  let before = null
  for (let row = 0; row < older.length; row++) {
    const totals = new Float64Array(width)
    const costsOfRow = costs[left.of[row]]
    for (let column = 0; column < width; column++) {
      let [way, total] = [Both, row === 0 && column === 0 ? 0 : row > 0 && column > 0 ? before[column - 1] : Infinity]
      if (row > 0 && before[column] + HoldCost < total) {
        [way, total] = [OlderOnly, before[column] + HoldCost]
      }

      if (column > 0 && totals[column - 1] + HoldCost < total) {
        [way, total] = [NewerOnly, totals[column - 1] + HoldCost]
      }

      totals[column] = total + costsOfRow[right.of[column]]
      ways[row * width + column] = way
    }

    before = totals
  }

  const pairs = []
  for (let row = older.length - 1, column = width - 1; row >= 0 && column >= 0;) {
    pairs.push([row, column])
    const way = ways[row * width + column]
    row -= way === NewerOnly ? 0 : 1
    column -= way === OlderOnly ? 0 : 1
  }

  return pairs.reverse()
}

// The runs of items that differ, [first, last] indexes each: those at most `gap` items apart are one, and one with fewer
// than `least` items that differ is none.
export function runsOf(differs, { gap, least }) {
  const runs = []
  for (const [index, isOther] of differs.entries()) {
    if (isOther) {
      const run = runs.at(-1)
      if (run && index - run.last - 1 <= gap) {
        run.last = index
        run.count++
      } else {
        runs.push({ first: index, last: index, count: 1 })
      }
    }
  }

  return runs.filter(run => run.count >= least).map(({ first, last }) => [first, last])
}
