// A minimal WebM writer for the generated recordings of the browser tests, the counterpart of the page's reader
// (public/tools/recording-player/webm.js): one video track, a cluster per key frame, SimpleBlocks without lacing.

// An EBML element: its id with its marker bits, its size in 8 bytes and its content.
function element(id, ...content) {
  const idBytes = []
  for (let rest = id; rest > 0; rest = Math.floor(rest / 256)) {
    idBytes.unshift(rest % 256)
  }

  const body = Buffer.concat(content.map(part => Buffer.from(part)))
  const size = Buffer.alloc(8)
  size.writeBigUInt64BE((1n << 56n) | BigInt(body.length))
  return Buffer.concat([Buffer.from(idBytes), size, body])
}

const text = (id, value) => element(id, Buffer.from(value, 'latin1'))

function uint(id, value) {
  const bytes = Buffer.alloc(4)
  bytes.writeUInt32BE(value)
  return element(id, bytes)
}

function float(id, value) {
  const bytes = Buffer.alloc(8)
  bytes.writeDoubleBE(value)
  return element(id, bytes)
}

// The WebM of encoded VP8 frames, { timeMs, key, data } each, the first one a key frame.
export function writeWebm({ width, height, durationMs, frames }) {
  const clusters = []
  for (const frame of frames) {
    if (frame.key || clusters.length === 0) {
      clusters.push({ timeMs: frame.timeMs, blocks: [] })
    }

    const cluster = clusters.at(-1)
    const head = Buffer.alloc(4)
    head[0] = 0x81
    head.writeInt16BE(frame.timeMs - cluster.timeMs, 1)
    head[3] = frame.key ? 0x80 : 0
    cluster.blocks.push(element(0xa3, head, frame.data))
  }

  return Buffer.concat([
    element(0x1a45dfa3,
      uint(0x4286, 1), uint(0x42f7, 1), uint(0x42f2, 4), uint(0x42f3, 8),
      text(0x4282, 'webm'), uint(0x4287, 2), uint(0x4285, 2)),
    element(0x18538067,
      element(0x1549a966, uint(0x2ad7b1, 1_000_000), float(0x4489, durationMs), text(0x4d80, 'test'), text(0x5741, 'test')),
      element(0x1654ae6b, element(0xae, uint(0xd7, 1), uint(0x73c5, 1), uint(0x83, 1), text(0x86, 'V_VP8'),
        element(0xe0, uint(0xb0, width), uint(0xba, height)))),
      ...clusters.map(cluster => element(0x1f43b675, uint(0xe7, cluster.timeMs), ...cluster.blocks))),
  ])
}
