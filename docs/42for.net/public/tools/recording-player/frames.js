// The pictures of a recording's video. readFrames gives every frame as the cells of picture-diff.js: decoded one after
// the other with WebCodecs, or read from a hidden <video> that seeks, where the browser or the file does not allow that.
// openPictures gives single pictures in their full size.
import { cellsOfPixels, cellsOfPlane, gridOf, hasLabel, isSamePicture } from './picture-diff.js'
import { readWebm } from './webm.js'

// How far apart the pictures are that a seeking video gives: each seek decodes from the key frame before. Near the end of
// a step, whose still needs neighbours, they are as close as the frames of a recording. The clock of the video is up to
// 0.4 s off that of the steps, and a still needs a moment before it.
const SeekStepMs = 200
const Near = { beforeMs: 800, afterMs: 400, stepMs: 40 }

// A video that has a picture shows it within this time.
const LongestPaintMs = 250

// A frame that differs less than this from the one before is the same one, kept once.
const Noise = 2

// So many frames wait for the decoder at a time.
const LongestQueue = 8

const PlanarFormats = new Set(['I420', 'I420A', 'NV12'])

// Waits for an event of a video or a decoder; an error of a video ends the wait at once, and so does the signal.
const once = (target, name, timeoutMs, signal) => new Promise((resolve, reject) => {
  if (signal?.aborted) {
    reject(signal.reason)
    return
  }

  const finish = (act, value) => {
    clearTimeout(timer)
    target.removeEventListener(name, done)
    target.removeEventListener('error', fail)
    signal?.removeEventListener('abort', stop)
    act(value)
  }
  const done = () => finish(resolve)
  const fail = () => finish(reject, new Error('The video cannot be read.'))
  const stop = () => finish(reject, signal.reason)
  const timer = setTimeout(() => finish(reject, new Error(`The video did not answer (${name}).`)), timeoutMs)
  target.addEventListener(name, done)
  target.addEventListener('error', fail)
  signal?.addEventListener('abort', stop)
})

// Waits until a video shows the picture that an act asks for. The event only tells that the video has it: what is drawn
// right then can still be the picture before, or a black one. A page in the background is not told when it is shown.
async function untilShown(video, name, timeoutMs, signal, act) {
  const shown = new Promise(resolve => video.requestVideoFrameCallback?.(resolve))
  const done = once(video, name, timeoutMs, signal)
  act()
  await done
  await Promise.race([shown, new Promise(resolve => setTimeout(resolve, LongestPaintMs))])
  signal?.throwIfAborted()
}

// The frames as they come, in order: times in ms and their cells, where a picture that stands still is one object.
function collect(grid) {
  const [times, cells] = [[], []]
  let kept = 0
  return {
    add(timeMs, picture) {
      const isSame = cells.length > 0 && isSamePicture(picture, cells.at(-1), Noise)
      times.push(timeMs)
      cells.push(isSame ? cells.at(-1) : picture)
      kept += isSame ? 0 : 1
    },
    // size is what the result takes in bytes, by which it is kept or dropped: its pictures, and a time and a reference for
    // each frame.
    result: durationMs => ({ grid, times, cells, durationMs, size: kept * grid.width * grid.height + times.length * 16 }),
  }
}

// Reads the cells of decoded frames; frame.copyTo gives the plane of the brightness as it is, twice as fast as a canvas.
// Only the brightness of BT.709 is the one that the pixels of a canvas give; what has another one goes over a canvas.
function createReader(grid) {
  let buffer = new Uint8Array(0)
  let context = null
  return async frame => {
    const { width, height } = frame.visibleRect
    if (PlanarFormats.has(frame.format) && frame.colorSpace?.matrix === 'bt709') {
      const size = frame.allocationSize()
      buffer = buffer.length < size ? new Uint8Array(size) : buffer
      const [{ offset, stride }] = await frame.copyTo(buffer)
      return cellsOfPlane(buffer, { width, height, offset, stride, isFullRange: frame.colorSpace.fullRange === true }, grid)
    }

    context ??= new OffscreenCanvas(width, height).getContext('2d', { willReadFrequently: true, alpha: false })
    context.drawImage(frame, 0, 0, width, height)
    return cellsOfPixels(context.getImageData(0, 0, width, height).data, { width, height }, grid)
  }
}

async function decodeFrames(track, { signal, onProgress }) {
  const grid = gridOf(track.width, track.height)
  const read = createReader(grid)
  const collected = collect(grid)
  const decoded = []
  // A decoder that failed is closed and gives no event any more, so its error ends the wait for one.
  const broken = new AbortController()
  const ended = AbortSignal.any([signal, broken.signal].filter(Boolean))
  const decoder = new VideoDecoder({
    output: frame => decoded.push(frame),
    error: error => broken.abort(error),
  })
  let done = 0
  const drain = async () => {
    while (decoded.length > 0) {
      const frame = decoded.shift()
      try {
        collected.add(frame.timestamp / 1000, await read(frame))
      } finally {
        frame.close()
      }

      onProgress?.(++done / track.frames.length)
    }

    ended.throwIfAborted()
  }

  try {
    decoder.configure({ codec: track.codec, codedWidth: track.width, codedHeight: track.height })
    for (const { timeUs, isKey, data } of track.frames) {
      decoder.decode(new EncodedVideoChunk({ type: isKey ? 'key' : 'delta', timestamp: timeUs, data }))
      if (decoder.decodeQueueSize > LongestQueue) {
        await once(decoder, 'dequeue', 10_000, ended)
      }

      await drain()
    }

    await decoder.flush()
    await drain()
  } finally {
    for (const frame of decoded) {
      frame.close()
    }

    if (decoder.state !== 'closed') {
      decoder.close()
    }
  }

  return { ...collected.result(track.durationMs), isCut: track.isCut }
}

// A hidden video of the file that goes to a time when it is asked, one time after the other.
async function openVideo(file, signal) {
  const video = document.createElement('video')
  const url = URL.createObjectURL(file)
  const close = () => {
    video.removeAttribute('src')
    video.load()
    URL.revokeObjectURL(url)
  }
  video.muted = true
  video.playsInline = true
  video.preload = 'auto'
  try {
    await untilShown(video, 'loadeddata', 20_000, signal, () => { video.src = url })
  } catch (error) {
    close()
    throw error
  }

  return {
    video,
    close,
    async seek(ms) {
      // A closed video has no length any more, so there is no time in it to go to.
      signal?.throwIfAborted()
      const time = Math.min(ms / 1000, video.duration)
      // Where the video already is, it shows nothing new to wait for.
      if (video.seeking || video.currentTime !== time) {
        await untilShown(video, 'seeked', 10_000, signal, () => { video.currentTime = time })
      }
    },
  }
}

// The times to which a video of this length seeks, in order, with more of them near the ends of the steps.
export function seekTimesOf(durationMs, ends = []) {
  const times = new Set()
  const add = (from, to, stepMs) => {
    for (let ms = Math.max(0, Math.floor(from / stepMs) * stepMs); ms < Math.min(to, durationMs); ms += stepMs) {
      times.add(ms)
    }
  }
  add(0, durationMs, SeekStepMs)
  for (const end of ends.map(ms => Math.min(ms, durationMs))) {
    add(end - Near.beforeMs, end + Near.afterMs, Near.stepMs)
  }

  return [...times].sort((left, right) => left - right)
}

// Reads the file by going to its times; track is what readWebm knows of it, null when it cannot read it.
async function seekFrames(file, track, { signal, onProgress, ends }) {
  const { video, seek, close } = await openVideo(file, signal)
  try {
    const { videoWidth: width, videoHeight: height } = video
    // The video of a file that was cut still has the length of its header, and shows its last picture until there; one
    // whose header tells no length has none.
    const durationMs = track?.isCut || !Number.isFinite(video.duration) ? track?.durationMs : video.duration * 1000
    if (!Number.isFinite(durationMs) || !(width > 0)) {
      throw new Error('The video has no length or no size.')
    }

    const grid = gridOf(width, height)
    const collected = collect(grid)
    const canvas = Object.assign(document.createElement('canvas'), { width, height })
    const context = canvas.getContext('2d', { willReadFrequently: true, alpha: false })
    const read = async ms => {
      await seek(ms)
      context.drawImage(video, 0, 0, width, height)
      return cellsOfPixels(context.getImageData(0, 0, width, height).data, { width, height }, grid)
    }
    let before = null
    for (const ms of seekTimesOf(durationMs, ends)) {
      const picture = await read(ms)
      // The start of each label tells the clock of the video, so its first frame is looked for.
      if (before && hasLabel(picture, grid) && !hasLabel(before.picture, grid)) {
        for (let between = before.ms + Near.stepMs; between < ms; between += Near.stepMs) {
          collected.add(between, await read(between))
        }
      }

      collected.add(ms, picture)
      before = { ms, picture }
      onProgress?.(ms / durationMs)
    }

    return { ...collected.result(durationMs), isCut: Boolean(track?.isCut) }
  } finally {
    close()
  }
}

async function canDecode({ codec, width, height }) {
  try {
    return Boolean(codec) && (await VideoDecoder.isConfigSupported({ codec, codedWidth: width, codedHeight: height })).supported
  } catch {
    return false
  }
}

// Every frame of the video: { grid, times (ms), cells, durationMs, size, isCut }, isCut for a file whose end is missing.
// ends are the times near which a video that seeks gives all of them, the ends of the recording's steps.
export async function readFrames(file, { signal, onProgress, ends = [] } = {}) {
  let track = null
  try {
    track = readWebm(await file.arrayBuffer())
    signal?.throwIfAborted()
    if (await canDecode(track)) {
      return await decodeFrames(track, { signal, onProgress })
    }
  } catch {
    // Not a file or a browser that allows it: the video element may still play it.
    signal?.throwIfAborted()
  }

  return seekFrames(file, track, { signal, onProgress, ends })
}

// The index of the frame on the screen at a time, the first one before any.
export function frameAt({ times }, ms) {
  let [low, high] = [0, times.length - 1]
  while (low < high) {
    const middle = (low + high + 1) >> 1
    if (times[middle] <= ms) {
      low = middle
    } else {
      high = middle - 1
    }
  }

  return low
}

// The pictures of a video in full size: draw(canvas, ms) puts the one of that time on a canvas.
export function openPictures(file) {
  const controller = new AbortController()
  const opening = openVideo(file, controller.signal)
  let last = opening
  opening.catch(() => {})
  return {
    draw(canvas, ms) {
      const drawing = last.catch(() => {}).then(async () => {
        const { video, seek } = await opening
        // A little into the frame, because a time on its edge may still show the one before.
        await seek(ms + 5)
        Object.assign(canvas, { width: video.videoWidth, height: video.videoHeight })
        canvas.getContext('2d').drawImage(video, 0, 0)
      })
      last = drawing
      return drawing
    },
    close() {
      controller.abort()
      opening.then(({ close }) => close(), () => {})
    },
  }
}
