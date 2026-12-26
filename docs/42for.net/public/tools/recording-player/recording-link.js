// The links to recordings, the fragment of the page's address:
//
//   #<project>/<case>                                    the newest recording
//   #<project>/<case>/<set>[/<step>]                     one recording, at a step
//   #<project>/<case>/compare[/<step>]                   the newest compared with an older one, which the page chooses
//   #<project>/<case>/compare/<newer>/<older>[/<step>]   these two compared
//
// <project> is the key or the id of a Testiny project, or ~ for a recording store; <case> is TC-166 or 166 in Testiny and
// the case's id in a store; <set> is the set's name without its case (setKeyOf); <step> is the key of a row of the newer
// recording, or older-<key> for a row that only the older one has. No DOM, so Node's test runner checks it.
import { CaseId, caseLabel } from './recording-set.js'

// The project of a link to a recording store.
export const StoreProject = '~'

// Where the local helper serves the page (tools/recording-player-server.mjs), at its default port.
export const HelperUrl = 'http://localhost:4180/tools/recording-player/'

export const LinkForms = [
  '#2SP/TC-166',
  '#2SP/TC-166/20261224-3e91e25/step-3',
  '#2SP/TC-166/compare',
  '#2SP/TC-166/compare/20261224-3e91e25/20261208-2b20650/step-3',
  '#~/SCH-TYP-06',
]

const TestinyCase = /^(?:tc-?)?0*([1-9]\d{0,9})$/i
const SetKey = /^\d{8}-[A-Za-z0-9_]{1,7}(?:-[A-Za-z0-9_]+)?$/
const StepKey = /^(?:preparation|step-\d{1,6})$/

// Whether a row's key can be in a link; a row made of chapters has another key.
export const isStepKey = key => StepKey.test(String(key ?? ''))

const isComparedKey = key => isStepKey(String(key ?? '').replace(/^older-/, ''))

// The link of a fragment, or null for a text that is none:
//   { project, caseId, mode: 'play', set, step } or { project, caseId, mode: 'compare', newer, older, step }, where a part
// that the link does not name is null, and caseId is a text without the TC- of Testiny.
export function parseLink(hash) {
  let parts
  try {
    parts = String(hash ?? '').replace(/^#/, '').split('/').map(part => decodeURIComponent(part).trim())
  } catch {
    return null
  }

  if (parts.length > 2 && parts.at(-1) === '') {
    parts.pop()
  }

  const [project, testCase = '', ...rest] = parts
  const store = project === StoreProject
  const caseId = store ? (CaseId.test(testCase) ? testCase : null) : TestinyCase.exec(testCase)?.[1]
  if (!project || project.length > 80 || !caseId) {
    return null
  }

  if (rest[0]?.toLowerCase() === 'compare') {
    const named = rest.slice(1)
    const sets = SetKey.test(named[0] ?? '') ? named.splice(0, 2) : []
    const [step = null, ...more] = named
    return more.length === 0 && (sets.length === 0 || SetKey.test(sets[1] ?? '')) && (step === null || isComparedKey(step))
      ? { project, caseId, mode: 'compare', newer: sets[0] ?? null, older: sets[1] ?? null, step }
      : null
  }

  const [set = null, step = null, ...more] = rest
  return more.length === 0 && (set === null || SetKey.test(set)) && (step === null || isStepKey(step))
    ? { project, caseId, mode: 'play', set, step }
    : null
}

// The fragment of a link of parseLink's shape; a play link names a step only with its set.
export function linkOf(link) {
  const named = link.mode === 'compare'
    ? ['compare', ...(link.newer && link.older ? [link.newer, link.older] : []), link.step]
    : link.set ? [link.set, link.step] : []
  const testCase = link.project === StoreProject ? link.caseId : `TC-${link.caseId}`
  return `#${[link.project, testCase, ...named].filter(Boolean).map(encodeURIComponent).join('/')}`
}

// The same link on the page of the local helper.
export const helperLink = link => `${HelperUrl}${linkOf(link)}`

// The command that starts the helper for the link's source, in docs/42for.net of the repository.
export const helperCommand = link => (link.project === StoreProject ? 'npm run player -- --store folder:<path>' : 'npm run player')

// The case of a link in words: "TC-166 of 2SP", "SCH-TYP-06".
export function linkedCase(link) {
  const store = link.project === StoreProject
  return store ? link.caseId : `${caseLabel({ store }, link.caseId)} of ${link.project}`
}
