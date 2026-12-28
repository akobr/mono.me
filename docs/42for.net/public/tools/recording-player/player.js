// The recording player's page: takes the files of a recording set from a file picker or a drop (files or folders), or
// from the local helper, plays the video with its captions, lists the steps with their expected results and
// verifications, shows the QA review of the recording and the models of its test, and follows the video. Two recordings
// of a case are compared (compare.js). Its address names a recording of the helper, or two (recording-link.js).
// Everything stays in the browser: files become blob: URLs, and the page's CSP allows no connection but to the helper
// that serves it.
import { createComparison } from './compare.js'
import { entryOf, isOfOneCase, loadComparison, newestFirst } from './compare-load.js'
import { byId, element, keepsKey, reveal } from './dom.js'
import { droppedItems, hasFiles, itemsOf } from './files.js'
import { createPane } from './pane.js'
import { chipsOf, factNodes, modelNodes, reviewNodes, stepItems, stripItems, titleOf } from './panels.js'
import { LinkForms, StoreProject, helperCommand, helperLink, isStepKey, linkOf, linkedCase, parseLink } from './recording-link.js'
import { caseLabel, caseNameOf, groupFiles, missingOf, newestOf, partsOf, rowAt, setKeyOf, setLabel, testNameOf } from './recording-set.js'
import { fileOf, lengthOf, noticesOf, readRecording } from './recording.js'
import { createSource } from './source.js'
import { createTabs } from './tabs.js'

const views = { empty: byId('empty'), chooser: byId('chooser'), player: byId('player'), compare: byId('compare') }
const list = byId('step-list')
const strip = byId('strip')
const picker = byId('files')

const tabs = createTabs(['steps', 'review', 'model', 'log'], { tab: name => byId(`tab-${name}`), panel: byId })
const pane = createPane(byId('video'), {
  onTime: highlight,
  onReady() {
    // A recording without a timeline gets its length from the video.
    if (!shown.totalMs && pane.durationMs > 0) {
      shown.totalMs = pane.durationMs
      renderStrip()
    }
  },
  onRate(rate) {
    byId('speed').value = String(rate)
  },
  onError() {
    notify(`${byId('notice').textContent} The video cannot be played in this browser (a WebM with VP8: Chrome, Edge, Firefox or Safari 15 and later).`.trim())
  },
})

// The recording on the page: its rows, length and current row, the entry that it is, and the library that it is from.
// A library is the recordings that a viewer can go to from it: { place, entries } (compare-load.js), newest first, where
// place is { project, caseId } of the helper's source, which links name, and null for the files of the viewer.
const Nothing = { rows: [], totalMs: 0, current: -1, playhead: null, entry: null, library: null }
let shown = { ...Nothing }

const comparison = createComparison({
  onPick: keys => compare(shown.library, keys),
  onAlone(key, step) {
    const { library } = shown
    open(library, library.entries.find(entry => entry.key === key), { step })
  },
  onMove: () => followAddress(),
})

// What the viewer chose last: a later choice ends the one before it, with its reads and with what the page said about it.
let choice = new AbortController()

function begin() {
  choice.abort()
  choice = new AbortController()
  problem('')
  linked(null)
  say('')
  return choice.signal
}

function show(name) {
  const focused = document.activeElement
  for (const [key, node] of Object.entries(views)) {
    node.hidden = key !== name
  }

  byId('open').hidden = name === 'empty'
  byId('to-source').hidden = name === 'empty' || byId('source').hidden
  // The focus of a button that went with its view goes to the heading of the new one, not to the start of the page.
  if (focused?.closest('[hidden]')) {
    views[name].querySelector('h1').focus()
  }
}

function reset() {
  pane.clear()
  comparison.close()
  shown = { ...Nothing }
}

function showStart() {
  reset()
  show('empty')
  document.title = 'Recording player · 42for.net'
}

function problem(text) {
  const node = byId('problem')
  node.textContent = text
  node.hidden = !text
}

// Says where the viewer is how the last choice goes, such as that it is read or refused; '' takes it back, and the list of
// the helper says again what it says of itself.
function say(text) {
  for (const id of ['player-status', 'compare-told', 'pick-problem']) {
    byId(id).textContent = text
  }

  byId('source-status').textContent = text || listStatus
}

// Leaves what cannot be shown for the start page, which says why: at the list of the helper, or at the files.
function giveUp({ place }, text) {
  showStart()
  place ? say(text) : problem(text)
}

function notify(text) {
  const notice = byId('notice')
  notice.textContent = text
  notice.hidden = !text
}

// The files of the viewer: one recording plays, of several one is chosen.
async function openFiles(items, signal = begin()) {
  setAddress('')
  const sets = groupFiles(items)
  if (sets.length === 0) {
    showStart()
    problem('None of the files is part of a recording: drop its .webm, .vtt, .srt or .timeline.json.')
    return
  }

  const library = { place: null, entries: sets.map(set => entryOf(set)) }
  if (sets.length === 1) {
    await play(library, library.entries[0], { signal })
    return
  }

  reset()
  byId('sets').replaceChildren(...library.entries.map(entry => element('li', {},
    element('button', { type: 'button', class: 'set', onclick: () => open(library, entry) },
      element('span', { class: 'base' }, entry.label),
      element('span', { class: 'parts' }, partsOf(entry.set))))))
  await offerComparison(library, signal)
  if (!signal.aborted) {
    show('chooser')
  }
}

// Two of the dropped recordings to compare: the two newest of a case, unless the viewer chooses others. The names of the
// files tell the case and the day, their timelines which one of a day was first.
async function offerComparison(library, signal) {
  const { entries } = library
  const first = entries.find(entry => entries.some(other => other !== entry && isOfOneCase(other, entry)))
  const [newer, older] = await newestFirst(first ? entries.filter(entry => isOfOneCase(entry, first)) : entries.slice(0, 2), { signal }).catch(() => entries)
  if (signal.aborted) {
    return
  }

  for (const [id, chosen] of [['pick-newer', newer], ['pick-older', older]]) {
    byId(id).replaceChildren(...entries.map(entry => element('option', { value: entry.key }, entry.label)))
    byId(id).value = chosen.key
  }

  byId('pick').onsubmit = event => {
    event.preventDefault()
    compare(library, { newer: byId('pick-newer').value, older: byId('pick-older').value })
  }
}

// Opens a recording that the viewer chose, and names it in the address.
async function open(library, entry, { step = null } = {}) {
  const signal = begin()
  await play(library, entry, { signal, step })
  if (!signal.aborted) {
    setAddress(currentLink())
  }
}

// Reads a recording and shows it, at the step; one that was overtaken by a later choice is not shown. The notice is what
// the page has to say about why it shows this one.
async function play(library, entry, { signal, step = null, notice = null }) {
  const { set } = entry
  try {
    const [recording, video] = await Promise.all([
      readRecording(set, { signal }),
      set.video ? fileOf(set.video, { signal }).catch(error => error) : null,
    ])
    signal.throwIfAborted()
    say('')
    const notices = [notice, ...noticesOf(recording)].filter(Boolean)
    if (video instanceof Error) {
      notices.push(`${set.video.name}: ${video.message}`)
    }

    const row = recording.rows.find(item => item.key === step)
    if (step && !row) {
      notices.push(`The link names ${step}, which this recording does not have.`)
    }

    reset()
    shown = { ...Nothing, rows: recording.rows, totalMs: lengthOf(recording), entry, library }
    pane.open({ file: video instanceof Error ? null : video, captions: recording.captions, chapters: recording.chapters, size: recording.size })
    render(recording)
    notify(notices.join(' '))
    show('player')
    if (row) {
      pane.seek(row.startMs)
    } else {
      highlight(0)
    }
  } catch (error) {
    // A file may have the schema of a recording's and something else in it.
    if (!signal.aborted) {
      giveUp(library, `${set.base} cannot be shown: ${error.message}`)
    }
  }
}

// Reads two recordings of a library and compares them; keys are { newer, older }, null for the page's own choice. The
// address follows, unless the comparison comes from it.
async function compare(library, { newer = null, older = null }, { signal = begin(), step = null, keepAddress = false } = {}) {
  say('Reading the recordings…')
  let compared
  try {
    compared = await loadComparison(library.entries, { newer, older }, { signal })
    signal.throwIfAborted()
  } catch (error) {
    if (!signal.aborted) {
      refuse(`The recordings could not be compared: ${error.message}`)
    }

    return
  }

  say('')
  if (compared.problem) {
    await tellProblem(library, compared, { signal, step, keepAddress })
    return
  }

  reset()
  shown = { ...Nothing, library }
  show('compare')
  try {
    comparison.show(compared, { ...library, step })
  } catch (error) {
    giveUp(library, `The recordings cannot be compared: ${error.message}`)
  }

  if (!keepAddress) {
    setAddress(currentLink())
  }
}

// A choice that leads nowhere: what is on the page stays, and the viewer is told why.
function refuse(text) {
  say(text)
  comparison.keep()
}

// Two recordings that cannot be compared: one alone is shown by itself, at the step of the link, and the rest is said
// where the viewer is. Only a link that led here is replaced by the address of what is shown.
async function tellProblem(library, { problem, key }, { signal, step, keepAddress }) {
  if (problem === 'alone') {
    const notice = 'This case has nothing older to compare this recording with.'
    const entry = library.entries.find(item => item.key === key)
    if (entry === shown.entry) {
      say(notice)
      return
    }

    await play(library, entry, { signal, step, notice })
    if (!signal.aborted) {
      setAddress(currentLink(), { replace: keepAddress })
    }

    return
  }

  const text = {
    same: 'This is one recording twice: choose two different ones.',
    missing: `There is no recording ${key}.${library.entries.length > 0 ? ' The recordings that are there are listed below.' : ''}`,
    empty: 'No test published a recording to this case yet.',
  }[problem]
  if (views.empty.hidden) {
    refuse(text)
  } else {
    linked({ title: 'These recordings cannot be compared', text })
  }
}

function render(recording) {
  const { timeline, review, model, log } = recording
  const title = titleOf(recording)
  byId('title').textContent = title
  document.title = `${title} · Recording player`
  byId('subtitle').textContent = testNameOf(timeline?.test) ?? ''
  byId('chips').replaceChildren(...chipsOf(timeline))
  byId('copy-link').hidden = !shown.library.place
  byId('compare-older').hidden = shown.library.entries.length < 2
  byId('copied').textContent = ''
  byId('captions').disabled = !recording.captions

  list.replaceChildren(...stepItems(shown.rows, { withTimeline: Boolean(timeline), onSeek: seek }))
  renderStrip()
  const facts = factNodes(timeline)
  byId('details').hidden = facts.length === 0
  byId('facts').replaceChildren(...facts)

  byId('review').replaceChildren(...(review ? reviewNodes(review, { nameOf: id => caseNameOf(timeline, id), onStep: number => seekRow(row => row.caseStep === number) }) : []))
  byId('model').replaceChildren(...(model ? modelNodes(model, { onKey: key => seekRow(row => row.key === key) }) : []))
  byId('log').textContent = log ?? ''
  tabs.offer('review', Boolean(review))
  tabs.offer('model', Boolean(model))
  tabs.offer('log', log !== null)
  tabs.select(shown.rows.length === 0 && model ? 'model' : 'steps')
}

function renderStrip() {
  strip.hidden = !shown.totalMs || shown.rows.length === 0
  if (strip.hidden) {
    strip.replaceChildren()
    return
  }

  shown.playhead = element('span', { class: 'playhead', 'aria-hidden': 'true' })
  strip.replaceChildren(...stripItems(shown.rows, shown.totalMs, { onSeek: seek }), shown.playhead)
}

// Moves the row of the time, and only when it changes.
function highlight(ms) {
  if (shown.playhead) {
    shown.playhead.style.left = `${Math.min(100, (ms / shown.totalMs) * 100)}%`
  }

  const index = rowAt(shown.rows, ms)
  if (index === shown.current) {
    return
  }

  for (const node of document.querySelectorAll('[data-index].current')) {
    node.classList.remove('current')
    node.removeAttribute('aria-current')
  }

  shown.current = index
  if (index < 0) {
    return
  }

  for (const node of [...list.children, ...strip.children].filter(node => node.dataset.index === String(index))) {
    node.classList.add('current')
    node.setAttribute('aria-current', 'step')
  }

  if (byId('follow').checked) {
    reveal(byId('steps'), list.children[index])
  }
}

// The viewer's own seek, which the address follows.
function seek(ms) {
  pane.seek(ms)
  followAddress()
}

// The first row that matches, such as the one that narrates a case step (not one that only shows the same number).
function seekRow(matches) {
  const row = shown.rows.find(matches)
  if (row) {
    seek(row.startMs)
  }
}

function moveStep(delta) {
  if (shown.rows.length > 0) {
    const from = shown.current < 0 && delta < 0 ? 0 : shown.current
    seek(shown.rows[Math.min(shown.rows.length - 1, Math.max(0, from + delta))].startMs)
  }
}

// The address: the fragment that names what the page shows. The viewer's choices add to the browser's history, and its
// Back opens the one before.
let address = location.hash ?? ''

function setAddress(hash, { replace = false } = {}) {
  if (hash !== address) {
    address = hash
    const url = hash || `${location.pathname}${location.search}`
    replace ? history.replaceState(null, '', url) : history.pushState(null, '', url)
  }
}

// The link of what is shown, at its current step; the files of the viewer have none.
function currentLink() {
  if (!shown.library?.place) {
    return ''
  }

  const step = shown.rows[shown.current]?.key
  return linkOf(comparison.link ?? { ...shown.library.place, mode: 'play', set: shown.entry.key, step: isStepKey(step) ? step : null })
}

// The viewer went to another step.
const followAddress = () => setAddress(currentLink(), { replace: true })

async function copyLink(told) {
  followAddress()
  try {
    await navigator.clipboard.writeText(location.href)
    told.textContent = 'Copied.'
  } catch {
    told.textContent = 'The browser did not let the page copy it: the link is in the address bar.'
  }
}

async function openAddress() {
  const signal = begin()
  if (!address) {
    showStart()
    return
  }

  const wanted = parseLink(address)
  showStart()
  if (!wanted) {
    linked({ title: 'This address is not a link to a recording', text: `The links are ${LinkForms.join(', ')}.` })
    return
  }

  await started
  if (!signal.aborted) {
    await openLink(wanted, signal)
  }
}

// Says what a link names when the page cannot open it: the command of the helper that can, and the page it serves.
function linked(told) {
  byId('linked').hidden = !told
  if (told) {
    byId('linked-title').textContent = told.title
    byId('linked-text').textContent = told.text
    byId('linked-help').hidden = !told.command
    byId('linked-command').textContent = told.command ?? ''
    byId('linked-open').hidden = !told.url
    byId('linked-open').setAttribute('href', told.url ?? '#')
  }
}

// The recordings of the local helper (tools/recording-player-server.mjs), from Testiny or from a recording store (a
// folder or an Azure Blob container): only on localhost, where the helper serves the page and its Content Security
// Policy lets the page reach it. The public page never asks.
const source = createSource({ fetch: (...request) => fetch(...request) })
// The helper answers; offered is null while it cannot read its source, or without a helper.
let offered = null
let search = new AbortController()
// What the list of the helper says of itself.
let listStatus = ''

const sourceStatus = text => {
  listStatus = text
  byId('source-status').textContent = text
}

function beginSearch() {
  search.abort()
  search = new AbortController()
  return search.signal
}

const projectOf = item => ({ id: item.id, key: item.key || String(item.id), name: item.name })

async function findCases(event) {
  event?.preventDefault()
  if (!offered) {
    return
  }

  begin()
  const project = source.store ? null : offered.projects.find(item => String(item.id) === byId('source-project').value)
  const signal = beginSearch()
  byId('source-sets').replaceChildren()
  sourceStatus('Finding the cases…')
  try {
    const cases = await source.findCases(project?.id, byId('source-query').value.trim(), { signal })
    signal.throwIfAborted()
    sourceStatus(cases.length === 0 ? 'No case matches.' : `${cases.length} case(s). Choose one to see its recordings.`)
    byId('source-cases').replaceChildren(...cases.map(item => element('li', {},
      element('button', { type: 'button', class: 'set', onclick: () => showSets(project, item) },
        element('span', { class: 'base' }, caseLabel(source, item.id)),
        item.title ? element('span', { class: 'parts' }, item.title) : null))))
  } catch (error) {
    if (!signal.aborted) {
      sourceStatus(error.message)
    }
  }
}

// The case that the viewer chose, which ends a link that is still looked up.
function showSets(project, testCase) {
  begin()
  findSets(project, testCase)
}

// Lists the recordings of a case and gives { sets, library }, newest first; null when a later search or an error ended it.
async function findSets(project, testCase) {
  const signal = beginSearch()
  const label = caseLabel(source, testCase.id)
  sourceStatus(`Finding the recordings of ${label}…`)
  try {
    const sets = await source.setsOf(project?.id, testCase.id, { signal })
    signal.throwIfAborted()
    const named = testCase.title ? `${label} · ${testCase.title}` : label
    sourceStatus(sets.length === 0 ? `${label} has no recording.` : `${named}: ${sets.length} recording(s), the newest first.`)
    const caseId = String(testCase.id)
    const library = {
      place: { project: project?.key ?? StoreProject, caseId },
      entries: sets.map(set => entryOf(source.recordingSet(caseId, set), { key: setKeyOf(set.base), label: setLabel(set) })),
    }
    byId('source-sets').replaceChildren(...sets.map((set, index) => element('li', {},
      element('button', { type: 'button', class: 'set', onclick: () => openListed(library, index) },
        element('span', { class: 'base' }, setLabel(set)),
        element('span', { class: 'parts' }, [`${set.files.length} file(s)`, ...missingOf(set)].join(' · '))),
      index < sets.length - 1
        ? element('button', { type: 'button', class: 'link-button', 'aria-label': `Compare ${setLabel(set)} with an older recording`, onclick: () => compare(library, { newer: library.entries[index].key }) }, 'Compare with an older one')
        : null)))
    return { sets, library }
  } catch (error) {
    if (!signal.aborted) {
      sourceStatus(error.message)
    }

    return null
  }
}

async function openListed(library, index, { signal = begin(), step = null, keepAddress = false } = {}) {
  const entry = library.entries[index]
  say(`Downloading ${entry.set.base}…`)
  await play(library, entry, { signal, step })
  if (!signal.aborted && !keepAddress) {
    setAddress(currentLink())
  }
}

// Opens what a link names, or says why not: another source, a project, a case or a recording that is not there.
async function openLink(wanted, signal) {
  const store = wanted.project === StoreProject
  const label = linkedCase(wanted)
  if (!offered) {
    if (byId('source').hidden) {
      linked({
        title: `A recording of ${label}`,
        text: `Recordings of ${store ? 'a store' : 'Testiny'} open through the player's helper on your computer, which reads them with your own access. Start it in docs/42for.net of the repository, then open the same link there.`,
        command: helperCommand(wanted),
        url: helperLink(wanted),
      })
    }

    return
  }

  if (store !== source.store) {
    linked({
      title: `A recording of ${label}`,
      text: `This link is to a recording ${store ? 'in a store' : 'of Testiny'}, and this helper reads ${source.store ? 'a store' : 'Testiny'}. Start the helper for it, then load this page again.`,
      command: helperCommand(wanted),
    })
    return
  }

  const project = store ? null : offered.projects.find(item => [item.key, String(item.id)].some(name => name.toLowerCase() === wanted.project.toLowerCase()))
  if (!store && !project) {
    linked({ title: `A recording of ${label}`, text: `The helper offers no project ${wanted.project}. Its projects are ${offered.projects.map(item => item.key).join(', ')}; another one needs a key that may read it, or --project <id>.` })
    return
  }

  if (project) {
    byId('source-project').value = String(project.id)
  }

  try {
    const testCase = await source.caseOf(project?.id, wanted.caseId, { signal })
    if (!testCase) {
      linked({ title: `There is no ${label}`, text: `The ${store ? 'store' : 'project'} has no such case.` })
      return
    }

    const found = await findSets(project, testCase)
    if (!found || signal.aborted) {
      return
    }

    const { sets, library } = found
    if (wanted.mode === 'compare' && sets.length > 0) {
      await compare(library, wanted, { signal, step: wanted.step, keepAddress: true })
      return
    }

    const listed = wanted.set ? sets.find(set => setKeyOf(set.base) === wanted.set) : newestOf(sets)
    if (!listed) {
      linked(wanted.set
        ? { title: `This recording of ${label} is not there`, text: `The case has no recording ${wanted.set}.${sets.length > 0 ? ' Its recordings are listed below.' : ''}` }
        : { title: `${label} has no recording`, text: 'No test published a recording to this case yet.' })
      return
    }

    await openListed(library, sets.indexOf(listed), { signal, step: wanted.step, keepAddress: true })
  } catch (error) {
    if (!signal.aborted) {
      linked({ title: `A recording of ${label}`, text: error.message })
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

  const found = await source.connect().catch(() => null)
  if (!found) {
    return // no helper: the page was served some other way
  }

  try {
    const { projects = [], named = false } = found.store ? {} : await source.projects()
    byId('source-project').replaceChildren(...projects.map(project => element('option', { value: project.id }, [project.key, project.name].filter(Boolean).join(' · '))))
    if (named) {
      sourceStatus('The key may not list every project, so these are only the ones the helper knows. For another one, start it with --project <id>.')
    }

    offered = { projects: projects.map(projectOf) }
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
  // A choice made while the dropped folder is read wins over it.
  const signal = begin()
  try {
    const items = await droppedItems(event.dataTransfer)
    if (!signal.aborted) {
      await openFiles(items, signal)
    }
  } catch (error) {
    if (!signal.aborted) {
      showStart()
      problem(`The files could not be read: ${error.message}`)
    }
  }
})

byId('choose').addEventListener('click', () => picker.click())
byId('open').addEventListener('click', () => picker.click())
picker.addEventListener('change', async () => {
  const items = itemsOf(picker.files)
  picker.value = ''
  if (items.length > 0) {
    await openFiles(items)
  }
})

byId('source-search').addEventListener('submit', findCases)
byId('to-source').addEventListener('click', () => {
  begin()
  setAddress('')
  showStart()
})
byId('copy-link').addEventListener('click', () => copyLink(byId('copied')))
byId('compare-copy').addEventListener('click', () => copyLink(byId('compare-copied')))
byId('compare-older').addEventListener('click', () => compare(shown.library, { newer: shown.entry.key }))

byId('speed').addEventListener('change', event => {
  pane.rate = Number(event.target.value)
})
byId('captions').addEventListener('change', event => {
  pane.captions = event.target.checked
})
byId('actions').addEventListener('change', event => list.classList.toggle('with-actions', event.target.checked))

document.addEventListener('keydown', event => {
  if (event.ctrlKey || event.metaKey || event.altKey || keepsKey(event.target, event.key)) {
    return
  }

  if (!views.compare.hidden) {
    if (comparison.press(event.key)) {
      event.preventDefault()
    }

    return
  }

  if (views.player.hidden) {
    return
  }

  const act = { n: () => moveStep(1), p: () => moveStep(-1), ' ': () => pane.toggle() }[event.key.toLowerCase()]
  if (act) {
    event.preventDefault()
    act()
  }
})

const started = startSource()
for (const name of ['popstate', 'hashchange']) {
  window.addEventListener(name, () => {
    if ((location.hash ?? '') !== address) {
      address = location.hash ?? ''
      openAddress()
    }
  })
}

if (address) {
  openAddress()
}
