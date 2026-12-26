// Two videos of the page under the one clock of a comparison (compare-clock.js), or each on its own. Together the clock
// drives them, each at the pace and the time that it gives; on their own each has the browser's controls, and the clock
// follows the one that was used last.
import { createClock, Sides } from './compare-clock.js'
import { createPane } from './pane.js'

// Below this pace a video is moved picture by picture, because browsers play no slower than about 0.06.
const SlowestRate = 0.2

// The time between two pictures of a recording (25 a second).
export const FrameMs = 40

// A page that was in the background gives its first tick late; the clock does not jump for it.
const LongestTickMs = 250

const clamp = (value, least, most) => Math.min(most, Math.max(least, value))

// videos are the two elements by their side. onPosition(position) is called on each tick and after each seek, onState()
// when it starts or stops, onLength() when the length of a video is known, onError(side) for one that cannot be played.
export function createDuet(videos, { onPosition = () => {}, onPicture = () => {}, onState = () => {}, onLength = () => {}, onError = () => {} } = {}) {
  let clock = createClock([], { older: 0, newer: 0 })
  let position = 0
  let playing = false
  let together = true
  let rate = 1
  let frame = 0
  let last = 0
  let used = 'newer'
  // The times to which the page itself moved the videos while each is on its own: no move of the viewer.
  const placed = { older: null, newer: null }

  const panes = Object.fromEntries(Sides.map(side => [side, createPane(videos[side], {
    onTime(ms) {
      onPicture(side, ms)
      if (together || (placed[side] !== null && videos[side].paused && Math.abs(ms - placed[side]) < FrameMs)) {
        return
      }

      placed[side] = null
      if (side === used) {
        position = clock.positionOf(side, ms)
        onPosition(position)
      }
    },
    onReady() {
      onLength(side)
      place()
    },
    onState() {
      if (!together) {
        used = videos[side].paused ? used : side
        onState()
      }
    },
    onError: () => onError(side),
  })]))

  function drive(side, target, pace, exact) {
    const video = videos[side]
    if (!panes[side].loaded || video.readyState < 1) {
      return
    }

    const time = clamp(target / 1000, 0, Number.isFinite(video.duration) ? video.duration : target / 1000)
    const drift = time - video.currentTime
    if (!playing || pace < SlowestRate || time >= video.duration) {
      if (!video.paused) {
        video.pause()
      }

      // A seek that was asked for always goes; a correction waits for the seek before it.
      if (exact || (Math.abs(drift) * 1000 > FrameMs && !video.seeking)) {
        video.currentTime = time
      }

      return
    }

    if (exact || (Math.abs(drift) > 0.6 && !video.seeking)) {
      video.currentTime = time
    }

    const wanted = clamp(rate * pace * (1 + clamp(drift * 2, -0.5, 0.5)), 0.1, 8)
    if (Math.abs(video.playbackRate - wanted) > 0.02) {
      video.playbackRate = wanted
    }

    if (video.paused) {
      video.play().catch(() => {})
    }
  }

  // Puts both videos where the position is.
  function place(exact = true) {
    const times = clock.timesAt(position)
    if (together) {
      const paces = clock.ratesAt(position)
      for (const side of Sides) {
        drive(side, times[side], paces[side], exact)
      }
    } else if (exact) {
      for (const side of Sides) {
        if (panes[side].loaded && videos[side].readyState >= 1) {
          placed[side] = Math.min(times[side], panes[side].durationMs || times[side])
          videos[side].currentTime = placed[side] / 1000
        }
      }
    }
  }

  function tick(now) {
    if (!playing) {
      return
    }

    position = Math.min(clock.length, position + clamp(now - last, 0, LongestTickMs) * rate)
    last = now
    if (position >= clock.length) {
      duet.pause()
      return
    }

    place(false)
    onPosition(position)
    frame = requestAnimationFrame(tick)
  }

  const duet = {
    panes,

    get position() {
      return position
    },

    get playing() {
      return playing || (!together && Sides.some(side => !videos[side].paused))
    },

    // Another clock, such as that of other recordings: from its start, or from where the old one was.
    use(next, { keep = false } = {}) {
      const times = clock.timesAt(position)
      clock = next
      position = keep ? clock.positionOf(used, times[used]) : 0
    },

    seek(to) {
      position = clamp(to, 0, clock.length)
      last = performance.now()
      place()
      onPosition(position)
    },

    play() {
      if (!together) {
        const pane = panes[panes[used].loaded ? used : Sides.find(side => panes[side].loaded) ?? used]
        if (pane.paused) {
          pane.toggle()
        }

        return
      }

      if (playing || clock.length === 0) {
        return
      }

      playing = true
      position = position >= clock.length ? 0 : position
      last = performance.now()
      place()
      cancelAnimationFrame(frame)
      frame = requestAnimationFrame(tick)
      onState()
    },

    pause() {
      const was = duet.playing
      playing = false
      cancelAnimationFrame(frame)
      for (const side of Sides) {
        videos[side].pause()
      }

      if (was) {
        if (together) {
          place()
          onPosition(position)
        }

        onState()
      }
    },

    toggle() {
      duet.playing ? duet.pause() : duet.play()
    },

    // One picture on (1) or back (-1).
    step(direction) {
      duet.pause()
      duet.seek(position + direction * FrameMs)
    },

    get rate() {
      return rate
    },

    set rate(value) {
      rate = value > 0 ? value : 1
      if (!together) {
        for (const side of Sides) {
          panes[side].rate = rate
        }
      }
    },

    get together() {
      return together
    },

    // Together under the clock, or each on its own with the browser's controls.
    set together(value) {
      if (value !== together) {
        duet.pause()
      }

      together = value
      for (const side of Sides) {
        videos[side].controls = !together
        panes[side].rate = together ? 1 : rate
      }

      place()
    },

    // Leaves both recordings, without a call back.
    clear() {
      playing = false
      cancelAnimationFrame(frame)
      for (const side of Sides) {
        placed[side] = null
        panes[side].clear()
      }

      clock = createClock([], { older: 0, newer: 0 })
      position = 0
      used = 'newer'
    },
  }

  document.addEventListener('visibilitychange', () => {
    if (document.hidden && together) {
      duet.pause()
    }
  })
  return duet
}
