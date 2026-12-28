// What changed between two recordings of a case, by their timelines and models: which step is which, what happened in
// each, what the product showed and what the test was given. No DOM and no network. The .NET report of the output
// models (UI.Automation.Runtime, Models/Diff) follows the same rules for the steps and the output; the vectors in
// src/Libraries/Testing/conformance keep the two together.
import { Rules } from './comparison-rules.js'
import { alignByScore, groupsOf, knownNames, lcs, mapNames, normalizerOf, onlyOrdered, replaceAll, replacedWords, sameNames, similarity, soften } from './comparison-text.js'
import { compareInputs } from './input-compare.js'
import { compareOutputs } from './output-compare.js'
import { stepsOf } from './recording-set.js'

// ---- The steps ----

// The events of a step with their normalised texts; the same event several times in a row, such as a poll, is one. Two
// that differ only in a generated name are two.
function eventsOf(events, normalize) {
  const rows = []
  for (const source of events) {
    const names = []
    const text = normalize(source.text ?? '', names)
    const event = {
      kind: source.kind,
      name: source.name,
      target: normalize(source.target ?? ''),
      value: normalize(source.expected ?? source.value ?? ''),
      text,
      passed: source.passed !== false,
      negated: source.negated === true,
      startMs: Number(source.startMs) || 0,
      names,
      count: 1,
      source,
    }
    event.key = `${event.kind}|${text}|${event.passed}`
    const last = rows.at(-1)
    if (last?.key === event.key && last.names.join('\n') === names.join('\n')) {
      last.count++
    } else {
      rows.push(event)
    }
  }

  return rows
}

// The number of a step with its occurrence, by which steps pair when their likeness is not known: the second step 2 is
// not the first. A step without a number of the case has its title in place of it.
function numberSteps(rows, titleOf) {
  const seen = new Map()
  for (const row of rows) {
    const number = row.key === 'preparation' ? 'preparation' : row.caseStep !== null ? `step:${row.caseStep}` : `title:${titleOf(row)}`
    const occurrence = (seen.get(number) ?? 0) + 1
    seen.set(number, occurrence)
    row.number = occurrence === 1 ? number : `${number}#${occurrence}`
  }

  return rows
}

const isStep = ({ key }) => key !== 'preparation'
const isOutputStep = ({ index }) => index !== 0

// Whether the steps of a recording are those of its output model, because it has no timeline or none with steps.
export const standsIn = ({ timeline, output }) => !timeline || (!stepsOf(timeline).some(isStep) && Boolean(output?.steps.some(isOutputStep)))

// The rows of a recording for the comparison: the preparation, then its steps. A step's end is where the next one starts.
// Steps of the output model have no times, expected results or events, and then the preparation has no time either: where
// it ends is not known. By their numbers, a step is called what the output model calls it (called), where the names of
// the target are placeholders, because the other side may have nothing else.
export function rowsOf(recording, normalize, { byNumber = false } = {}) {
  const { timeline, output } = recording
  const steps = timeline ? stepsOf(timeline) : []
  if (standsIn(recording)) {
    steps.push(...(output?.steps ?? []).filter(isOutputStep).map(step => ({ key: `step-${step.index}`, caseStep: step.caseStep ?? null, title: step.title ?? '', expected: null, startMs: null, endMs: null, outcome: '', events: [] })))
  }

  if (steps[0]?.key !== 'preparation' && (steps.length > 0 || output?.steps.length > 0)) {
    steps.unshift({ key: 'preparation', caseStep: null, title: 'Preparation', expected: null, startMs: 0, endMs: 0, outcome: '', events: [] })
  }

  const isUntimed = standsIn(recording)
  const titles = new Map(byNumber ? output?.steps.map(step => [step.index, normalize(step.title ?? '')]) : [])
  const indexOf = ({ key }) => (key === 'preparation' ? 0 : Number(key.slice('step-'.length)))
  return numberSteps(steps.map((step, position) => ({
    key: step.key,
    index: indexOf(step),
    caseStep: Number.isInteger(step.caseStep) ? step.caseStep : null,
    title: normalize(step.title),
    called: titles.get(indexOf(step)) ?? null,
    expected: normalize(step.expected ?? ''),
    startMs: isUntimed ? null : step.startMs,
    endMs: isUntimed ? null : steps[position + 1]?.startMs ?? step.endMs,
    outcome: step.outcome,
    events: eventsOf(step.events, normalize),
    source: step,
  })), ({ called, title }) => called ?? title)
}

// The share of the events that two steps have in common, 0 to 1, whatever their order.
function commonEvents(older, newer) {
  const all = older.events.length + newer.events.length
  const left = new Map()
  for (const { key } of older.events) {
    left.set(key, (left.get(key) ?? 0) + 1)
  }

  let common = 0
  for (const { key } of newer.events) {
    if ((left.get(key) ?? 0) > 0) {
      left.set(key, left.get(key) - 1)
      common++
    }
  }

  return (2 * common) / all
}

// How alike two steps are, 0 to 1; what neither of them has says nothing about it. The preparation is only ever the
// preparation.
export function stepScore(older, newer) {
  if (older.index === 0 || newer.index === 0) {
    return older.index === newer.index ? 1 : 0
  }

  const { weights } = Rules.steps
  const parts = [[weights.title, similarity(older.title, newer.title)]]
  if (older.expected || newer.expected) {
    parts.push([weights.expected, similarity(older.expected, newer.expected)])
  }

  if (older.events.length + newer.events.length > 0) {
    parts.push([weights.events, commonEvents(older, newer)])
  }

  const whole = parts.length === 3 ? 1 : parts.reduce((sum, [weight]) => sum + weight, 0)
  return parts.reduce((sum, [weight, score]) => sum + weight * score, 0) / whole
}

// Which step of the older recording is which of the newer one: { pairs, moved, replaced }, [older, newer] positions each.
// The pairs keep the order and are the most alike on the whole, not each by its number, because a step that is put into a
// case renumbers every step after it. Of the rest, those much alike are moved, and two of one number in one gap replace
// each other. byNumber is for a recording whose steps are known by their numbers alone.
export function pairSteps(older, newer, { byNumber = false } = {}) {
  const { threshold, sameNumberBonus, movedThreshold } = Rules.steps
  let pairs
  const moved = []
  if (byNumber) {
    const numbers = new Map(older.map((row, index) => [row.number, index]))
    const all = newer.map((row, index) => [numbers.get(row.number) ?? -1, index]).filter(([index]) => index >= 0)
    const kept = lcs(older.map(row => row.number), newer.map(row => row.number))
    pairs = kept
    moved.push(...all.filter(([from]) => !kept.some(([index]) => index === from)))
  } else {
    pairs = alignByScore(older.length, newer.length, (o, n) => Math.min(1, stepScore(older[o], newer[n]) + (older[o].number === newer[n].number ? sameNumberBonus : 0)), threshold)
    const takenOlder = new Set(pairs.map(([o]) => o))
    const takenNewer = new Set(pairs.map(([, n]) => n))
    const alike = []
    older.forEach((left, o) => newer.forEach((right, n) => {
      if (!takenOlder.has(o) && !takenNewer.has(n)) {
        const score = stepScore(left, right)
        if (score >= movedThreshold) {
          alike.push([o, n, score])
        }
      }
    }))
    for (const [o, n] of alike.sort((left, right) => right[2] - left[2])) {
      if (!takenOlder.has(o) && !takenNewer.has(n)) {
        takenOlder.add(o)
        takenNewer.add(n)
        moved.push([o, n])
      }
    }
  }

  const free = (side, index) => !moved.some(pair => pair[side] === index)
  const replaced = []
  let [o, n] = [0, 0]
  for (const [a, b] of [...pairs, [older.length, newer.length]]) {
    for (; n < b; n++) {
      if (newer[n].caseStep !== null && free(1, n)) {
        const from = older.findIndex((row, index) => index >= o && index < a && row.number === newer[n].number && free(0, index))
        if (from >= 0) {
          replaced.push([from, n])
          o = from + 1
        }
      }
    }

    [o, n] = [a + 1, b + 1]
  }

  return { pairs, moved, replaced }
}

// The steps in the order of the newer recording, the older one's own where they were: [older, newer] positions, null for
// a side that has none. In one gap the removed steps come before the added ones, and a replaced one before its
// replacement.
function mergeSteps(olderCount, newerCount, { pairs, moved, replaced }) {
  const merged = []
  const movedTo = new Map(moved.map(([o, n]) => [n, o]))
  const movedFrom = new Set(moved.map(([o]) => o))
  const replacedBy = new Map(replaced.map(([o, n]) => [n, o]))
  let [o, n] = [0, 0]
  const flush = end => {
    for (; o < end; o++) {
      if (!movedFrom.has(o)) {
        merged.push([o, null])
      }
    }
  }
  for (const [a, b] of [...pairs, [olderCount, newerCount]]) {
    for (; n < b; n++) {
      const next = replaced.find(([from, to]) => to >= n && to < b && from >= o)?.[0] ?? a
      flush(replacedBy.has(n) ? next + 1 : next)
      merged.push([movedTo.get(n) ?? null, n])
    }

    flush(a)
    if (a < olderCount && b < newerCount) {
      merged.push([a, b])
    }

    [o, n] = [a + 1, b + 1]
  }

  return merged
}

// The rows of a recording without steps (a test that was not narrated yet), by the steps of the other one: every event
// goes to the step of the event it matches, one that matches none, or only one elsewhere, to the step of the event before
// it, so the steps are one after the other in time. A step whose events are all missing is left out, so it comes out as
// added or removed.
export function borrowSteps(bare, narrated) {
  const events = bare.flatMap(row => row.events)
  const flat = narrated.flatMap((row, step) => row.events.map(event => ({ event, step })))
  const stepOf = new Map(flat.map(({ event, step }) => [event, step]))
  const matched = new Map(diffEvents(events, flat.map(({ event }) => event)).filter(item => item.older && item.newer && item.change !== 'moved').map(item => [item.older, stepOf.get(item.newer)]))
  let step = events.map(event => matched.get(event)).find(found => found !== undefined) ?? 0
  const own = narrated.map(() => [])
  for (const event of events) {
    step = matched.get(event) ?? step
    own[step].push(event)
  }

  const end = bare.at(-1)?.endMs ?? 0
  const rows = narrated
    .map((row, index) => ({ ...row, borrowed: true, outcome: '', events: own[index], startMs: own[index][0]?.startMs ?? null }))
    .filter((row, index) => row.events.length > 0 || narrated[index].events.length === 0)
  let next = end
  for (const row of [...rows].reverse()) {
    row.startMs = row.index === 0 ? 0 : row.startMs ?? next
    row.endMs = next
    next = row.startMs
  }

  return rows
}

// ---- The transcript ----

function eventScore(older, newer) {
  if (older.kind !== newer.kind) {
    return 0
  }

  const { name, target, text } = Rules.events.weights
  return name * (older.name === newer.name ? 1 : 0) + target * similarity(older.target, newer.target) + text * similarity(older.text, newer.text)
}

// The events of two steps, in the order of the newer one: { change, older, newer }, kept, changed (alike, in one place),
// added, removed, or moved (the same event elsewhere in the step).
export function diffEvents(older, newer) {
  const items = []
  let [o, n] = [0, 0]
  const gap = (a, b) => {
    const [left, right] = [older.slice(o, a), newer.slice(n, b)]
    const pairs = alignByScore(left.length, right.length, (i, j) => eventScore(left[i], right[j]), Rules.events.threshold)
    let [i, j] = [0, 0]
    for (const [x, y] of [...pairs, [left.length, right.length]]) {
      items.push(...left.slice(i, x).map(event => ({ change: 'removed', older: event, newer: null })))
      items.push(...right.slice(j, y).map(event => ({ change: 'added', older: null, newer: event })))
      if (x < left.length) {
        items.push({ change: 'changed', older: left[x], newer: right[y] })
      }

      [i, j] = [x + 1, y + 1]
    }
  }

  for (const [a, b] of [...lcs(older.map(event => event.key), newer.map(event => event.key)), [older.length, newer.length]]) {
    gap(a, b)
    if (a < older.length) {
      items.push({ change: 'kept', older: older[a], newer: newer[b] })
    }

    [o, n] = [a + 1, b + 1]
  }

  const gone = new Set()
  for (const removed of items.filter(item => item.change === 'removed')) {
    const added = items.find(item => item.change === 'added' && item.newer.key === removed.older.key)
    if (added) {
      Object.assign(added, { change: 'moved', older: removed.older })
      gone.add(removed)
    }
  }

  return items.filter(item => !gone.has(item))
}

// Which parts of a changed event differ: its action or check, its target, its value, its outcome.
const partsOf = (older, newer) => [
  older.name !== newer.name || older.negated !== newer.negated ? 'what' : null,
  older.target !== newer.target ? 'target' : null,
  older.value !== newer.value ? 'value' : null,
  older.passed !== newer.passed ? 'outcome' : null,
].filter(Boolean)

// The reasons of a changed event that is no change of the test or the product. They are shown, and never counted:
//   generated  it differs only in a value that is random in every run;
//   data       the test typed or chose another value in the same place, other test data;
//   follows    an earlier one of these two explains it: the old value became the new one;
//   order      the generated names of the step's events only stand in another order;
//   not-reached  the other recording failed before it.
export const MutedReasons = new Set(['generated', 'data', 'follows', 'order', 'not-reached'])

// Gives every changed event its parts, and its reason when one is known, over all rows in their order.
export function explain(rows) {
  // The replaced values as a whole, and their replaced words, which also explain a part of a value. The whole ones come
  // first, because a word may be as short as "1".
  const values = new Map()
  const words = new Map()
  for (const item of rows.flatMap(row => row.events).filter(item => item.change === 'changed')) {
    const { older, newer } = item
    item.parts = partsOf(older, newer)
    const sameCall = older.kind === newer.kind && older.name === newer.name && older.passed === newer.passed && older.negated === newer.negated
    const alike = soften(older.text, older.kind) === soften(newer.text, newer.kind) && older.passed === newer.passed
    // Another page, key or command is another action, and so is a field that is cleared.
    const isData = older.kind === 'action' && Rules.events.data.includes(older.name) && Boolean(older.value && newer.value) && older.value !== newer.value
    if (sameCall && isData && older.target === newer.target) {
      item.why = alike ? 'generated' : 'data'
      values.set(older.value.trim(), newer.value.trim())
      for (const [from, to] of replacedWords(older.value, newer.value)) {
        if (/[\p{L}\p{N}]/u.test(from)) {
          words.set(from.trim(), to.trim())
        }
      }
    } else if (alike) {
      item.why = 'generated'
    } else if (sameCall && [values, new Map([...words, ...values])].some(map => replaceAll(older.text, map) === newer.text)) {
      item.why = 'follows'
    }
  }
}

// Whether an event that differs in a generated value too has another name than the map knows for it.
const hasOtherName = ({ older, newer }, names) => older.names.length === newer.names.length && older.names.some((name, index) => names.has(name) && names.get(name) !== newer.names[index])

// What the events have in common that may only stand in another order: a check without its position in a list; an action
// on another item of a list is another action.
const orderKeyOf = ({ older }) => (older.kind === 'action' ? older.key : `${soften(older.text, older.kind).replace(/ ?\(#[0-9]+\)/g, '')}|${older.passed}`)

// Gives an event whose generated names are not those of the other recording the reason 'name', because it may be the
// wrong one of two names of a kind; or 'order', which is muted, while the same checks of the step have the same names in
// another order, as in a sorted list.
function guardNames(rows, names) {
  for (const row of rows) {
    const broken = row.events.filter(item => (item.change === 'kept' && !sameNames(item.older.names, item.newer.names, names)) || (item.why === 'generated' && hasOtherName(item, names)))
    for (const items of groupsOf(broken, orderKeyOf)) {
      const why = onlyOrdered(items.map(item => [item.older.names, item.newer.names]), names) ? 'order' : 'name'
      for (const item of items) {
        Object.assign(item, { change: 'changed', why, parts: [...(item.parts ?? []), 'name'] })
      }
    }
  }
}

// ---- The whole ----

export const isCounted = item => item.change !== 'kept' && !MutedReasons.has(item.why)

// The counted differences of the output of a row: another page that no earlier row has already, and the blocks.
export const countedOutput = ({ output }) => (output?.page && !output.page.again ? 1 : 0) + (output?.blocks.filter(block => block.counts).length ?? 0)

const sideOf = row => row && {
  index: row.borrowed ? null : row.index,
  caseStep: row.caseStep,
  title: row.source.title,
  expected: row.source.expected ?? null,
  startMs: row.startMs,
  endMs: row.endMs,
  outcome: row.outcome,
}

// Compares two recordings, { timeline, input, output, variant } each with any part null. The result:
//   rows      a row per step in the order of the newer recording: { key (its step in a link), status, replaces, older,
//             newer, title, expected and outcome (whether they differ), events, output }
//   inputs    what the two tests were given that differs (compareInputs)
//   borrowed  the side whose steps are the other's, because it has none
//   notices   what could not be compared, { code, side } each: no-timeline, no-timeline-steps (the
//             output model has them), no-steps, no-input, no-output
//   code      whether the test's code is the same: 'same', 'changed' or 'unknown'
//   counts    the rows by their status
export function compareRecordings(older, newer) {
  const named = Boolean(older.input && newer.input)
  const sides = { older, newer }
  const normalize = { older: normalizerOf(older, { named }), newer: normalizerOf(newer, { named }) }
  const byNumber = standsIn(older) || standsIn(newer)
  const rows = { older: rowsOf(older, normalize.older, { byNumber }), newer: rowsOf(newer, normalize.newer, { byNumber }) }
  const notices = []
  const hasSteps = side => rows[side].some(row => row.index !== 0)
  for (const side of ['older', 'newer']) {
    const { timeline, input, output } = sides[side]
    for (const [code, missing] of [['no-timeline', !timeline], ['no-timeline-steps', Boolean(timeline) && standsIn(sides[side])], ['no-steps', Boolean(timeline) && !hasSteps(side)], ['no-input', !input], ['no-output', !output]]) {
      if (missing) {
        notices.push({ code, side })
      }
    }
  }

  let borrowed = null
  if (!byNumber && hasSteps('older') !== hasSteps('newer')) {
    borrowed = hasSteps('older') ? 'newer' : 'older'
    rows[borrowed] = borrowSteps(rows[borrowed], rows[borrowed === 'older' ? 'newer' : 'older'])
  }

  const pairing = pairSteps(rows.older, rows.newer, { byNumber })
  const moved = new Set(pairing.moved.map(([, n]) => n))
  const replacedBy = new Map(pairing.replaced.map(([o, n]) => [`o${o}`, rows.newer[n].key]).concat(pairing.replaced.map(([o, n]) => [`n${n}`, `older-${rows.older[o].key}`])))
  const compared = mergeSteps(rows.older.length, rows.newer.length, pairing).map(([o, n]) => {
    const [left, right] = [rows.older[o] ?? null, rows.newer[n] ?? null]
    // A title of the timeline is no other one than that of an output model, which holds placeholders.
    const titles = [left, right].map(row => (byNumber ? row?.called : row?.title) ?? null)
    const replaces = (left && right ? null : replacedBy.get(right ? `n${n}` : `o${o}`)) ?? null
    return {
      key: right ? right.key : `older-${left.key}`,
      status: replaces ? 'replaced' : !left ? 'added' : !right ? 'removed' : moved.has(n) ? 'moved' : 'same',
      replaces,
      left,
      right,
      title: !titles.includes(null) && titles[0] !== titles[1],
      expected: Boolean(left && right && !byNumber) && left.expected !== right.expected,
      outcome: Boolean(left?.outcome && right?.outcome) && left.outcome !== right.outcome,
      events: left && right && !byNumber ? diffEvents(left.events, right.events) : [],
      output: null,
    }
  })

  // A preparation in which nothing happened on either side is no row, unless it is the only one.
  const isEmpty = row => !row || (row.events.length === 0 && !(row.endMs > 0))
  const hasOutput = [older, newer].some(({ output }) => output?.steps.some(step => step.index === 0))
  const shown = compared.filter(row => row.key !== 'preparation' || compared.length === 1 || hasOutput || !isEmpty(row.left) || !isEmpty(row.right))
  markNotReached(shown, sides)
  explain(shown)

  const kept = shown.flatMap(row => row.events).filter(item => item.change === 'kept').map(item => [item.older.names, item.newer.names])
  const outputs = older.output && newer.output && !borrowed
    ? compareOutputs(older, newer, shown.filter(row => row.left && row.right).map(row => ({ key: row.key, older: row.left.index, newer: row.right.index })), {
      normalize,
      named,
      kept,
    })
    : null
  const names = outputs?.names ?? mapNames(kept, knownNames(older, newer, normalize))
  guardNames(shown, names)
  for (const row of shown) {
    row.output = outputs?.rows.get(row.key) ?? null
    if (row.status === 'same' && (row.title || row.expected || row.outcome || row.events.some(isCounted) || countedOutput(row) > 0)) {
      row.status = 'changed'
    }
  }

  const statuses = { changed: 'changed', added: 'added', removed: 'removed', moved: 'moved', replaced: 'replaced', 'not-reached': 'notReached', same: 'same' }
  const counts = Object.fromEntries(Object.values(statuses).map(name => [name, 0]))
  for (const row of shown) {
    // The two rows of a replaced step are one difference.
    if (row.status !== 'replaced' || row.right) {
      counts[statuses[row.status]]++
    }
  }

  const hashes = [older, newer].map(side => side.timeline?.test?.sourceHash)
  return {
    rows: shown.map(({ left, right, ...row }) => ({ ...row, older: sideOf(left), newer: sideOf(right) })),
    inputs: compareInputs(older, newer, names),
    borrowed,
    notices,
    code: hashes.some(hash => !hash) ? 'unknown' : hashes[0] === hashes[1] ? 'same' : 'changed',
    counts,
  }
}

// What a failed recording did not reach is not removed or added: the other one's steps after its last, and the events
// after the last ones they share.
function markNotReached(rows, sides) {
  for (const [failed, own, other] of [['older', 'left', 'added'], ['newer', 'right', 'removed']]) {
    const outcome = sides[failed].timeline?.outcome
    if (!outcome || outcome === 'Passed') {
      continue
    }

    // The other one's steps stand after the failed one's own in the same place, so the last step that both have is where
    // they part. The step that was put in the place of one that was reached is no step that was not.
    const last = rows.findLastIndex(row => row[own])
    const common = rows.findLastIndex(row => row.left && row.right)
    for (const row of rows.slice(common + 1).filter(row => !row[own] && row.status !== 'replaced')) {
      row.status = 'not-reached'
    }

    // The failed one may end with an event of its own, such as the new check that failed.
    const events = rows[last]?.events ?? []
    for (const event of events.slice(events.findLastIndex(item => item.older && item.newer) + 1).filter(({ change }) => change === other)) {
      event.why = 'not-reached'
    }
  }
}
