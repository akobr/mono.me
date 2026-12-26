// What the product showed differently in two recordings: the output models (output.json) of their paired steps. No DOM
// and no network. The .NET output report (OutputModelDiff) follows the same rules; the vectors in
// src/Libraries/Testing/conformance keep the two together.
import { Rules } from './comparison-rules.js'
import { isAlike, lcs, mapNames, onlyOrdered, replaceAll, sameNames, targetNamesOf } from './comparison-text.js'

const isObject = value => value !== null && typeof value === 'object' && !Array.isArray(value)
const kindOf = observation => (isObject(observation) && typeof observation.kind === 'string' ? observation.kind : null)
const lineOf = value => (typeof value === 'string' ? value : JSON.stringify(value ?? null))

// The path of a property: $.name, or $['name'] when the name is no identifier.
export const pathOf = (parent, name) => (/^[A-Za-z_][A-Za-z0-9_]*$/.test(name) ? `${parent}.${name}` : `${parent}['${name.replaceAll('\\', '\\\\').replaceAll("'", "\\'")}']`)

// The words of a command's name up to the first that is not [a-z][a-z-]*: "sform story set" of
// "sform story set <rst> -p <organization>.<project> #2".
export function leadingWords(name) {
  const words = name.replace(/ #[0-9]+$/, '').split(' ').filter(Boolean)
  const end = words.findIndex(word => !/^[a-z][a-z-]*$/.test(word))
  return (end < 0 ? words : words.slice(0, end)).join(' ')
}

// The lines of a whole observation: each property as "name: value", an array as "name:" and its indented elements.
// How many lines were cut is no part of what it holds.
const describe = observation => (isObject(observation)
  ? Object.entries(observation).filter(([name]) => name !== 'truncated').flatMap(([name, value]) => (Array.isArray(value) ? [`${name}:`, ...value.map(item => `  ${lineOf(item)}`)] : [`${name}: ${lineOf(value)}`]))
  : [lineOf(observation)])

// The texts of a side for the comparison: { line, key, names } of a line, where key has every placeholder of the test as
// its value again and is then normalised, so another name of a placeholder is no change, and names are the generated
// names in it. A placeholder that both sides know stays a name when its values are different things, such as the user.
function readerOf(side, other, normalize, normalizeOther, named) {
  const target = targetNamesOf(side.input)
  const values = new Map(Object.entries(named ? side.input?.placeholders ?? {} : {}).filter(([name, value]) => {
    if (typeof value !== 'string' || target.has(name)) {
      return false
    }

    const theirs = other.input?.placeholders?.[name]
    return typeof theirs !== 'string' || normalize(value) === normalizeOther(theirs)
  }))
  return line => {
    const names = []
    const key = normalize(replaceAll(line, values), names)
    return { line, key, names }
  }
}

// Which lines of a snapshot are inside a region of toasts, the line of the region itself included.
const isInToast = keys => {
  const inside = []
  let region = -1
  for (const key of keys) {
    const indent = key.length - key.trimStart().length
    if (region >= 0 && indent <= region) {
      region = -1
    }

    if (region < 0 && Rules.toastRegions.some(name => key.trimStart().replace(/^- '?/, '').startsWith(`region "${name}`))) {
      region = indent
    }

    inside.push(region >= 0)
  }

  return inside
}

// The indexes of the steps that end with a notification on the page: the region of toasts holds more than its empty list.
export function stepsWithToasts(output) {
  const shows = ({ aria }) => {
    const lines = Array.isArray(aria) ? aria.map(String) : []
    return isInToast(lines).some((isInside, index) => isInside && !/^\s*- '?(region\b|list:?$)/.test(lines[index]))
  }
  return new Set((output?.steps ?? []).filter(step => Object.values(step.observations ?? {}).filter(isObject).some(shows)).map(step => step.index))
}

// The pairs of observations of two steps, in the order of the newer one, the older one's own where they were:
// [older name, newer name], null for a side that has none. They pair by name; a command that is left over pairs with one
// that starts with the same words.
function pairObservations(older, newer, read) {
  const keyed = (observations, reader) => {
    const seen = new Map()
    return Object.keys(observations).map(name => {
      const { key } = reader(name)
      const occurrence = (seen.get(key) ?? 0) + 1
      seen.set(key, occurrence)
      return { name, key: occurrence === 1 ? key : `${key}\n${occurrence}`, words: kindOf(observations[name]) === 'command' ? leadingWords(key) : '' }
    })
  }
  const [left, right] = [keyed(older, read.older), keyed(newer, read.newer)]
  const pairs = right.map(({ key }) => left.findIndex(item => item.key === key))
  const taken = new Set(pairs)
  left.forEach(({ words }, index) => {
    const to = taken.has(index) || !words ? -1 : right.findIndex((item, position) => pairs[position] < 0 && item.words === words)
    if (to >= 0) {
      pairs[to] = index
      taken.add(index)
    }
  })

  const merged = []
  let next = 0
  pairs.forEach((from, to) => {
    if (from >= 0) {
      for (; next < from; next++) {
        if (!taken.has(next)) {
          merged.push([left[next].name, null])
        }
      }

      next = Math.max(next, from + 1)
    } else if (next < left.length && !taken.has(next)) {
      merged.push([left[next++].name, null])
    }

    merged.push([left[from]?.name ?? null, right[to].name, from >= 0 && left[from].key !== right[to].key])
  })
  for (; next < left.length; next++) {
    if (!taken.has(next)) {
      merged.push([left[next].name, null])
    }
  }

  return merged
}

// The values of two observations of one kind that are to compare: { path, older, newer } with the lines of both. An
// array is its elements, one line each, so one that is put in does not move the others; a stream that is missing is an
// empty one.
function valuesOf(older, newer, path = '$') {
  const has = (value, name) => Object.hasOwn(value, name)
  if (isObject(older) && isObject(newer)) {
    const names = [...Object.keys(newer), ...Object.keys(older).filter(name => !has(newer, name))].filter(name => path !== '$' || name !== 'truncated')
    return names.flatMap(name => valuesOf(has(older, name) ? older[name] : undefined, has(newer, name) ? newer[name] : undefined, pathOf(path, name)))
  }

  const linesOf = value => (value === undefined ? [] : Array.isArray(value) ? value.map(lineOf) : [lineOf(value)])
  return [{ path, older: linesOf(older), newer: linesOf(newer) }]
}

const indentOf = line => line.length - line.trimStart().length
const dedent = (...lists) => {
  const least = Math.min(...lists.flat().map(indentOf))
  return lists.map(lines => lines.map(line => line.slice(least)))
}

// Whether a line stands several times in a list, sorted by the generated names in it.
function isSortedByNames(lines, key) {
  const values = lines.filter(line => line.key === key).map(line => line.names.join('\n'))
  return values.length > 1 && values.every((value, index) => index === 0 || values[index - 1] <= value)
}

// The changed lines of two lists, in blocks: runs of lines that have no equal one on the other side. Equal lines whose
// generated names break the map of the names (why: 'name') are changed too; unless they are only in another order
// ('order'), because the same names stand in it, or because it is sorted by them on both sides (a list that is cut then
// ends with others). A toast's lines are blocks of their own.
function blocksOf({ older, newer, pairs }, names) {
  const broken = pairs.filter(([o, n]) => !sameNames(older[o].names, newer[n].names, names))
  const isPermutation = broken.length > 0 && onlyOrdered(broken.map(([o, n]) => [older[o].names, newer[n].names]), names)
  const whys = new Map(broken.map(([o]) => [o, isPermutation || [older, newer].every(lines => isSortedByNames(lines, older[o].key)) ? 'order' : 'name']))
  const toast = { older: isInToast(older.map(line => line.key)), newer: isInToast(newer.map(line => line.key)) }
  const blocks = []
  let run = null
  const flush = () => {
    for (const inToast of run ? [false, true] : []) {
      const removed = run.older.filter(index => toast.older[index] === inToast)
      const added = run.newer.filter(index => toast.newer[index] === inToast)
      if (removed.length + added.length > 0) {
        blocks.push({
          why: run.order ? 'order' : run.names === run.older.length && run.names === run.newer.length ? 'name' : null,
          toast: inToast,
          at: added[0] ?? run.at,
          removed: removed.map(index => older[index]),
          added: added.map(index => newer[index]),
        })
      }
    }

    run = null
  }
  const take = (order, name, removed, added) => {
    if (run?.order !== order) {
      flush()
      run = { order, older: [], newer: [], names: 0, at: 0 }
    }

    run.older.push(...removed)
    run.newer.push(...added)
    run.names += name ? 1 : 0
  }
  const range = (from, to) => Array.from({ length: to - from }, (_, index) => from + index)

  let [o, n] = [0, 0]
  for (const [a, b] of [...pairs, [older.length, newer.length]]) {
    if (a > o || b > n) {
      take(false, false, range(o, a), range(n, b))
      run.at = b
    }

    const why = whys.get(a)
    if (why) {
      take(why === 'order', why === 'name', [a], [b])
    } else {
      flush()
    }

    [o, n] = [a + 1, b + 1]
  }

  return blocks
}

// Compares the output models of paired steps: steps is [{ key, older, newer }] with the steps' indexes, normalize the
// normalisation of each side, named whether both sides have their placeholders, kept the generated names of equal events
// ([older names, newer names] each). The result is { names, rows }: names maps the generated names of the older recording
// to those of the newer one, and rows has for each key that differs:
//   page    another page at the end of the step, { older, newer, again }, with the step that has the same change already;
//           the pages themselves are not compared then
//   blocks  the changes that this step is the first one to have: { observation, previous (its other name in the older
//           recording), path, change, why, toast, counts, at, removed, added, before, after (lines around it), alsoIn,
//           nearlyIn (later steps with the same or nearly the same change) }; change is lines, added or removed (the
//           whole observation), kind (it became another kind) or renamed (only its name is another one)
//   again   the changes that an earlier step has already: { from, near, block }
//   cut     the observations with lines that the recording left out, so a difference in them is not seen
export function compareOutputs(older, newer, steps, { normalize, named, kept = [] }) {
  const read = {
    older: readerOf(older, newer, normalize.older, normalize.newer, named),
    newer: readerOf(newer, older, normalize.newer, normalize.older, named),
  }
  const observationsOf = output => new Map(output.steps.map(step => [step.index, step.observations ?? {}]))
  const [left, right] = [observationsOf(older.output), observationsOf(newer.output)]
  const votes = [...kept]
  const compared = steps.map(step => {
    const [before, after] = [left.get(step.older) ?? {}, right.get(step.newer) ?? {}]
    const row = { key: step.key, page: null, values: [], cut: [] }
    const urls = [before, after].map(({ url }) => (kindOf(url) === 'url' ? String(url.url) : null))
    if (urls.every(url => url !== null) && read.older(urls[0]).key !== read.newer(urls[1]).key) {
      row.page = { older: urls[0], newer: urls[1], again: null }
    }

    for (const [from, to, renamed] of pairObservations(before, after, read)) {
      const [x, y] = [before[from], after[to]]
      const name = to ?? from
      if (row.page && (name === 'url' || name === 'page') && from && to) {
        continue
      }

      const value = { observation: name, previous: renamed ? from : null, path: null }
      const add = (change, removed, added) => row.values.push({ ...value, change, older: removed.map(read.older), newer: added.map(read.newer), pairs: [] })
      if (from === null) {
        add('added', [], describe(y))
      } else if (to === null) {
        add('removed', describe(x), [])
      } else if (kindOf(x) !== kindOf(y)) {
        add('kind', describe(x), describe(y))
      } else {
        if (x?.truncated > 0 || y?.truncated > 0) {
          row.cut.push(name)
        }

        const count = row.values.length
        let differs = false
        for (const { path, older: removed, newer: added } of valuesOf(x, y)) {
          const lines = { older: removed.map(read.older), newer: added.map(read.newer) }
          const pairs = lcs(lines.older.map(line => line.key), lines.newer.map(line => line.key))
          votes.push(...pairs.map(([o, n]) => [lines.older[o].names, lines.newer[n].names]).filter(([names]) => names.length > 0))
          differs ||= pairs.length < lines.older.length || pairs.length < lines.newer.length
          row.values.push({ ...value, path, change: 'lines', ...lines, pairs })
        }

        if (renamed && !differs) {
          row.values.splice(count)
          add('renamed', [from], [to])
        }
      }
    }

    return row
  })

  const names = mapNames(votes)
  const roots = []
  const rows = new Map()
  for (const row of compared) {
    if (row.page) {
      const same = page => read.older(page.older).key === read.older(row.page.older).key && read.newer(page.newer).key === read.newer(row.page.newer).key
      row.page.again = [...rows].find(([, item]) => item.page && same(item.page))?.[0] ?? null
    }

    const blocks = row.values.flatMap(value => blocksOf(value, names).map(block => {
      const [removed, added] = dedent(block.removed.map(line => line.key), block.added.map(line => line.key))
      return { ...block, value, texts: [removed.join('\n'), added.join('\n')] }
    }))

    // The change of an earlier step, the same one first, then one that is nearly the same; each stands for one change of
    // this step only.
    const same = (root, block) => root.value.observation === block.value.observation && root.value.path === block.value.path && root.value.change === block.value.change && root.toast === block.toast && root.why === block.why
    const free = new Set(roots)
    const found = new Map()
    for (const [near, isEqual] of [[false, (a, b) => a === b], [true, (a, b) => isAlike(a, b, Rules.blocks.threshold)]]) {
      for (const block of blocks.filter(block => !found.has(block))) {
        const root = [...free].find(root => same(root, block) && root.texts.every((text, side) => isEqual(text, block.texts[side])))
        if (root) {
          found.set(block, { root, near })
          free.delete(root)
        }
      }
    }

    const result = { page: row.page, blocks: [], again: [], cut: row.cut }
    for (const block of blocks) {
      const { value, why, toast, at, removed, added } = block
      const { context } = Rules.blocks
      const end = added.length > 0 ? at + added.length : at
      const shown = {
        observation: value.observation,
        previous: value.previous,
        path: value.path,
        change: value.change,
        why,
        toast,
        counts: !toast && why !== 'order',
        at,
        removed: removed.map(line => line.line),
        added: added.map(line => line.line),
        before: value.newer.slice(Math.max(0, at - context), at).map(line => line.line),
        after: value.newer.slice(end, end + context).map(line => line.line),
        alsoIn: [],
        nearlyIn: [],
      }
      const earlier = found.get(block)
      if (earlier) {
        const list = earlier.near ? earlier.root.shown.nearlyIn : earlier.root.shown.alsoIn
        if (!list.includes(row.key)) {
          list.push(row.key)
        }

        result.again.push({ from: earlier.root.key, near: earlier.near, block: shown })
      } else {
        roots.push({ ...block, key: row.key, shown })
        result.blocks.push(shown)
      }
    }

    if (result.page || result.blocks.length > 0 || result.again.length > 0 || result.cut.length > 0) {
      rows.set(row.key, result)
    }
  }

  return { names, rows }
}
