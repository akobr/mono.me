// The reader of WebM files: node --test "test/*.test.mjs".
import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { readWebm } from '../public/tools/recording-player/webm.js'
import { writeWebm } from './browser/support/webm-writer.mjs'

// An element with its id, its size (null for an unknown one) and its content.
function element(id, content, { isEndless = false } = {}) {
  const body = Buffer.concat(content.map(part => Buffer.from(part)))
  const idBytes = Buffer.from(id.toString(16).padStart(2, '0'), 'hex')
  const size = isEndless ? [0x01, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff] : [0x40 | (body.length >> 8), body.length & 0xff]
  return Buffer.concat([idBytes, Buffer.from(size), body])
}

const uint = (id, value) => element(id, [[value >> 8, value & 0xff]])
const text = (id, value) => element(id, [Buffer.from(value, 'latin1')])
const block = (track, time, flags, data) => [[0x80 | track, (time >> 8) & 0xff, time & 0xff, flags], data]
const Header = element(0x1a45dfa3, [text(0x4282, 'webm')])

// A file as the recorder writes it, whose segment and clusters have no known size: a video and an audio track, simple
// blocks in the first cluster and groups in the second.
function recorded({ flags = 0, codec = 'V_VP8', isEndless = true } = {}) {
  const duration = Buffer.alloc(8)
  duration.writeDoubleBE(2000)
  return Buffer.concat([Header, element(0x18538067, [
    element(0xec, [Buffer.alloc(9)]),
    element(0x1549a966, [element(0x2ad7b1, [[0x0f, 0x42, 0x40]]), element(0x4489, [duration])]),
    element(0x1654ae6b, [
      element(0xae, [uint(0xd7, 2), uint(0x83, 2), text(0x86, 'A_OPUS')]),
      element(0xae, [uint(0xd7, 1), uint(0x83, 1), text(0x86, codec), element(0xe0, [uint(0xb0, 1280), uint(0xba, 800)])]),
    ]),
    element(0x1f43b675, [uint(0xe7, 0), element(0xa3, block(1, 0, 0x80, [1, 2, 3])), element(0xa3, block(2, 10, 0x80, [9])), element(0xa3, block(1, 40, flags, [4, 5]))], { isEndless }),
    element(0x1f43b675, [uint(0xe7, 1000), element(0xa0, [element(0xa1, block(1, 0, 0, [6])), element(0xfb, [[0xd8]])]), element(0xa0, [element(0xa1, block(1, 40, 0, [7, 8]))])], { isEndless }),
  ], { isEndless })])
}

const framesOf = webm => webm.frames.map(({ timeUs, isKey, data }) => [timeUs, isKey, [...data]])
const Frames = [[0, true, [1, 2, 3]], [40_000, false, [4, 5]], [1_000_000, false, [6]], [1_040_000, true, [7, 8]]]

describe('reading a WebM', () => {
  it('finds the video track with its codec, size, duration and frames', () => {
    for (const isEndless of [true, false]) {
      const webm = readWebm(recorded({ isEndless }))
      assert.deepEqual({ ...webm, frames: framesOf(webm) }, { codec: 'vp8', width: 1280, height: 800, durationMs: 2000, isCut: false, frames: Frames })
    }
  })

  it('takes an ArrayBuffer, as a file gives it', () => {
    const bytes = recorded()
    assert.deepEqual(framesOf(readWebm(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length))), Frames)
  })

  it('reads what the writer of the browser tests writes', () => {
    const frames = [{ timeMs: 0, key: true, data: Buffer.from([1]) }, { timeMs: 100, key: false, data: Buffer.from([2]) }, { timeMs: 200, key: true, data: Buffer.from([3]) }]
    const webm = readWebm(writeWebm({ width: 640, height: 400, durationMs: 300, frames }))
    assert.deepEqual([webm.width, webm.height, webm.durationMs, framesOf(webm)], [640, 400, 300, [[0, true, [1]], [100_000, false, [2]], [200_000, true, [3]]]])
  })

  it('keeps what came before the end of a file that was cut, and lasts as long as that', () => {
    const bytes = recorded()
    const webm = readWebm(bytes.subarray(0, bytes.length - 3))
    assert.deepEqual(framesOf(webm), Frames.slice(0, 3))
    assert.deepEqual([webm.isCut, webm.durationMs], [true, 1000])
  })

  it('knows a file as cut also where that was right after a frame, or in the head of what comes next', () => {
    // The last frame, a group of 12 bytes, is missing in part or as a whole.
    const bytes = recorded({ isEndless: false })
    for (let missing = 1; missing <= 12; missing++) {
      const webm = readWebm(bytes.subarray(0, bytes.length - missing))
      assert.deepEqual([webm.isCut, webm.durationMs, webm.frames.length], [true, 1000, 3], `${missing} bytes`)
    }

    // Without a size of the cluster only the head of the next frame tells it.
    const endless = recorded()
    const next = endless.lastIndexOf(Buffer.from([0xa3, 0x40]))
    for (const more of [1, 2]) {
      const webm = readWebm(endless.subarray(0, next + more))
      assert.deepEqual([webm.isCut, webm.durationMs, webm.frames.length], [true, 0, 1], `${more} bytes more`)
    }
  })

  it('knows a file as cut in the head of a group, and between the head and its block', () => {
    // The last group has a head of three bytes, then its block; the cluster around it has no known size.
    const bytes = recorded()
    const from = bytes.lastIndexOf(Buffer.from([0xa0, 0x40]))
    for (const more of [1, 2, 3, 4, 5]) {
      const webm = readWebm(bytes.subarray(0, from + more))
      assert.deepEqual([webm.isCut, webm.durationMs, webm.frames.length], [true, 1000, 3], `${more} bytes more`)
    }
  })

  it('knows a file as cut in the head of a cluster, or before its first frame', () => {
    const bytes = recorded()
    const from = bytes.lastIndexOf(Buffer.from([0x1f, 0x43, 0xb6, 0x75]))
    for (const more of [1, 2, 3, 4, 8, 12, 13, 16]) {
      const webm = readWebm(bytes.subarray(0, from + more))
      assert.deepEqual([webm.isCut, webm.durationMs, webm.frames.length], [true, 40, 2], `${more} bytes more`)
    }
  })

  it('misses nothing when only the index after the frames was cut', () => {
    const cues = element(0x1c53bb6b, [Buffer.alloc(20)])
    for (const isEndless of [true, false]) {
      for (const length of [2, 5, 12]) {
        const webm = readWebm(Buffer.concat([recorded({ isEndless }), cues.subarray(0, length)]))
        assert.deepEqual([webm.isCut, webm.durationMs, webm.frames.length], [false, 2000, 4], `${length} bytes`)
      }
    }
  })

  it('names no codec that a browser would not know', () => {
    assert.equal(readWebm(recorded({ codec: 'V_THEORA' })).codec, null)
  })

  // A file with one video track: the content of its first cluster, and of its duration.
  const single = (blocks, duration = []) => Buffer.concat([Header, element(0x18538067, [
    element(0x1549a966, duration),
    element(0x1654ae6b, [element(0xae, [uint(0xd7, 1), uint(0x83, 1), text(0x86, 'V_VP8')])]),
    element(0x1f43b675, [uint(0xe7, 0), ...blocks], { isEndless: true }),
  ], { isEndless: true })])

  it('knows the key frame of a group by the group alone, in whatever order its elements come', () => {
    const [refers, first] = [element(0xfb, [[0xd8]]), element(0xa3, block(1, 0, 0x80, [1]))]
    const of = time => element(0xa1, block(1, time, 0, [2]))
    const keysOf = (...blocks) => readWebm(single(blocks)).frames.map(({ isKey }) => isKey)
    assert.deepEqual(keysOf(first, element(0xa0, [refers, of(40)]), element(0xa0, [of(80)])), [true, false, true])
    assert.deepEqual(keysOf(first, element(0xa0, [of(40), refers]), element(0xa0, [of(80)])), [true, false, true])
  })

  it('lasts until its last frame when its header tells no length', () => {
    const blocks = [0, 40, 80].map(time => element(0xa3, block(1, time, 0x80, [1])))
    const short = Buffer.alloc(4)
    short.writeFloatBE(120)
    assert.deepEqual([[], [element(0x4489, [])], [element(0x4489, [short])]].map(duration => readWebm(single(blocks, duration)).durationMs), [80, 80, 120])
  })

  it('reads as many frames as a long recording has', () => {
    const blocks = Array.from({ length: 200_000 }, () => element(0xa3, block(1, 40, 0x80, [1])))
    assert.equal(readWebm(single(blocks)).frames.length, 200_000)
  })

  it('refuses what it cannot read', () => {
    assert.throws(() => readWebm(single([element(0xa3, [[0x81, 0x00]]), element(0xa3, block(1, 0, 0x80, [1]))])), /a block without its head/)
    assert.throws(() => readWebm(recorded({ flags: 0x02 })), /laced/)
    assert.throws(() => readWebm(Buffer.from('not a video')), /no EBML header/)
    assert.throws(() => readWebm(Buffer.alloc(0)), /no EBML header/)
    assert.throws(() => readWebm(Buffer.concat([Header, element(0x18538067, [])])), /no video track/)
    assert.throws(() => readWebm(Buffer.concat([Header, element(0x18538067, [Buffer.alloc(4)])])), /no element at byte/)
  })
})
