// Which older recording of a case is the one to compare a newer one with, when nobody chose it. No DOM and no network:
// the candidates bring a function that reads them.

const branchOf = ({ timeline }) => {
  const { branch } = timeline?.run ?? {}
  return branch && branch !== 'main' && branch !== 'HEAD' ? branch : null
}
const pullRequestOf = ({ timeline }) => timeline?.run?.pullRequest || null
const commitOf = ({ commit, timeline }) => (commit ?? timeline?.run?.commit ?? '').slice(0, 7).toLowerCase()

// Whether a recording started before another one: by the times in their timelines, else by the days in their names.
function isOlder(set, than) {
  const [mine, theirs] = [set, than].map(({ timeline }) => Date.parse(timeline?.run?.startedAt))
  return Number.isNaN(mine) || Number.isNaN(theirs) ? (set.date ?? '') < (than.date ?? '') : mine < theirs
}

// What speaks against a set as the base of the newer one:
//   variant  the test had other data
//   layout   the page had another layout, desktop or phone
//   commit   the same code
//   branch   the same pull request or feature branch, so a change of it may be in both already
export function objectionsTo(set, newer) {
  const same = (one, other) => Boolean(one) && one === other
  const layouts = [set, newer].map(({ output }) => output?.layout ?? null)
  return [
    (set.variant ?? null) !== (newer.variant ?? null) ? 'variant' : null,
    layouts[0] && layouts[1] && layouts[0] !== layouts[1] ? 'layout' : null,
    same(commitOf(set), commitOf(newer)) ? 'commit' : null,
    same(pullRequestOf(set), pullRequestOf(newer)) || same(branchOf(set), branchOf(newer)) ? 'branch' : null,
  ].filter(Boolean)
}

// The older recording to compare the newer one with: { set, objections }, or null when the case has none. newer is
// { variant, date, commit, timeline, output }; the candidates, newest first, are { variant, date, commit, read }, where
// read() gives { timeline, output } or null. Only a set that has a timeline and started before the newer one counts:
// the newest without an objection, else the newest without a variant and with no other objection, else the newest.
export async function olderOf(newer, candidates) {
  const known = new Map()
  const judge = async set => {
    if (!known.has(set)) {
      const files = await set.read()
      const read = { ...set, ...files }
      known.set(set, files?.timeline && isOlder(read, newer) ? { set, objections: objectionsTo(read, newer) } : null)
    }

    return known.get(set)
  }

  // By their names some can be left out before anything of them is read.
  const named = ({ variant, commit, date }) => objectionsTo({ variant, commit }, { variant: newer.variant, commit: commitOf(newer) }).concat(date && newer.date && date > newer.date ? 'newer' : [])
  const passes = [
    [set => named(set).length === 0, objections => objections.length === 0],
    [set => !set.variant && named(set).every(objection => objection === 'variant'), objections => objections.every(objection => objection === 'variant')],
    [set => !named(set).includes('newer'), () => true],
  ]
  for (const [isCandidate, isBase] of passes) {
    for (const set of candidates.filter(isCandidate)) {
      const judged = await judge(set)
      if (judged && isBase(judged.objections)) {
        return judged
      }
    }
  }

  return null
}
