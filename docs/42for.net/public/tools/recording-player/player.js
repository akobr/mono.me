// The recording player's page: takes the files of a recording set from a file picker or a drop (files or folders),
// plays the video with its captions, lists the steps with their expected results and verifications, shows the QA
// review of the recording, and follows the video. It also compares two recordings (compare.js). Everything stays in the
// browser: files become blob: URLs, and the page's CSP allows no connection. Where the local helper serves the page, it
// opens recordings from Testiny, also by a link in the URL's fragment (#2SP/TC-181, #2SP/TC-181/compare).
import { compareKeydown, showComparison, stopComparison } from './compare.js'
import { byId, element, link } from './dom.js'
import {
  CaseVerdicts,
  StepVerdicts,
  chaptersOf,
  countsText,
  detailsOf,
  formatTime,
  groupFiles,
  humanize,
  linkOf,
  linksOf,
  parseLink,
  parseVtt,
  partsOf,
  readReview,
  readTimeline,
  reviewOf,
  rowAt,
  setKeyOf,
  srtToVtt,
  stepsOf,
} from './recording-set.js'

const views = { empty: byId('empty'), chooser: byId('chooser'), player: byId('player'), compare: byId('compare') }
const video = byId('video')
const list = byId('steps')
const strip = byId('strip')
const picker = byId('files')

// Folders of a dropped run: deep enough for <run>/<class>/<method>/attempt-n, bounded for a wrong drop.
const MaxDepth = 5
const MaxFiles = 5000

let urls = []
let loading = 0
// The newest search or case selection of Testiny: an older one's answer is dropped.
let discovering = 0
let rows = []
let current = -1
let durationMs = 0
let playhead = null
let frame = 0

// What the helper found on Testiny: the projects its key may read, the case whose recordings the panel lists (with
// when they were read), and the set the player shows (null for files from this computer).
const testiny = { projects: [], context: null, current: null }

function show(name) {
  if (name !== 'compare' && !views.compare.hidden) {
    stopComparison()
  }

  for (const [key, node] of Object.entries(views)) {
    node.hidden = key !== name
  }

  if (name === 'empty') {
    document.title = 'Recording player · 42for.net'
  }

  byId('open').hidden = name === 'empty'
  byId('to-testiny').hidden = name === 'empty' || byId('testiny').hidden
  byId('to-compare').hidden = name !== 'player' || !olderThanCurrent()
  byId('copy-link').hidden = (name !== 'player' && name !== 'compare') || !parseLink(location.hash)
}

// The fragment without a link, for what does not come from Testiny (a new history entry, so Back returns to the link).
function leaveLink() {
  testiny.current = null
  if (location.hash) {
    history.pushState(null, '', location.pathname + location.search)
  }
}

function objectUrl(blob) {
  const url = URL.createObjectURL(blob)
  urls.push(url)
  return url
}

function reset() {
  cancelAnimationFrame(frame)
  video.pause()
  video.removeAttribute('src')
  for (const track of video.querySelectorAll('track')) {
    track.remove()
  }

  video.load()
  for (const url of urls) {
    URL.revokeObjectURL(url)
  }

  urls = []
  rows = []
  current = -1
  durationMs = 0
  playhead = null
}

// The side panel: the steps, the QA review, or the log of a terminal recording.
function showTab(name) {
  for (const tab of ['steps', 'review', 'log']) {
    byId(tab).hidden = tab !== name
    byId(`tab-${tab}`).setAttribute('aria-selected', String(tab === name))
    // Only the selected tab is in the tab order; the arrow keys move between the tabs shown.
    byId(`tab-${tab}`).tabIndex = tab === name ? 0 : -1
  }
}

const tabs = ['steps', 'review', 'log']

function moveTab(event, name) {
  const direction = { ArrowLeft: -1, ArrowRight: 1 }[event.key]
  if (!direction) {
    return
  }

  event.preventDefault()
  const shown = tabs.filter(tab => !byId(`tab-${tab}`).hidden)
  const next = shown[(shown.indexOf(name) + direction + shown.length) % shown.length]
  showTab(next)
  byId(`tab-${next}`).focus()
}

function problem(text) {
  const node = byId('problem')
  node.textContent = text
  node.hidden = !text
}

async function open(items) {
  loading++
  problem('')
  const sets = groupFiles(items)
  if (sets.length === 0) {
    reset()
    show('empty')
    problem('None of the files is part of a recording: drop its .webm, .vtt, .srt or .timeline.json.')
    return
  }

  if (sets.length === 1) {
    await load(sets[0])
    return
  }

  reset()
  byId('sets').replaceChildren(...sets.map(set => element('li', {},
    element('button', { type: 'button', class: 'set', onclick: () => load(set) },
      element('span', { class: 'base' }, set.base),
      element('span', { class: 'parts' }, partsOf(set))))))
  renderChooserCompare(sets)
  show('chooser')
}

class Overtaken extends Error {}

// A later open or load wins: a load that was overtaken while it read its files stops.
async function load(set) {
  const token = ++loading
  reset()
  const notices = []
  // A read that ends after a later selection, read or failed, is overtaken: its error is not this load's.
  const read = async item => {
    try {
      const text = await item.file.text()
      if (token !== loading) {
        throw new Overtaken()
      }

      return text
    } catch (error) {
      throw token !== loading ? new Overtaken() : error
    }
  }

  let timeline = null
  if (set.timeline) {
    try {
      timeline = readTimeline(await read(set.timeline))
    } catch (error) {
      if (error instanceof Overtaken) {
        return
      }

      notices.push(`${set.timeline.name}: ${error.message}`)
    }
  }

  let review = null
  if (set.review) {
    try {
      review = reviewOf(readReview(await read(set.review)))
    } catch (error) {
      if (error instanceof Overtaken) {
        return
      }

      notices.push(`${set.review.name}: ${error.message}`)
    }
  }

  try {
    await present(set, timeline, review, notices, read)
  } catch (error) {
    if (!(error instanceof Overtaken)) {
      throw error
    }
  }
}

async function present(set, timeline, review, notices, read) {
  if (timeline) {
    rows = stepsOf(timeline)
    durationMs = Number(timeline.video?.durationMs) || 0
  } else if (set.chapters) {
    rows = chaptersOf(parseVtt(await read(set.chapters)))
    notices.push('No timeline: the steps show without their expected results and verifications.')
  } else {
    notices.push('No timeline or chapters: the video plays without its steps.')
  }

  const size = timeline?.video?.size
  video.style.aspectRatio = size?.width > 0 && size?.height > 0 ? `${size.width} / ${size.height}` : ''
  if (set.video) {
    video.hidden = false
    video.src = objectUrl(set.video.file)
  } else {
    video.hidden = true
    notices.push('No video: the steps and verifications only.')
  }

  // A track needs text/vtt, whatever type the browser gave the file.
  let captions = null
  if (set.captions) {
    captions = new Blob([await read(set.captions)], { type: 'text/vtt' })
  } else if (set.srt) {
    captions = new Blob([srtToVtt(await read(set.srt))], { type: 'text/vtt' })
  }

  if (captions) {
    video.append(element('track', { kind: 'captions', label: 'Steps and verifications', srclang: 'en', src: objectUrl(captions), default: true }))
  }

  if (set.chapters) {
    video.append(element('track', { kind: 'chapters', label: 'Steps', srclang: 'en', src: objectUrl(new Blob([await read(set.chapters)], { type: 'text/vtt' })) }))
  }

  byId('captions').disabled = !captions
  setCaptions()

  renderHeading(set, timeline)
  renderSteps(Boolean(timeline))
  renderStrip()
  renderDetails(timeline)
  renderReview(review)
  byId('tab-review').hidden = !review
  byId('log').textContent = set.log ? await read(set.log) : ''
  byId('tab-log').hidden = !set.log
  showTab('steps')

  const notice = byId('notice')
  notice.textContent = notices.join(' ')
  notice.hidden = notices.length === 0
  show('player')
  highlight(0)
}

function renderHeading(set, timeline) {
  const test = timeline?.test ?? {}
  const links = timeline ? linksOf(timeline) : null
  const caseTitle = links?.cases.find(item => item.title)?.title
  const title = caseTitle ?? (test.method ? humanize(test.method) : set.base)
  byId('title').textContent = title
  document.title = `${title} · Recording player`

  const className = typeof test.class === 'string' ? test.class.split('.').pop() : ''
  byId('subtitle').textContent = className && test.method ? `${className}.${test.method}` : ''

  const chips = []
  if (timeline) {
    const failed = timeline.outcome && timeline.outcome !== 'Passed'
    chips.push(element('span', { class: `chip outcome ${failed ? 'failed' : 'passed'}` }, timeline.outcome ?? 'Unknown'))
    for (const item of links.cases) {
      const chip = link(item, 'chip case')
      if (item.title) {
        chip.title = item.title
      }

      chips.push(chip)
    }

    if (links.source) {
      chips.push(link(links.source, 'chip'))
    }

    if (links.commit) {
      chips.push(link({ ...links.commit, label: `Commit ${links.commit.label}` }, 'chip'))
    }

    if (links.pullRequest) {
      chips.push(link({ ...links.pullRequest, label: `Pull request ${links.pullRequest.label}` }, 'chip'))
    }

    const recorded = new Date(timeline.run?.startedAt ?? '')
    if (!Number.isNaN(recorded.getTime())) {
      chips.push(element('span', { class: 'chip quiet' }, `Recorded ${recorded.toLocaleString()}`))
    }
  }

  byId('chips').replaceChildren(...chips)
}

const isVerification = event => event.isVerification ?? event.kind === 'verification'

function eventItem(event) {
  const verification = isVerification(event)
  const passed = event.passed !== false
  const mark = verification ? (passed ? '✔' : '✘') : (passed ? '›' : '✘')
  return element('li', { class: `event ${verification ? 'verification' : 'action'} ${passed ? 'passed' : 'failed'}` },
    element('button', { type: 'button', onclick: () => seek(event.startMs) },
      element('span', { class: 'mark', 'aria-hidden': 'true' }, mark),
      element('span', { class: 'text' }, event.because || event.text || event.name || ''),
      element('time', {}, formatTime(event.startMs))),
    event.because && event.text ? element('p', { class: 'generated' }, event.text) : null,
    event.error ? element('pre', { class: 'error' }, event.error) : null)
}

function renderSteps(withTimeline) {
  list.replaceChildren(...rows.map((row, index) => {
    const outcome = row.outcome === 'Failed' ? 'failed' : row.outcome === 'Passed' ? 'passed' : ''
    const verifications = row.events.filter(isVerification)
    const actions = row.events.length - verifications.length
    const label = row.number != null ? `Step ${row.number}: ${row.title}` : row.title
    return element('li', { class: `step ${outcome} ${row.key === 'preparation' ? 'preparation' : ''}`, 'data-index': index },
      element('button', { type: 'button', class: 'head', 'aria-label': `${label}, at ${formatTime(row.startMs)}`, onclick: () => seek(row.startMs) },
        element('span', { class: 'number' }, row.number ?? '·'),
        element('span', { class: 'name' }, row.title),
        element('time', {}, formatTime(row.startMs)),
        outcome === 'failed' ? element('span', { class: 'mark', 'aria-hidden': 'true' }, '✘') : null),
      row.expected ? element('p', { class: 'expected' }, element('span', { class: 'label' }, 'Expected'), ' ', row.expected) : null,
      withTimeline && row.key !== 'preparation' && verifications.length === 0 ? element('p', { class: 'unverified' }, 'No verification in this step.') : null,
      row.events.length > 0 ? element('ul', { class: 'events' }, row.events.map(eventItem)) : null,
      actions > 0 ? element('p', { class: 'action-count' }, `${actions} action${actions === 1 ? '' : 's'}`) : null)
  }))
  list.classList.toggle('with-actions', byId('actions').checked)
}

// The QA review: per case its verdict, counts and summary, then each step with its verdict, what it promises, the
// verifications that back it, the gaps and the checks. A step's head seeks the video to that step. The reviewer's words
// are data: they go in as text only.
function renderReview(review) {
  const panel = byId('review')
  if (!review) {
    panel.replaceChildren()
    return
  }

  const by = review.reviewer
    ? element('p', { class: 'review-by' }, `Reviewed by ${review.reviewer.model}. A model's review: read it as a pointer, not a verdict.`)
    : element('p', { class: 'review-by' }, `Checks only, no model reviewed the steps${review.error ? `: ${review.error}` : '.'}`)

  const cases = review.cases.map(item => element('section', { class: 'review-case' },
    element('h3', {},
      element('span', { class: `verdict case ${item.verdict}` }, CaseVerdicts[item.verdict]),
      ' ',
      review.cases.length > 1 || item.title ? `TC-${item.id}${item.title ? ` · ${item.title}` : ''}` : ''),
    element('p', { class: 'review-counts' }, countsText(item.counts)),
    item.summary ? element('p', { class: 'review-summary' }, item.summary) : null,
    item.error ? element('p', { class: 'review-error' }, item.error) : null,
    element('ol', { class: 'review-steps' }, item.steps.map(step => element('li', { class: `review-step ${step.verdict}` },
      element('button', { type: 'button', class: 'head', 'aria-label': `Step ${step.number}: ${step.action}, ${StepVerdicts[step.verdict]}`, onclick: () => seekStep(step.number) },
        element('span', { class: 'number' }, step.number),
        element('span', { class: 'name' }, step.action),
        element('span', { class: `verdict ${step.verdict}` }, StepVerdicts[step.verdict])),
      step.expected ? element('p', { class: 'expected' }, element('span', { class: 'label' }, 'Expected'), ' ', step.expected) : null,
      findings('evidence', '✔', step.evidence),
      findings('gaps', '⚠', step.gaps),
      findings('checks', '·', step.checks)))),
    item.extraSteps.length > 0 ? element('p', { class: 'review-extra' }, `Test steps of no case step: ${item.extraSteps.join(', ')}.`) : null))

  panel.replaceChildren(by, ...cases)
}

function findings(kind, mark, items) {
  return items.length === 0
    ? null
    : element('ul', { class: `findings ${kind}` }, items.map(item => element('li', {}, element('span', { class: 'mark', 'aria-hidden': 'true' }, mark), ' ', item)))
}

// The first row that narrates the case step (not one that only shows the same index).
function seekStep(number) {
  const row = rows.find(item => item.caseStep === number)
  if (row) {
    seek(row.startMs)
  }
}

function totalMs() {
  return durationMs || (rows.length > 0 ? rows[rows.length - 1].endMs : 0)
}

function renderStrip() {
  const total = totalMs()
  strip.replaceChildren()
  strip.hidden = !total || rows.length === 0
  if (strip.hidden) {
    return
  }

  rows.forEach((row, index) => {
    const label = row.number != null ? `Step ${row.number} · ${row.title}` : row.title
    const segment = element('button', {
      type: 'button',
      class: `segment ${row.outcome === 'Failed' ? 'failed' : ''} ${row.key === 'preparation' ? 'preparation' : ''}`,
      title: `${formatTime(row.startMs)} ${label}`,
      'aria-label': `${label}, at ${formatTime(row.startMs)}`,
      'data-index': index,
      onclick: () => seek(row.startMs),
    })
    segment.style.left = `${(row.startMs / total) * 100}%`
    segment.style.width = `${Math.max(0.5, ((row.endMs - row.startMs) / total) * 100)}%`
    strip.append(segment)
  })

  playhead = element('span', { class: 'playhead', 'aria-hidden': 'true' })
  strip.append(playhead)
}

function renderDetails(timeline) {
  const facts = timeline ? detailsOf(timeline) : []
  byId('details').hidden = facts.length === 0
  byId('facts').replaceChildren(...facts.flatMap(([label, value]) => {
    const recorded = label === 'Recorded' ? new Date(value) : null
    const text = recorded && !Number.isNaN(recorded.getTime()) ? `${recorded.toLocaleString()} (${value})` : value
    return [element('dt', {}, label), element('dd', {}, text)]
  }))
}

function seek(ms) {
  const target = Math.max(0, Number(ms) || 0)
  if (!video.hidden && video.src) {
    video.currentTime = target / 1000 + 0.01
  }

  highlight(target)
}

// Keeps the row in view inside the list, never by scrolling the page.
function reveal(item) {
  if (!byId('follow').checked || list.scrollHeight <= list.clientHeight + 1) {
    return
  }

  const top = item.offsetTop
  const bottom = top + item.offsetHeight
  if (top < list.scrollTop || bottom > list.scrollTop + list.clientHeight) {
    list.scrollTo({ top: Math.max(0, top - 8), behavior: 'smooth' })
  }
}

function highlight(ms) {
  const total = totalMs()
  if (playhead && total) {
    playhead.style.left = `${Math.min(100, (ms / total) * 100)}%`
  }

  const index = rowAt(rows, ms)
  if (index === current) {
    return
  }

  for (const node of document.querySelectorAll('[data-index].current')) {
    node.classList.remove('current')
    node.removeAttribute('aria-current')
  }

  current = index
  if (index < 0) {
    return
  }

  for (const node of document.querySelectorAll(`[data-index="${index}"]`)) {
    node.classList.add('current')
    node.setAttribute('aria-current', 'step')
  }

  const item = list.querySelector(`[data-index="${index}"]`)
  if (item) {
    reveal(item)
  }
}

function follow() {
  highlight(video.currentTime * 1000)
  if (!video.paused && !video.ended) {
    frame = requestAnimationFrame(follow)
  }
}

function setCaptions() {
  for (const track of video.textTracks) {
    if (track.kind === 'captions' || track.kind === 'subtitles') {
      track.mode = byId('captions').checked ? 'showing' : 'hidden'
    }
  }
}

function step(delta) {
  if (rows.length === 0) {
    return
  }

  const from = current < 0 ? (delta > 0 ? -1 : 0) : current
  const index = Math.min(rows.length - 1, Math.max(0, from + delta))
  seek(rows[index].startMs)
}

// The files of a drop: dropped files as they are, the files of dropped folders with their folder's path.
async function droppedItems(transfer) {
  const entries = Array.from(transfer.items ?? [])
    .filter(item => item.kind === 'file')
    .map(item => item.webkitGetAsEntry?.())
    .filter(Boolean)
  if (entries.length === 0) {
    return Array.from(transfer.files ?? []).map(file => ({ name: file.name, folder: '', file }))
  }

  const items = []
  for (const entry of entries) {
    await collect(entry, '', items, 0)
  }

  return items
}

async function collect(entry, folder, items, depth) {
  if (items.length >= MaxFiles) {
    return
  }

  if (entry.isFile) {
    const file = await new Promise((resolve, reject) => entry.file(resolve, reject))
    items.push({ name: file.name, folder, file })
    return
  }

  if (!entry.isDirectory || depth >= MaxDepth) {
    return
  }

  const path = folder ? `${folder}/${entry.name}` : entry.name
  const reader = entry.createReader()
  for (;;) {
    const batch = await new Promise((resolve, reject) => reader.readEntries(resolve, reject))
    if (batch.length === 0) {
      break
    }

    for (const child of batch) {
      await collect(child, path, items, depth + 1)
    }
  }
}

const hasFiles = event => Array.from(event.dataTransfer?.types ?? []).includes('Files')
let dragDepth = 0

window.addEventListener('dragenter', event => {
  if (hasFiles(event)) {
    event.preventDefault()
    dragDepth++
    byId('dropping').hidden = false
  }
})

window.addEventListener('dragleave', event => {
  if (hasFiles(event) && --dragDepth <= 0) {
    dragDepth = 0
    byId('dropping').hidden = true
  }
})

window.addEventListener('dragover', event => {
  if (hasFiles(event)) {
    event.preventDefault()
    event.dataTransfer.dropEffect = 'copy'
  }
})

window.addEventListener('drop', async event => {
  if (!hasFiles(event)) {
    return
  }

  event.preventDefault()
  dragDepth = 0
  byId('dropping').hidden = true
  // A selection made while the dropped folder is read wins over it.
  const token = ++loading
  try {
    const items = await droppedItems(event.dataTransfer)
    if (token === loading) {
      leaveLink()
      await open(items)
    }
  } catch (error) {
    if (token === loading) {
      show('empty')
      problem(`The files could not be read: ${error.message}`)
    }
  }
})

byId('tab-steps').addEventListener('click', () => showTab('steps'))
byId('tab-review').addEventListener('click', () => showTab('review'))
byId('tab-log').addEventListener('click', () => showTab('log'))
for (const tab of tabs) {
  byId(`tab-${tab}`).addEventListener('keydown', event => moveTab(event, tab))
}
byId('choose').addEventListener('click', () => picker.click())
byId('open').addEventListener('click', () => picker.click())

// Testiny through the local helper (tools/recording-player-server.mjs): only on localhost, where the helper serves the
// page and its Content Security Policy lets the page reach it. The public page never asks.
const testinyStatus = text => {
  byId('testiny-status').textContent = text
}

async function helper(path) {
  const response = await fetch(path, { headers: { Accept: 'application/json' } })
  const body = await response.json().catch(() => ({}))
  if (!response.ok) {
    throw new Error(body.error ?? `The helper answered ${response.status}.`)
  }

  return body
}

function listOf(id, items) {
  byId(id).replaceChildren(...items)
}

async function findCases(event) {
  event?.preventDefault()
  const project = testiny.projects.find(item => String(item.id) === byId('testiny-project').value)
  const query = byId('testiny-query').value.trim()
  listOf('testiny-sets', [])
  byId('testiny-compare').hidden = true
  const token = ++discovering
  testinyStatus('Finding the cases…')
  try {
    const cases = await helper(`/testiny/cases?project=${encodeURIComponent(project?.id ?? '')}&q=${encodeURIComponent(query)}`)
    if (token !== discovering) {
      return
    }

    testinyStatus(cases.length === 0 ? 'No case matches.' : `${cases.length} case(s). Choose one to see its recordings.`)
    listOf('testiny-cases', cases.map(item => element('li', {},
      element('button', { type: 'button', class: 'set', onclick: () => findSets(project, item) },
        element('span', { class: 'base' }, `TC-${item.id}`),
        element('span', { class: 'parts' }, item.title)))))
  } catch (error) {
    if (token === discovering) {
      testinyStatus(error.message)
    }
  }
}

// A case and its recordings, newest first; read again after a minute, or when the viewer chooses the case.
async function caseContext(project, caseId, { fresh = false } = {}) {
  const known = testiny.context
  if (!fresh && known && known.project.id === project.id && known.testCase.id === caseId && performance.now() - known.at < 60_000) {
    return known
  }

  const [cases, sets] = await Promise.all([
    helper(`/testiny/cases?project=${encodeURIComponent(project.id)}&q=${caseId}`),
    helper(`/testiny/sets?project=${encodeURIComponent(project.id)}&case=${caseId}`),
  ])
  const testCase = cases.find(item => item.id === caseId) ?? { id: caseId, title: '' }
  return { project, testCase, sets, at: performance.now() }
}

const keyOf = (context, set) => setKeyOf(set.base, context.testCase.id)

// The link of a case's recording or comparison: the newest one without its key, so the link keeps opening the newest.
function linkTo(context, mode, ...sets) {
  const base = { project: context.project.key || String(context.project.id), caseId: context.testCase.id, mode }
  if (mode === 'compare') {
    const [newer, older] = sets
    const usual = newer === context.sets[0] && older === context.sets[1]
    return { ...base, newer: usual ? null : keyOf(context, newer), older: usual ? null : keyOf(context, older) }
  }

  return { ...base, set: sets[0] === context.sets[0] ? null : keyOf(context, sets[0]) }
}

// Shows the link in the address bar (a new history entry) and opens it.
function go(link) {
  const hash = linkOf(link)
  if (location.hash !== hash) {
    history.pushState(null, '', hash)
  }

  return route()
}

function renderCase(context) {
  const { testCase, sets } = context
  testiny.context = context
  listOf('testiny-cases', [element('li', {},
    element('button', { type: 'button', class: 'set', onclick: () => findSets(context.project, testCase) },
      element('span', { class: 'base' }, `TC-${testCase.id}`),
      element('span', { class: 'parts' }, testCase.title)))])
  testinyStatus(sets.length === 0 ? `TC-${testCase.id} has no recording.` : `TC-${testCase.id} · ${testCase.title}: ${sets.length} recording(s), the newest first.`)
  byId('testiny-compare').hidden = sets.length < 2
  listOf('testiny-sets', sets.map((set, index) => element('li', { class: 'set-row' },
    element('button', { type: 'button', class: 'set', onclick: () => go(linkTo(context, 'play', set)) },
      element('span', { class: 'base' }, `${set.date} · ${set.commit}${index === 0 ? ' · newest' : ''}`),
      element('span', { class: 'parts' }, `${set.files.length} file(s)`)),
    index > 0 ? element('button', { type: 'button', class: 'button', onclick: () => go(linkTo(context, 'compare', sets[0], set)) }, 'Compare with the newest') : null)))
}

async function findSets(project, testCase) {
  const token = ++discovering
  testinyStatus(`Finding the recordings of TC-${testCase.id}…`)
  try {
    const context = await caseContext(project, testCase.id, { fresh: true })
    if (token !== discovering) {
      return
    }

    renderCase({ ...context, testCase: { ...context.testCase, title: context.testCase.title || testCase.title } })
  } catch (error) {
    if (token === discovering) {
      testinyStatus(error.message)
    }
  }
}

// The files of Testiny's blobs, kept for the visit (the last 60): going back, a comparison after its newest recording
// and a comparison with a third recording download nothing again.
const downloads = new Map()

function download(item) {
  const key = `${item.id}/${item.blobId}`
  if (!downloads.has(key)) {
    const reading = fetch(`/testiny/raw/${item.id}/${encodeURIComponent(item.blobId)}`).then(async response => {
      if (!response.ok) {
        throw new Error(`${item.name} could not be downloaded (${response.status}).`)
      }

      return new File([await response.blob()], item.name)
    })
    reading.catch(() => downloads.delete(key))
    downloads.set(key, reading)
    while (downloads.size > 60) {
      downloads.delete(downloads.keys().next().value)
    }
  }

  return downloads.get(key)
}

const filesOf = set => Promise.all(set.files.map(async item => ({ name: item.name, folder: '', file: await download(item) })))

// A later selection wins: a download that was overtaken (by another set, a file or the way back to Testiny) is dropped.
async function openSet(set, context) {
  const token = ++loading
  testinyStatus(`Downloading ${set.base}…`)
  try {
    const items = await filesOf(set)
    if (token !== loading) {
      return
    }

    testinyStatus('')
    testiny.current = { set, context }
    await open(items)
  } catch (error) {
    if (token === loading) {
      show('empty')
      testinyStatus(error.message)
    }
  }
}

// The set after the one in the player, in its case's list (the recording before it), or null.
function olderThanCurrent() {
  const current = testiny.current
  if (!current) {
    return null
  }

  const index = current.context.sets.indexOf(current.set)
  return index >= 0 ? current.context.sets[index + 1] ?? null : null
}

byId('to-compare').addEventListener('click', () => {
  const older = olderThanCurrent()
  if (older) {
    go(linkTo(testiny.current.context, 'compare', testiny.current.set, older))
  }
})
byId('testiny-compare-newest').addEventListener('click', () => {
  const context = testiny.context
  if (context?.sets.length >= 2) {
    go(linkTo(context, 'compare', context.sets[0], context.sets[1]))
  }
})
byId('copy-link').addEventListener('click', async () => {
  const button = byId('copy-link')
  try {
    await navigator.clipboard.writeText(location.href)
    button.textContent = 'Copied'
  } catch {
    button.textContent = 'Copy it from the address bar'
  }

  setTimeout(() => {
    button.textContent = 'Copy link'
  }, 1500)
})

// One side of a comparison from the files of one set: the video, the timeline and the captions.
async function sideOf(set, facts) {
  if (!set?.video) {
    throw new Error(`${set?.base ?? 'A recording'} has no video to compare.`)
  }

  let timeline = null
  if (set.timeline) {
    try {
      timeline = readTimeline(await set.timeline.file.text())
    } catch {
      // the comparison goes on without the steps
    }
  }

  let captions = null
  if (set.captions) {
    captions = new Blob([await set.captions.file.text()], { type: 'text/vtt' })
  } else if (set.srt) {
    captions = new Blob([srtToVtt(await set.srt.file.text())], { type: 'text/vtt' })
  }

  return { base: set.base, video: set.video.file, timeline, captions, date: facts?.date ?? null, commit: facts?.commit ?? null }
}

function titleOf(sides, fallback) {
  for (const side of sides) {
    const timeline = side.timeline
    const title = timeline ? linksOf(timeline).cases.find(item => item.title)?.title : null
    if (title) {
      return title
    }
  }

  const method = sides.find(side => side.timeline?.test?.method)?.timeline.test.method
  return fallback || (method ? humanize(method) : sides[0].base)
}

// Two sets of a case from Testiny, compared: the newer is the one nearer the top of the case's list.
async function compareSets(context, first, second) {
  const [newerSet, olderSet] = context.sets.indexOf(first) <= context.sets.indexOf(second) ? [first, second] : [second, first]
  const token = ++loading
  testinyStatus(`Downloading ${newerSet.base} and ${olderSet.base}…`)
  try {
    const [newerItems, olderItems] = await Promise.all([filesOf(newerSet), filesOf(olderSet)])
    if (token !== loading) {
      return
    }

    const [newer, older] = await Promise.all([sideOf(groupFiles(newerItems)[0], newerSet), sideOf(groupFiles(olderItems)[0], olderSet)])
    if (token !== loading) {
      return
    }

    testinyStatus('')
    testiny.current = null
    reset()
    show('compare')
    showComparison({
      title: titleOf([newer, older], context.testCase.title),
      newer: { ...newer, label: 'Latest' },
      older: { ...older, label: 'Previous' },
      choices: {
        sets: context.sets.map(set => ({ key: keyOf(context, set), label: `${set.date} · ${set.commit}` })),
        newer: keyOf(context, newerSet),
        older: keyOf(context, olderSet),
      },
      onOpen: side => go(linkTo(context, 'play', side === 'newer' ? newerSet : olderSet)),
      onPick: (newerKey, olderKey) => {
        const picked = [newerKey, olderKey].map(key => context.sets.find(set => keyOf(context, set) === key))
        if (picked.every(Boolean)) {
          go(linkTo(context, 'compare', ...picked.sort((left, right) => context.sets.indexOf(left) - context.sets.indexOf(right))))
        }
      },
    })
  } catch (error) {
    if (token === loading) {
      show('empty')
      testinyStatus(error.message)
    }
  }
}

// Two sets of the files from this computer, compared: the newer is the one chosen as the latest.
async function compareLocal(newerSet, olderSet) {
  const token = ++loading
  try {
    const [newer, older] = await Promise.all([sideOf(newerSet), sideOf(olderSet)])
    if (token !== loading) {
      return
    }

    reset()
    show('compare')
    showComparison({
      title: titleOf([newer, older]),
      newer: { ...newer, label: 'Latest' },
      older: { ...older, label: 'Previous' },
      choices: null,
      onOpen: side => load(side === 'newer' ? newerSet : olderSet),
    })
  } catch (error) {
    if (token === loading) {
      show('empty')
      problem(error.message)
    }
  }
}

// Opens what the fragment links to (parseLink): a case's recording, or a comparison of two. Without a link, a view
// that came from a link goes back to the empty page.
let routing = 0

async function route() {
  const link = parseLink(location.hash)
  const mine = ++routing
  if (!link) {
    if (testiny.current || !views.compare.hidden) {
      loading++
      testiny.current = null
      reset()
      show('empty')
    }

    return
  }

  const available = await testinyReady
  if (mine !== routing) {
    return
  }

  if (!available) {
    loading++
    reset()
    show('empty')
    problem('A link to a Testiny case opens only where the local helper serves the page: run npm run player in docs/42for.net, then open the link on http://localhost:4180/tools/recording-player/.')
    return
  }

  const project = testiny.projects.find(item => item.key?.toLowerCase() === link.project.toLowerCase() || String(item.id) === link.project)
  if (!project) {
    loading++
    reset()
    show('empty')
    testinyStatus(`No project ${link.project} that the helper's key may read.`)
    return
  }

  byId('testiny-project').value = String(project.id)
  byId('testiny-query').value = `TC-${link.caseId}`
  const token = ++discovering
  testinyStatus(`Finding the recordings of TC-${link.caseId}…`)
  let context
  try {
    context = await caseContext(project, link.caseId)
  } catch (error) {
    if (token === discovering && mine === routing) {
      show('empty')
      testinyStatus(error.message)
    }

    return
  }

  if (token !== discovering || mine !== routing) {
    return
  }

  renderCase(context)
  const { sets } = context
  const byKey = key => sets.find(set => keyOf(context, set) === key)
  const missing = text => {
    loading++
    testiny.current = null
    reset()
    show('empty')
    testinyStatus(text)
  }

  if (sets.length === 0) {
    return missing(`TC-${link.caseId} has no recording.`)
  }

  if (link.mode === 'compare') {
    const newer = link.newer ? byKey(link.newer) : sets[0]
    const older = link.older ? byKey(link.older) : sets[1]
    if (!newer || !older) {
      return missing(!link.newer && sets.length < 2 ? `TC-${link.caseId} has one recording: nothing to compare it with.` : `TC-${link.caseId} has no recording ${!newer ? link.newer : link.older}.`)
    }

    return compareSets(context, newer, older)
  }

  const set = link.set ? byKey(link.set) : sets[0]
  return set ? openSet(set, context) : missing(`TC-${link.caseId} has no recording ${link.set}.`)
}

// Only where the helper serves the page: it lets the page connect to itself (connect-src 'self'); any other server
// keeps connect-src 'none', so the page does not try (and log a refused connection). True when the helper answers.
async function startTestiny() {
  const policy = document.querySelector('meta[http-equiv="Content-Security-Policy"]')?.getAttribute('content') ?? ''
  if (!['localhost', '127.0.0.1'].includes(location.hostname) || !policy.includes("connect-src 'self'")) {
    return false
  }

  try {
    const status = await helper('/testiny/status')
    testiny.projects = status.projects
    listOf('testiny-project', status.projects.map(project => element('option', { value: project.id }, `${project.key} · ${project.name}`)))
    byId('testiny').hidden = false
    return true
  } catch (error) {
    // No helper (the page was served some other way: fetch fails), or a helper that cannot read Testiny (it says why).
    if (!(error instanceof TypeError)) {
      byId('testiny').hidden = false
      testinyStatus(error.message)
    }

    return false
  }
}

byId('testiny-search').addEventListener('submit', findCases)
byId('to-testiny').addEventListener('click', () => {
  loading++
  leaveLink()
  reset()
  show('empty')
})
const testinyReady = startTestiny()
window.addEventListener('hashchange', route)
route()

picker.addEventListener('change', async () => {
  const items = Array.from(picker.files ?? []).map(file => ({ name: file.name, folder: '', file }))
  picker.value = ''
  if (items.length > 0) {
    leaveLink()
    await open(items)
  }
})

// The chooser of dropped files with two recordings or more: any two of them compared.
let chooserSets = []

function renderChooserCompare(sets) {
  chooserSets = sets.filter(set => set.video)
  byId('chooser-compare').hidden = chooserSets.length < 2
  for (const [id, chosen] of [['chooser-newer', 0], ['chooser-older', 1]]) {
    listOf(id, chooserSets.map((set, index) => element('option', { value: index, selected: index === chosen }, set.base)))
  }
}

byId('chooser-compare').addEventListener('submit', event => {
  event.preventDefault()
  const newer = chooserSets[Number(byId('chooser-newer').value)]
  const older = chooserSets[Number(byId('chooser-older').value)]
  if (newer && older && newer !== older) {
    compareLocal(newer, older)
  }
})

byId('speed').addEventListener('change', event => {
  video.playbackRate = Number(event.target.value) || 1
})
byId('captions').addEventListener('change', setCaptions)
byId('actions').addEventListener('change', event => list.classList.toggle('with-actions', event.target.checked))

video.addEventListener('play', () => {
  cancelAnimationFrame(frame)
  frame = requestAnimationFrame(follow)
})
video.addEventListener('seeked', () => highlight(video.currentTime * 1000))
video.addEventListener('timeupdate', () => {
  if (video.paused) {
    highlight(video.currentTime * 1000)
  }
})
video.addEventListener('ratechange', () => {
  byId('speed').value = String(video.playbackRate)
})
video.addEventListener('loadedmetadata', () => {
  video.playbackRate = Number(byId('speed').value) || 1
  if (!video.style.aspectRatio && video.videoWidth > 0 && video.videoHeight > 0) {
    video.style.aspectRatio = `${video.videoWidth} / ${video.videoHeight}`
  }

  setCaptions()
  if (!durationMs && Number.isFinite(video.duration) && video.duration > 0) {
    durationMs = video.duration * 1000
    renderStrip()
  }
})
video.addEventListener('error', () => {
  if (video.src) {
    const notice = byId('notice')
    notice.textContent = `${notice.textContent} The video cannot be played in this browser (a WebM with VP8: Chrome, Edge, Firefox or Safari 15 and later).`.trim()
    notice.hidden = false
  }
})

document.addEventListener('keydown', event => {
  if (event.ctrlKey || event.metaKey || event.altKey || event.target.closest?.('input, select, textarea')) {
    return
  }

  if (!views.compare.hidden) {
    compareKeydown(event)
    return
  }

  if (views.player.hidden) {
    return
  }

  const key = event.key.toLowerCase()
  if (key === 'n') {
    step(1)
  } else if (key === 'p') {
    step(-1)
  } else if (key === ' ' && event.target !== video && !event.target.closest?.('button, a, summary')) {
    event.preventDefault()
    if (!video.hidden && video.src) {
      if (video.paused) {
        video.play()
      } else {
        video.pause()
      }
    }
  }
})
