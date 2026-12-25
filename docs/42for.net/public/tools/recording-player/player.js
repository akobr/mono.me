// The recording player's page: takes the files of a recording set from a file picker or a drop (files or folders),
// plays the video with its captions, lists the steps with their expected results and verifications, shows the QA
// review of the recording and the models of its test, and follows the video. Everything stays in the browser: files become blob: URLs, and the page's CSP allows no connection.
import {
  CaseVerdicts,
  StepVerdicts,
  caseLabel,
  chaptersOf,
  countsText,
  detailsOf,
  formatTime,
  groupFiles,
  humanize,
  linksOf,
  modelOf,
  parseVtt,
  partsOf,
  readInput,
  readOutput,
  readReview,
  readTimeline,
  reviewOf,
  rawPathOf,
  rowAt,
  sourceOf,
  srtToVtt,
  stepsOf,
  testNameOf,
} from './recording-set.js'

const byId = id => document.getElementById(id)
const views = { empty: byId('empty'), chooser: byId('chooser'), player: byId('player') }
const video = byId('video')
const list = byId('steps')
const strip = byId('strip')
const picker = byId('files')

// Folders of a dropped run: deep enough for <run>/<class>/<method>/attempt-n, bounded for a wrong drop.
const MaxDepth = 5
const MaxFiles = 5000

let urls = []
let loading = 0
// The newest search or case selection of the helper's source: an older one's answer is dropped.
let discovering = 0
// The source of the local helper (sourceOf): Testiny or a recording store; null without the helper, and when the helper
// cannot read Testiny.
let source = null
let rows = []
let current = -1
let durationMs = 0
let playhead = null
let frame = 0

function element(tag, props = {}, ...children) {
  const node = document.createElement(tag)
  for (const [key, value] of Object.entries(props)) {
    if (value == null || value === false) {
      continue
    }

    if (key === 'class') {
      node.className = value
    } else if (key.startsWith('on')) {
      node.addEventListener(key.slice(2), value)
    } else {
      node.setAttribute(key, value === true ? '' : String(value))
    }
  }

  for (const child of children.flat()) {
    if (child != null && child !== false) {
      node.append(child instanceof Node ? child : document.createTextNode(String(child)))
    }
  }

  return node
}

function show(name) {
  for (const [key, node] of Object.entries(views)) {
    node.hidden = key !== name
  }

  byId('open').hidden = name === 'empty'
  byId('to-source').hidden = name === 'empty' || byId('source').hidden
}

function link(item, className) {
  return item.url
    ? element('a', { class: className, href: item.url, target: '_blank', rel: 'noopener noreferrer' }, item.label)
    : element('span', { class: className }, item.label)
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

// The side panel: the steps, the QA review, the input and output models, or the log of a terminal recording.
const tabs = ['steps', 'review', 'model', 'log']

function showTab(name) {
  for (const tab of tabs) {
    byId(tab).hidden = tab !== name
    byId(`tab-${tab}`).setAttribute('aria-selected', String(tab === name))
    // Only the selected tab is in the tab order; the arrow keys move between the tabs shown.
    byId(`tab-${tab}`).tabIndex = tab === name ? 0 : -1
  }
}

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

  const models = {}
  for (const [kind, parse] of [['input', readInput], ['output', readOutput]]) {
    if (!set[kind]) {
      continue
    }

    try {
      models[kind] = parse(await read(set[kind]))
    } catch (error) {
      if (error instanceof Overtaken) {
        return
      }

      notices.push(`${set[kind].name}: ${error.message}`)
    }
  }

  const model = models.input || models.output ? modelOf(models.input ?? null, models.output ?? null) : null
  try {
    await present(set, timeline, review, model, notices, read)
  } catch (error) {
    if (!(error instanceof Overtaken)) {
      throw error
    }
  }
}

async function present(set, timeline, review, model, notices, read) {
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
  renderModel(model)
  byId('tab-model').hidden = !model
  byId('log').textContent = set.log ? await read(set.log) : ''
  byId('tab-log').hidden = !set.log
  showTab(rows.length === 0 && model ? 'model' : 'steps')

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

  byId('subtitle').textContent = testNameOf(test) ?? ''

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

// The input and output models: the variant's model with its placeholders and the run, then what each step observed. The
// values are the product's and the tests' own: they go in as text only. The title of a step seeks the video to it, because
// the steps' index is the timeline's.
function renderModel(model) {
  const panel = byId('model')
  if (!model) {
    panel.replaceChildren()
    return
  }

  const pairs = items => element('dl', { class: 'pairs' }, items.map(([label, value]) => [element('dt', {}, label), element('dd', {}, value)]).flat())
  const input = [
    model.model
      ? element('section', { class: 'model-input' },
        element('h3', {}, `Input · ${model.model.name}`),
        element('p', { class: 'review-counts' }, [model.model.resource, model.model.hash].filter(Boolean).join(' · ')),
        element('pre', { class: 'model-value' }, model.model.value))
      : null,
    model.placeholders.length > 0 ? element('section', {}, element('h3', {}, 'Placeholders'), pairs(model.placeholders)) : null,
    model.run.length > 0 ? element('details', {}, element('summary', {}, 'The run'), pairs(model.run)) : null,
  ]
  const steps = model.steps.map(step => element('li', { class: 'model-step' },
    element('button', { type: 'button', class: 'head', onclick: () => seekKey(step.key) },
      element('span', { class: 'number' }, step.number ?? '·'),
      element('span', { class: 'name' }, step.title)),
    step.observations.length === 0 ? element('p', { class: 'review-counts' }, 'Nothing observed.') : null,
    step.observations.map(observation => element('details', { class: 'observation' },
      element('summary', {}, element('code', {}, observation.name), ' ', element('span', { class: 'kind' }, observation.kind)),
      observation.parts.map(([label, value]) => [element('p', { class: 'label' }, label), element('pre', { class: 'model-value' }, value)]).flat(),
      observation.truncated > 0 ? element('p', { class: 'review-counts' }, `${observation.truncated} more line(s) were left out.`) : null))))

  panel.replaceChildren(...input.filter(Boolean),
    ...(model.hasOutput ? [element('h3', {}, 'Output'), element('ol', { class: 'model-steps' }, steps)] : []))
}

function seekKey(key) {
  const row = rows.find(item => item.key === key)
  if (row) {
    seek(row.startMs)
  }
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
byId('tab-model').addEventListener('click', () => showTab('model'))
byId('tab-log').addEventListener('click', () => showTab('log'))
for (const tab of tabs) {
  byId(`tab-${tab}`).addEventListener('keydown', event => moveTab(event, tab))
}
byId('choose').addEventListener('click', () => picker.click())
byId('open').addEventListener('click', () => picker.click())

// The recordings of the local helper (tools/recording-player-server.mjs), from Testiny or from a recording store (a
// folder or an Azure Blob container): only on localhost, where the helper serves the page and its Content Security
// Policy lets the page reach it. The public page never asks.
const sourceStatus = text => {
  byId('source-status').textContent = text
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
  if (!source) {
    return
  }

  const project = byId('source-project').value
  const query = byId('source-query').value.trim()
  listOf('source-sets', [])
  const token = ++discovering
  sourceStatus('Finding the cases…')
  try {
    const cases = await helper(source.store
      ? `/store/cases?q=${encodeURIComponent(query)}`
      : `/testiny/cases?project=${encodeURIComponent(project)}&q=${encodeURIComponent(query)}`)
    if (token !== discovering) {
      return
    }

    sourceStatus(cases.length === 0 ? 'No case matches.' : `${cases.length} case(s). Choose one to see its recordings.`)
    listOf('source-cases', cases.map(item => element('li', {},
      element('button', { type: 'button', class: 'set', onclick: () => findSets(project, item) },
        element('span', { class: 'base' }, caseLabel(source, item.id)),
        item.title ? element('span', { class: 'parts' }, item.title) : null))))
  } catch (error) {
    if (token === discovering) {
      sourceStatus(error.message)
    }
  }
}

async function findSets(project, testCase) {
  const token = ++discovering
  const label = caseLabel(source, testCase.id)
  sourceStatus(`Finding the recordings of ${label}…`)
  try {
    const sets = await helper(source.store
      ? `/store/sets?case=${encodeURIComponent(testCase.id)}`
      : `/testiny/sets?project=${encodeURIComponent(project)}&case=${testCase.id}`)
    if (token !== discovering) {
      return
    }

    const named = testCase.title ? `${label} · ${testCase.title}` : label
    sourceStatus(sets.length === 0 ? `${label} has no recording.` : `${named}: ${sets.length} recording(s), the newest first.`)
    listOf('source-sets', sets.map(set => element('li', {},
      element('button', { type: 'button', class: 'set', onclick: () => openSet(set, testCase.id) },
        element('span', { class: 'base' }, [set.date, set.commit, set.variant].filter(Boolean).join(' · ')),
        element('span', { class: 'parts' }, `${set.files.length} file(s)`)))))
  } catch (error) {
    if (token === discovering) {
      sourceStatus(error.message)
    }
  }
}

// A later selection wins: a download that was overtaken (by another set, a file or the way back to the source) is
// dropped.
async function openSet(set, caseId) {
  const token = ++loading
  sourceStatus(`Downloading ${set.base}…`)
  try {
    const items = await Promise.all(set.files.map(async item => {
      const response = await fetch(rawPathOf(source, caseId, item))
      if (!response.ok) {
        throw new Error(`${item.name} could not be downloaded (${response.status}).`)
      }

      return { name: item.name, folder: '', file: new File([await response.blob()], item.name) }
    }))
    if (token !== loading) {
      return
    }

    sourceStatus('')
    await open(items)
  } catch (error) {
    if (token === loading) {
      sourceStatus(error.message)
    }
  }
}

// Only where the helper serves the page: it lets the page connect to itself (connect-src 'self'); any other server
// keeps connect-src 'none', so the page does not try (and log a refused connection). The panel and its button name
// the source. A Testiny that cannot be read shows the panel too, with the reason in its status and without its search.
async function startSource() {
  const policy = document.querySelector('meta[http-equiv="Content-Security-Policy"]')?.getAttribute('content') ?? ''
  if (!['localhost', '127.0.0.1'].includes(location.hostname) || !policy.includes("connect-src 'self'")) {
    return
  }

  let found
  try {
    found = sourceOf(await helper('/source'))
  } catch {
    return // no helper: the page was served some other way
  }

  if (!found) {
    return
  }

  try {
    if (!found.store) {
      const status = await helper('/testiny/status')
      listOf('source-project', status.projects.map(project => element('option', { value: project.id }, [project.key, project.name].filter(Boolean).join(' · '))))
      if (status.named) {
        sourceStatus('The key may not list every project, so these are only the ones the helper knows. For another one, start it with --project <id>.')
      }
    }

    source = found
  } catch (error) {
    byId('source-search').hidden = true
    sourceStatus(error.message)
  }

  byId('to-source').textContent = found.button
  byId('source-title').textContent = found.button
  byId('source-privacy').textContent = found.privacy
  byId('source-query').placeholder = found.placeholder
  byId('source-project-field').hidden = found.store
  byId('source').hidden = false
}

byId('source-search').addEventListener('submit', findCases)
byId('to-source').addEventListener('click', () => {
  loading++
  reset()
  show('empty')
})
startSource()
picker.addEventListener('change', async () => {
  const items = Array.from(picker.files ?? []).map(file => ({ name: file.name, folder: '', file }))
  picker.value = ''
  if (items.length > 0) {
    await open(items)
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
  if (views.player.hidden || event.ctrlKey || event.metaKey || event.altKey || event.target.closest?.('input, select, textarea')) {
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
