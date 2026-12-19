// The comparison of two recordings: both videos (side by side or one above the other), a timeline of their differences
// on a common clock, and the way from change to change. The frames are read once (frames.js) and aligned
// (recording-diff.js); the common clock then plays both videos together, each where the alignment puts it.
// Everything stays in the browser, like the player.
import { byId, element, link } from './dom.js'
import { Cancelled, probeVideo, sampleVideo } from './frames.js'
import {
  FineThreshold,
  Tolerances,
  align,
  changeAt,
  changesOf,
  difference,
  differenceMask,
  differencesOf,
  positionOf,
  runsOf,
  sampleStepMs,
  signatureSize,
  slopesAt,
  timesAt,
  toleranceOf,
} from './recording-diff.js'
import { RepositoryUrl, linksOf, rowAt, stepsOf } from './recording-set.js'

const Sides = ['newer', 'older']
const view = byId('compare')
const pair = byId('pair')
const track = byId('difftrack')
const videos = { newer: byId('video-newer'), older: byId('video-older') }
const overlays = { newer: byId('overlay-newer'), older: byId('overlay-older') }
const badges = { newer: byId('badge-newer'), older: byId('badge-older') }
const panes = { newer: byId('pane-newer'), older: byId('pane-older') }

const Labels = {
  newer: { modified: 'Changed', new: 'New', removed: 'Not in the latest' },
  older: { modified: 'Changed', new: 'Not in the previous', removed: 'Removed' },
}

const Kinds = { new: 'New', removed: 'Removed', modified: 'Changed' }

// The view's choices, kept for the next visit.
const settings = {
  layout: 'side',
  tolerance: 'normal',
  linked: true,
  highlight: true,
  captions: true,
  ...read(),
}

function read() {
  try {
    const stored = JSON.parse(localStorage.getItem('recording-player.compare') ?? '{}')
    return {
      ...(['side', 'stacked'].includes(stored.layout) ? { layout: stored.layout } : {}),
      ...(Object.hasOwn(Tolerances, stored.tolerance) ? { tolerance: stored.tolerance } : {}),
      ...(typeof stored.linked === 'boolean' ? { linked: stored.linked } : {}),
      ...(typeof stored.highlight === 'boolean' ? { highlight: stored.highlight } : {}),
      ...(typeof stored.captions === 'boolean' ? { captions: stored.captions } : {}),
    }
  } catch {
    return {}
  }
}

function save() {
  try {
    localStorage.setItem('recording-player.compare', JSON.stringify(settings))
  } catch {
    // no storage: the choices last for the visit
  }
}

// The signatures of a video, per sample step and size, for the visit: a third recording compared with one of these
// reads only its own frames.
const signatures = new WeakMap()

function signaturesOf(file, probe, options) {
  const key = `${options.stepMs}:${options.size.drawWidth}x${options.size.drawHeight}`
  const known = signatures.get(file) ?? new Map()
  signatures.set(file, known)
  if (!known.has(key)) {
    const reading = sampleVideo(file, probe, options)
    known.set(key, reading)
    reading.catch(() => known.delete(key))
  }

  return known.get(key)
}

let token = 0
let urls = []
let shown = null
let analysis = null
let clock = { playing: false, position: 0, startPosition: 0, startedAt: 0, rate: 1 }
let frame = 0
let overlayKey = ''
let lastActive = 'newer'
let highlighted = -2

// The comparison of two recordings. Each side: { base, label, video (File), timeline, captions (Blob), date, commit }.
// options: { title, newer, older, notices, choices: { sets: [{ key, label }], newer, older } | null, onOpen(side),
// onPick(newerKey, olderKey) }.
export async function showComparison(options) {
  stopComparison()
  const mine = ++token
  shown = options
  renderHeading(options)
  renderChoices(options)
  for (const side of Sides) {
    preparePane(side, options[side])
  }

  applySettings()
  setLinked(false, { keep: true })
  renderNotice(options.notices ?? [])
  byId('diff').hidden = true
  progress('Reading the frames of both recordings…', 0)
  try {
    await analyse(options, mine)
  } catch (error) {
    if (error instanceof Cancelled || mine !== token) {
      return
    }

    progress(`The recordings could not be compared: ${error.message} Both videos still play on their own.`, null)
    setLinked(false, { keep: true })
  }
}

// Leaves the comparison: stops the videos and the reading of frames, and frees the videos.
export function stopComparison() {
  token++
  cancelAnimationFrame(frame)
  clock = { ...clock, playing: false, position: 0 }
  byId('compare-play').textContent = 'Play'
  analysis = null
  overlayKey = ''
  highlighted = -2
  for (const side of Sides) {
    const video = videos[side]
    video.pause()
    video.removeAttribute('src')
    for (const item of video.querySelectorAll('track')) {
      item.remove()
    }

    video.load()
    clearOverlay(side)
  }

  for (const url of urls) {
    URL.revokeObjectURL(url)
  }

  urls = []
}

function objectUrl(blob) {
  const url = URL.createObjectURL(blob)
  urls.push(url)
  return url
}

function when(side) {
  const started = new Date(side.timeline?.run?.startedAt ?? '')
  return Number.isNaN(started.getTime()) ? side.date ?? '' : started.toLocaleString()
}

function commitOf(side) {
  const full = side.timeline?.run?.commit
  return typeof full === 'string' && /^[0-9a-f]{7,40}$/i.test(full) ? full.toLowerCase() : side.commit ?? null
}

function renderHeading(options) {
  byId('compare-title').textContent = options.title
  document.title = `${options.title} · Comparison · Recording player`
  const chips = []
  const links = options.newer.timeline ? linksOf(options.newer.timeline) : null
  for (const item of links?.cases ?? []) {
    chips.push(link(item, 'chip case'))
  }

  const newerCommit = commitOf(options.newer)
  const olderCommit = commitOf(options.older)
  if (newerCommit && olderCommit && newerCommit !== olderCommit) {
    chips.push(link({ label: `Commits ${olderCommit.slice(0, 7)}…${newerCommit.slice(0, 7)}`, url: `${RepositoryUrl}/compare/${olderCommit}...${newerCommit}` }, 'chip'))
  }

  byId('compare-chips').replaceChildren(...chips)
}

function renderChoices(options) {
  const choices = options.choices
  byId('compare-choices').hidden = !choices
  if (!choices) {
    return
  }

  for (const side of Sides) {
    byId(`choose-${side}`).replaceChildren(...choices.sets.map(set => element('option', { value: set.key, selected: set.key === choices[side] }, set.label)))
  }
}

function renderNotice(notices) {
  const notice = byId('compare-notice')
  notice.textContent = notices.join(' ')
  notice.hidden = notices.length === 0
}

function preparePane(side, recording) {
  const outcome = recording.timeline?.outcome
  byId(`caption-${side}`).replaceChildren(
    element('strong', {}, recording.label),
    ...[when(recording), commitOf(recording)?.slice(0, 7)].filter(Boolean).map(text => [' · ', text]).flat(),
    outcome ? element('span', { class: `chip outcome ${outcome === 'Passed' ? 'passed' : 'failed'}` }, outcome) : null)

  const video = videos[side]
  const size = recording.timeline?.video?.size
  byId(`frame-${side}`).style.aspectRatio = size?.width > 0 && size?.height > 0 ? `${size.width} / ${size.height}` : ''
  video.muted = true
  video.src = objectUrl(recording.video)
  if (recording.captions) {
    video.append(element('track', { kind: 'captions', label: 'Steps and verifications', srclang: 'en', src: objectUrl(recording.captions), default: true }))
  }

  badges[side].hidden = true
  panes[side].classList.remove('waiting')
}

function progress(text, share) {
  const status = byId('compare-status')
  status.hidden = !text
  byId('compare-status-text').textContent = text ?? ''
  const bar = byId('compare-progress')
  bar.hidden = share == null
  if (share != null) {
    bar.value = share
  }
}

async function analyse(options, mine) {
  const files = { newer: options.newer.video, older: options.older.video }
  const probes = { newer: await probeVideo(files.newer), older: await probeVideo(files.older) }
  if (mine !== token) {
    throw new Cancelled()
  }

  const finite = value => (Number.isFinite(value) && value > 0 ? value : null)
  const durations = Sides.map(side => finite(probes[side].durationMs) ?? finite(Number(options[side].timeline?.video?.durationMs)))
  const frameByFrame = Sides.every(side => probes[side].method === 'webcodecs')
  const stepMs = sampleStepMs(durations, frameByFrame)
  const reference = Sides.map(side => probes[side]).find(probe => probe.width > 0) ?? { width: videos.newer.videoWidth, height: videos.newer.videoHeight }
  const size = signatureSize(reference.width, reference.height)
  const ratios = Sides.map(side => probes[side]).filter(probe => probe.width > 0).map(probe => probe.height / probe.width)
  const notices = [...(options.notices ?? [])]
  if (ratios.length === 2 && Math.abs(ratios[0] - ratios[1]) > 0.01) {
    notices.push('The two videos have different sizes: most of each frame counts as changed.')
  }

  if (!frameByFrame) {
    notices.push('This browser cannot decode the videos frame by frame (WebCodecs): the comparison seeks each sample, which takes longer.')
  }

  renderNotice(notices)
  const shares = { newer: 0, older: 0 }
  const isCancelled = () => mine !== token
  const read = side => signaturesOf(files[side], probes[side], {
    stepMs,
    size,
    durationMs: durations[Sides.indexOf(side)],
    isCancelled,
    onProgress: share => {
      shares[side] = share
      if (mine === token) {
        progress('Reading the frames of both recordings…', (shares.newer + shares.older) / 2)
      }
    },
  })
  const [newer, older] = await Promise.all([read('newer'), read('older')])
  if (mine !== token) {
    throw new Cancelled()
  }

  // A moment for the page to show the step (a timer: a hidden page runs no animation frames).
  progress('Aligning the recordings…', 1)
  await new Promise(resolve => setTimeout(resolve, 16))
  if (mine !== token) {
    throw new Cancelled()
  }

  const steps = align(older.coarse, newer.coarse)
  analysis = {
    stepMs,
    steps,
    values: differencesOf(steps, older.fine, newer.fine),
    newer,
    older,
    size,
    rows: {
      newer: options.newer.timeline ? stepsOf(options.newer.timeline) : [],
      older: options.older.timeline ? stepsOf(options.older.timeline) : [],
    },
    labels: [],
    changes: [],
  }

  applyTolerance()
  progress(null, null)
  byId('diff').hidden = false
  // Both videos played on their own while their frames were read: the comparison goes on from where the viewer is.
  setLinked(settings.linked, { keep: true })
  followAlone()
}

// The verdicts and the changes with the chosen tolerance: instant, the frames are not read again.
function applyTolerance() {
  if (!analysis) {
    return
  }

  const { labels, changes } = changesOf(analysis.steps, analysis.values, toleranceOf(settings.tolerance), analysis.stepMs)
  analysis.labels = labels
  analysis.changes = changes
  highlighted = -2
  overlayKey = ''
  renderTimeline()
  renderChanges()
  renderPosition(position())
}

const total = () => analysis?.steps.length ?? 0
const percent = index => `${(index / Math.max(1, total())) * 100}%`

function precise(ms) {
  const tenths = Math.max(0, Math.round(ms / 100))
  const seconds = Math.floor(tenths / 10)
  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}.${tenths % 10}`
}

function stepName(change) {
  const side = change.newer ? 'newer' : 'older'
  const rows = analysis.rows[side]
  const index = rowAt(rows, change[side].startMs)
  if (index < 0) {
    return null
  }

  const row = rows[index]
  return row.number != null ? `Step ${row.number} · ${row.title}` : row.title
}

function changeText(change) {
  const parts = [Kinds[change.kind]]
  if (change.newer) {
    parts.push(`latest ${precise(change.newer.startMs)}–${precise(change.newer.endMs)}`)
  }

  if (change.older) {
    parts.push(`previous ${precise(change.older.startMs)}–${precise(change.older.endMs)}`)
  }

  const step = stepName(change)
  if (step) {
    parts.push(step)
  }

  return parts.join(' · ')
}

function renderTimeline() {
  const lanes = { newer: byId('lane-newer'), older: byId('lane-older') }
  const segments = { newer: [], older: [] }
  for (const run of runsOf(analysis.labels)) {
    if (run.label === 'same') {
      continue
    }

    for (const side of Sides) {
      const absent = (side === 'newer' && run.label === 'removed') || (side === 'older' && run.label === 'new')
      const segment = element('span', { class: `segment ${absent ? 'absent' : run.label}` })
      segment.style.left = percent(run.start)
      segment.style.width = `max(2px, ${((run.end - run.start) / total()) * 100}%)`
      segments[side].push(segment)
    }
  }

  for (const side of Sides) {
    const ticks = analysis.rows[side].filter(row => row.key !== 'preparation').map(row => {
      const tick = element('span', { class: 'tick', title: `${row.number != null ? `Step ${row.number} · ` : ''}${row.title}` })
      tick.style.left = percent(positionOf(analysis.steps, side, row.startMs, analysis.stepMs))
      return tick
    })
    lanes[side].replaceChildren(...segments[side], ...ticks)
  }

  byId('change-hits').replaceChildren(...analysis.changes.map((change, index) => {
    const hit = element('button', {
      type: 'button',
      class: `hit ${change.kind}`,
      tabindex: -1,
      title: `Change ${index + 1}: ${changeText(change)}`,
      'aria-label': `Change ${index + 1}: ${changeText(change)}`,
      'data-change': index,
      onclick: event => {
        event.stopPropagation()
        goToChange(index)
      },
    })
    hit.style.left = percent(change.start)
    hit.style.width = `max(6px, ${((change.end - change.start) / total()) * 100}%)`
    return hit
  }))

  track.setAttribute('aria-valuemax', String(Math.max(0, total() - 1)))
}

function renderChanges() {
  const count = analysis.changes.length
  byId('changes-title').textContent = count === 0
    ? `No change with the ${Tolerances[settings.tolerance].label.toLowerCase()} tolerance.`
    : `${count} change${count === 1 ? '' : 's'} with the ${Tolerances[settings.tolerance].label.toLowerCase()} tolerance`
  byId('changes').replaceChildren(...analysis.changes.map((change, index) => element('li', { class: `change ${change.kind}`, 'data-change': index },
    element('button', { type: 'button', onclick: () => goToChange(index) },
      element('span', { class: 'number' }, index + 1),
      element('span', { class: `kind ${change.kind}` }, Kinds[change.kind]),
      element('span', { class: 'text' }, changeText(change).split(' · ').slice(1).join(' · '))))))
}

// The position on the common clock (a step index, fractional while playing).
function position() {
  if (!analysis) {
    return 0
  }

  if (!clock.playing) {
    return clock.position
  }

  const moved = ((performance.now() - clock.startedAt) / analysis.stepMs) * clock.rate
  return Math.min(total() - 1, clock.startPosition + moved)
}

function renderPosition(at) {
  if (!analysis) {
    return
  }

  const index = Math.min(total() - 1, Math.max(0, Math.floor(at)))
  byId('diff-playhead').style.left = percent(at)
  const times = timesAt(analysis.steps, at, analysis.stepMs)
  const newerTotal = analysis.newer.count * analysis.stepMs
  const olderTotal = analysis.older.count * analysis.stepMs
  byId('compare-time').textContent = `Latest ${precise(times.newerMs)} / ${precise(newerTotal)} · Previous ${precise(times.olderMs)} / ${precise(olderTotal)}`
  track.setAttribute('aria-valuenow', String(index))
  track.setAttribute('aria-valuetext', `Latest ${precise(times.newerMs)}, previous ${precise(times.olderMs)}`)

  const label = analysis.labels[index] ?? 'same'
  for (const side of Sides) {
    const text = Labels[side][label]
    badges[side].hidden = !text
    badges[side].textContent = text ?? ''
    badges[side].className = `badge ${side === 'newer' && label === 'removed' ? 'absent' : side === 'older' && label === 'new' ? 'absent' : label}`
    panes[side].classList.toggle('waiting', (side === 'newer' && label === 'removed') || (side === 'older' && label === 'new'))
  }

  renderCurrentChange(at)
  renderOverlays()
}

function renderCurrentChange(at) {
  const { changes } = analysis
  const { at: inside, next } = changeAt(changes, Math.floor(at))
  const before = inside >= 0 ? inside - 1 : next - 1
  byId('change-prev').disabled = before < 0 && !(inside >= 0 && at - changes[inside].start >= 1)
  byId('change-next').disabled = (inside >= 0 ? inside + 1 : next) >= changes.length
  byId('change-label').textContent = changes.length === 0
    ? 'No change'
    : inside >= 0
      ? `Change ${inside + 1} of ${changes.length} · ${changeText(changes[inside])}`
      : `${changes.length} change${changes.length === 1 ? '' : 's'} · ${next < changes.length ? `the next at latest ${precise(changes[next].newerAtMs)}` : 'none after this'}`

  if (inside === highlighted) {
    return
  }

  highlighted = inside
  for (const node of view.querySelectorAll('[data-change].current')) {
    node.classList.remove('current')
  }

  if (inside >= 0) {
    for (const node of view.querySelectorAll(`[data-change="${inside}"]`)) {
      node.classList.add('current')
    }

    const item = byId('changes').querySelector(`li[data-change="${inside}"]`)
    const list = byId('changes')
    if (item && list.scrollHeight > list.clientHeight + 1) {
      const top = item.offsetTop - list.offsetTop
      if (top < list.scrollTop || top + item.offsetHeight > list.scrollTop + list.clientHeight) {
        list.scrollTo({ top: Math.max(0, top - 8), behavior: 'smooth' })
      }
    }
  }
}

// The differences of the two frames on screen, tinted over both videos, when they differ by more than the tolerance.
function renderOverlays() {
  const samples = Sides.map(side => Math.min(analysis[side].count - 1, Math.max(0, Math.round((videos[side].currentTime * 1000) / analysis.stepMs))))
  const key = `${settings.highlight}:${settings.tolerance}:${samples.join(':')}`
  if (key === overlayKey) {
    return
  }

  overlayKey = key
  const [newerSample, olderSample] = samples
  const newer = analysis.newer.fine[newerSample]
  const older = analysis.older.fine[olderSample]
  if (!settings.highlight || !newer || !older || difference(older, newer, FineThreshold) <= toleranceOf(settings.tolerance).share) {
    clearOverlay('newer')
    clearOverlay('older')
    return
  }

  const mask = differenceMask(older, newer)
  const { fineWidth: width, fineHeight: height } = analysis.size
  for (const side of Sides) {
    const canvas = overlays[side]
    canvas.width = width
    canvas.height = height
    const context = canvas.getContext('2d')
    const image = context.createImageData(width, height)
    for (let y = 0; y < height; y++) {
      for (let x = 0; x < width; x++) {
        let near = 0
        for (let dy = -1; dy <= 1 && !near; dy++) {
          for (let dx = -1; dx <= 1 && !near; dx++) {
            const nx = x + dx
            const ny = y + dy
            near = nx >= 0 && ny >= 0 && nx < width && ny < height && mask[ny * width + nx] ? 1 : 0
          }
        }

        if (near) {
          const at = 4 * (y * width + x)
          image.data[at] = 255
          image.data[at + 1] = 176
          image.data[at + 2] = 0
          image.data[at + 3] = mask[y * width + x] ? 150 : 80
        }
      }
    }

    context.putImageData(image, 0, 0)
    canvas.hidden = false
  }
}

function clearOverlay(side) {
  const canvas = overlays[side]
  canvas.getContext('2d').clearRect(0, 0, canvas.width, canvas.height)
  canvas.hidden = true
}

// Playing together: the common clock drives both videos, each at its own pace where the alignment puts it.
function follow(at, exact) {
  const times = timesAt(analysis.steps, at, analysis.stepMs)
  const slopes = slopesAt(analysis.steps, at)
  drive(videos.newer, times.newerMs / 1000, slopes.newer, exact)
  drive(videos.older, times.olderMs / 1000, slopes.older, exact)
}

function drive(video, target, slope, exact) {
  if (video.readyState < 1) {
    return
  }

  const drift = target - video.currentTime
  if (!clock.playing || slope < 0.2) {
    if (!video.paused) {
      video.pause()
    }

    // A seek asked for (exact) always goes; a correction waits for the seek before it.
    if (exact || (Math.abs(drift) > 0.04 && !video.seeking)) {
      video.currentTime = Math.max(0, target)
    }

    return
  }

  if (exact || (Math.abs(drift) > 0.6 && !video.seeking)) {
    video.currentTime = Math.max(0, target)
  }

  const rate = Math.min(4, Math.max(0.1, clock.rate * slope * (1 + Math.max(-0.5, Math.min(0.5, drift * 2)))))
  if (Math.abs(video.playbackRate - rate) > 0.02) {
    video.playbackRate = rate
  }

  if (video.paused) {
    video.play().catch(() => {})
  }
}

function tick() {
  if (!clock.playing || !analysis) {
    return
  }

  const at = position()
  if (at >= total() - 1) {
    pause()
    return
  }

  follow(at, false)
  renderPosition(at)
  frame = requestAnimationFrame(tick)
}

function play() {
  if (!analysis || !settings.linked) {
    const active = videos[lastActive]
    if (active.paused) {
      active.play().catch(() => {})
    } else {
      active.pause()
    }

    return
  }

  const at = clock.position >= total() - 1 ? 0 : clock.position
  clock = { ...clock, playing: true, startPosition: at, startedAt: performance.now(), rate: Number(byId('compare-speed').value) || 1 }
  byId('compare-play').textContent = 'Pause'
  cancelAnimationFrame(frame)
  frame = requestAnimationFrame(tick)
}

function pause() {
  const at = position()
  clock = { ...clock, playing: false, position: at }
  cancelAnimationFrame(frame)
  byId('compare-play').textContent = 'Play'
  for (const side of Sides) {
    videos[side].pause()
  }

  if (analysis) {
    follow(at, true)
    renderPosition(at)
  }
}

function toggle() {
  if (settings.linked && analysis) {
    if (clock.playing) {
      pause()
    } else {
      play()
    }
  } else {
    play()
  }
}

function seekTo(at) {
  if (!analysis) {
    return
  }

  const target = Math.min(total() - 1, Math.max(0, at))
  if (settings.linked) {
    clock = { ...clock, position: target, startPosition: target, startedAt: performance.now() }
    follow(target, true)
  } else {
    const times = timesAt(analysis.steps, target, analysis.stepMs)
    videos.newer.currentTime = times.newerMs / 1000
    videos.older.currentTime = times.olderMs / 1000
    clock = { ...clock, position: target }
  }

  overlayKey = ''
  renderPosition(target)
}

function goToChange(index) {
  const change = analysis?.changes[index]
  if (change) {
    seekTo(change.start)
  }
}

function moveChange(direction) {
  if (!analysis || analysis.changes.length === 0) {
    return
  }

  const at = position()
  const { at: inside, next } = changeAt(analysis.changes, Math.floor(at))
  if (direction > 0) {
    goToChange(inside >= 0 ? inside + 1 : next)
  } else if (inside >= 0 && at - analysis.changes[inside].start >= 1) {
    goToChange(inside)
  } else {
    goToChange((inside >= 0 ? inside : next) - 1)
  }
}

function stepFrame(direction) {
  if (!analysis) {
    return
  }

  if (clock.playing) {
    pause()
  }

  seekTo(Math.round(position()) + direction)
}

// Each video on its own: its own controls; a click on the timeline still seeks both, and the timeline follows the
// video that played last.
function setLinked(linked, { keep } = {}) {
  if (!keep) {
    settings.linked = linked
    save()
  }

  byId('linked').checked = settings.linked
  byId('linked').disabled = !analysis
  const together = linked && Boolean(analysis)
  if (clock.playing && !together) {
    pause()
  }

  for (const side of Sides) {
    videos[side].controls = !together
    videos[side].playbackRate = 1
  }

  byId('compare-play').hidden = !together
  byId('compare-speed-label').hidden = !together
  if (together) {
    seekTo(positionOf(analysis.steps, lastActive, videos[lastActive].currentTime * 1000, analysis.stepMs))
  }
}

function followAlone() {
  if (!analysis || settings.linked) {
    return
  }

  const video = videos[lastActive]
  const at = positionOf(analysis.steps, lastActive, video.currentTime * 1000, analysis.stepMs)
  clock = { ...clock, position: at }
  renderPosition(at)
  if (Sides.some(side => !videos[side].paused)) {
    cancelAnimationFrame(frame)
    frame = requestAnimationFrame(followAlone)
  }
}

function applySettings() {
  pair.className = `pair ${settings.layout}`
  for (const button of view.querySelectorAll('[data-layout]')) {
    const chosen = button.dataset.layout === settings.layout
    button.setAttribute('aria-checked', String(chosen))
    button.tabIndex = chosen ? 0 : -1
  }

  byId('tolerance').value = settings.tolerance
  byId('linked').checked = settings.linked
  byId('highlight').checked = settings.highlight
  byId('compare-captions').checked = settings.captions
  setCaptions()
}

function setCaptions() {
  for (const side of Sides) {
    for (const textTrack of videos[side].textTracks) {
      if (textTrack.kind === 'captions' || textTrack.kind === 'subtitles') {
        textTrack.mode = settings.captions ? 'showing' : 'hidden'
      }
    }
  }
}

function setLayout(layout) {
  settings.layout = layout
  save()
  applySettings()
}

// The keys of the comparison: Space plays or pauses, N and P move between changes, "," and "." step one sample.
export function compareKeydown(event) {
  if (view.hidden) {
    return false
  }

  const key = event.key.toLowerCase()
  if (key === 'n') {
    moveChange(1)
  } else if (key === 'p') {
    moveChange(-1)
  } else if (key === ',' || key === '.') {
    stepFrame(key === '.' ? 1 : -1)
  } else if (key === ' ' && !Sides.some(side => event.target === videos[side]) && !event.target.closest?.('button, a, summary, [role="slider"]')) {
    event.preventDefault()
    toggle()
  } else {
    return false
  }

  return true
}

// The controls.
for (const button of view.querySelectorAll('[data-layout]')) {
  button.addEventListener('click', () => setLayout(button.dataset.layout))
  button.addEventListener('keydown', event => {
    if (['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(event.key)) {
      event.preventDefault()
      const next = settings.layout === 'side' ? 'stacked' : 'side'
      setLayout(next)
      view.querySelector(`[data-layout="${next}"]`).focus()
    }
  })
}

byId('tolerance').replaceChildren(...Object.entries(Tolerances).map(([name, tolerance]) => element('option', { value: name },
  `${tolerance.label}: ${tolerance.share * 100} % of the picture, ${tolerance.shortestMs / 1000} s`)))
byId('tolerance').addEventListener('change', event => {
  settings.tolerance = Object.hasOwn(Tolerances, event.target.value) ? event.target.value : 'normal'
  save()
  applyTolerance()
})
byId('linked').addEventListener('change', event => setLinked(event.target.checked))
byId('highlight').addEventListener('change', event => {
  settings.highlight = event.target.checked
  save()
  overlayKey = ''
  if (analysis) {
    renderOverlays()
  }
})
byId('compare-captions').addEventListener('change', event => {
  settings.captions = event.target.checked
  save()
  setCaptions()
})
byId('compare-play').addEventListener('click', toggle)
byId('compare-speed').addEventListener('change', event => {
  if (clock.playing) {
    const at = position()
    clock = { ...clock, startPosition: at, startedAt: performance.now(), rate: Number(event.target.value) || 1 }
  } else {
    clock = { ...clock, rate: Number(event.target.value) || 1 }
  }
})
byId('change-prev').addEventListener('click', () => moveChange(-1))
byId('change-next').addEventListener('click', () => moveChange(1))
for (const side of Sides) {
  byId(`open-${side}`).addEventListener('click', () => shown?.onOpen?.(side))
  byId(`choose-${side}`).addEventListener('change', () => {
    const newer = byId('choose-newer').value
    const older = byId('choose-older').value
    if (newer !== older) {
      shown?.onPick?.(newer, older)
    }
  })

  const video = videos[side]
  video.addEventListener('play', () => {
    if (!settings.linked || !analysis) {
      lastActive = side
      cancelAnimationFrame(frame)
      frame = requestAnimationFrame(followAlone)
    }
  })
  video.addEventListener('seeked', () => {
    if (!settings.linked || !analysis) {
      if (!clock.playing && document.activeElement === video) {
        lastActive = side
      }

      followAlone()
    } else if (!clock.playing) {
      renderOverlays()
    }
  })
  video.addEventListener('loadedmetadata', () => {
    if (!byId(`frame-${side}`).style.aspectRatio && video.videoWidth > 0) {
      byId(`frame-${side}`).style.aspectRatio = `${video.videoWidth} / ${video.videoHeight}`
    }

    setCaptions()
  })
  byId(`frame-${side}`).addEventListener('click', event => {
    if (settings.linked && analysis && event.target !== video) {
      toggle()
    }
  })
  video.addEventListener('click', () => {
    if (settings.linked && analysis) {
      toggle()
    }
  })
}

// The timeline: a click seeks (into a change: to its start), the arrows step, Home and End go to the ends.
track.addEventListener('click', event => {
  if (!analysis) {
    return
  }

  const box = track.getBoundingClientRect()
  seekTo(Math.floor(((event.clientX - box.left) / box.width) * total()))
})
track.addEventListener('keydown', event => {
  if (!analysis) {
    return
  }

  const second = Math.max(1, Math.round(1000 / analysis.stepMs))
  const moves = { ArrowLeft: -1, ArrowRight: 1, PageDown: -second * 5, PageUp: second * 5 }
  if (event.key in moves) {
    event.preventDefault()
    if (clock.playing) {
      pause()
    }

    seekTo(Math.round(position()) + moves[event.key])
  } else if (event.key === 'Home' || event.key === 'End') {
    event.preventDefault()
    seekTo(event.key === 'Home' ? 0 : total() - 1)
  }
})
