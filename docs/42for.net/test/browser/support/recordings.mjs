// Generated recordings for the browser tests: a timeline, models, captions and a video made from one short description,
// so no recording of a product is committed and each test says what differs.
import { writeWebm } from './webm-writer.mjs'

// The size of the generated videos, the proportions of the recorder's 1280 × 800.
export const VideoSize = { width: 640, height: 400 }

// A label of an action covers the bottom of the picture (752 to 800 of 800) for this long, as the recorder draws it.
export const LabelMs = 800

const check = (text, target, extra = {}) => ({ kind: 'verification', name: 'toBeVisible', target, text, isVerification: true, passed: true, negated: false, ...extra })
const act = (text, target, extra = {}) => ({ kind: 'action', name: 'click', target, text, isVerification: false, passed: true, ...extra })

// An action, such as click('button "Save"'), and a verification, such as visible('heading "Saved"').
export const click = (target, extra) => act(`click ${target}`, target, extra)
export const open = path => act(`open ${path}`, 'the page', { name: 'goto', value: path })
export const fill = (target, value) => act(`fill ${target} with "${value}"`, target, { name: 'fill', value })
export const visible = (target, extra) => check(`${target} is visible`, target, extra)
export const hasText = (target, text) => check(`${target} has the text "${text}"`, target, { name: 'toHaveText', expected: text })

const day = commitDate => commitDate.replaceAll('-', '')

// The timeline of a test: preparation, then its steps, { title, expected, caseStep, ms, events, outcome } each. The
// events of a step are spread evenly over it.
export function timelineOf({
  caseId = '12',
  system = null,
  caseTitle = 'Machines are listed',
  method = 'Machines_AreListed',
  commit = '3e91e2510aa0c2f4e8f1f1c7a4f3b2a190e8d7c6',
  branch = 'main',
  pullRequest = '',
  startedAt = '2026-12-24T10:00:00Z',
  runId = '20261224-100000-ab12',
  sourceHash = 'sha256:1111',
  preparation = { ms: 1000, events: [open('acme/billing/machines')] },
  steps = [],
  outcome = 'Passed',
  run = {},
}) {
  let at = 0
  const spread = (ms, events) => events.map((event, index) => {
    const startMs = at + (ms * index) / events.length + 20
    return { ...event, startMs, endMs: startMs + Math.min(80, ms / events.length / 2), caption: event.text }
  })
  const before = spread(preparation.ms, preparation.events)
  at = preparation.ms
  const rows = steps.map((step, index) => {
    const ms = step.ms ?? 1000
    const row = {
      index: index + 1,
      caseStep: step.caseStep === undefined ? index + 1 : step.caseStep,
      title: step.title,
      expected: step.expected ?? null,
      startMs: at,
      endMs: at + ms - 1,
      outcome: step.outcome ?? 'Passed',
      events: spread(ms, step.events ?? []),
    }
    at += ms
    return row
  })
  return {
    schema: '42.ui-automation.timeline.v1',
    test: {
      id: `Suite/Tests.MachineTests/${method}`,
      class: 'Suite.Tests.MachineTests',
      method,
      displayName: method,
      cases: [{ id: caseId, system, title: caseTitle }],
      sourceHash,
      source: { path: 'src/Tests/MachineTests.cs', line: 10 },
    },
    run: { runId, commit, branch, pullRequest, target: 'http://localhost:4174', profile: 'mock,recording', browser: 'chromium', os: 'Linux', viewport: { width: 1440, height: 900 }, startedAt, attempt: 1, ...run },
    video: { file: 'recording.webm', durationMs: at, size: VideoSize },
    outcome,
    steps: rows,
    events: before,
  }
}

const vttTime = ms => `${String(Math.floor(ms / 3600000)).padStart(2, '0')}:${String(Math.floor(ms / 60000) % 60).padStart(2, '0')}:${String(Math.floor(ms / 1000) % 60).padStart(2, '0')}.${String(Math.floor(ms) % 1000).padStart(3, '0')}`

export function captionsOf(timeline) {
  const events = [...timeline.events, ...timeline.steps.flatMap(step => step.events)]
  return `WEBVTT\n\n${events.map(event => `${vttTime(event.startMs)} --> ${vttTime(event.startMs + 400)}\n${event.text}\n`).join('\n')}`
}

export function chaptersOf(timeline) {
  return `WEBVTT\n\n${timeline.steps.map(step => `${vttTime(step.startMs)} --> ${vttTime(step.endMs)}\nStep ${step.caseStep} · ${step.title}\n`).join('\n')}`
}

// The input and the output model of a timeline's test. pages: the lines of the page at the end of each step by the
// step's index (0 is the preparation), or { url, lines } for a page of its own.
export function inputOf(timeline, { variant = null, model = null, placeholders = {}, run = {} } = {}) {
  return {
    schema: '42.ui-automation.input.v1',
    test: { ...timeline.test, variant },
    attempt: 1,
    model,
    placeholders: { '<run>': timeline.run.runId, '<base-url>': timeline.run.target, '<organization>': 'acme', '<project>': 'billing', ...placeholders },
    run: { runId: timeline.run.runId, seed: 4711, testSeed: 1, profile: timeline.run.profile, target: timeline.run.target, user: 'u-1', organization: 'acme', project: 'billing', ...run },
  }
}

export function outputOf(timeline, pages, { variant = null, layout = 'desktop' } = {}) {
  const page = value => (Array.isArray(value) ? { url: '/<organization>/<project>/machines', lines: value } : value)
  return {
    schema: '42.ui-automation.output.v1',
    test: { ...timeline.test, variant },
    attempt: 1,
    layout,
    outcome: timeline.outcome,
    steps: [{ index: 0, caseStep: null, title: 'Preparation' }, ...timeline.steps].map(step => {
      const { url, lines } = page(pages[step.index] ?? ['- heading "Machines" [level=2]'])
      return { index: step.index, caseStep: step.caseStep, title: step.title, observations: { page: { kind: 'aria', aria: lines }, url: { kind: 'url', url } } }
    }),
  }
}

// The files of a set by their names; video is the bytes of a WebM, or null for a set without one.
export function filesOf({ caseId = '12', date = '2026-12-24', commit, variant = null, timeline = null, input = null, output = null, review = null, log = null, video = null }) {
  const base = `case-${caseId}-${day(date)}-${commit}${variant ? `-${variant.replaceAll('-', '_')}` : ''}`
  const files = {}
  const add = (suffix, content) => {
    if (content != null) {
      files[`${base}${suffix}`] = Buffer.isBuffer(content) || typeof content === 'string' ? Buffer.from(content) : Buffer.from(JSON.stringify(content))
    }
  }

  if (timeline) {
    add('.vtt', captionsOf(timeline))
    add('.chapters.vtt', chaptersOf(timeline))
  }

  add('.timeline.json', timeline)
  add('.input.json', input)
  add('.output.json', output)
  add('.review.json', review)
  add('.log', log)
  add('.webm', video)
  return { base, files }
}

// The set with a title of its first step that is no text and cannot become one, which its schema does not tell.
export function damaged(set) {
  const name = `${set.base}.timeline.json`
  const timeline = JSON.parse(set.files[name])
  timeline.steps[0].title = { toString: null }
  return { ...set, files: { ...set.files, [name]: Buffer.from(JSON.stringify(timeline)) } }
}

// A video of the timeline, encoded by the browser of the page (VP8, a frame each 100 ms): its scenes, { fromMs, color,
// boxes: [{ x, y, w, h, color }] } in shares of the picture, and the label of each action but a page's opening, which
// the recorder draws offsetMs away from the action's start.
export async function videoOf(page, timeline, scenes, { offsetMs = 0, labels = true } = {}) {
  const actions = [...timeline.events, ...timeline.steps.flatMap(step => step.events)].filter(event => labels && event.kind === 'action' && event.name !== 'goto')
  const frames = await page.evaluate(async ({ size, durationMs, scenes, actions, labelMs }) => {
    const canvas = new OffscreenCanvas(size.width, size.height)
    const context = canvas.getContext('2d')
    const chunks = []
    let failure = null
    const encoder = new VideoEncoder({
      output: chunk => {
        const data = new Uint8Array(chunk.byteLength)
        chunk.copyTo(data)
        let binary = ''
        for (const byte of data) {
          binary += String.fromCharCode(byte)
        }

        chunks.push({ timeMs: Math.round(chunk.timestamp / 1000), key: chunk.type === 'key', data: btoa(binary) })
      },
      error: error => {
        failure = error
      },
    })
    encoder.configure({ codec: 'vp8', width: size.width, height: size.height, bitrate: 2_000_000, framerate: 10 })
    for (let timeMs = 0; timeMs < durationMs; timeMs += 100) {
      const scene = scenes.findLast(item => item.fromMs <= timeMs) ?? scenes[0]
      context.fillStyle = scene.color ?? '#ffffff'
      context.fillRect(0, 0, size.width, size.height)
      for (const box of scene.boxes ?? []) {
        context.fillStyle = box.color
        context.fillRect(box.x * size.width, box.y * size.height, box.w * size.width, box.h * size.height)
      }

      if (actions.some(start => timeMs >= start && timeMs < start + labelMs)) {
        context.fillStyle = '#7f7f7f'
        context.fillRect(0, 0.94 * size.height, size.width, 0.06 * size.height)
      }

      const frame = new VideoFrame(canvas, { timestamp: timeMs * 1000 })
      encoder.encode(frame, { keyFrame: timeMs % 2000 === 0 })
      frame.close()
    }

    await encoder.flush()
    encoder.close()
    if (failure) {
      throw failure
    }

    return chunks
  }, { size: VideoSize, durationMs: timeline.video.durationMs, scenes, actions: actions.map(event => event.startMs + offsetMs), labelMs: LabelMs })
  return writeWebm({ ...VideoSize, durationMs: timeline.video.durationMs, frames: frames.map(frame => ({ ...frame, data: Buffer.from(frame.data, 'base64') })) })
}
