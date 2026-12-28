// The texts of two recordings made comparable, and their likeness. No DOM and no network; the rules and constants are
// the shared ones (comparison-rules.js), which the .NET output report follows too.
import { Rules } from './comparison-rules.js'

const escapeRegex = text => text.replace(/[.*+?^${}()|[\]\\/]/g, '\\$&')
const compiled = (rules, flags) => rules.map(({ pattern, replacement }) => ({ pattern: new RegExp(pattern, flags), replacement }))
const Names = compiled(Rules.names, 'gi')
const Patterns = compiled(Rules.patterns, 'g')
const Soft = Rules.soft.map(({ pattern, replacement, only }) => ({ pattern: new RegExp(pattern, 'g'), replacement, only }))

// The facts of a run in input.json that name no part of the target.
const RunFacts = new Set(['runId', 'seed', 'testSeed', 'profile', 'target', 'user'])

// The placeholders of the target's own names, such as <organization> and <project>.
export const targetNamesOf = input => new Set(Object.keys(input?.run ?? {}).filter(name => !RunFacts.has(name)).map(name => `<${name}>`))

// The values of the target's names in a text become their placeholders, as whole words, the longest first; a value of
// less than 4 letters and "default" stay, because they are words too.
function targetOf(input) {
  const names = new Map()
  for (const name of targetNamesOf(input)) {
    const value = input.placeholders?.[name]
    if (typeof value === 'string' && value.length >= 4 && value !== 'default' && !names.has(value)) {
      names.set(value, name)
    }
  }

  if (names.size === 0) {
    return text => text
  }

  const words = [...names.keys()].sort((left, right) => right.length - left.length).map(escapeRegex).join('|')
  const pattern = new RegExp(`(?<![\\p{L}\\p{N}_-])(?:${words})(?![\\p{L}\\p{N}_-])`, 'gu')
  return text => text.replace(pattern, value => names.get(value))
}

// The normalisation of a recording's texts: (text, names) => text, where names, when given, takes the generated names
// that were replaced, in their order. The names of the target count only when both recordings know them (named).
export function normalizerOf({ timeline, input }, { named = true } = {}) {
  const target = named ? targetOf(input) : text => text
  const [runId, address] = ['runId', 'target'].map(name => timeline?.run?.[name] ?? input?.run?.[name])
  const underscored = String(runId ?? '').replaceAll('-', '_')
  return (text, names = null) => {
    let result = target(String(text))
    if (address) {
      result = result.replaceAll(address, '<base-url>')
    }

    for (const { pattern, replacement } of Names) {
      result = result.replace(pattern, (value, ...groups) => {
        names?.push(value)
        return replacement.replace(/\$([1-9])/g, (_, group) => groups[group - 1] ?? '').toLowerCase()
      })
    }

    // In the three forms in which a test may write it.
    for (const id of runId ? [runId, underscored, underscored.toUpperCase()] : []) {
      result = result.replaceAll(id, '<run>')
    }

    return Patterns.reduce((text, { pattern, replacement }) => text.replace(pattern, replacement), result)
  }
}

// The text of an event of a kind, action or verification, without the values that are random in every run, more than the
// normalisation hides.
export const soften = (text, kind) => Soft.filter(({ only }) => !only || only === kind).reduce((result, { pattern, replacement }) => result.replace(pattern, replacement), text)

// The words of a text in lower case. JavaScript writes a capital sigma at the end of a word as another small letter than
// inside it; both are one letter here.
const wordsOf = text => String(text ?? '').toLowerCase().replaceAll('ς', 'σ').match(/<[^<>\s]+>|[\p{L}\p{N}_]+|[^\s\p{L}\p{N}_]/gu) ?? []
const isWord = word => /[\p{L}\p{N}]/u.test(word)

// A comparison of more cells than this is not made; the middle of the two lists is then all changed.
const MaxCells = 4_000_000

// The pairs of a longest common subsequence of two lists of texts, [older index, newer index] each, their common start
// and end first.
export function lcs(older, newer) {
  let start = 0
  while (start < older.length && start < newer.length && older[start] === newer[start]) {
    start++
  }

  let end = 0
  while (end < older.length - start && end < newer.length - start && older[older.length - 1 - end] === newer[newer.length - 1 - end]) {
    end++
  }

  const pairs = Array.from({ length: start }, (_, index) => [index, index])
  const rows = older.length - start - end
  const columns = newer.length - start - end
  if (rows > 0 && columns > 0 && (rows + 1) * (columns + 1) <= MaxCells) {
    const width = columns + 1
    const lengths = new Uint32Array((rows + 1) * width)
    for (let i = rows - 1; i >= 0; i--) {
      for (let j = columns - 1; j >= 0; j--) {
        lengths[i * width + j] = older[start + i] === newer[start + j]
          ? lengths[(i + 1) * width + j + 1] + 1
          : Math.max(lengths[(i + 1) * width + j], lengths[i * width + j + 1])
      }
    }

    let i = 0
    let j = 0
    while (i < rows && j < columns) {
      if (older[start + i] === newer[start + j]) {
        pairs.push([start + i++, start + j++])
      } else if (lengths[(i + 1) * width + j] >= lengths[i * width + j + 1]) {
        i++
      } else {
        j++
      }
    }
  }

  for (let index = end; index > 0; index--) {
    pairs.push([older.length - index, newer.length - index])
  }

  return pairs
}

// How alike two texts are, 0 to 1: twice their common subsequence of words over the words of both.
export function similarity(left, right) {
  if (left === right) {
    return 1
  }

  const [a, b] = [wordsOf(left), wordsOf(right)]
  return a.length + b.length === 0 ? 1 : (2 * lcs(a, b).length) / (a.length + b.length)
}

// Whether two texts are at least as alike as the threshold, by their words of letters and numbers alone: the signs are
// the same in every line of a role, so with them any two buttons of one word would be alike. Long texts whose words
// cannot reach the threshold are not compared.
export function isAlike(left, right, threshold) {
  const [a, b] = [left, right].map(text => wordsOf(text).filter(isWord))
  if (left === right || a.length + b.length === 0) {
    return left === right
  }

  const counts = new Map()
  for (const word of a) {
    counts.set(word, (counts.get(word) ?? 0) + 1)
  }

  let common = 0
  for (const word of b) {
    const count = counts.get(word) ?? 0
    if (count > 0) {
      counts.set(word, count - 1)
      common++
    }
  }

  return (2 * common) / (a.length + b.length) >= threshold && (2 * lcs(a, b).length) / (a.length + b.length) >= threshold
}

// The pairing in order with the greatest sum of scores above the threshold: score(row, column) is 0 to 1.
export function alignByScore(rows, columns, score, threshold) {
  const width = columns + 1
  const best = new Float64Array((rows + 1) * width)
  const gains = new Float64Array(rows * columns).fill(-1)
  for (let i = rows - 1; i >= 0; i--) {
    for (let j = columns - 1; j >= 0; j--) {
      const value = score(i, j)
      let paired = -1
      if (value >= threshold) {
        // A pair at the threshold itself still counts for something.
        gains[i * columns + j] = value - threshold + 1e-6
        paired = gains[i * columns + j] + best[(i + 1) * width + j + 1]
      }

      best[i * width + j] = Math.max(paired, best[(i + 1) * width + j], best[i * width + j + 1])
    }
  }

  const pairs = []
  let i = 0
  let j = 0
  while (i < rows && j < columns) {
    const gain = gains[i * columns + j]
    if (gain >= 0 && best[i * width + j] === gain + best[(i + 1) * width + j + 1]) {
      pairs.push([i++, j++])
    } else if (best[(i + 1) * width + j] >= best[i * width + j + 1]) {
      i++
    } else {
      j++
    }
  }

  return pairs
}

// Two texts as the runs of words that they share and those that one replaced by another: { same, older, newer } each,
// whose texts give the two again.
export function wordRuns(left, right) {
  const words = text => text.match(/\s+|[\p{L}\p{N}_]+|[^\s\p{L}\p{N}_]/gu) ?? []
  const [a, b] = [words(left), words(right)]
  const runs = []
  let i = 0
  let j = 0
  for (const [x, y] of [...lcs(a, b), [a.length, b.length]]) {
    if (x > i || y > j) {
      runs.push({ same: false, older: a.slice(i, x).join(''), newer: b.slice(j, y).join('') })
    }

    if (x < a.length) {
      if (!runs.at(-1)?.same) {
        runs.push({ same: true, older: '', newer: '' })
      }

      runs.at(-1).older += a[x]
      runs.at(-1).newer += b[y]
    }

    i = x + 1
    j = y + 1
  }

  return runs
}

// The replaced runs of words between two texts, [old, new] each.
export const replacedWords = (left, right) => wordRuns(left, right).filter(run => !run.same).map(run => [run.older, run.newer])

// Replaces every key of the map in the text by its value, the longest first.
export function replaceAll(text, map) {
  const keys = [...map.keys()].filter(Boolean).sort((left, right) => right.length - left.length)
  return keys.length === 0 ? text : text.replace(new RegExp(keys.map(escapeRegex).join('|'), 'g'), key => map.get(key))
}

// Whether a generated name is a whole one, and not only the first part that all names of its run have.
const isWhole = name => name.split('-').length > 4

// The generated names that both tests gave one placeholder: { pairs, certain } with [older, newer] each. They are certain
// when both tests gave the same placeholders to generated names: a test that makes one name more numbers those after it
// anew, so <rst-1> is then not the same thing in both.
export function knownNames(older, newer, normalize) {
  const targets = new Set([older, newer].flatMap(({ input }) => [...targetNamesOf(input)]))
  const [left, right] = [[older, normalize.older], [newer, normalize.newer]].map(([{ input }, normalizeSide]) => new Map(Object.entries(input?.placeholders ?? {}).filter(([name, value]) => {
    const names = []
    return !targets.has(name) && typeof value === 'string' && normalizeSide(value, names) && names.length === 1 && names[0] === value
  })))
  const pairs = [...left].filter(([name]) => right.has(name)).map(([name, value]) => [value, right.get(name)])
  return { pairs, certain: pairs.length === left.size && pairs.length === right.size }
}

// The items in groups of one key, in the order of the first ones.
export function groupsOf(items, keyOf) {
  const groups = new Map()
  for (const item of items) {
    const key = keyOf(item)
    groups.set(key, [...(groups.get(key) ?? []), item])
  }

  return [...groups.values()]
}

// The generated names of the older recording by those of the newer one, one to one, from pairs of texts that are equal
// after the normalisation ([older names, newer names] each): every pair votes, and the most votes win. known are the
// names that both tests gave one placeholder (knownNames), which have a vote too, or stand before all votes when they are
// certain. A test may make a word part of such a name, as in <name>-changed; the name with another word is another one,
// whatever the votes: an older name that had its newer one by votes takes the one that it leaves. Only where that is a
// name of a placeholder, or one with a word too, both stay as they were voted.
export function mapNames(pairs, { pairs: known, certain } = { pairs: [], certain: false }) {
  const votes = new Map()
  for (const [older, newer] of [...pairs, ...known.map(([from, to]) => [[from], [to]])]) {
    older.forEach((from, index) => {
      if (newer[index] !== undefined) {
        const key = `${from}\n${newer[index]}`
        votes.set(key, (votes.get(key) ?? 0) + 1)
      }
    })
  }

  const map = new Map()
  const taken = new Set()
  const voted = [...votes].sort((left, right) => right[1] - left[1]).map(([key]) => key.split('\n'))
  for (const [from, to] of [...(certain ? known : []), ...voted]) {
    if (!map.has(from) && !taken.has(to)) {
      map.set(from, to)
      taken.add(to)
    }
  }

  const given = new Set(known.map(([from]) => from))
  const roots = known.filter(([from, to]) => isWhole(from) && map.get(from) === to).sort(([left], [right]) => right.length - left.length)
  const holders = new Map([...map].map(([from, to]) => [to, from]))
  for (const name of [...map.keys()].filter(name => !given.has(name))) {
    const [from, to] = roots.find(([root]) => name.startsWith(root) && /^(-[a-z]+)+$/.test(name.slice(root.length))) ?? []
    if (!from) {
      continue
    }

    const [voted, own] = [map.get(name), to + name.slice(from.length)]
    const holder = holders.get(own)
    if (!given.has(holder)) {
      holders.set(voted, holder)
      if (holder !== undefined) {
        map.set(holder, voted)
      }

      holders.set(own, name)
      map.set(name, own)
    }

    given.add(name)
  }

  return map
}

// Whether the older names are the newer ones by the map. A text may hold what only looks like a replaced name, so the
// sides can have another number of them.
export const sameNames = (older, newer, map) => older.length === newer.length && older.every((name, index) => map.get(name) === newer[index])

// Whether pairs of one text whose names break the map are the same texts in another order, as a list that is sorted by
// the names. Two names that change places inside one text are another text. A name that the map does not know is as good as
// any other such name of the other side.
export function onlyOrdered(pairs, map) {
  const known = new Set(map.values())
  const textOf = names => names.map(name => `${name}\n`).join('')
  const older = pairs.map(([names]) => textOf(names.map(name => map.get(name) ?? ''))).sort()
  const newer = pairs.map(([, names]) => textOf(names.map(name => (known.has(name) ? name : '')))).sort()
  return older.every((text, index) => text === newer[index])
}
