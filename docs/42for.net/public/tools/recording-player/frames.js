// The frames of a recording for its comparison: one signature (recording-diff.js) every stepMs, of the frame on screen at
// that time. Decoded frame by frame with WebCodecs when the browser can (a WebM that webm.js reads, a codec its
// VideoDecoder supports); else a hidden <video> seeks to each sample, which is slower (each seek decodes from the key
// frame before).
import { signatureOf } from './recording-diff.js'
import { demuxWebm } from './webm.js'

export class Cancelled extends Error {
  constructor() {
    super('Cancelled.')
  }
}

// What the video is and how it can be read: { method: 'webcodecs' | 'seeking', durationMs, width, height, track, config }.
export async function probeVideo(file) {
  let track = null
  try {
    track = demuxWebm(new Uint8Array(await file.arrayBuffer()))
  } catch {
    return { method: 'seeking', durationMs: null, width: 0, height: 0 }
  }

  const facts = { durationMs: track.durationMs, width: track.width, height: track.height }
  if (!track.webCodec || typeof globalThis.VideoDecoder !== 'function' || typeof globalThis.EncodedVideoChunk !== 'function') {
    return { method: 'seeking', ...facts }
  }

  const config = { codec: track.webCodec, codedWidth: track.width, codedHeight: track.height }
  try {
    const support = await VideoDecoder.isConfigSupported(config)
    return support.supported ? { method: 'webcodecs', ...facts, track, config } : { method: 'seeking', ...facts }
  } catch {
    return { method: 'seeking', ...facts }
  }
}

function canvasOf(size) {
  const canvas = typeof OffscreenCanvas === 'function'
    ? new OffscreenCanvas(size.drawWidth, size.drawHeight)
    : Object.assign(document.createElement('canvas'), { width: size.drawWidth, height: size.drawHeight })
  const context = canvas.getContext('2d', { willReadFrequently: true, alpha: false })
  context.imageSmoothingEnabled = true
  context.imageSmoothingQuality = 'high'
  return context
}

function draw(context, source, size) {
  context.drawImage(source, 0, 0, size.drawWidth, size.drawHeight)
  return signatureOf(context.getImageData(0, 0, size.drawWidth, size.drawHeight).data, size)
}

const countOf = (durationMs, stepMs) => Math.max(1, Math.floor(Math.max(0, durationMs - 1) / stepMs) + 1)

// The signatures of the video's samples: { stepMs, count, fine: Uint8Array[], coarse: Uint8Array[], method }.
// size: the signature size (recording-diff.js signatureSize), the same for both recordings of a comparison.
export async function sampleVideo(file, probe, { stepMs, size, durationMs, onProgress, isCancelled }) {
  const total = durationMs ?? probe.durationMs
  return probe.method === 'webcodecs'
    ? decodeSamples(probe, { stepMs, size, durationMs: total, onProgress, isCancelled })
    : seekSamples(file, { stepMs, size, durationMs: total, onProgress, isCancelled })
}

async function decodeSamples(probe, { stepMs, size, durationMs, onProgress, isCancelled }) {
  const frames = probe.track.frames
  const shown = frames.map((frame, index) => index).sort((left, right) => frames[left].timestamp - frames[right].timestamp)
  const lastMs = frames[shown.at(-1)].timestamp / 1000
  const count = countOf(Math.max(durationMs || 0, lastMs + 1), stepMs)

  // Each sample's frame: the last one shown by its time (the first before any).
  const wanted = new Map()
  let at = 0
  for (let sample = 0; sample < count; sample++) {
    const time = sample * stepMs * 1000 + 500
    while (at + 1 < shown.length && frames[shown[at + 1]].timestamp <= time) {
      at++
    }

    const timestamp = frames[shown[at]].timestamp
    wanted.set(timestamp, [...(wanted.get(timestamp) ?? []), sample])
  }

  const context = canvasOf(size)
  const fine = new Array(count)
  const coarse = new Array(count)
  let decoded = 0
  let failure = null
  const decoder = new VideoDecoder({
    output: frame => {
      try {
        const samples = wanted.get(frame.timestamp)
        if (samples && !failure) {
          const signature = draw(context, frame, size)
          for (const sample of samples) {
            fine[sample] = signature.fine
            coarse[sample] = signature.coarse
          }
        }
      } catch (error) {
        failure ??= error
      } finally {
        frame.close()
      }

      onProgress?.(++decoded / frames.length)
    },
    error: error => {
      failure ??= error
    },
  })

  try {
    decoder.configure(probe.config)
    for (const frame of frames) {
      if (failure) {
        throw failure
      }

      if (isCancelled?.()) {
        throw new Cancelled()
      }

      decoder.decode(new EncodedVideoChunk({ type: frame.key === false ? 'delta' : 'key', timestamp: frame.timestamp, data: frame.data }))
      while (decoder.decodeQueueSize > 8 && !failure) {
        await new Promise(resolve => ('ondequeue' in decoder ? decoder.addEventListener('dequeue', resolve, { once: true }) : setTimeout(resolve, 2)))
      }
    }

    await decoder.flush()
    if (failure) {
      throw failure
    }
  } finally {
    if (decoder.state !== 'closed') {
      decoder.close()
    }
  }

  return fill({ stepMs, count, fine, coarse, method: 'webcodecs' })
}

// A sample whose frame never came (a decoder that skipped it) takes the one before, or after.
function fill(samples) {
  const { fine, coarse } = samples
  const first = fine.findIndex(Boolean)
  if (first < 0) {
    throw new Error('No frame could be read.')
  }

  for (let index = 0; index < fine.length; index++) {
    if (!fine[index]) {
      const from = index < first ? first : index - 1
      fine[index] = fine[from]
      coarse[index] = coarse[from]
    }
  }

  return samples
}

function once(target, name, timeoutMs) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => {
      target.removeEventListener(name, done)
      reject(new Error(`The video did not answer (${name}).`))
    }, timeoutMs)
    const done = () => {
      clearTimeout(timer)
      resolve()
    }

    target.addEventListener(name, done, { once: true })
  })
}

async function seekSamples(file, { stepMs, size, durationMs, onProgress, isCancelled }) {
  const video = document.createElement('video')
  const url = URL.createObjectURL(file)
  video.muted = true
  video.playsInline = true
  video.preload = 'auto'
  try {
    const loaded = once(video, 'loadeddata', 20000)
    video.src = url
    await loaded
    const total = Number.isFinite(video.duration) && video.duration > 0 ? video.duration * 1000 : durationMs
    if (!total) {
      throw new Error('The video has no duration.')
    }

    const count = countOf(total, stepMs)
    const context = canvasOf(size)
    const fine = new Array(count)
    const coarse = new Array(count)
    for (let sample = 0; sample < count; sample++) {
      if (isCancelled?.()) {
        throw new Cancelled()
      }

      const seeked = once(video, 'seeked', 10000)
      video.currentTime = Math.min(sample * stepMs, total - 1) / 1000
      await seeked
      const signature = draw(context, video, size)
      fine[sample] = signature.fine
      coarse[sample] = signature.coarse
      onProgress?.((sample + 1) / count)
    }

    return fill({ stepMs, count, fine, coarse, method: 'seeking' })
  } finally {
    video.removeAttribute('src')
    video.load()
    URL.revokeObjectURL(url)
  }
}
