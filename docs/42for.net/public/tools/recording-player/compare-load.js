// Which two recordings are compared, read and compared: the ones of a link or a choice, else the newest and the older one
// that fits it (compare-base.js). No DOM; the recordings are read through their sets, so Node's test runner checks it.
import { olderOf } from './compare-base.js'
import { Sides } from './compare-clock.js'
import { compareRecordings } from './recording-compare.js'
import { readInput, readOutput, readTimeline, setFileOf } from './recording-set.js'
import { fileOf, readRecording } from './recording.js'

// A recording that can be chosen: { key, label, caseId, date, commit, variant, set }. The key names it among the others,
// and in a link; what the name of its files does not tell is null.
export function entryOf(set, { key = set.base, label = set.base } = {}) {
  const name = setFileOf(`${set.base.split('/').at(-1)}.webm`)
  return { key, label, caseId: name?.caseId ?? null, date: name?.date ?? null, commit: name?.commit ?? null, variant: name?.variant ?? null, set }
}

// What a file of a set holds, null for one that is missing or cannot be read.
async function readPart(part, reader, signal) {
  try {
    const text = part ? await (await fileOf(part, { signal })).text() : null
    signal?.throwIfAborted()
    return part ? reader(text) : null
  } catch {
    signal?.throwIfAborted()
    return null
  }
}

// The timeline and the models of an entry, null without a timeline that can be read; the input model only where no output
// model can be read, because either tells the variant.
async function readFacts({ set }, signal) {
  const [timeline, output] = await Promise.all([readPart(set.timeline, readTimeline, signal), readPart(set.output, readOutput, signal)])
  return timeline && { timeline, output, input: output ? null : await readPart(set.input, readInput, signal) }
}

// The variant of a recording: by the name of its files, else by its models.
const variantOf = (entry, { input, output }) => entry.variant ?? output?.test?.variant ?? input?.test?.variant ?? null

// When a recording was made: as its timeline tells, else at the start of the day in its name, 0 when neither is known.
const madeAt = ({ date }, timeline) => Date.parse(timeline?.run?.startedAt) || Date.parse(date) || 0

// What tells the case of a recording: the name of its files, which a store may spell in other letters, and its timeline.
const caseOf = ({ caseId }, timeline) => ({
  name: caseId?.toLowerCase() ?? null,
  test: timeline?.test?.id || null,
  cases: (Array.isArray(timeline?.test?.cases) ? timeline.test.cases : []).map(item => String(item?.id ?? '')).filter(Boolean),
})

// Whether two recordings are of one case, by the names of their files, else by what their timelines say.
const isSameCase = (one, other) => (one.name && other.name
  ? one.name === other.name
  : (one.test !== null && one.test === other.test) || one.cases.some(id => other.cases.includes(id)))

// The two of the entries to offer for a comparison, the newer one first: the two newest of the first case that has more
// than one, else the first two. Only where a name tells no case are the timelines of all of them read for it.
export async function pairToOffer(entries, { signal } = {}) {
  const read = async some => {
    const timelines = await Promise.all(some.map(({ set }) => readPart(set.timeline, readTimeline, signal)))
    signal?.throwIfAborted()
    return some.map((entry, index) => ({ entry, told: caseOf(entry, timelines[index]), at: madeAt(entry, timelines[index]) }))
  }
  const areNamed = entries.every(({ caseId }) => caseId)
  const all = areNamed ? entries.map(entry => ({ entry, told: caseOf(entry, null) })) : await read(entries)
  const first = all.find(one => all.some(other => other !== one && isSameCase(one.told, other.told)))
  const some = first ? all.filter(one => one === first || isSameCase(first.told, one.told)) : all.slice(0, 2)
  const [newer, ...others] = (areNamed ? await read(some.map(({ entry }) => entry)) : some).sort((left, right) => right.at - left.at)
  // A test can be of more than one case, so two that are of one case with the first one need not be so with each other.
  const older = others.find(one => isSameCase(newer.told, one.told)) ?? others[0]
  return [newer, older].filter(Boolean).map(({ entry }) => entry)
}

// The candidates with the newest first and with their variants. The helper lists its sets so; the files of a viewer come by
// their names, which may tell neither, so they are read for it.
async function inOrder(candidates) {
  if (!candidates.some(({ set }) => set.timeline?.file)) {
    return candidates
  }

  const read = await Promise.all(candidates.map(async candidate => {
    const facts = await candidate.read()
    return { candidate: { ...candidate, variant: variantOf(candidate, facts ?? {}) }, at: madeAt(candidate, facts?.timeline) }
  }))
  return read.sort((left, right) => right.at - left.at).map(({ candidate }) => candidate)
}

const isWhole = ({ set }) => Boolean(set.video && set.timeline)

// Reads and compares two of the entries, which come newest first. newer and older are keys, null for the page's own
// choice. The result is { newer, older, guess, result }, each side { entry, recording } and guess what speaks against the
// older one that the page chose (null for a chosen one), or { problem, key }:
//   empty    there is no recording
//   missing  the case has no recording of that key
//   same     one recording twice
//   alone    nothing older to compare the newer one, whose key it is, with
export async function loadComparison(entries, { newer = null, older = null } = {}, { signal } = {}) {
  const entryAt = key => entries.find(entry => entry.key === key)
  const missing = [newer, older].find(key => key !== null && !entryAt(key))
  if (missing !== undefined) {
    return { problem: 'missing', key: missing }
  }

  if (newer !== null && newer === older) {
    return { problem: 'same', key: newer }
  }

  const right = newer === null ? entries.find(isWhole) ?? entries[0] : entryAt(newer)
  if (!right) {
    return { problem: 'empty', key: null }
  }

  let left = older === null ? null : entryAt(older)
  let guess = null
  const reading = readRecording(right.set, { signal })
  if (!left) {
    const { timeline, input, output } = await reading
    const candidates = entries.filter(entry => entry !== right).map(entry => {
      const read = async () => {
        const facts = await readFacts(entry, signal)
        return facts && isSameCase(caseOf(entry, facts.timeline), caseOf(right, timeline)) ? facts : null
      }
      let reading = null
      return { ...entry, entry, read: () => (reading ??= read()) }
    })
    const found = await olderOf({ ...right, variant: variantOf(right, { input, output }), timeline, output }, await inOrder(candidates))
    if (!found) {
      return { problem: 'alone', key: right.key }
    }

    left = found.set.entry
    guess = { objections: found.objections }
  }

  const sides = { newer: { entry: right }, older: { entry: left } };
  [sides.newer.recording, sides.older.recording] = await Promise.all([reading, readRecording(left.set, { signal })])
  signal?.throwIfAborted()
  const partsOf = ({ entry, recording: { timeline, input, output } }) => ({ timeline, input, output, variant: variantOf(entry, { input, output }) })
  return { ...sides, guess, result: compareRecordings(partsOf(sides.older), partsOf(sides.newer)) }
}

const Objections = {
  variant: 'its test has other data (another variant)',
  layout: 'it has another layout',
  commit: 'it is of the same commit',
  branch: 'it is of the same branch or pull request, so a change of it may be in both',
}

// Why the page took this older recording, for its reader.
export function guessText({ objections }) {
  const list = objections.map(name => Objections[name])
  return list.length === 0
    ? 'The page chose the older recording: the newest one before it with the same variant and layout, of another commit.'
    : `The page chose the older recording, because the case has no better one: ${[list.slice(0, -1).join(', '), list.at(-1)].filter(Boolean).join(' and ')}.`
}

// What is missing on a side, what that is called with none, and what follows.
const Gaps = {
  'no-timeline': ['a timeline', 'the steps are paired by their numbers, and their expected results and transcripts are not compared'],
  'no-timeline-steps': ['steps in its timeline', 'the steps are paired by their numbers, and their expected results and transcripts are not compared'],
  'no-steps': ['any steps', 'what happened is compared as a whole'],
  'no-input': ['an input model', 'what the tests were given is only compared as far as the timelines tell'],
  'no-output': ['an output model', 'what the product showed is not compared'],
  'no-video': ['a video', 'the rest is compared'],
}

const Names = { older: 'The older recording', newer: 'The newer recording' }

const startOf = ({ entry, recording }) => recording.timeline?.run?.startedAt ?? entry.date ?? null

// What the comparison could not do or its reader should know, a sentence each.
export function comparisonNotices({ older, newer, result }) {
  const sides = { older, newer }
  const notices = []
  const methods = Sides.map(side => sides[side].recording.timeline?.test?.id ?? null)
  if (methods[0] && methods[1] && methods[0] !== methods[1] && !isSameCase(...Sides.map(side => caseOf(sides[side].entry, sides[side].recording.timeline)))) {
    notices.push('These are recordings of two different cases, so most of what follows may differ.')
  }

  const [from, to] = [startOf(older), startOf(newer)]
  if (from && to && Date.parse(from) > Date.parse(to)) {
    notices.push('The sides are swapped: the recording on the older side is the later one.')
  }

  const gaps = [...result.notices, ...Sides.filter(side => !sides[side].recording.video).map(side => ({ code: 'no-video', side }))]
  for (const [code, [what, consequence]] of Object.entries(Gaps)) {
    const missing = gaps.filter(gap => gap.code === code).map(({ side }) => side)
    if (code === 'no-steps' && result.borrowed) {
      notices.push(`${Names[result.borrowed]} has no steps: its events are put to the steps of the other one.`)
    } else if (missing.length > 0) {
      notices.push(`${missing.length === 2 ? 'Neither recording has' : `${Names[missing[0]]} does not have`} ${what}: ${consequence}.`)
    }
  }

  return [...notices, ...Sides.flatMap(side => sides[side].recording.problems.map(problem => `${Names[side]}: ${problem}`))]
}
