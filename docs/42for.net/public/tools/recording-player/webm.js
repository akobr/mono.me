// A minimal WebM (Matroska, EBML) demuxer for the comparison of recordings: the first video track's codec, size,
// duration and frames, so a VideoDecoder (WebCodecs) can decode every frame once instead of seeking a <video> to each
// sample. No DOM: an ArrayBuffer in, Node's test runner checks it (docs/42for.net/test/webm.test.mjs).
//
// It reads what Playwright's screencast and MediaRecorder write: SimpleBlocks and BlockGroups without lacing, clusters
// of known or unknown size. Anything else throws, and the caller falls back to seeking.

const Ids = {
  Ebml: 0x1a45dfa3,
  Segment: 0x18538067,
  Info: 0x1549a966,
  TimecodeScale: 0x2ad7b1,
  Duration: 0x4489,
  Tracks: 0x1654ae6b,
  TrackEntry: 0xae,
  TrackNumber: 0xd7,
  TrackType: 0x83,
  CodecId: 0x86,
  Video: 0xe0,
  PixelWidth: 0xb0,
  PixelHeight: 0xba,
  Cluster: 0x1f43b675,
  Timecode: 0xe7,
  SimpleBlock: 0xa3,
  BlockGroup: 0xa0,
  Block: 0xa1,
  ReferenceBlock: 0xfb,
}

// The elements whose children are read: the rest are skipped by their size.
const Masters = new Set([Ids.Segment, Ids.Info, Ids.Tracks, Ids.TrackEntry, Ids.Video, Ids.Cluster, Ids.BlockGroup])

// The WebCodecs codec string of a Matroska codec id, or null.
export const Codecs = Object.freeze({
  V_VP8: 'vp8',
  V_VP9: 'vp09.00.10.08',
  V_AV1: 'av01.0.08M.08',
})

function vint(bytes, at, keepMarker) {
  const first = bytes[at]
  if (first === undefined || first === 0) {
    throw new Error(`Not a WebM: no element at byte ${at}.`)
  }

  let length = 1
  let mask = 0x80
  while (!(first & mask)) {
    length++
    mask >>= 1
  }

  let value = keepMarker ? first : first & (mask - 1)
  let allOnes = (first & (mask - 1)) === mask - 1
  for (let index = 1; index < length; index++) {
    const byte = bytes[at + index]
    if (byte === undefined) {
      throw new Error('Not a WebM: it ends inside an element.')
    }

    value = value * 256 + byte
    allOnes &&= byte === 0xff
  }

  return { value, length, unknown: !keepMarker && allOnes }
}

function unsigned(bytes, at, size) {
  let value = 0
  for (let index = 0; index < size; index++) {
    value = value * 256 + bytes[at + index]
  }

  return value
}

function float(view, at, size) {
  return size === 4 ? view.getFloat32(at) : size === 8 ? view.getFloat64(at) : 0
}

// The first video track of a WebM: { codec (Matroska id), webCodec (or null), width, height, durationMs, frames }, each
// frame { timestamp (µs), key, data (a view into the buffer) } in decoding order.
export function demuxWebm(buffer) {
  const bytes = buffer instanceof Uint8Array ? buffer : new Uint8Array(buffer)
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength)
  if (bytes.length < 4 || unsigned(bytes, 0, 4) !== Ids.Ebml) {
    throw new Error('Not a WebM: no EBML header.')
  }

  let scale = 1_000_000
  let duration = null
  const tracks = []
  let track = null
  let clusterTime = 0
  let group = null
  const blocks = []

  const block = (at, size, simple) => {
    const number = vint(bytes, at, false)
    const head = at + number.length
    const relative = view.getInt16(head)
    const flags = bytes[head + 2]
    if (flags & 0x06) {
      throw new Error('A laced block: not supported.')
    }

    return { track: number.value, time: clusterTime + relative, key: simple ? Boolean(flags & 0x80) : null, data: bytes.subarray(head + 3, at + size) }
  }

  const closeGroup = () => {
    if (group?.block) {
      blocks.push({ ...group.block, key: !group.referenced })
    }

    group = null
  }

  let at = 0
  while (at < bytes.length) {
    const id = vint(bytes, at, true)
    const size = vint(bytes, at + id.length, false)
    const data = at + id.length + size.length
    if (id.value === Ids.Cluster || id.value === Ids.SimpleBlock || id.value === Ids.BlockGroup || id.value === Ids.Timecode) {
      // A BlockGroup ends where the next block, group or cluster starts (its children follow it in the flat walk).
      if (id.value !== Ids.Timecode) {
        closeGroup()
      }
    }

    if (Masters.has(id.value)) {
      if (id.value === Ids.TrackEntry) {
        track = { number: 0, type: 0, codec: '', width: 0, height: 0 }
        tracks.push(track)
      } else if (id.value === Ids.BlockGroup) {
        group = { block: null, referenced: false }
      }

      // Read the children: the next element is the first child, also for a master of unknown size.
      at = data
      continue
    }

    if (size.unknown) {
      throw new Error('An element of unknown size that is not a cluster or a segment.')
    }

    const end = data + size.value
    if (end > bytes.length) {
      // A recording cut short: keep what came before.
      break
    }

    switch (id.value) {
      case Ids.TimecodeScale:
        scale = unsigned(bytes, data, size.value) || scale
        break
      case Ids.Duration:
        duration = float(view, data, size.value)
        break
      case Ids.TrackNumber:
        if (track) track.number = unsigned(bytes, data, size.value)
        break
      case Ids.TrackType:
        if (track) track.type = unsigned(bytes, data, size.value)
        break
      case Ids.CodecId:
        if (track) track.codec = new TextDecoder().decode(bytes.subarray(data, end)).replace(/\0+$/, '')
        break
      case Ids.PixelWidth:
        if (track) track.width = unsigned(bytes, data, size.value)
        break
      case Ids.PixelHeight:
        if (track) track.height = unsigned(bytes, data, size.value)
        break
      case Ids.Timecode:
        clusterTime = unsigned(bytes, data, size.value)
        break
      case Ids.SimpleBlock:
        blocks.push(block(data, size.value, true))
        break
      case Ids.Block:
        if (group) group.block = block(data, size.value, false)
        break
      case Ids.ReferenceBlock:
        if (group) group.referenced = true
        break
      default:
        break
    }

    at = end
  }

  closeGroup()
  const video = tracks.find(item => item.type === 1) ?? tracks.find(item => item.width > 0)
  if (!video) {
    throw new Error('The WebM has no video track.')
  }

  const toMicroseconds = time => Math.round((time * scale) / 1000)
  const frames = blocks.filter(item => item.track === video.number).map(item => ({ timestamp: toMicroseconds(item.time), key: item.key, data: item.data }))
  if (frames.length === 0) {
    throw new Error('The WebM has no frames.')
  }

  const last = frames.reduce((latest, frame) => Math.max(latest, frame.timestamp), 0)
  return {
    codec: video.codec,
    webCodec: Codecs[video.codec] ?? null,
    width: video.width,
    height: video.height,
    durationMs: duration ? (duration * scale) / 1e6 : last / 1000,
    frames,
  }
}
