// A small reader of WebM files (Matroska, EBML): the codec, the size, the duration and the frames of the first video
// track, so a VideoDecoder reads every frame once instead of a <video> that seeks to each of them. It reads what the
// recorder and MediaRecorder write: SimpleBlocks and BlockGroups without lacing, in clusters of known or unknown size.
// Anything else throws, and the caller seeks. No DOM, so Node's test runner checks it.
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

// The elements whose children are read; every other one is skipped by its size.
const Parents = new Set([Ids.Segment, Ids.Info, Ids.Tracks, Ids.TrackEntry, Ids.Video, Ids.Cluster, Ids.BlockGroup])

// The elements that hold a frame, or begin what holds one: where a file ends inside one of them, frames are missing.
const Frames = new Set([Ids.Cluster, Ids.Timecode, Ids.BlockGroup, Ids.SimpleBlock, Ids.Block])

// The first byte of a cluster's id: the only one of these ids that a file can end inside, and no other id begins with it.
const FirstOfCluster = Ids.Cluster >>> 24

// The names that WebCodecs has for the codecs of a WebM.
const Codecs = { V_VP8: 'vp8', V_VP9: 'vp09.00.10.08', V_AV1: 'av01.0.08M.08' }

const VideoTrack = 1

// The id and the size of an element take at most so many bytes.
const LongestHead = 12

// A number whose first byte tells its length; an id keeps the bit that does so.
function numberAt(bytes, at, { isId = false } = {}) {
  const first = bytes[at]
  if (!first) {
    throw new Error(`Not a WebM: no element at byte ${at}.`)
  }

  const length = Math.clz32(first) - 23
  if (at + length > bytes.length) {
    throw new Error('Not a WebM: it ends inside an element.')
  }

  const mask = (1 << (8 - length)) - 1
  let value = isId ? first : first & mask
  let isUnknown = !isId && value === mask
  for (let index = 1; index < length; index++) {
    value = value * 256 + bytes[at + index]
    isUnknown &&= bytes[at + index] === 0xff
  }

  return { value, length, isUnknown }
}

// The first video track: { codec, width, height, durationMs, isCut, frames }, codec as WebCodecs names it (null for one
// that it does not have) and each frame { timeUs, isKey, data } in the order of decoding, its data a view into the buffer.
// A file that was cut in its frames (isCut) lasts until the last one that it has, whatever its header says.
export function readWebm(buffer) {
  const bytes = buffer instanceof Uint8Array ? buffer : new Uint8Array(buffer)
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength)
  if (bytes.length < 4 || view.getUint32(0) !== Ids.Ebml) {
    throw new Error('Not a WebM: it has no EBML header.')
  }

  let scale = 1_000_000
  let duration = 0
  let clusterTime = 0
  let framesEnd = 0
  // Whether a cluster of unknown size began that has no frame yet.
  let isWaiting = false
  let isCut = false
  // The block of the group that is read, and whether the group refers to another one, in whatever order they come.
  let group = { block: null, refers: false }
  const tracks = []
  const blocks = []
  const unsigned = (at, end) => bytes.subarray(at, end).reduce((value, byte) => value * 256 + byte, 0)
  const float = (at, end) => (end - at === 4 ? view.getFloat32(at) : end - at === 8 ? view.getFloat64(at) : 0)

  const addBlock = (at, end, isSimple) => {
    isWaiting = false
    const track = numberAt(bytes, at)
    const head = at + track.length
    if (head + 3 > end) {
      throw new Error('Not a WebM: a block without its head.')
    }

    const flags = bytes[head + 2]
    if (flags & 0x06) {
      throw new Error('A WebM with laced blocks cannot be read.')
    }

    // Whether a block of a group is a key frame is told by the group: it refers to no other block.
    blocks.push({ track: track.value, time: clusterTime + view.getInt16(head), isKey: isSimple ? Boolean(flags & 0x80) : !group.refers, data: bytes.subarray(head + 3, end) })
    if (!isSimple) {
      group.block = blocks.at(-1)
    }
  }

  const readers = {
    [Ids.TimecodeScale]: (at, end) => { scale = unsigned(at, end) || scale },
    [Ids.Duration]: (at, end) => { duration = float(at, end) },
    [Ids.TrackNumber]: (at, end) => { tracks.at(-1).number = unsigned(at, end) },
    [Ids.TrackType]: (at, end) => { tracks.at(-1).type = unsigned(at, end) },
    [Ids.CodecId]: (at, end) => { tracks.at(-1).codec = new TextDecoder().decode(bytes.subarray(at, end)).replace(/\0+$/, '') },
    [Ids.PixelWidth]: (at, end) => { tracks.at(-1).width = unsigned(at, end) },
    [Ids.PixelHeight]: (at, end) => { tracks.at(-1).height = unsigned(at, end) },
    [Ids.Timecode]: (at, end) => { clusterTime = unsigned(at, end) },
    [Ids.SimpleBlock]: (at, end) => addBlock(at, end, true),
    [Ids.Block]: (at, end) => addBlock(at, end, false),
    [Ids.ReferenceBlock]: () => {
      group.refers = true
      if (group.block) {
        group.block.isKey = false
      }
    },
  }

  // One walk over all elements: after a parent comes its first child, which also reads a parent of unknown size.
  for (let at = 0; at < bytes.length;) {
    let id = null
    let size = null
    try {
      id = numberAt(bytes, at, { isId: true })
      size = numberAt(bytes, at + id.length)
    } catch (error) {
      // The file can also end inside the head of an element. Without a frame before it, it is no recording.
      if (blocks.length === 0 || bytes.length - at >= LongestHead) {
        throw error
      }

      isCut = id ? Frames.has(id.value) : bytes[at] === FirstOfCluster
      break
    }

    const from = at + id.length + size.length
    if (Parents.has(id.value)) {
      if (id.value === Ids.TrackEntry) {
        tracks.push({ number: 0, type: 0, codec: '', width: 0, height: 0 })
      } else if (id.value === Ids.BlockGroup) {
        group = { block: null, refers: false }
      }

      if (Frames.has(id.value)) {
        isWaiting = size.isUnknown
        framesEnd = Math.max(framesEnd, size.isUnknown ? 0 : from + size.value)
      }

      at = from
      continue
    }

    if (size.isUnknown) {
      throw new Error('A WebM with an element of unknown size that is no cluster cannot be read.')
    }

    const end = from + size.value
    if (end > bytes.length) {
      // The end of the file is missing: what came before it is a recording too. An index after the frames is no loss.
      isCut = Frames.has(id.value)
      break
    }

    readers[id.value]?.(from, end)
    at = end
  }

  // A file that ends exactly after an element is told by the cluster or the group around it: it says how long it is, or has
  // no frame.
  isCut ||= framesEnd > bytes.length || isWaiting

  const video = tracks.find(track => track.type === VideoTrack)
  if (!video) {
    throw new Error('The WebM has no video track.')
  }

  const frames = blocks.filter(block => block.track === video.number).map(({ time, isKey, data }) => ({ timeUs: Math.round((time * scale) / 1000), isKey, data }))
  if (frames.length === 0) {
    throw new Error('The WebM has no frames.')
  }

  const lastMs = frames.reduce((last, { timeUs }) => Math.max(last, timeUs), 0) / 1000
  return {
    codec: Codecs[video.codec] ?? null,
    width: video.width,
    height: video.height,
    durationMs: isCut ? lastMs : (duration * scale) / 1_000_000 || lastMs,
    isCut,
    frames,
  }
}
