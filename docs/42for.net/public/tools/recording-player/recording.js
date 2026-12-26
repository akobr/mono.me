// A recording read from the files of its set, without the DOM: what the player and the comparison show. A set is
// { base, video?, timeline?, … } of groupFiles or of the helper's source; each part has its file, or load() that
// downloads it.
import {
  chaptersOf,
  modelOf,
  parseVtt,
  readInput,
  readOutput,
  readReview,
  readTimeline,
  reviewOf,
  setFileOf,
  setKeyOf,
  srtToVtt,
  stepsOf,
} from './recording-set.js'

// The file of a part of a set.
export const fileOf = async (part, { signal } = {}) => part.file ?? part.load({ signal })

const Texts = {
  timeline: readTimeline,
  review: content => reviewOf(readReview(content)),
  input: readInput,
  output: readOutput,
  captions: String,
  srt: srtToVtt,
  chapters: String,
  log: String,
}

// Reads every file of the set but its video, whose part it hands on. A file that cannot be read is named in problems and
// missing in the rest; only an aborted signal ends the reading.
export async function readRecording(set, { signal } = {}) {
  const kinds = Object.keys(Texts).filter(kind => set[kind] && !(kind === 'srt' && set.captions))
  const read = {}
  const problems = await Promise.all(kinds.map(async kind => {
    try {
      const file = await fileOf(set[kind], { signal })
      const text = await file.text()
      signal?.throwIfAborted()
      read[kind] = Texts[kind](text)
      return null
    } catch (error) {
      signal?.throwIfAborted()
      return `${set[kind].name}: ${error.message}`
    }
  }))

  const { timeline = null, input = null, output = null } = read
  const size = timeline?.video?.size
  return {
    base: set.base,
    key: setKeyOf(set.base),
    // { caseId, date, commit, variant } of a published set, null for the files of a run's artifacts.
    name: setFileOf(`${set.base}.webm`),
    timeline,
    rows: timeline ? stepsOf(timeline) : read.chapters ? chaptersOf(parseVtt(read.chapters)) : [],
    durationMs: Number(timeline?.video?.durationMs) || 0,
    size: size?.width > 0 && size?.height > 0 ? { width: size.width, height: size.height } : null,
    input,
    output,
    model: input || output ? modelOf(input, output) : null,
    review: read.review ?? null,
    captions: read.captions ?? read.srt ?? null,
    chapters: read.chapters ?? null,
    log: read.log ?? null,
    video: set.video ?? null,
    problems: problems.filter(Boolean),
  }
}

// What the player says above a recording that lacks something.
export function noticesOf(recording) {
  const notices = [...recording.problems]
  if (!recording.timeline) {
    notices.push(recording.rows.length > 0
      ? 'No timeline: the steps show without their expected results and verifications.'
      : 'No timeline or chapters: the video plays without its steps.')
  }

  if (!recording.video) {
    notices.push('No video: the steps and verifications only.')
  }

  return notices
}

// The length of a recording: its timeline's, else the end of its last step.
export const lengthOf = recording => recording.durationMs || (recording.rows.at(-1)?.endMs ?? 0)
