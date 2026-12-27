// The parts of a comparison as elements: its steps, its timeline, what the tests were given, and the differences of one
// step. What a click does is the caller's. The words of the recordings are data, so they go in as text only.
import { element, link } from './dom.js'
import { outcomeChip } from './panels.js'
import { countedOutput, isCounted } from './recording-compare.js'
import { formatTime, linksOf } from './recording-set.js'
import { similarity, wordRuns } from './comparison-text.js'

// The words of the page for a step's status; the two rows of a replaced step have their own.
const Statuses = {
  same: 'Same',
  changed: 'Changed',
  added: 'New',
  removed: 'Removed',
  moved: 'Moved',
  replaced: 'Replaced',
  'not-reached': 'Not reached',
}

// The picture is the word of a row only when nothing else in it changed.
const isPictureOnly = row => row.status === 'same' && Boolean(row.picture?.counts)

export const statusOf = row => (isPictureOnly(row) ? 'Picture differs' : row.status === 'replaced' && row.newer ? 'Replacement' : Statuses[row.status])

const numberOf = side => (side ? side.caseStep ?? side.index : null)

// The number of a step, "4 → 5" when it is another one in the newer recording, "·" for the preparation.
export function numbersOf({ older, newer }) {
  const numbers = [older, newer].map(numberOf).filter(number => number !== null)
  if (newer?.index === 0 || older?.index === 0) {
    return '·'
  }

  return numbers.length === 2 && numbers[0] === numbers[1] ? String(numbers[0]) : numbers.join(' → ')
}

export const titleOfRow = row => (row.newer ?? row.older).title

// A row in words: "Step 4 → 5 · Open the login page", "Preparation".
export const nameOfRow = row => (numbersOf(row) === '·' ? titleOfRow(row) : `Step ${numbersOf(row)} · ${titleOfRow(row)}`)

const plural = (count, one, many = `${one}s`) => `${count} ${count === 1 ? one : many}`

// What differs in a row, a few words each; a muted one is no difference of its own.
export function marksOf(row) {
  const events = row.events.filter(isCounted).length
  const output = countedOutput(row)
  return [
    row.title ? { text: 'title' } : null,
    row.expected ? { text: 'expected result' } : null,
    row.outcome ? { text: 'outcome' } : null,
    events > 0 ? { text: `transcript ${events}` } : null,
    output > 0 ? { text: `output ${output}` } : null,
    output === 0 && (row.output?.again.length > 0 || row.output?.page) ? { text: 'output as before', muted: true } : null,
  ].filter(Boolean)
}

export const statusNode = row => element('span', { class: `status ${isPictureOnly(row) ? 'picture' : row.status}` }, statusOf(row))

// Whether a row is one of those that "changes only" and the way from change to change show.
export const isChange = row => row.status !== 'same' || Boolean(row.picture?.counts)

export function countsText(rows) {
  const counts = new Map()
  for (const row of rows.filter(row => row.status !== 'replaced' || row.newer)) {
    counts.set(row.status, (counts.get(row.status) ?? 0) + 1)
  }

  const words = { changed: 'changed', added: 'new', removed: 'removed', moved: 'moved', replaced: 'replaced', 'not-reached': 'not reached', same: 'the same' }
  return Object.entries(words).filter(([status]) => counts.has(status)).map(([status, word]) => `${counts.get(status)} ${word}`).join(', ')
}

const markNodes = row => marksOf(row).concat(row.picture?.marks ?? []).map(({ text, muted }) => element('span', { class: `difference ${muted ? 'muted' : ''}` }, text))

// The items of the list of steps; data-row is the row's.
export function rowItems(rows, { onChoose }) {
  return rows.map((row, index) => element('li', { class: `compared ${row.status}`, 'data-row': index },
    element('button', { type: 'button', class: 'head', onclick: () => onChoose(index) },
      element('span', { class: 'number' }, numbersOf(row)),
      element('span', { class: 'name' }, titleOfRow(row)),
      statusNode(row),
      element('span', { class: 'marks' }, markNodes(row)))))
}

// Brings the item of a row up to date with its picture, which is known later than the rest.
export function updateRow(item, row) {
  item.classList.toggle('picture', isPictureOnly(row))
  item.querySelector('.status').replaceWith(statusNode(row))
  item.querySelector('.marks').replaceChildren(...markNodes(row))
}

// Names a segment of the time line by its row, as updateRow does an item of the list; start is where the row starts.
export function updateSegment(segment, row, start) {
  const label = `${nameOfRow(row)}: ${statusOf(row)}`
  segment.classList.toggle('picture', isPictureOnly(row))
  segment.setAttribute('title', label)
  segment.setAttribute('aria-label', `${label}, at ${formatTime(start)}`)
}

// The steps on the common clock, a button each over both lanes; a side that does not have the step has no bar.
export function segmentItems(rows, clock, { onChoose }) {
  return rows.map((row, index) => {
    const start = clock.startOf(index)
    if (start === null) {
      return null
    }

    const segment = element('button', { type: 'button', class: `compared-segment ${row.status}`, 'data-row': index, onclick: () => onChoose(index) },
      ['older', 'newer'].map(side => element('span', { class: `lane ${row[side] ? '' : 'absent'}` })))
    updateSegment(segment, row, start)
    segment.style.left = `${(start / clock.length) * 100}%`
    segment.style.width = `${(clock.lengthOf(index) / clock.length) * 100}%`
    return segment
  }).filter(Boolean)
}

const localTime = text => {
  const time = new Date(text ?? '')
  return Number.isNaN(time.getTime()) ? null : time.toLocaleString()
}

// What a side is: its outcome, commit, branch or pull request, and when it was recorded.
export function sideChips({ entry, recording: { timeline } }) {
  const links = timeline ? linksOf(timeline) : null
  const commit = links?.commit ?? (entry.commit ? { label: entry.commit } : null)
  const branch = timeline?.run?.branch
  const recorded = localTime(timeline?.run?.startedAt)
  return [
    timeline ? outcomeChip(timeline.outcome) : null,
    commit ? link({ ...commit, label: `Commit ${commit.label}` }, 'chip') : null,
    links?.pullRequest ? link({ ...links.pullRequest, label: `Pull request ${links.pullRequest.label}` }, 'chip') : branch ? element('span', { class: 'chip' }, `Branch ${branch}`) : null,
    recorded ? element('span', { class: 'chip quiet' }, `Recorded ${recorded}`) : null,
  ].filter(Boolean)
}

// ---- Texts with their differences ----

const Signs = { removed: '−', added: '+', kept: ' ' }

// A text whose runs of words that the other side does not have are marked.
const marked = (runs, side) => runs.map(run => (run.same || !run[side] ? run[side] : element(side === 'older' ? 'del' : 'ins', {}, run[side])))

// Two versions of a text, one below the other, with their other words marked.
function versions(older, newer) {
  const runs = wordRuns(older, newer)
  return [
    element('p', { class: 'version removed' }, element('span', { class: 'sign', 'aria-label': 'older' }, Signs.removed), ' ', element('span', {}, marked(runs, 'older'))),
    element('p', { class: 'version added' }, element('span', { class: 'sign', 'aria-label': 'newer' }, Signs.added), ' ', element('span', {}, marked(runs, 'newer'))),
  ]
}

const lineOf = (change, content) => element('span', { class: `line ${change}` }, element('span', { class: 'sign' }, Signs[change]), ' ', content, '\n')

// Lines of a text as { change, text }, null for lines that are left out, without the indent that all of them have; words
// are marked in lines that changed one by one.
function lineNodes(all) {
  const indent = Math.min(...all.filter(line => line?.text.trim()).map(({ text }) => text.length - text.trimStart().length))
  const lines = all.map(line => line && { ...line, text: line.text.slice(Number.isFinite(indent) ? indent : 0) })
  const nodes = []
  for (let index = 0; index < lines.length; index++) {
    const start = index
    while (lines[index]?.change === 'removed') {
      index++
    }

    const removed = lines.slice(start, index)
    const middle = index
    while (lines[index]?.change === 'added') {
      index++
    }

    const added = lines.slice(middle, index)
    const areOneByOne = removed.length > 0 && removed.length === added.length && removed.every((line, at) => similarity(line.text, added[at].text) >= 0.5)
    const runs = areOneByOne ? removed.map((line, at) => wordRuns(line.text, added[at].text)) : null
    nodes.push(...removed.map((line, at) => lineOf('removed', runs ? marked(runs[at], 'older') : line.text)))
    nodes.push(...added.map((line, at) => lineOf('added', runs ? marked(runs[at], 'newer') : line.text)))
    if (index < lines.length) {
      nodes.push(lines[index] === null ? element('span', { class: 'line gap' }, '⋯\n') : lineOf('kept', lines[index].text))
    }
  }

  return element('pre', { class: 'lines', tabindex: 0 }, nodes)
}

// ---- What the tests were given ----

const Code = {
  same: 'The code of the test is the same.',
  changed: 'The code of the test changed.',
  unknown: 'Whether the code of the test changed is not known.',
}

// What the input model of a side tells also when the test had none of it.
const Declared = new Set(['Variant', 'Declared model', 'Placeholders'])

function givenTable(rows, hasInput) {
  const cell = (row, side) => element('td', {}, row[side] ?? element('span', { class: 'unknown' }, Declared.has(row.label) && hasInput[side] ? 'none' : 'not known'))
  return element('table', {},
    element('thead', {}, element('tr', {}, element('td', {}), element('th', { scope: 'col' }, 'Older'), element('th', { scope: 'col' }, 'Newer'))),
    element('tbody', {}, rows.flatMap(row => [
      element('tr', {}, element('th', { scope: 'row' }, row.label), cell(row, 'older'), cell(row, 'newer')),
      row.lines?.length > 0 ? element('tr', {}, element('td', { colspan: 3 }, lineNodes(row.lines))) : null,
    ])))
}

// What the two tests were given: a table of what differs, or one line. What is only another generated word is folded.
export function givenNodes({ inputs, code, notices }) {
  const [rows, muted] = [inputs.filter(row => !row.muted), inputs.filter(row => row.muted)]
  const hasInput = Object.fromEntries(['older', 'newer'].map(name => [name, !notices.some(notice => notice.code === 'no-input' && notice.side === name)]))
  const same = hasInput.older && hasInput.newer ? 'Both tests were given the same.' : 'Nothing differs in what is known of what the tests were given.'
  return [
    rows.length > 0
      ? element('details', { open: true }, element('summary', {}, `What the tests were given differs in ${plural(rows.length, 'thing')}. ${Code[code]}`), givenTable(rows, hasInput))
      : element('p', {}, `${same} ${Code[code]}`),
    muted.length > 0 ? element('details', { class: 'muted' }, element('summary', {}, 'Other generated words and names'), givenTable(muted, hasInput)) : null,
  ].filter(Boolean)
}

// ---- The differences of one step ----

// Why a changed event is shown and what it means; only 'name' counts.
const Reasons = {
  generated: 'only a generated value differs',
  data: 'other test data',
  follows: 'follows from other test data',
  order: 'the same names in another order',
  name: 'another one of the generated names',
  'not-reached': 'not reached',
}

const Changes = {
  changed: ['~', 'Changed'],
  added: ['+', 'New'],
  removed: ['−', 'Removed'],
  moved: ['↕', 'Moved within the step'],
  kept: ['', 'The same'],
}

const textOf = event => (event.count > 1 ? `${event.text} (${event.count} times)` : event.text)

// An event with what it was in each recording: the raw texts, and the way to their times.
function eventNode({ change, why, older, newer }, onSeek) {
  const [sign, word] = Changes[change]
  // Of two texts that are the same without their generated values, the raw ones show what differs.
  const isRaw = older && newer && older.text === newer.text
  const texts = change === 'changed'
    ? isRaw ? [older.source.text ?? '', newer.source.text ?? ''] : [textOf(older), textOf(newer)]
    : [textOf(newer ?? older)]
  const failed = event => (event && event.passed === false ? element('span', { class: 'failed' }, ' (failed)') : null)
  const raw = [['older', 'Older', older], ['newer', 'Newer', newer]].filter(([, , event]) => event)
  return element('li', { class: `event-change ${change} ${why && why !== 'name' ? 'muted' : ''}` },
    element('details', {},
      element('summary', {},
        sign ? element('span', { class: 'sign', role: 'img', 'aria-label': word }, sign) : null,
        element('span', { class: 'texts' },
          texts.length === 2 ? versions(...texts) : element('span', {}, texts[0], failed(newer ?? older)),
          why ? element('span', { class: 'reason' }, Reasons[why]) : null,
          texts.length === 2 && older.passed !== newer.passed ? element('span', { class: 'reason failed' }, newer.passed ? 'failed in the older recording' : 'failed in the newer recording') : null)),
      element('dl', { class: 'raw' }, raw.flatMap(([side, label, event]) => [
        element('dt', {}, element('button', { type: 'button', class: 'link-button', onclick: () => onSeek(side, event.startMs) }, `${label} at ${formatTime(event.startMs)}`)),
        element('dd', {}, event.source.text ?? ''),
      ]))))
}

// The transcript: every difference, and what stayed the same between them folded.
function transcriptNodes(events, onSeek) {
  const nodes = []
  let kept = []
  const flush = () => {
    if (kept.length > 0) {
      nodes.push(element('li', { class: 'kept-events' }, element('details', {}, element('summary', {}, `${plural(kept.length, 'event')} the same`), element('ul', { class: 'event-changes' }, kept.map(item => eventNode(item, onSeek))))))
      kept = []
    }
  }
  for (const item of events) {
    if (item.change === 'kept') {
      kept.push(item)
    } else {
      flush()
      nodes.push(eventNode(item, onSeek))
    }
  }

  flush()
  return element('ul', { class: 'event-changes' }, nodes)
}

const Wholes = {
  added: 'only in the newer recording',
  removed: 'only in the older recording',
  kind: 'became something else',
  renamed: 'only its name differs',
}

const listOf = names => (names.length > 1 ? `${names.slice(0, -1).join(', ')} and ${names.at(-1)}` : names[0] ?? '')

function blockNode(block, nameOf) {
  const facts = [
    block.why === 'name' ? null : Wholes[block.change],
    block.previous ? `was ${block.previous}` : null,
    block.toast ? 'a notification, which does not count' : null,
    block.why === 'order' ? `${Reasons.order}, which does not count` : block.why ? Reasons[block.why] : null,
    block.alsoIn.length > 0 ? `also in ${listOf(block.alsoIn.map(nameOf))}` : null,
    block.nearlyIn.length > 0 ? `nearly so in ${listOf(block.nearlyIn.map(nameOf))}` : null,
  ].filter(Boolean)
  const lines = [['kept', block.before], ['removed', block.removed], ['added', block.added], ['kept', block.after]].flatMap(([change, texts]) => texts.map(text => ({ change, text })))
  return element('li', { class: `block ${block.counts ? '' : 'muted'}` },
    element('p', { class: 'where' }, element('code', {}, [block.observation, block.path && !['$', '$.aria'].includes(block.path) ? block.path : null].filter(Boolean).join(' ')), facts.length > 0 ? ` ${facts.join('; ')}` : null),
    lineNodes(lines))
}

function outputNodes({ page, blocks, again, cut }, { nameOf, onChooseKey }) {
  const earlier = new Map()
  for (const { from, near, block } of again) {
    const key = `${from}|${near}`
    earlier.set(key, { from, near, blocks: [...(earlier.get(key)?.blocks ?? []), block] })
  }

  const blockList = shown => element('ul', { class: 'blocks' }, shown.map(block => blockNode(block, nameOf)))
  const goTo = (key, text = nameOf(key)) => element('button', { type: 'button', class: 'link-button', onclick: () => onChooseKey(key) }, text)
  // A change that is only nearly that of an earlier step has other words, which can be read here too.
  const againNode = ({ from, near, blocks: shown }) => (near
    ? element('div', { class: 'again nearly' }, element('details', {}, element('summary', {}, `${plural(shown.length, 'change')} nearly as in ${nameOf(from)}`), blockList(shown)), goTo(from, `Go to ${nameOf(from)}`))
    : element('p', { class: 'again' }, `${plural(shown.length, 'change')} as in `, goTo(from), '.'))
  return [
    page ? element('p', { class: 'other-page' }, 'The step ends on another page', page.again ? [', as ', goTo(page.again)] : null, ': ', element('code', {}, page.older), ' became ', element('code', {}, page.newer), '. What the two pages show is not compared.') : null,
    blocks.length > 0 ? blockList(blocks) : null,
    ...[...earlier.values()].map(againNode),
    cut.length > 0 ? element('p', { class: 'again' }, `The recordings left out lines of ${listOf(cut)}: a difference in them is not seen here.`) : null,
  ].filter(Boolean)
}

const Sentences = {
  added: 'Only the newer recording has this step.',
  removed: 'Only the older recording has this step.',
  moved: 'The step is at another place of the test.',
}

function sentenceOf(row, result, nameOf) {
  if (row.status === 'not-reached') {
    return `The ${row.older ? 'newer' : 'older'} recording failed before this step.`
  }

  if (row.status === 'replaced') {
    return row.newer ? `The newer recording has this step in place of ${nameOf(row.replaces)}.` : `The newer recording has ${nameOf(row.replaces)} in its place.`
  }

  return Sentences[row.status] ?? null
}

// The differences of a row: its title and expected result, transcript and output. eventsOf(side, step) gives the events
// of a step that only one side has; onSeek(side, ms) goes to a time of a recording and onChooseKey(key) to another row.
export function detailNodes(row, { result, eventsOf, nameOf, onSeek, onChooseKey }) {
  const { older, newer } = row
  const sentence = sentenceOf(row, result, nameOf)
  const nodes = [
    element('h2', { tabindex: -1 }, nameOfRow(row), ' ', statusNode(row)),
    sentence ? element('p', { class: 'sentence' }, sentence) : null,
  ]
  const section = (title, ...content) => nodes.push(element('section', {}, element('h3', {}, title), ...content))
  if (!older || !newer) {
    const side = older ? 'older' : 'newer'
    const step = row[side]
    if (step.expected) {
      section('Expected result', element('p', {}, step.expected))
    }

    const events = eventsOf(side, step)
    if (events.length > 0) {
      section('Transcript', element('ul', { class: 'event-changes' }, events.map(event => element('li', { class: 'event-change' },
        element('button', { type: 'button', class: 'link-button', onclick: () => onSeek(side, event.startMs) }, formatTime(event.startMs)), ' ', event.text ?? ''))))
    }

    return nodes.filter(Boolean)
  }

  if (row.title) {
    section('Title', versions(older.title, newer.title))
  }

  if (row.expected) {
    section('Expected result', versions(older.expected ?? '', newer.expected ?? ''))
  } else if (newer.expected) {
    section('Expected result', element('p', {}, newer.expected))
  }

  if (row.outcome) {
    section('Outcome', element('p', {}, `${older.outcome} in the older recording, ${newer.outcome} in the newer one.`))
  }

  if (row.events.length > 0) {
    const isSame = row.events.every(({ change }) => change === 'kept')
    section('Transcript', isSame ? element('p', { class: 'again' }, 'Nothing differs.') : null, transcriptNodes(row.events, onSeek))
  }

  if (row.output) {
    section('What the product showed', ...outputNodes(row.output, { nameOf, onChooseKey }))
  } else if (!result.borrowed && !result.notices.some(({ code }) => code === 'no-output')) {
    section('What the product showed', element('p', { class: 'again' }, 'Nothing differs.'))
  }

  return nodes.filter(Boolean)
}
