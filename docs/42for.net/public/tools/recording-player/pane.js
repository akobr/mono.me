// One video of the page with its captions, its object URLs, its rate and its clock. onTime(ms) is called on every frame
// while it plays and after each seek, also without a video, where a seek only moves the clock.
import { element } from './dom.js'

export function createPane(video, { onTime = () => {}, onReady = () => {}, onRate = () => {}, onState = () => {}, onError = () => {} } = {}) {
  let urls = []
  let frame = 0
  let rate = 1
  let captions = true
  let sized = false

  function objectUrl(blob) {
    const url = URL.createObjectURL(blob)
    urls.push(url)
    return url
  }

  function setCaptions() {
    for (const track of video.textTracks ?? []) {
      if (track.kind === 'captions' || track.kind === 'subtitles') {
        track.mode = captions ? 'showing' : 'hidden'
      }
    }
  }

  // A video that loads anew starts at its default rate, so the chosen one is the default too.
  function setRate(value) {
    rate = value
    video.defaultPlaybackRate = value
    video.playbackRate = value
  }

  const track = (kind, label, text) => element('track', {
    kind,
    label,
    srclang: 'en',
    // A track needs text/vtt, whatever type the browser gave the file.
    src: objectUrl(new Blob([text], { type: 'text/vtt' })),
    default: kind === 'captions',
  })

  const pane = {
    video,

    get loaded() {
      return !video.hidden && Boolean(video.src)
    },

    get timeMs() {
      return video.currentTime * 1000
    },

    get durationMs() {
      return Number.isFinite(video.duration) ? video.duration * 1000 : 0
    },

    get paused() {
      return video.paused
    },

    get rate() {
      return rate
    },

    set rate(value) {
      setRate(value > 0 ? value : 1)
    },

    get captions() {
      return captions
    },

    set captions(value) {
      captions = value
      setCaptions()
    },

    // Shows a recording: the file of its video (null hides the video), its captions and chapters as WebVTT, and the size
    // of its picture, by which the video keeps its place before it is loaded.
    open({ file = null, captions: text = null, chapters = null, size = null }) {
      pane.clear()
      sized = Boolean(size)
      video.style.aspectRatio = size ? `${size.width} / ${size.height}` : ''
      video.hidden = !file
      if (file) {
        video.src = objectUrl(file)
      }

      if (text) {
        video.append(track('captions', 'Steps and verifications', text))
      }

      if (chapters) {
        video.append(track('chapters', 'Steps', chapters))
      }

      setCaptions()
    },

    clear() {
      cancelAnimationFrame(frame)
      video.pause()
      video.removeAttribute('src')
      for (const node of video.querySelectorAll('track')) {
        node.remove()
      }

      video.load()
      for (const url of urls) {
        URL.revokeObjectURL(url)
      }

      urls = []
    },

    seek(ms) {
      const target = Math.max(0, Number(ms) || 0)
      if (pane.loaded) {
        video.currentTime = target / 1000 + 0.01
      }

      onTime(target)
    },

    toggle() {
      if (!pane.loaded) {
        return
      }

      if (video.paused) {
        // The browser refuses a play that a pause overtook, which is no error of the page.
        video.play()?.catch(() => {})
      } else {
        video.pause()
      }
    },
  }

  function follow() {
    onTime(pane.timeMs)
    if (!video.paused && !video.ended) {
      frame = requestAnimationFrame(follow)
    }
  }

  video.addEventListener('play', () => {
    cancelAnimationFrame(frame)
    frame = requestAnimationFrame(follow)
    onState()
  })
  video.addEventListener('pause', () => onState())
  video.addEventListener('ended', () => onState())
  video.addEventListener('seeked', () => onTime(pane.timeMs))
  video.addEventListener('timeupdate', () => {
    if (video.paused && pane.loaded) {
      onTime(pane.timeMs)
    }
  })
  // The video's own controls can change the rate too.
  video.addEventListener('ratechange', () => {
    if (video.playbackRate > 0 && video.playbackRate !== rate) {
      setRate(video.playbackRate)
    }

    onRate(rate)
  })
  video.addEventListener('loadedmetadata', () => {
    if (!sized && video.videoWidth > 0 && video.videoHeight > 0) {
      video.style.aspectRatio = `${video.videoWidth} / ${video.videoHeight}`
    }

    setCaptions()
    onReady()
  })
  video.addEventListener('error', () => {
    if (video.src) {
      onError()
    }
  })
  return pane
}
