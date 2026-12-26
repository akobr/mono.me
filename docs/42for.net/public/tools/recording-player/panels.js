// The parts of a recording as elements: its heading, step list, strip, QA review, models and details. Seeking is the
// caller's: onSeek(ms). The words of a recording, a review and a model are data, so they go in as text only.
import { element, link } from './dom.js'
import {
  CaseVerdicts,
  StepVerdicts,
  countsText,
  detailsOf,
  formatTime,
  humanize,
  linksOf,
} from './recording-set.js'

export const isVerification = event => event.isVerification ?? event.kind === 'verification'

const localTime = text => {
  const time = new Date(text ?? '')
  return Number.isNaN(time.getTime()) ? null : time.toLocaleString()
}

// The title of a recording: its case's, else its test's in words, else the name of its files.
export function titleOf(recording) {
  const title = recording.timeline ? linksOf(recording.timeline).cases.find(item => item.title)?.title : null
  const method = recording.timeline?.test?.method
  return title ?? (method ? humanize(method) : recording.base)
}

export function outcomeChip(outcome) {
  const failed = outcome && outcome !== 'Passed'
  return element('span', { class: `chip outcome ${failed ? 'failed' : 'passed'}` }, outcome ?? 'Unknown')
}

// The outcome, the cases, and where the recording comes from; none without a timeline.
export function chipsOf(timeline) {
  if (!timeline) {
    return []
  }

  const links = linksOf(timeline)
  const recorded = localTime(timeline.run?.startedAt)
  return [
    outcomeChip(timeline.outcome),
    ...links.cases.map(item => {
      const chip = link(item, 'chip case')
      if (item.title) {
        chip.title = item.title
      }

      return chip
    }),
    links.source ? link(links.source, 'chip') : null,
    links.commit ? link({ ...links.commit, label: `Commit ${links.commit.label}` }, 'chip') : null,
    links.pullRequest ? link({ ...links.pullRequest, label: `Pull request ${links.pullRequest.label}` }, 'chip') : null,
    recorded ? element('span', { class: 'chip quiet' }, `Recorded ${recorded}`) : null,
  ].filter(Boolean)
}

function eventItem(event, onSeek) {
  const verification = isVerification(event)
  const passed = event.passed !== false
  const mark = verification ? (passed ? '✔' : '✘') : (passed ? '›' : '✘')
  return element('li', { class: `event ${verification ? 'verification' : 'action'} ${passed ? 'passed' : 'failed'}` },
    element('button', { type: 'button', onclick: () => onSeek(event.startMs) },
      element('span', { class: 'mark', 'aria-hidden': 'true' }, mark),
      element('span', { class: 'text' }, event.because || event.text || event.name || ''),
      element('time', {}, formatTime(event.startMs))),
    event.because && event.text ? element('p', { class: 'generated' }, event.text) : null,
    event.error ? element('pre', { class: 'error' }, event.error) : null)
}

// The items of the step list; data-index is the row's.
export function stepItems(rows, { withTimeline, onSeek }) {
  return rows.map((row, index) => {
    const outcome = row.outcome === 'Failed' ? 'failed' : row.outcome === 'Passed' ? 'passed' : ''
    const verifications = row.events.filter(isVerification)
    const actions = row.events.length - verifications.length
    const label = row.number != null ? `Step ${row.number}: ${row.title}` : row.title
    return element('li', { class: `step ${outcome} ${row.key === 'preparation' ? 'preparation' : ''}`, 'data-index': index },
      element('button', { type: 'button', class: 'head', 'aria-label': `${label}, at ${formatTime(row.startMs)}`, onclick: () => onSeek(row.startMs) },
        element('span', { class: 'number' }, row.number ?? '·'),
        element('span', { class: 'name' }, row.title),
        element('time', {}, formatTime(row.startMs)),
        outcome === 'failed' ? element('span', { class: 'mark', 'aria-hidden': 'true' }, '✘') : null),
      row.expected ? element('p', { class: 'expected' }, element('span', { class: 'label' }, 'Expected'), ' ', row.expected) : null,
      withTimeline && row.key !== 'preparation' && verifications.length === 0 ? element('p', { class: 'unverified' }, 'No verification in this step.') : null,
      row.events.length > 0 ? element('ul', { class: 'events' }, row.events.map(event => eventItem(event, onSeek))) : null,
      actions > 0 ? element('p', { class: 'action-count' }, `${actions} action${actions === 1 ? '' : 's'}`) : null)
  })
}

// The segments of the steps on a strip as long as the recording, a button each; data-index is the row's.
export function stripItems(rows, totalMs, { onSeek }) {
  return rows.map((row, index) => {
    const label = row.number != null ? `Step ${row.number} · ${row.title}` : row.title
    const segment = element('button', {
      type: 'button',
      class: `segment ${row.outcome === 'Failed' ? 'failed' : ''} ${row.key === 'preparation' ? 'preparation' : ''}`,
      title: `${formatTime(row.startMs)} ${label}`,
      'aria-label': `${label}, at ${formatTime(row.startMs)}`,
      'data-index': index,
      onclick: () => onSeek(row.startMs),
    })
    segment.style.left = `${(row.startMs / totalMs) * 100}%`
    segment.style.width = `${Math.max(0.5, ((row.endMs - row.startMs) / totalMs) * 100)}%`
    return segment
  })
}

function findings(kind, mark, items) {
  return items.length === 0
    ? null
    : element('ul', { class: `findings ${kind}` }, items.map(item => element('li', {}, element('span', { class: 'mark', 'aria-hidden': 'true' }, mark), ' ', item)))
}

// The QA review: per case its verdict, counts and summary, then each step with its verdict, what it promises, the
// verifications that back it, the gaps and the checks. A step's head calls onStep(number); nameOf(id) names a case.
export function reviewNodes(review, { onStep, nameOf }) {
  const by = review.reviewer
    ? element('p', { class: 'review-by' }, `Reviewed by ${review.reviewer.model}. A model's review: read it as a pointer, not a verdict.`)
    : element('p', { class: 'review-by' }, `Checks only, no model reviewed the steps${review.error ? `: ${review.error}` : '.'}`)

  return [by, ...review.cases.map(item => element('section', { class: 'review-case' },
    element('h3', {},
      element('span', { class: `verdict case ${item.verdict}` }, CaseVerdicts[item.verdict]),
      ' ',
      review.cases.length > 1 || item.title ? `${nameOf(item.id)}${item.title ? ` · ${item.title}` : ''}` : ''),
    element('p', { class: 'review-counts' }, countsText(item.counts)),
    item.summary ? element('p', { class: 'review-summary' }, item.summary) : null,
    item.error ? element('p', { class: 'review-error' }, item.error) : null,
    element('ol', { class: 'review-steps' }, item.steps.map(step => element('li', { class: `review-step ${step.verdict}` },
      element('button', { type: 'button', class: 'head', 'aria-label': `Step ${step.number}: ${step.action}, ${StepVerdicts[step.verdict]}`, onclick: () => onStep(step.number) },
        element('span', { class: 'number' }, step.number),
        element('span', { class: 'name' }, step.action),
        element('span', { class: `verdict ${step.verdict}` }, StepVerdicts[step.verdict])),
      step.expected ? element('p', { class: 'expected' }, element('span', { class: 'label' }, 'Expected'), ' ', step.expected) : null,
      findings('evidence', '✔', step.evidence),
      findings('gaps', '⚠', step.gaps),
      findings('checks', '·', step.checks)))),
    item.extraSteps.length > 0 ? element('p', { class: 'review-extra' }, `Test steps of no case step: ${item.extraSteps.join(', ')}.`) : null))]
}

// The input and output models: the variant's model with its placeholders and the run, then what each step observed. The
// title of a step calls onKey(key), because the steps' index is the timeline's.
export function modelNodes(model, { onKey }) {
  const pairs = items => element('dl', { class: 'pairs' }, items.map(([label, value]) => [element('dt', {}, label), element('dd', {}, value)]).flat())
  const input = [
    model.model
      ? element('section', { class: 'model-input' },
        element('h3', {}, `Input · ${model.model.name}`),
        element('p', { class: 'review-counts' }, [model.model.resource, model.model.hash].filter(Boolean).join(' · ')),
        element('pre', { class: 'model-value' }, model.model.value))
      : null,
    model.placeholders.length > 0 ? element('section', {}, element('h3', {}, 'Placeholders'), pairs(model.placeholders)) : null,
    model.run.length > 0 ? element('details', {}, element('summary', {}, 'The run'), pairs(model.run)) : null,
  ]
  const steps = model.steps.map(step => element('li', { class: 'model-step' },
    element('button', { type: 'button', class: 'head', onclick: () => onKey(step.key) },
      element('span', { class: 'number' }, step.number ?? '·'),
      element('span', { class: 'name' }, step.title)),
    step.observations.length === 0 ? element('p', { class: 'review-counts' }, 'Nothing observed.') : null,
    step.observations.map(observation => element('details', { class: 'observation' },
      element('summary', {}, element('code', {}, observation.name), ' ', element('span', { class: 'kind' }, observation.kind)),
      observation.parts.map(([label, value]) => [element('p', { class: 'label' }, label), element('pre', { class: 'model-value' }, value)]).flat(),
      observation.truncated > 0 ? element('p', { class: 'review-counts' }, `${observation.truncated} more line(s) were left out.`) : null))))

  return [...input.filter(Boolean), ...(model.hasOutput ? [element('h3', {}, 'Output'), element('ol', { class: 'model-steps' }, steps)] : [])]
}

// The details of a recording as the items of a definition list.
export function factNodes(timeline) {
  return (timeline ? detailsOf(timeline) : []).flatMap(([label, value]) => {
    const recorded = label === 'Recorded' ? localTime(value) : null
    return [element('dt', {}, label), element('dd', {}, recorded ? `${recorded} (${value})` : value)]
  })
}
