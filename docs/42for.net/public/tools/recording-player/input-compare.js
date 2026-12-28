// What two tests were given differently: their input models (input.json) and the facts of their runs. No DOM and no
// network.
import { lcs, normalizerOf, replaceAll, targetNamesOf } from './comparison-text.js'

const textOf = value => (value === undefined || value === null || value === '' ? null : typeof value === 'object' ? JSON.stringify(value) : String(value))
const sizeOf = viewport => (viewport?.width && viewport?.height ? `${viewport.width} × ${viewport.height}` : null)

// The facts of a run, in the order of the table, each from the first file that has it. A fact that no file of a side
// can hold is not compared; the notices say which file is missing.
const Facts = [
  ['Target', ['input', 'timeline'], ({ run }) => run?.target],
  ['Profile', ['input', 'timeline'], ({ run }) => run?.profile],
  ['Browser', ['timeline'], ({ run }) => run?.browser],
  ['System', ['timeline'], ({ run }) => run?.os],
  ['Device', ['timeline'], ({ run }) => run?.device],
  ['Viewport', ['timeline'], ({ run }) => sizeOf(run?.viewport)],
  ['Layout', ['output'], ({ layout }) => layout],
  ['Outcome', ['timeline', 'output'], ({ outcome }) => outcome],
]

// The changed lines of two texts with the lines around them: { change: kept | removed | added, text }, null for the lines
// left out between two changes.
export function lineDiff(older, newer, context = 3) {
  const lines = []
  let [o, n] = [0, 0]
  for (const [a, b] of [...lcs(older, newer), [older.length, newer.length]]) {
    lines.push(...older.slice(o, a).map(text => ({ change: 'removed', text })), ...newer.slice(n, b).map(text => ({ change: 'added', text })))
    if (a < older.length && b < newer.length) {
      lines.push({ change: 'kept', text: newer[b] })
    }

    [o, n] = [a + 1, b + 1]
  }

  const shown = []
  let last = -1
  lines.forEach((line, index) => {
    if (lines.slice(Math.max(0, index - context), index + context + 1).some(({ change }) => change !== 'kept')) {
      shown.push(...(last >= 0 && last < index - 1 ? [null, line] : [line]))
      last = index
    }
  })
  return shown
}

const isPath = value => /^(?:[A-Za-z]:)?[\\/]/.test(value)

// The placeholders that the two tests do not share: { renamed (by their values), gone, fresh }, and in others those of
// one name whose values are different things. Another folder of a run is none.
function comparePlaceholders(older, newer, names) {
  const [left, right] = [older.input.placeholders ?? {}, newer.input.placeholders ?? {}]
  const [normalizeOlder, normalizeNewer] = [older, newer].map(side => normalizerOf(side))
  const targets = new Set([...targetNamesOf(older.input), ...targetNamesOf(newer.input)])
  const differs = (from, to) => normalizeOlder(from) !== normalizeNewer(to) && !(isPath(String(from)) && isPath(String(to)))
  const used = new Set(Object.keys(left).filter(name => Object.hasOwn(right, name)))
  const byValue = new Map(Object.entries(right).filter(([name]) => !used.has(name)).reverse().map(([name, value]) => [value, name]))
  const renamed = []
  const gone = []
  for (const [name, value] of Object.entries(left).filter(([name]) => !used.has(name))) {
    const to = byValue.get(replaceAll(String(value), names)) ?? null
    if (to === null || used.has(to)) {
      gone.push(name)
    } else {
      used.add(to)
      renamed.push([name, to])
    }
  }

  return {
    renamed,
    gone,
    fresh: Object.keys(right).filter(name => !used.has(name)),
    others: Object.keys(left).filter(name => Object.hasOwn(right, name) && !targets.has(name) && differs(left[name], right[name])),
  }
}

// The rows of the table of the input, each a difference: { label, older, newer, lines, muted }. older and newer are
// texts, null for a value that is not known or not there; lines is the line diff of a declared model; a muted row
// explains other generated texts and is no change of the test.
export function compareInputs(older, newer, names) {
  const rows = []
  const both = Boolean(older.input && newer.input)
  const add = (label, left, right, more = {}) => {
    const [a, b] = [textOf(left), textOf(right)]
    if (a !== b || more.lines) {
      rows.push({ label, older: a, newer: b, lines: null, muted: false, ...more })
    }
  }

  add('Variant', older.variant, newer.variant)
  const models = [older, newer].map(({ input }) => input?.model ?? null)
  const hashes = models.map(model => model?.hash ?? null)
  if (!both && models.some(Boolean)) {
    add('Declared model', models[0]?.name, models[1]?.name)
  } else if (both && hashes[0] !== hashes[1]) {
    const linesOf = model => (model ? (JSON.stringify(model.value, null, 2) ?? '').split('\n') : [])
    add('Declared model', models[0]?.name, models[1]?.name, { lines: lineDiff(linesOf(models[0]), linesOf(models[1])) })
  }

  for (const [label, files, factOf] of [['Test', ['timeline', 'input'], ({ test }) => test?.method], ...Facts]) {
    const [left, right] = [older, newer].map(side => files.map(name => side[name]).filter(Boolean))
    if (left.length > 0 && right.length > 0) {
      add(label, left.map(factOf).find(textOf), right.map(factOf).find(textOf))
    }
  }

  if (both) {
    const labels = [...new Set([...targetNamesOf(older.input), ...targetNamesOf(newer.input)])].map(name => name.slice(1, -1))
    for (const name of labels) {
      add(name[0].toUpperCase() + name.slice(1), older.input.run?.[name], newer.input.run?.[name])
    }

    if (older.input.run?.seed !== newer.input.run?.seed || older.input.run?.testSeed !== newer.input.run?.testSeed) {
      add('Generated words', older.input.run?.testSeed, newer.input.run?.testSeed, { muted: true })
    }

    const { renamed, gone, fresh, others } = comparePlaceholders(older, newer, names)
    for (const name of others) {
      add(`Placeholder ${name}`, older.input.placeholders[name], newer.input.placeholders[name], { muted: true })
    }

    for (const [from, to] of renamed) {
      add('Placeholder', from, to, { muted: true })
    }

    if (gone.length > 0 || fresh.length > 0) {
      add('Placeholders', gone.join(' '), fresh.join(' '), { muted: true })
    }
  }

  return rows
}
