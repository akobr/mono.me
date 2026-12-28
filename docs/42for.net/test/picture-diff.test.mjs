// How two pictures and two stretches of video are compared: node --test "test/*.test.mjs".
import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { alignPictures, areaOf, cellsOfPixels, cellsOfPlane, differingCells, gridOf, runsOf, shareOf } from '../public/tools/recording-player/picture-diff.js'

const Size = { width: 640, height: 400 }
const Grid = gridOf(Size.width, Size.height)
const cellsWith = (value, ...areas) => {
  const cells = new Uint8Array(Grid.width * Grid.height).fill(value)
  for (const [area, other] of areas) {
    areaOf(Grid, area).forEach((isInside, index) => {
      cells[index] = isInside ? other : cells[index]
    })
  }

  return cells
}

describe('the cells of a picture', () => {
  it('has a grid of its proportions', () => {
    assert.deepEqual(gridOf(1280, 800), { width: 160, height: 100 })
    assert.deepEqual(gridOf(1920, 1080), { width: 160, height: 90 })
    assert.deepEqual(gridOf(390, 844), { width: 160, height: 346 })
  })

  it('averages the brightness, the same from the plane of a decoder and from the pixels of a canvas', () => {
    // White on the left and black on the right, with a white square of one cell in the black.
    const isWhite = (x, y) => x < 320 || (x >= 480 && x < 484 && y >= 200 && y < 204)
    const stride = 700
    const plane = new Uint8Array(20 + stride * Size.height)
    const pixels = new Uint8ClampedArray(Size.width * Size.height * 4).fill(255)
    for (let y = 0; y < Size.height; y++) {
      for (let x = 0; x < Size.width; x++) {
        plane[20 + y * stride + x] = isWhite(x, y) ? 235 : 16
        pixels.fill(isWhite(x, y) ? 255 : 0, 4 * (y * Size.width + x), 4 * (y * Size.width + x) + 3)
      }
    }

    const decoded = cellsOfPlane(plane, { ...Size, offset: 20, stride }, Grid)
    assert.deepEqual(decoded, cellsOfPixels(pixels, Size, Grid))
    assert.deepEqual([decoded[0], decoded[79], decoded[80], decoded[50 * 160 + 120], decoded[50 * 160 + 121]], [255, 255, 0, 255, 0])
  })

  it('takes the brightness of a colour as a decoder does, by BT.709', () => {
    const cellOf = (...color) => cellsOfPixels(Uint8ClampedArray.from({ length: Size.width * Size.height * 4 }, (_, index) => [...color, 255][index % 4]), Size, Grid)[0]
    assert.deepEqual([cellOf(255, 0, 0), cellOf(0, 255, 0), cellOf(0, 0, 255), cellOf(255, 255, 255)], [53, 182, 18, 255])
  })

  it('covers every cell of a picture that does not divide evenly', () => {
    const size = { width: 250, height: 90 }
    const cells = cellsOfPlane(new Uint8Array(size.width * size.height).fill(100), { ...size, isFullRange: true }, gridOf(size.width, size.height))
    assert.ok(cells.every(value => value === 100))
  })
})

describe('the share that differs', () => {
  const [white, half] = [cellsWith(250), cellsWith(250, [{ x: 0, y: 0, width: 0.5, height: 1 }, 100])]

  it('counts the cells whose brightness is another one, not the noise', () => {
    assert.equal(shareOf(white, half), 0.5)
    assert.equal(shareOf(white, cellsWith(250 - 24)), 0)
    assert.equal(shareOf(white, cellsWith(250 - 25)), 1)
    assert.equal(shareOf(half, half), 0)
  })

  it('leaves areas out, and marks the rest', () => {
    const upper = areaOf(Grid, { x: 0, y: 0, width: 1, height: 0.5 })
    assert.equal(shareOf(white, half, [upper]), 0.25)
    const cells = differingCells(white, half, [upper])
    assert.equal(cells.reduce((sum, value) => sum + value), 0.25 * cells.length)
    assert.deepEqual([cells[0], cells[50 * 160], cells[50 * 160 + 80]], [0, 1, 0])
  })
})

describe('two stretches of video', () => {
  const screen = shade => cellsWith(250, [{ x: 0.1 * shade, y: 0.2, width: 0.3, height: 0.6 }, 40])
  const [a, b, c] = [screen(0), screen(3), screen(6)]

  it('go together picture by picture when both are the same', () => {
    assert.deepEqual(alignPictures([a, b, c], [a, b, c], Grid), [[0, 0], [1, 1], [2, 2]])
  })

  it('let one side stand still while the other one waits for the same picture', () => {
    const pairs = alignPictures([a, b, c, c], [a, a, a, b, c], Grid)
    assert.deepEqual(new Set(pairs.map(([o, n]) => `${o >= 2 ? 'c' : 'ab'[o]}${'aaabc'[n]}`)), new Set(['aa', 'bb', 'cc']))
    assert.deepEqual([pairs[0], pairs.at(-1)], [[0, 0], [3, 4]])
  })

  it('keep a screen that changed next to its old one', () => {
    const changed = cellsWith(250, [{ x: 0.3, y: 0.2, width: 0.3, height: 0.6 }, 40], [{ x: 0.8, y: 0.8, width: 0.1, height: 0.1 }, 40])
    assert.deepEqual(alignPictures([a, b, c], [a, changed, changed, c], Grid).filter(([o]) => o === 1).map(([, n]) => n), [1, 2])
  })

  it('know a picture that comes back', () => {
    const pairs = alignPictures([a, b, a, b, c], [a, b, b, a, b, c], Grid)
    assert.deepEqual(pairs.map(([o, n]) => `${'ababc'[o]}${'abbabc'[n]}`), ['aa', 'bb', 'bb', 'aa', 'bb', 'cc'])
  })

  it('have no pairs when one of them is empty', () => {
    assert.deepEqual(alignPictures([], [a], Grid), [])
  })
})

describe('runs of what differs', () => {
  const runs = (text, options) => runsOf([...text].map(sign => sign === 'x'), options)

  it('joins those that are near, and leaves the short ones out', () => {
    assert.deepEqual(runs('..xx.xx....x', { gap: 1, least: 3 }), [[2, 6]])
    assert.deepEqual(runs('..xx..xx', { gap: 1, least: 2 }), [[2, 3], [6, 7]])
    assert.deepEqual(runs('....', { gap: 1, least: 1 }), [])
  })
})
