// The recording player's logic, without the page: which file of a recording set is what, the steps of a timeline
// (42.ui-automation.timeline.v1), its QA review (42.ui-automation.review.v1), the input and output models of its test
// (42.ui-automation.input.v1, 42.ui-automation.output.v1), WebVTT and SRT, the links of a recording, and the names of
// the local helper's source. No DOM and no network, so Node's test
// runner checks it (docs/42for.net/test/recording-player.test.mjs).

export const TimelineSchemaPrefix = '42.ui-automation.timeline.'

export const ReviewSchemaPrefix = '42.ui-automation.review.'

export const InputSchemaPrefix = '42.ui-automation.input.'

export const OutputSchemaPrefix = '42.ui-automation.output.'

// The repository the recorded tests live in: the source, commit and pull request links.
export const RepositoryUrl = 'https://github.com/akobr/mono.me'

// The web link of a Testiny case with {id}, for a timeline whose case has no url. Null: a link names the case's project
// (https://app.testiny.io/2SP/testcases/tc/181), which only the recording knows; such a case has no link.
export const TestinyCaseUrl = null

const Suffixes = [
  ['.chapters.vtt', 'chapters'],
  ['.timeline.json', 'timeline'],
  ['.review.json', 'review'],
  ['.input.json', 'input'],
  ['.output.json', 'output'],
  ['.vtt', 'captions'],
  ['.srt', 'srt'],
  ['.webm', 'video'],
  ['.mp4', 'video'],
  ['.log', 'log'],
]

// The names of a test's files in a run's artifacts (not published): one set per folder.
const ArtifactNames = {
  'recording.webm': 'video',
  'recording.vtt': 'captions',
  'chapters.vtt': 'chapters',
  'recording.srt': 'srt',
  'recording.log': 'log',
  'timeline.json': 'timeline',
  'review.json': 'review',
  'input.json': 'input',
  'output.json': 'output',
}

// A second download of a file gets " (1)" before its extension.
const DownloadCopy = / \(\d+\)(?=\.[^.]+$)/

// A case id that can name a set (RecordingSetName): letters, digits, '.', '_' and '-', starting and ending with a letter
// or a digit, e.g. 181 or SCH-TYP-06.
export const CaseId = /^[A-Za-z0-9](?:[A-Za-z0-9._-]*[A-Za-z0-9])?$/

// A set's file: case-<id>-<yyyyMMdd>-<commit7>, -<variant> for a set of a variant of a data-driven test, and its suffix
// (RecordingSetName). The id runs up to the last -<date>-<commit> before the variant or the suffix, so it may contain
// '-': case-SCH-TYP-06-20261219-3a6b6db.timeline.json is the timeline of SCH-TYP-06. The commit is at most 7 letters,
// digits and '_'; the variant is its $name with each '-' written as '_', case-491-20261219-3a6b6db-two_words.webm.
// Groups: 1 the base name, 2 the case id, 3 the day, 4 the commit, 5 the variant, 6 the suffix.
export const SetFile = /^(case-([A-Za-z0-9](?:[A-Za-z0-9._-]*[A-Za-z0-9])?)-(\d{8})-([A-Za-z0-9_]{1,7})(?:-([A-Za-z0-9_]+))?)\.(.+)$/

// The parts of a set's file name ({ base, caseId, date: "yyyy-MM-dd", commit, variant, suffix }; variant the $name with
// '-' again, null without one), or null for another name, such as one whose date is no real day.
export function setFileOf(name) {
  const match = SetFile.exec(String(name ?? ''))
  if (!match) {
    return null
  }

  const [, base, caseId, digits, commit, variant, suffix] = match
  const date = `${digits.slice(0, 4)}-${digits.slice(4, 6)}-${digits.slice(6)}`
  return isDay(date) ? { base, caseId, date, commit, variant: variant?.replaceAll('_', '-') ?? null, suffix } : null
}

// Whether yyyy-MM-dd is a real day: 2026-02-30 would be read as 2026-03-02.
function isDay(date) {
  const read = new Date(`${date}T00:00:00Z`)
  return !Number.isNaN(read.getTime()) && read.toISOString().startsWith(date)
}

// The name of a set without its case, as links write it: "20261224-3e91e25", "20261224-3e91e25-two_words". Null for the
// base of no published set, such as "recording" of a run's artifacts.
export function setKeyOf(base) {
  const set = setFileOf(`${base}.webm`)
  return set ? set.base.slice(`case-${set.caseId}-`.length) : null
}

// The kind and the base name of a file of a recording set, or null for a file of no set. "case-2-20261203-6eeca7d.webm"
// is the video of the set "case-2-20261203-6eeca7d", "case-SCH-TYP-06-20261219-3a6b6db.webm" (a store's, whose case id
// may contain '-') of the set "case-SCH-TYP-06-20261219-3a6b6db"; "recording.webm" of a run's artifacts is the video of
// the set "recording".
export function classify(name, folder = '') {
  const plain = String(name).replace(DownloadCopy, '')
  const lower = plain.toLowerCase()
  if (ArtifactNames[lower]) {
    return { kind: ArtifactNames[lower], base: folder ? `${folder}/recording` : 'recording' }
  }

  for (const [suffix, kind] of Suffixes) {
    if (lower.endsWith(suffix) && lower.length > suffix.length) {
      const base = plain.slice(0, plain.length - suffix.length)
      return { kind, base: folder ? `${folder}/${base}` : base }
    }
  }

  return null
}

// The recording sets in the given files ({ name, folder? } and anything else, kept as the set's parts), newest name
// first. Files of one folder and of one kind each, whatever their names, are one set: the viewer dropped one recording.
// Files of separate folders stay separate sets, and so do those that name two different published sets: the timeline of
// one recording never goes with the video of another.
export function groupFiles(files) {
  const sets = new Map()
  const known = []
  for (const file of files) {
    const kind = classify(file.name, file.folder ?? '')
    if (!kind) {
      continue
    }

    known.push({ file, folder: file.folder ?? '', ...kind })
    const set = sets.get(kind.base) ?? { base: kind.base }
    if (!set[kind.kind]) {
      set[kind.kind] = file
    }

    sets.set(kind.base, set)
  }

  if (sets.size > 1) {
    const kinds = known.map(item => item.kind)
    const named = known.map(item => setFileOf(item.file.name.replace(DownloadCopy, ''))?.base).filter(Boolean)
    if (new Set(kinds).size === kinds.length && new Set(known.map(item => item.folder)).size === 1 && new Set(named).size <= 1) {
      const merged = { base: (known.find(item => item.kind === 'video') ?? known[0]).base }
      for (const item of known) {
        merged[item.kind] = item.file
      }

      return [merged]
    }
  }

  // Every test of a run has its input and output model, recorded or not: next to recordings, a set of these two alone is
  // no recording to choose.
  const all = [...sets.values()].sort((left, right) => right.base.localeCompare(left.base))
  const recorded = all.filter(set => Object.keys(set).some(kind => !['base', 'input', 'output'].includes(kind)))
  return recorded.length > 0 ? recorded : all
}

// What a set has, for the chooser: "video, captions, timeline".
export function partsOf(set) {
  return ['video', 'captions', 'srt', 'chapters', 'timeline', 'input', 'output', 'review', 'log'].filter(kind => set[kind]).join(', ')
}

// What a listed set ({ files: [{ name }] }) lacks, in words: without a video or a timeline it is no whole recording, and
// without models its steps' output cannot be compared.
export function missingOf(set) {
  const kinds = new Set(set.files.map(file => classify(file.name)?.kind))
  return [['video', 'no video'], ['timeline', 'no steps'], ['output', 'no models']].filter(([kind]) => !kinds.has(kind)).map(([, words]) => words)
}

// Whether a listed set can be watched with its steps.
export const isComplete = set => !missingOf(set).some(words => words !== 'no models')

// The set to open for a link that names none: the newest whole one, else the newest. The sets come newest first.
export const newestOf = sets => sets.find(isComplete) ?? sets[0] ?? null

// A listed set in words: its day, commit and variant.
export const setLabel = set => [set.date, set.commit, set.variant].filter(Boolean).join(' · ')

// An SRT file as WebVTT: the header, and a dot before the milliseconds.
export function srtToVtt(text) {
  const body = String(text).replace(/^﻿/, '').replace(/\r\n?/g, '\n')
  return `WEBVTT\n\n${body.replace(/(\d{2}:\d{2}:\d{2}),(\d{3})/g, '$1.$2')}`
}

function seconds(timestamp) {
  const parts = timestamp.trim().split(':').map(Number)
  if (parts.some(Number.isNaN)) {
    return Number.NaN
  }

  return parts.reduce((total, part) => total * 60 + part, 0)
}

// The cues of a WebVTT file: start and end in milliseconds, and the text.
export function parseVtt(text) {
  const blocks = String(text).replace(/^﻿/, '').replace(/\r\n?/g, '\n').split(/\n{2,}/)
  const cues = []
  for (const block of blocks) {
    const lines = block.split('\n')
    const timing = lines.findIndex(line => line.includes('-->'))
    if (timing < 0 || /^(NOTE|STYLE|REGION)\b/.test(lines[0])) {
      continue
    }

    const [from, rest] = lines[timing].split('-->')
    const start = seconds(from)
    const end = seconds(rest.trim().split(/\s+/)[0])
    if (Number.isNaN(start) || Number.isNaN(end)) {
      continue
    }

    cues.push({ startMs: start * 1000, endMs: end * 1000, text: lines.slice(timing + 1).join('\n').trim() })
  }

  return cues
}

const isObject = value => value !== null && typeof value === 'object'

// The timeline in the text of a timeline.json; throws when the text is not one.
export function readTimeline(text) {
  let timeline
  try {
    timeline = JSON.parse(String(text).replace(/^﻿/, ''))
  } catch {
    throw new Error('The timeline is not JSON.')
  }

  if (!timeline || typeof timeline !== 'object' || typeof timeline.schema !== 'string' || !timeline.schema.startsWith(TimelineSchemaPrefix)) {
    throw new Error(`The timeline is not a recording's timeline (schema ${TimelineSchemaPrefix}*).`)
  }

  if (!Array.isArray(timeline.steps ?? [])) {
    throw new Error('The timeline has no list of steps.')
  }

  const steps = timeline.steps ?? []
  if (!steps.every(isObject) || ![timeline, ...steps].every(({ events }) => !Array.isArray(events) || events.every(isObject))) {
    throw new Error('The timeline has a step or an event without its data.')
  }

  return timeline
}

const number = value => (typeof value === 'number' && Number.isFinite(value) ? value : 0)

// The QA review in the text of a review.json; throws when the text is not one.
export function readReview(text) {
  let review
  try {
    review = JSON.parse(String(text).replace(/^﻿/, ''))
  } catch {
    throw new Error('The review is not JSON.')
  }

  if (!review || typeof review !== 'object' || typeof review.schema !== 'string' || !review.schema.startsWith(ReviewSchemaPrefix)) {
    throw new Error(`The review is not a recording's QA review (schema ${ReviewSchemaPrefix}*).`)
  }

  return review
}

// The verdicts of a case step and of a case, as the review names them, with their labels; any other value is unreviewed.
export const StepVerdicts = {
  covered: 'Covered',
  partial: 'Partly covered',
  uncovered: 'Not covered',
  'not-narrated': 'Not narrated',
  'no-expectation': 'Nothing to check',
  unreviewed: 'Not reviewed',
}

export const CaseVerdicts = {
  covered: 'Covered',
  gaps: 'Gaps',
  unreviewed: 'Not reviewed',
}

const text = value => (typeof value === 'string' ? value.trim() : '')
const texts = value => (Array.isArray(value) ? value.map(text).filter(Boolean) : [])
const count = value => (Number.isInteger(value) && value >= 0 ? value : 0)
const known = (value, verdicts) => (Object.hasOwn(verdicts, value) ? value : 'unreviewed')

// What the Review tab shows of a review: who reviewed (or why no one did), and per case its verdict, summary, counts
// and steps with their verdicts, expected results, evidence, gaps and checks. Every value is text or a number; a verdict
// is one of StepVerdicts or CaseVerdicts.
export function reviewOf(review) {
  const reviewer = review.reviewer && typeof review.reviewer === 'object' && text(review.reviewer.model)
    ? { name: text(review.reviewer.name), model: text(review.reviewer.model) }
    : null
  const cases = (Array.isArray(review.cases) ? review.cases : []).filter(item => item && typeof item === 'object').map(item => {
    const counts = item.counts ?? {}
    const steps = (Array.isArray(item.steps) ? item.steps : []).filter(step => step && Number.isInteger(step.number)).map(step => ({
      number: step.number,
      action: text(step.action),
      expected: text(step.expected) || null,
      narrated: step.narrated !== false,
      verdict: known(step.verdict, StepVerdicts),
      evidence: texts(step.evidence),
      gaps: texts(step.gaps),
      checks: texts(step.checks),
    }))
    return {
      id: text(String(item.id ?? '')),
      title: text(item.title) || null,
      verdict: known(item.verdict, CaseVerdicts),
      summary: text(item.summary),
      error: text(item.error) || null,
      counts: {
        steps: count(counts.steps) || steps.length,
        covered: count(counts.covered),
        partial: count(counts.partial),
        uncovered: count(counts.uncovered),
        notNarrated: count(counts.notNarrated),
        noExpectation: count(counts.noExpectation),
        unreviewed: count(counts.unreviewed),
      },
      steps,
      extraSteps: (Array.isArray(item.extraSteps) ? item.extraSteps : []).map(step => text(step?.title)).filter(Boolean),
    }
  })

  return { reviewer, error: text(review.error) || null, cases }
}

// A case's counts in words: "4 of 5 steps backed · 1 gap".
export function countsText(counts) {
  const backed = counts.covered + counts.noExpectation
  const gaps = counts.partial + counts.uncovered + counts.notNarrated
  const parts = [`${backed} of ${counts.steps} step${counts.steps === 1 ? '' : 's'} backed`]
  if (gaps > 0) {
    parts.push(`${gaps} gap${gaps === 1 ? '' : 's'}`)
  }

  if (counts.unreviewed > 0) {
    parts.push(`${counts.unreviewed} not reviewed`)
  }

  return parts.join(' · ')
}

function readModel(content, prefix, what) {
  let model
  try {
    model = JSON.parse(String(content).replace(/^\uFEFF/, ''))
  } catch {
    throw new Error(`The ${what} is not JSON.`)
  }

  if (!model || typeof model !== 'object' || typeof model.schema !== 'string' || !model.schema.startsWith(prefix)) {
    throw new Error(`The ${what} is not a test's ${what} (schema ${prefix}*).`)
  }

  return model
}

// The input model in the text of an input.json, and the output model in that of an output.json, without what is no step;
// each throws when the text is not one.
export const readInput = content => readModel(content, InputSchemaPrefix, 'input model')

export function readOutput(content) {
  const output = readModel(content, OutputSchemaPrefix, 'output model')
  if (!Array.isArray(output.steps)) {
    throw new Error('The output model has no list of steps.')
  }

  return { ...output, steps: output.steps.filter(isObject) }
}

const objectOf = value => (value && typeof value === 'object' && !Array.isArray(value) ? value : {})
const shown = value => (typeof value === 'string' ? value : JSON.stringify(value, null, 2) ?? '')

// An array of lines is a text of several lines; any other array or object is shown as JSON.
const linesOf = value => (Array.isArray(value) && value.every(line => typeof line === 'string') ? value.join('\n') : shown(value))

// The labels of the fixed facts of a run in input.json, in their order; a name of the target (organization, project,
// view, as the suite's setup gives them) follows with its own name, its first letter in capitals.
const RunFacts = [
  ['runId', 'Run'],
  ['seed', 'Seed'],
  ['testSeed', 'Seed of the test'],
  ['profile', 'Profile'],
  ['target', 'Target'],
  ['user', 'User'],
]

const labelOf = name => name.charAt(0).toUpperCase() + name.slice(1)

// What the Model tab shows of the input and output models of a set (either may be null): the model as declared, its
// placeholders and the facts of the run, and per step its observations with their parts. Every value is text. An
// observation's parts are its properties as the file has them, so a kind this page does not know is shown too, and a
// null as "null", so an observed null is not taken for a missing part.
export function modelOf(input, output) {
  const model = objectOf(input?.model)
  const run = objectOf(input?.run)
  const fixed = new Set(RunFacts.map(([name]) => name))
  const facts = [
    ...RunFacts.map(([name, label]) => [label, run[name]]),
    ...Object.entries(run).filter(([name]) => !fixed.has(name)).map(([name, value]) => [labelOf(name), value]),
  ]
  return {
    test: text(input?.test?.displayName) || text(output?.test?.displayName) || null,
    outcome: text(output?.outcome) || null,
    hasOutput: Boolean(output),
    model: input?.model ? { name: text(model.name), method: text(model.method), resource: text(model.resource), hash: text(model.hash), value: shown(model.value) } : null,
    placeholders: Object.entries(objectOf(input?.placeholders)).map(([name, value]) => [name, shown(value)]),
    run: facts.filter(([, value]) => value != null && value !== '').map(([label, value]) => [label, shown(value)]),
    steps: (Array.isArray(output?.steps) ? output.steps : []).filter(step => step && typeof step === 'object').map(step => ({
      key: step.index === 0 ? 'preparation' : `step-${step.index}`,
      number: Number.isInteger(step.caseStep) ? step.caseStep : null,
      title: text(step.title),
      observations: Object.entries(objectOf(step.observations)).map(([name, value]) => {
        const { kind, truncated, ...parts } = objectOf(value)
        return {
          name,
          kind: text(kind) || 'value',
          truncated: count(truncated),
          parts: Object.entries(parts).filter(([, part]) => part !== undefined).map(([label, part]) => [label, linesOf(part)]),
        }
      }),
    })),
  }
}

// The key of a step in the list and in links; what comes before the first step has the index 0.
export const stepKeyOf = index => (index === 0 ? 'preparation' : `step-${index}`)

// The rows of the step list: "Preparation" for what the test did before its first step, then each step with its
// expected result, verifications and actions, on the video's clock.
export function stepsOf(timeline) {
  const steps = Array.isArray(timeline.steps) ? timeline.steps : []
  const before = Array.isArray(timeline.events) ? timeline.events : []
  const end = number(timeline.video?.durationMs)
  const rows = []
  const first = steps.length > 0 ? number(steps[0].startMs) : end
  if (before.length > 0 || (steps.length > 0 && first > 0)) {
    rows.push({
      key: 'preparation',
      number: null,
      caseStep: null,
      title: 'Preparation',
      expected: null,
      startMs: 0,
      endMs: first,
      outcome: before.some(event => event.passed === false) ? 'Failed' : 'Passed',
      events: before,
    })
  }

  for (const step of steps) {
    rows.push({
      key: `step-${step.index}`,
      number: step.caseStep ?? step.index ?? null,
      // The case step the row narrates; a step without one shows its index as number, but matches no case step.
      caseStep: Number.isInteger(step.caseStep) ? step.caseStep : null,
      title: String(step.title ?? ''),
      expected: step.expected ?? null,
      startMs: number(step.startMs),
      endMs: number(step.endMs),
      outcome: String(step.outcome ?? ''),
      events: Array.isArray(step.events) ? step.events : [],
    })
  }

  return rows
}

// The rows of the step list from chapters alone (no timeline): "Step 2 · Click "Bulk create"" is step 2.
export function chaptersOf(cues) {
  return cues.map((cue, index) => {
    const match = /^Step\s+(\d+)\s+·\s+(.*)$/s.exec(cue.text)
    return {
      key: `chapter-${index}`,
      number: match ? Number(match[1]) : null,
      caseStep: match ? Number(match[1]) : null,
      title: match ? match[2] : cue.text,
      expected: null,
      startMs: cue.startMs,
      endMs: cue.endMs,
      outcome: '',
      events: [],
    }
  })
}

// The index of the row the time is in: the last row that started by then, or -1 before the first.
export function rowAt(rows, ms) {
  let found = -1
  for (let index = 0; index < rows.length; index++) {
    if (rows[index].startMs <= ms) {
      found = index
    }
  }

  return found
}

// 0:07, 12:03 or 1:02:03.
export function formatTime(ms) {
  const total = Math.max(0, Math.floor(number(ms) / 1000))
  const hours = Math.floor(total / 3600)
  const minutes = Math.floor((total % 3600) / 60)
  const rest = String(total % 60).padStart(2, '0')
  return hours > 0 ? `${hours}:${String(minutes).padStart(2, '0')}:${rest}` : `${minutes}:${rest}`
}

// A test method's name as words: "Annotations_CreateResponsibility_AppearsInGrid" is "Annotations · Create
// responsibility · Appears in grid".
export function humanize(method) {
  return String(method ?? '')
    .split('_')
    .filter(Boolean)
    .map(part => {
      const words = part.replace(/([a-z0-9])([A-Z])/g, '$1 $2').replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2').split(' ')
      return words.map((word, index) => (index === 0 || /^[A-Z0-9]{2,}$/.test(word) ? word : word.toLowerCase())).join(' ')
    })
    .join(' · ')
}

const Commit = /^[0-9a-f]{7,40}$/i
const PullRequest = /^\d{1,7}$/
const SourcePath = /^[\w.-]+(\/[\w.-]+)*$/
const HttpsUrl = /^https:\/\/[^\s"'<>\\]+$/

// The links of a recording, each null when the timeline does not have what it needs: the commit, the pull request, the
// test's source at the commit (or a search for the test without its source), and its cases with their titles (a case's
// url from the timeline when it is an https link, else the caseUrl template). The cases are Testiny's, and those of
// repository mode (system Repository), named by their own ids with their files' links and never the Testiny template.
export function linksOf(timeline, { repositoryUrl = RepositoryUrl, caseUrl = TestinyCaseUrl } = {}) {
  const run = timeline.run ?? {}
  const test = timeline.test ?? {}
  const commit = typeof run.commit === 'string' && Commit.test(run.commit) ? run.commit.toLowerCase() : null
  const pullRequest = run.pullRequest != null && PullRequest.test(String(run.pullRequest)) ? String(run.pullRequest) : null
  const path = typeof test.source?.path === 'string' && SourcePath.test(test.source.path) && !test.source.path.split('/').includes('..') ? test.source.path : null
  const line = Number.isInteger(test.source?.line) && test.source.line > 0 ? test.source.line : null

  let source = null
  if (path && commit) {
    source = `${repositoryUrl}/blob/${commit}/${path.split('/').map(encodeURIComponent).join('/')}${line ? `#L${line}` : ''}`
  } else if (typeof test.method === 'string' && /^\w+$/.test(test.method)) {
    source = `${repositoryUrl}/search?q=${encodeURIComponent(test.method)}&type=code`
  }

  const cases = (Array.isArray(test.cases) ? test.cases : [])
    .filter(item => item && (item.system == null || /^(?:testiny|repository)$/i.test(String(item.system))))
    .map(item => {
      const repository = /^repository$/i.test(String(item.system ?? ''))
      const id = repository ? null : /^(?:TC-)?(\d+)$/i.exec(String(item.id ?? ''))?.[1]
      const title = typeof item.title === 'string' && item.title.trim() ? item.title.trim() : null
      const url = typeof item.url === 'string' && HttpsUrl.test(item.url) ? item.url : id && caseUrl ? caseUrl.replace('{id}', id) : null
      return { label: id ? `TC-${id}` : String(item.id ?? ''), url, title }
    })

  return {
    commit: commit ? { label: commit.slice(0, 7), url: `${repositoryUrl}/commit/${commit}` } : null,
    pullRequest: pullRequest ? { label: `#${pullRequest}`, url: `${repositoryUrl}/pull/${pullRequest}` } : null,
    source: source ? { label: path && commit ? 'Test source' : 'Find the test', url: source, exact: Boolean(path && commit) } : null,
    cases,
  }
}

// The source of the local helper's recordings (its answer to GET /source), as the page names it: Testiny, or a recording
// store, a folder or an Azure Blob container, by its name. Null for an answer that is none of them.
export function sourceOf(answer) {
  const name = typeof answer?.name === 'string' && answer.name.trim() ? answer.name.trim() : null
  const placeholder = 'SCH-TYP-06 or a part of a case id'
  switch (answer?.kind) {
    case 'testiny':
      return {
        kind: 'testiny',
        store: false,
        button: 'Open from Testiny',
        placeholder: 'TC-2 or words of its title',
        privacy: 'Through the helper on this computer, with its API key; the page never sees the key.',
      }
    case 'folder':
      return {
        kind: 'folder',
        store: true,
        button: name ? `Open from the folder ${name}` : 'Open from a folder',
        placeholder,
        privacy: 'Through the helper on this computer, which reads the recording store in the folder.',
      }
    case 'blob':
      return {
        kind: 'blob',
        store: true,
        button: name ? `Open from Azure Blob ${name}` : 'Open from Azure Blob',
        placeholder,
        privacy: 'Through the helper on this computer, with its SAS or Azure sign-in; the page never sees either.',
      }
    default:
      return null
  }
}

// A case as its source names it: TC-12 in Testiny, the id itself in a store, such as SCH-TYP-06.
export function caseLabel(source, id) {
  return source?.store ? String(id) : `TC-${id}`
}

// A case of a recording as its timeline names it (linksOf), else a number as Testiny's TC-12 and any other id as it is.
export function caseNameOf(timeline, id) {
  const named = timeline ? linksOf(timeline).cases.find(item => item.label === String(id) || item.label === `TC-${id}`) : null
  return named?.label ?? (/^\d+$/.test(String(id)) ? `TC-${id}` : String(id))
}

// The helper's path of a file of a listed set: a blob of Testiny ({ id, blobId }), or a file of the case in a store
// ({ name }).
export function rawPathOf(source, caseId, file) {
  return source?.store
    ? `/store/raw/${encodeURIComponent(caseId)}/${encodeURIComponent(file.name)}`
    : `/testiny/raw/${file.id}/${encodeURIComponent(file.blobId)}`
}

// The test of a timeline as the page names it: its class without the namespace, then its display name, which holds the
// variant of a data-driven test, "SchemaRestoreTests.Schema_Restore(type)"; the method without a display name. Null
// without a class or a method.
export function testNameOf(test) {
  const className = typeof test?.class === 'string' ? test.class.split('.').pop() : ''
  const method = text(test?.method)
  return className && method ? `${className}.${text(test?.displayName) || method}` : null
}

// The details of the recording, as label and text pairs, without the empty ones.
export function detailsOf(timeline) {
  const run = timeline.run ?? {}
  const test = timeline.test ?? {}
  const video = timeline.video ?? {}
  const viewport = run.viewport && run.viewport.width ? `${run.viewport.width} × ${run.viewport.height}` : null
  const rows = [
    ['Test', testNameOf(test) ?? test.displayName],
    ['Outcome', timeline.outcome],
    ['Recorded', run.startedAt],
    ['Commit', run.commit],
    ['Branch', run.branch],
    ['Pull request', run.pullRequest ? `#${run.pullRequest}` : null],
    ['Target', run.target],
    ['Profile', run.profile],
    ['Browser', run.browser],
    ['Device', run.device],
    ['Viewport', viewport],
    ['OS', run.os],
    ['Video', video.durationMs ? `${formatTime(video.durationMs)}${video.size?.width ? `, ${video.size.width} × ${video.size.height}` : ''}` : null],
    ['Run', run.runId ? `${run.runId}${run.attempt > 1 ? `, attempt ${run.attempt}` : ''}` : null],
    ['Source hash', test.sourceHash],
  ]
  return rows.filter(([, value]) => value != null && value !== '').map(([label, value]) => [label, String(value)])
}
