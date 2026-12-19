// The WebM demuxer of the comparison (public/tools/recording-player/webm.js): npm test (node --test "test/*.test.mjs")
import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { demuxWebm } from '../public/tools/recording-player/webm.js'

// An EBML element: its id (with its marker bits), its size and its content; size 'unknown' writes the 8-byte unknown size.
function element(id, content, size = null) {
  const idBytes = []
  for (let rest = id; rest > 0; rest = Math.floor(rest / 256)) {
    idBytes.unshift(rest % 256)
  }

  const body = Buffer.concat(content.map(part => (Buffer.isBuffer(part) ? part : Buffer.from(part))))
  const sizeBytes = size === 'unknown' ? [0x01, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff] : [0x40 | (body.length >> 8), body.length & 0xff]
  return Buffer.concat([Buffer.from(idBytes), Buffer.from(sizeBytes), body])
}

const uint = (id, value) => element(id, [[value >> 8, value & 0xff]])
const text = (id, value) => element(id, [Buffer.from(value, 'latin1')])
const float = (id, value) => {
  const bytes = Buffer.alloc(8)
  bytes.writeDoubleBE(value)
  return element(id, [bytes])
}

// A block of the track: its number (a 1-byte vint), the time relative to its cluster, the flags and the frame's bytes.
const blockBody = (track, relative, flags, data) => [[0x80 | track, (relative >> 8) & 0xff, relative & 0xff, flags], data]

function webm({ laced = false } = {}) {
  return Buffer.concat([
    element(0x1a45dfa3, [text(0x4282, 'webm')]),
    element(0x18538067, [
      element(0x1549a966, [element(0x2ad7b1, [[0x0f, 0x42, 0x40]]), float(0x4489, 2000)]),
      element(0x1654ae6b, [
        element(0xae, [uint(0xd7, 1), uint(0x83, 1), text(0x86, 'V_VP8'), element(0xe0, [uint(0xb0, 1280), uint(0xba, 800)])]),
        element(0xae, [uint(0xd7, 2), uint(0x83, 2), text(0x86, 'A_OPUS')]),
      ]),
      element(0x1f43b675, [
        uint(0xe7, 0),
        element(0xa3, blockBody(1, 0, 0x80, [1, 2, 3])),
        element(0xa3, blockBody(2, 10, 0x80, [9])),
        element(0xa3, blockBody(1, 40, laced ? 0x02 : 0x00, [4, 5])),
      ], 'unknown'),
      element(0x1f43b675, [
        uint(0xe7, 1000),
        element(0xa0, [element(0xa1, blockBody(1, 0, 0, [6])), element(0xfb, [[0xd8]])]),
        element(0xa0, [element(0xa1, blockBody(1, 40, 0, [7, 8]))]),
      ], 'unknown'),
    ], 'unknown'),
  ])
}

describe('demuxWebm', () => {
  it('reads the video track\'s codec, size, duration and frames, of simple blocks and block groups', () => {
    const track = demuxWebm(webm())
    assert.equal(track.codec, 'V_VP8')
    assert.equal(track.webCodec, 'vp8')
    assert.equal(track.width, 1280)
    assert.equal(track.height, 800)
    assert.equal(track.durationMs, 2000)
    assert.deepEqual(track.frames.map(frame => [frame.timestamp, frame.key, [...frame.data]]), [
      [0, true, [1, 2, 3]],
      [40_000, false, [4, 5]],
      [1_000_000, false, [6]],
      [1_040_000, true, [7, 8]],
    ])
  })

  it('takes an ArrayBuffer too', () => {
    const bytes = webm()
    assert.equal(demuxWebm(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length)).frames.length, 4)
  })

  it('refuses what it cannot read', () => {
    assert.throws(() => demuxWebm(webm({ laced: true })), /laced/)
    assert.throws(() => demuxWebm(Buffer.from('not a video')), /Not a WebM/)
    assert.throws(() => demuxWebm(Buffer.concat([element(0x1a45dfa3, [text(0x4282, 'webm')]), element(0x18538067, [])])), /no video track/)
  })
})
