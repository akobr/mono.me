// The logic of the recording player (public/tools/recording-player/recording-set.js), and the start of its page (player.js)
// with and without the local helper: npm test (node --test "test/*.test.mjs")
import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { afterEach, describe, it } from 'node:test'
import {
  caseLabel,
  caseNameOf,
  chaptersOf,
  classify,
  countsText,
  detailsOf,
  formatTime,
  groupFiles,
  humanize,
  linksOf,
  missingOf,
  modelOf,
  newestOf,
  parseVtt,
  partsOf,
  rawPathOf,
  readInput,
  readOutput,
  readReview,
  readTimeline,
  reviewOf,
  rowAt,
  setKeyOf,
  setLabel,
  sourceOf,
  srtToVtt,
  stepsOf,
  testNameOf,
} from '../public/tools/recording-player/recording-set.js'

const timeline = {
  schema: '42.ui-automation.timeline.v1',
  test: {
    class: '_42.Platform.UI.Admin.AutomationTests.Tests.Annotations.AnnotationBulkCreateTests',
    method: 'Annotations_CreateResponsibility_AppearsInGrid',
    cases: [{ id: '2' }, { id: 'TC-18', system: 'Testiny', title: 'Compact lines', url: 'https://app.testiny.io/2SP/testcases/tc/18' }, { id: 'X-1', system: 'TestRail' }],
    sourceHash: 'sha256:abc',
    source: { path: 'src/Platform/UI.Admin.AutomationTests/src/Tests/Annotations/AnnotationBulkCreateTests.cs', line: 30 },
  },
  run: {
    runId: '20261203-003310-bhbk',
    commit: '6eeca7dd4a05b2cc708c1d9cfb850b3ecd3bcd50',
    branch: 'feat/424-375-publishing',
    pullRequest: '239',
    target: 'http://127.0.0.1:4174',
    viewport: { width: 1440, height: 900 },
    startedAt: '2026-12-03T00:33:14.2189045+00:00',
    attempt: 1,
  },
  video: { file: 'recording.webm', durationMs: 37510.1, size: { width: 1280, height: 800 } },
  outcome: 'Passed',
  events: [{ kind: 'action', name: 'goto', text: 'open the page', startMs: 100, endMs: 200, passed: true }],
  steps: [
    {
      index: 1, caseStep: 1, title: 'Open the Annotations page', expected: 'The grid is shown', startMs: 547.6, endMs: 7264.2, outcome: 'Passed',
      events: [{ kind: 'verification', name: 'toBeVisible', text: 'the grid is visible', startMs: 6000, endMs: 6010, passed: true, isVerification: true }],
    },
    { index: 2, caseStep: 3, title: 'Click "Bulk create"', startMs: 7264.6, endMs: 12528.7, outcome: 'Failed', events: [] },
  ],
}

describe('classify and groupFiles', () => {
  it('reads the kind and the set from a published name, also of a second download', () => {
    assert.deepEqual(classify('case-2-20261203-6eeca7d.chapters.vtt'), { kind: 'chapters', base: 'case-2-20261203-6eeca7d' })
    assert.deepEqual(classify('case-2-20261203-6eeca7d.timeline.json'), { kind: 'timeline', base: 'case-2-20261203-6eeca7d' })
    assert.deepEqual(classify('case-2-20261203-6eeca7d (1).webm'), { kind: 'video', base: 'case-2-20261203-6eeca7d' })
    assert.deepEqual(classify('chapters.vtt', 'run/Bulk'), { kind: 'chapters', base: 'run/Bulk/recording' })
    assert.deepEqual(classify('case-12-20261203-6eeca7d.log'), { kind: 'log', base: 'case-12-20261203-6eeca7d' })
    assert.deepEqual(classify('recording.log', 'run/Version'), { kind: 'log', base: 'run/Version/recording' })
    assert.equal(classify('trace.zip'), null)
    assert.equal(classify('recording-selection.json'), null)
    assert.equal(classify('.vtt'), null)
  })

  it('groups the files of each set, newest name first', () => {
    const names = ['case-2-20261202-aaaaaaa.webm', 'case-2-20261203-bbbbbbb.webm', 'case-2-20261203-bbbbbbb.vtt', 'case-2-20261202-aaaaaaa.vtt', 'notes.txt']
    const sets = groupFiles(names.map(name => ({ name })))
    assert.deepEqual(sets.map(set => set.base), ['case-2-20261203-bbbbbbb', 'case-2-20261202-aaaaaaa'])
    assert.equal(sets[0].captions.name, 'case-2-20261203-bbbbbbb.vtt')
  })

  it('takes files of one kind each as one set, whatever their names', () => {
    const sets = groupFiles([{ name: 'video.webm' }, { name: 'case-2-x.timeline.json' }, { name: 'subtitles.srt' }])
    assert.equal(sets.length, 1)
    assert.deepEqual(Object.keys(sets[0]).sort(), ['base', 'srt', 'timeline', 'video'])
  })

  it('keeps the tests of a dropped run apart by their folders', () => {
    const files = ['A/recording.webm', 'A/timeline.json', 'B/recording.webm', 'B/timeline.json'].map(path => {
      const [folder, name] = path.split('/')
      return { name, folder }
    })
    assert.deepEqual(groupFiles(files).map(set => set.base), ['B/recording', 'A/recording'])
  })

  it('reads a store\'s set, whose case id is a reference', () => {
    const base = 'case-SCH-TYP-06-20261219-3a6b6db'
    assert.deepEqual(classify(`${base}.timeline.json`), { kind: 'timeline', base })
    const sets = groupFiles([`${base}.webm`, `${base}.vtt`, `${base}.timeline.json`, 'case-SCH-TYP-06-20261218-1111111.webm'].map(name => ({ name })))
    assert.deepEqual(sets.map(set => set.base), [base, 'case-SCH-TYP-06-20261218-1111111'])
    assert.equal(partsOf(sets[0]), 'video, captions, timeline')
  })

  it('does not join the incomplete sets of separate folders', () => {
    const sets = groupFiles([{ name: 'timeline.json', folder: 'A' }, { name: 'recording.webm', folder: 'B' }])
    assert.deepEqual(sets.map(set => set.base), ['B/recording', 'A/recording'])
    assert.equal(sets[0].timeline, undefined)
    assert.equal(sets[1].video, undefined)
  })

  it('never joins the files of two published sets', () => {
    const mixed = ['case-2-20261203-6eeca7d.timeline.json', 'case-2-20261224-3e91e25.webm']
    assert.deepEqual(groupFiles(mixed.map(name => ({ name }))).map(set => [set.base, partsOf(set)]), [['case-2-20261224-3e91e25', 'video'], ['case-2-20261203-6eeca7d', 'timeline']])
    // A second download of a file is still the file, and a renamed one belongs to the only set there is.
    assert.equal(groupFiles([{ name: 'case-2-20261203-6eeca7d (1).webm' }, { name: 'case-2-20261203-6eeca7d.timeline.json' }]).length, 1)
    assert.equal(groupFiles([{ name: 'renamed.webm' }, { name: 'case-2-20261203-6eeca7d.timeline.json' }]).length, 1)
  })

  it('tells what a listed set lacks, and opens the newest whole one', () => {
    const listed = (base, ...suffixes) => ({ base, files: suffixes.map(suffix => ({ name: `${base}.${suffix}` })) })
    const whole = listed('case-2-20261203-6eeca7d', 'webm', 'timeline.json', 'output.json')
    const old = listed('case-2-20261202-1111111', 'webm', 'timeline.json')
    const uploading = listed('case-2-20261224-3e91e25', 'timeline.json')
    assert.deepEqual([whole, old, uploading].map(missingOf), [[], ['no models'], ['no video', 'no models']])
    assert.equal(newestOf([uploading, whole, old]), whole)
    assert.equal(newestOf([uploading]), uploading)
    assert.equal(newestOf([]), null)
  })

  it('names a set by its day, commit and variant', () => {
    assert.equal(setKeyOf('case-2-20261203-6eeca7d'), '20261203-6eeca7d')
    assert.equal(setKeyOf('case-SCH-TYP-06-20261219-3a6b6db-two_words'), '20261219-3a6b6db-two_words')
    assert.equal(setKeyOf('A/recording'), null)
    assert.equal(setLabel({ date: '2026-12-19', commit: '3a6b6db', variant: 'two-words' }), '2026-12-19 · 3a6b6db · two-words')
  })

  it('names a case as its timeline does', () => {
    const timeline = { test: { cases: [{ id: '491', system: 'Repository' }, { id: '12' }] } }
    assert.equal(caseNameOf(timeline, '491'), '491')
    assert.equal(caseNameOf(timeline, '12'), 'TC-12')
    assert.equal(caseNameOf(null, '12'), 'TC-12')
    assert.equal(caseNameOf(null, 'SCH-TYP-06'), 'SCH-TYP-06')
  })
})

describe('captions', () => {
  it('turns an SRT into WebVTT', () => {
    assert.equal(srtToVtt('﻿1\r\n00:00:01,500 --> 00:00:02,000\r\nStep 1\r\n'), 'WEBVTT\n\n1\n00:00:01.500 --> 00:00:02.000\nStep 1\n')
  })

  it('reads the cues of a WebVTT, without notes and settings', () => {
    const cues = parseVtt('WEBVTT\n\nNOTE a note\n\n00:00:00.548 --> 00:00:07.264 line:0 align:center\nStep 1 · Open the page\n\n01:02.000 --> 01:03.500\nTwo\nlines\n')
    assert.deepEqual(cues, [
      { startMs: 548, endMs: 7264, text: 'Step 1 · Open the page' },
      { startMs: 62000, endMs: 63500, text: 'Two\nlines' },
    ])
  })

  it('makes steps of chapters', () => {
    const rows = chaptersOf([{ startMs: 0, endMs: 10, text: 'Step 2 · Click "Done"' }, { startMs: 10, endMs: 20, text: 'Free text' }])
    assert.deepEqual(rows.map(row => [row.number, row.title]), [[2, 'Click "Done"'], [null, 'Free text']])
  })
})

describe('the timeline', () => {
  it('refuses a JSON that is not a timeline', () => {
    assert.throws(() => readTimeline('{"schema":"other"}'), /not a recording's timeline/)
    assert.throws(() => readTimeline('not json'), /not JSON/)
    assert.throws(() => readTimeline(JSON.stringify({ ...timeline, steps: {} })), /The timeline has no list of steps/)
    for (const odd of [{ steps: [null] }, { steps: [{ index: 1, events: [null] }] }, { events: ['open'] }]) {
      assert.throws(() => readTimeline(JSON.stringify({ ...timeline, ...odd })), /a step or an event without its data/)
    }

    assert.equal(readTimeline(JSON.stringify(timeline)).outcome, 'Passed')
  })

  it('lists the preparation and the steps with their case step numbers', () => {
    const rows = stepsOf(timeline)
    assert.deepEqual(rows.map(row => [row.title, row.number, row.startMs, row.outcome]), [
      ['Preparation', null, 0, 'Passed'],
      ['Open the Annotations page', 1, 547.6, 'Passed'],
      ['Click "Bulk create"', 3, 7264.6, 'Failed'],
    ])
    assert.equal(rows[1].expected, 'The grid is shown')
    assert.equal(rows[0].events.length, 1)
  })

  it('finds the step at a time', () => {
    const rows = stepsOf(timeline)
    assert.equal(rowAt(rows, 0), 0)
    assert.equal(rowAt(rows, 600), 1)
    assert.equal(rowAt(rows, 40000), 2)
    assert.equal(rowAt([], 10), -1)
  })

  it('links the source at the commit, the pull request and the Testiny cases only', () => {
    const links = linksOf(timeline, { caseUrl: 'https://testiny.example/1/cases/{id}' })
    assert.equal(links.source.url, 'https://github.com/akobr/mono.me/blob/6eeca7dd4a05b2cc708c1d9cfb850b3ecd3bcd50/src/Platform/UI.Admin.AutomationTests/src/Tests/Annotations/AnnotationBulkCreateTests.cs#L30')
    assert.equal(links.commit.label, '6eeca7d')
    assert.equal(links.pullRequest.url, 'https://github.com/akobr/mono.me/pull/239')
    assert.deepEqual(links.cases, [
      { label: 'TC-2', url: 'https://testiny.example/1/cases/2', title: null },
      { label: 'TC-18', url: 'https://app.testiny.io/2SP/testcases/tc/18', title: 'Compact lines' },
    ])
    assert.equal(linksOf(timeline).cases[0].url, null)
    assert.equal(linksOf(timeline).cases[1].url, 'https://app.testiny.io/2SP/testcases/tc/18')
  })

  it('links a case of repository mode by its own id and its file, never the Testiny template', () => {
    const repository = {
      ...timeline,
      test: {
        ...timeline.test,
        cases: [
          { id: 'SCH-TYP-06', system: 'Repository', title: 'Restore a type schema', url: 'https://github.com/akobr/mono.me/blob/main/docs/Platform/Cli.AutomationTests/cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md' },
          { id: '491', system: 'Repository' },
        ],
      },
    }
    const links = linksOf(repository, { caseUrl: 'https://testiny.example/1/cases/{id}' })
    assert.deepEqual(links.cases, [
      { label: 'SCH-TYP-06', url: 'https://github.com/akobr/mono.me/blob/main/docs/Platform/Cli.AutomationTests/cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md', title: 'Restore a type schema' },
      { label: '491', url: null, title: null },
    ])
  })

  it('keeps cases with the same numeric ID distinct across systems', () => {
    const mixed = { test: { cases: [
      { id: 'TC-491', system: 'tEsTiNy' },
      { id: '491', system: 'rEpOsItOrY', title: ' Restore schema ' },
      { id: '491', system: 'Other' },
      { id: '492' },
    ] } }

    assert.deepEqual(linksOf(mixed, { caseUrl: 'https://testiny.example/cases/{id}' }).cases, [
      { label: 'TC-491', url: 'https://testiny.example/cases/491', title: null },
      { label: '491', url: null, title: 'Restore schema' },
      { label: 'TC-492', url: 'https://testiny.example/cases/492', title: null },
    ])
  })

  it('makes no link of values that are not what they claim', () => {
    const forged = {
      ...timeline,
      run: { commit: 'javascript:alert(1)', pullRequest: '1/../../x' },
      test: { method: 'A_B', cases: [{ id: '<b>' }, { id: '3', url: 'javascript:alert(1)' }, { id: '4', url: 'https://x.example/"><script>' }], source: { path: '../../etc/passwd', line: 'x' } },
    }
    const links = linksOf(forged)
    assert.equal(links.commit, null)
    assert.equal(links.pullRequest, null)
    assert.equal(links.source.url, 'https://github.com/akobr/mono.me/search?q=A_B&type=code')
    assert.deepEqual(links.cases.map(item => [item.label, item.url]), [['<b>', null], ['TC-3', null], ['TC-4', null]])
  })

  it('describes the run without empty values', () => {
    const details = Object.fromEntries(detailsOf(timeline))
    assert.equal(details.Test, 'AnnotationBulkCreateTests.Annotations_CreateResponsibility_AppearsInGrid')
    assert.equal(details.Viewport, '1440 × 900')
    assert.equal(details['Pull request'], '#239')
    assert.equal(details.Video, '0:37, 1280 × 800')
    assert.equal(details.Device, undefined)
  })

  it('names the test by its class and display name, which holds the variant', () => {
    const variant = { ...timeline, test: { ...timeline.test, class: '_42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreTests', method: 'Schema_Restore', displayName: 'Schema_Restore(type)' } }
    assert.equal(Object.fromEntries(detailsOf(variant)).Test, 'SchemaRestoreTests.Schema_Restore(type)')
    assert.equal(testNameOf(variant.test), 'SchemaRestoreTests.Schema_Restore(type)')
    // Without a display name, the method, as before; without a class or a method, no name.
    assert.equal(testNameOf(timeline.test), 'AnnotationBulkCreateTests.Annotations_CreateResponsibility_AppearsInGrid')
    assert.equal(testNameOf({ ...variant.test, displayName: ' ' }), 'SchemaRestoreTests.Schema_Restore')
    assert.equal(testNameOf({ method: 'Schema_Restore', displayName: 'Schema_Restore(type)' }), null)
    assert.equal(testNameOf(undefined), null)
    assert.equal(Object.fromEntries(detailsOf({ test: { displayName: 'Schema_Restore(type)' } })).Test, 'Schema_Restore(type)')
  })
})

describe('text', () => {
  it('humanizes a test method', () => {
    assert.equal(humanize('Annotations_CreateResponsibility_AppearsInGrid'), 'Annotations · Create responsibility · Appears in grid')
    assert.equal(humanize('AnnotationForm_JsonAndYaml_EditAndGuardKeyFields'), 'Annotation form · Json and yaml · Edit and guard key fields')
    assert.equal(humanize('SignIn_ShowsURLParts'), 'Sign in · Shows URL parts')
  })

  it('formats times', () => {
    assert.equal(formatTime(7264), '0:07')
    assert.equal(formatTime(723000), '12:03')
    assert.equal(formatTime(3723000), '1:02:03')
    assert.equal(formatTime(-5), '0:00')
  })
})

describe('case steps of the rows', () => {
  it('keeps the case step apart from the number shown', () => {
    const rows = stepsOf({ video: { durationMs: 9000 }, steps: [
      { index: 1, caseStep: null, title: 'Prepare the data', startMs: 0, endMs: 1000, events: [] },
      { index: 2, caseStep: 1, title: 'Open settings', startMs: 1000, endMs: 9000, events: [] },
    ] })

    assert.deepEqual(rows.map(row => [row.number, row.caseStep]), [[1, null], [1, 1]])
  })
})

describe('the QA review', () => {
  const review = {
    schema: '42.ui-automation.review.v1',
    reviewer: { name: 'Anthropic', model: 'claude-sonnet-5-5', inputTokens: 3900 },
    cases: [
      {
        system: 'testiny',
        id: '112',
        title: 'Filters build the query',
        verdict: 'gaps',
        summary: ' Step 2 never checks the URL. ',
        counts: { steps: 3, covered: 1, partial: 1, uncovered: 0, notNarrated: 1, noExpectation: 0, unreviewed: 0 },
        steps: [
          { number: 1, action: 'Click "Filters"', expected: 'The sheet opens', narrated: true, verdict: 'covered', evidence: ['dialog "Filters" is visible'], gaps: [], checks: [] },
          { number: 2, action: 'Pick a type', expected: 'The URL gets q=type:sbt', narrated: true, verdict: 'partial', evidence: [], gaps: ['Nothing checks the URL', 7, ''], checks: [] },
          { number: 3, action: 'Apply', narrated: false, verdict: '<img src=x>', evidence: [], gaps: [], checks: ['The test does not narrate this step.'] },
          { action: 'no number' },
        ],
        extraSteps: [{ caseStep: null, title: 'Clean up' }],
      },
    ],
  }

  it('reads a review and refuses other JSON', () => {
    assert.equal(readReview(JSON.stringify(review)).cases.length, 1)
    assert.throws(() => readReview('{'), /not JSON/)
    assert.throws(() => readReview(JSON.stringify({ schema: '42.ui-automation.timeline.v1' })), /QA review/)
  })

  it('gives the rows of the Review tab, with known verdicts only', () => {
    const view = reviewOf(review)

    assert.deepEqual(view.reviewer, { name: 'Anthropic', model: 'claude-sonnet-5-5' })
    assert.equal(view.error, null)
    const [item] = view.cases
    assert.equal(item.verdict, 'gaps')
    assert.equal(item.summary, 'Step 2 never checks the URL.')
    assert.deepEqual(item.steps.map(step => step.verdict), ['covered', 'partial', 'unreviewed'])
    assert.deepEqual(item.steps[1].gaps, ['Nothing checks the URL'])
    assert.equal(item.steps[2].expected, null)
    assert.equal(item.steps[2].narrated, false)
    assert.deepEqual(item.extraSteps, ['Clean up'])
    assert.equal(countsText(item.counts), '1 of 3 steps backed · 2 gaps')
  })

  it('says why a review has the checks only', () => {
    const view = reviewOf({ schema: '42.ui-automation.review.v1', error: 'No reviewer: configure Recording:Review:Anthropic.', cases: [{ id: 2, verdict: 'odd', counts: { steps: 1, unreviewed: 1 }, steps: [] }] })

    assert.equal(view.reviewer, null)
    assert.equal(view.error, 'No reviewer: configure Recording:Review:Anthropic.')
    assert.equal(view.cases[0].verdict, 'unreviewed')
    assert.equal(view.cases[0].id, '2')
    assert.equal(countsText(view.cases[0].counts), '0 of 1 step backed · 1 not reviewed')
  })

  it('is part of a set, published or in the artifacts', () => {
    assert.deepEqual(classify('case-112-20261204-3e00be6.review.json'), { kind: 'review', base: 'case-112-20261204-3e00be6' })
    assert.deepEqual(classify('review.json', 'Tests/Filter'), { kind: 'review', base: 'Tests/Filter/recording' })
    assert.equal(classify('case-112-20261204-3e00be6.timeline.json').kind, 'timeline')
  })
})

describe('the input and output models', () => {
  const input = {
    schema: '42.ui-automation.input.v1',
    test: { id: 'x', displayName: 'Schema_Restore(annotation)' },
    attempt: 1,
    model: { resource: 'SchemaRestoreTests.json', method: 'Schema_Restore', name: 'annotation', hash: 'sha256:5d1c', value: { kind: 'annotation' } },
    placeholders: { '<rst>': 'rst.cli-1f2e' },
    run: { runId: '20261220-101500-k3x9', seed: 4711, testSeed: 1234, profile: 'dev', target: 'http://localhost:7071/api', user: 'u-4f2a9c1e', view: null },
  }
  const output = {
    schema: '42.ui-automation.output.v1',
    outcome: 'Passed',
    steps: [
      { index: 0, caseStep: null, title: 'Preparation', observations: {} },
      {
        index: 2, caseStep: 2, title: 'Restore',
        observations: {
          'sform restore <rst>': { kind: 'command', exitCode: 0, stdout: ['Restored v1', 'as v3.'], truncated: 3 },
          schema: { kind: 'value', value: { type: 'object' } },
          odd: null,
        },
      },
      null,
    ],
  }

  it('reads each model and refuses other JSON', () => {
    assert.equal(readInput(JSON.stringify(input)).model.name, 'annotation')
    assert.equal(readOutput(`\uFEFF${JSON.stringify(output)}`).outcome, 'Passed')
    assert.throws(() => readInput('{'), /The input model is not JSON/)
    assert.throws(() => readInput(JSON.stringify(output)), /42\.ui-automation\.input\./)
    assert.throws(() => readOutput('null'), /not a test's output model/)
    assert.throws(() => readOutput(JSON.stringify({ ...output, steps: {} })), /The output model has no list of steps/)
    assert.deepEqual(readOutput(JSON.stringify({ ...output, steps: [null, ...output.steps, 3] })).steps, output.steps.filter(Boolean))
  })

  it('gives what the Model tab shows, as text', () => {
    const view = modelOf(input, output)

    assert.equal(view.test, 'Schema_Restore(annotation)')
    assert.equal(view.outcome, 'Passed')
    assert.equal(view.model.name, 'annotation')
    assert.equal(view.model.value, '{\n  "kind": "annotation"\n}')
    assert.deepEqual(view.placeholders, [['<rst>', 'rst.cli-1f2e']])
    assert.deepEqual(view.steps.map(step => [step.key, step.number, step.observations.length]), [['preparation', null, 0], ['step-2', 2, 3]])
    const [command, value, odd] = view.steps[1].observations
    assert.deepEqual(command, { name: 'sform restore <rst>', kind: 'command', truncated: 3, parts: [['exitCode', '0'], ['stdout', 'Restored v1\nas v3.']] })
    assert.deepEqual(value.parts, [['value', '{\n  "type": "object"\n}']])
    assert.deepEqual(odd, { name: 'odd', kind: 'value', truncated: 0, parts: [] })
  })

  it('shows an observed null as null', () => {
    const steps = [{ index: 1, caseStep: 1, title: 'Read', observations: { nothing: { kind: 'value', value: null } } }]

    const [nothing] = modelOf(null, { ...output, steps }).steps[0].observations

    assert.deepEqual(nothing, { name: 'nothing', kind: 'value', truncated: 0, parts: [['value', 'null']] })
  })

  it('labels the facts of the run, without the empty ones', () => {
    assert.deepEqual(modelOf(input, null).run, [
      ['Run', '20261220-101500-k3x9'],
      ['Seed', '4711'],
      ['Seed of the test', '1234'],
      ['Profile', 'dev'],
      ['Target', 'http://localhost:7071/api'],
      ['User', 'u-4f2a9c1e'],
    ])
  })

  it('shows a name of the target it does not know by its own name, after the known facts', () => {
    const run = { organization: 'acme', user: 'u-1', project: 'cli-tests', runId: 'r-1' }
    assert.deepEqual(modelOf({ ...input, run }, null).run, [['Run', 'r-1'], ['User', 'u-1'], ['Organization', 'acme'], ['Project', 'cli-tests']])
  })

  it('shows either model alone, and a test without JSON models', () => {
    assert.deepEqual(modelOf(null, output).placeholders, [])
    assert.equal(modelOf(null, output).test, null)
    assert.equal(modelOf({ ...input, model: null }, null).model, null)
    assert.equal(modelOf(input, null).hasOutput, false)
    assert.deepEqual(modelOf(input, null).steps, [])
  })

  it('are files of a set, published or in the artifacts', () => {
    const base = 'case-12-20261219-3a6b6db-two_words'
    assert.deepEqual(classify(`${base}.input.json`), { kind: 'input', base })
    assert.deepEqual(classify(`${base}.output.json`), { kind: 'output', base })
    assert.deepEqual(classify('output.json', 'Tests/Restore'), { kind: 'output', base: 'Tests/Restore/recording' })
    assert.equal(partsOf(groupFiles([`${base}.webm`, `${base}.input.json`, `${base}.output.json`].map(name => ({ name })))[0]), 'video, input, output')
  })

  it('make no recording of their own next to recordings', () => {
    const files = ['A/recording.webm', 'A/input.json', 'B/input.json', 'B/output.json'].map(path => {
      const [folder, name] = path.split('/')
      return { name, folder }
    })
    assert.deepEqual(groupFiles(files).map(set => set.base), ['A/recording'])
    assert.deepEqual(groupFiles(files.slice(2)).map(set => set.base), ['B/recording'])
  })
})

describe('the source of the local helper', () => {
  it('names Testiny on the button, and its cases TC-<id>', () => {
    const source = sourceOf({ kind: 'testiny' })
    assert.equal(source.button, 'Open from Testiny')
    assert.equal(source.store, false)
    assert.equal(caseLabel(source, 181), 'TC-181')
    assert.equal(rawPathOf(source, 181, { id: 471, blobId: 'b/471', name: 'case-181-20261203-5ecc948.webm' }), '/testiny/raw/471/b%2F471')
  })

  it('names a store by its kind and name, and its cases by their ids', () => {
    const folder = sourceOf({ kind: 'folder', name: 'recordings/cli' })
    assert.equal(folder.button, 'Open from the folder recordings/cli')
    assert.equal(folder.store, true)
    assert.equal(caseLabel(folder, 'SCH-TYP-06'), 'SCH-TYP-06')
    assert.equal(rawPathOf(folder, 'SCH-TYP-06', { name: 'case-SCH-TYP-06-20261219-3a6b6db.webm' }), '/store/raw/SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm')
    assert.equal(sourceOf({ kind: 'blob', name: 'acct/recordings' }).button, 'Open from Azure Blob acct/recordings')
    assert.equal(sourceOf({ kind: 'blob' }).button, 'Open from Azure Blob')
    assert.match(sourceOf({ kind: 'blob' }).privacy, /never sees/)
  })

  it('knows no other source', () => {
    assert.equal(sourceOf({ kind: 'testrail' }), null)
    assert.equal(sourceOf(null), null)
  })
})

describe('the panel of the local helper', () => {
  // As much of a document as the page needs to start: the elements of index.html with an id, hidden as they are there.
  class FakeNode {
    constructor(tag, text = '') {
      Object.assign(this, { tag, hidden: false, textContent: text, children: [], attributes: {}, listeners: {} })
    }

    get value() {
      return this.typed ?? this.children[0]?.attributes.value ?? ''
    }

    set value(text) {
      this.typed = text
    }

    append(...nodes) {
      this.children.push(...nodes)
      this.textContent += nodes.map(node => node.textContent).join('')
    }

    replaceChildren(...nodes) {
      Object.assign(this, { children: [], textContent: '' })
      this.append(...nodes)
    }

    setAttribute(name, value) {
      this.attributes[name] = value
    }

    addEventListener(name, listener) {
      this.listeners[name] = listener
    }
  }

  const before = Object.fromEntries(['document', 'window', 'location', 'Node', 'fetch'].map(name => [name, Object.getOwnPropertyDescriptor(globalThis, name)]))
  const page = new URL('../public/tools/recording-player/', import.meta.url)
  let opened = 0

  afterEach(() => {
    for (const [name, descriptor] of Object.entries(before)) {
      delete globalThis[name]
      if (descriptor) {
        Object.defineProperty(globalThis, name, descriptor)
      }
    }
  })

  // Opens the page as the helper serves it (connect-src 'self'), or as another server does, with the answers of the
  // helper by their paths: [status, body]. A path without an answer is a failed connection.
  async function openPage(answers, { connect = 'self' } = {}) {
    const html = (await readFile(new URL('index.html', page), 'utf8')).replace("connect-src 'none'", `connect-src '${connect}'`)
    const elements = new Map()
    for (const [open, tag] of html.matchAll(/<([a-z][a-z0-9]*)\b[^>]*>/g)) {
      const id = / id="([^"]+)"/.exec(open)?.[1]
      if (id) {
        elements.set(id, Object.assign(new FakeNode(tag), { hidden: / hidden[ >]/.test(open) }))
      }
    }

    const asked = []
    const policy = /<meta http-equiv="Content-Security-Policy" content="([^"]+)">/.exec(html)[1]
    const globals = {
      Node: FakeNode,
      window: new FakeNode('window'),
      location: { hostname: 'localhost' },
      document: Object.assign(new FakeNode('document'), {
        getElementById: id => elements.get(id) ?? null,
        querySelector: () => ({ getAttribute: () => policy }),
        createElement: tag => new FakeNode(tag),
        createTextNode: text => new FakeNode('#text', text),
      }),
      fetch: async path => {
        asked.push(path)
        if (!answers[path]) {
          throw new TypeError('Failed to fetch')
        }

        const [status, body] = answers[path]
        return { ok: status === 200, status, json: async () => body }
      },
    }
    for (const [name, value] of Object.entries(globals)) {
      Object.defineProperty(globalThis, name, { value, configurable: true, writable: true })
    }

    // A new address each time, so that the module starts again.
    await import(new URL(`player.js?${++opened}`, page))
    await settled()
    return {
      asked,
      byId: id => elements.get(id),
      search: async () => {
        elements.get('source-search').listeners.submit({ preventDefault() {} })
        await settled()
      },
    }
  }

  // The answers above come within the microtasks of one turn.
  const settled = () => new Promise(done => setImmediate(done))

  const testiny = [200, { kind: 'testiny' }]
  const projects = [{ id: 1, key: '2SP', name: 'Admin UI' }, { id: 4, key: 'DEMO', name: 'Demo' }]

  it('lists the projects of Testiny and finds a case in the chosen one', async () => {
    const { asked, byId, search } = await openPage({
      '/source': testiny,
      '/testiny/status': [200, { ok: true, projects }],
      '/testiny/cases?project=1&q=TC-2': [200, [{ id: 2, title: 'Create annotations' }]],
    })
    assert.equal(byId('source').hidden, false)
    assert.equal(byId('source-search').hidden, false)
    assert.equal(byId('source-title').textContent, 'Open from Testiny')
    assert.deepEqual(byId('source-project').children.map(option => [option.attributes.value, option.textContent]), [['1', '2SP · Admin UI'], ['4', 'DEMO · Demo']])
    assert.equal(byId('source-status').textContent, '')

    byId('source-query').value = 'TC-2'
    await search()
    assert.deepEqual(asked, ['/source', '/testiny/status', '/testiny/cases?project=1&q=TC-2'])
    assert.equal(byId('source-cases').textContent, 'TC-2Create annotations')
  })

  it('says that there may be more projects than those the helper was told of', async () => {
    const { byId } = await openPage({ '/source': testiny, '/testiny/status': [200, { ok: true, named: true, projects }] })
    assert.equal(byId('source').hidden, false)
    assert.equal(byId('source-search').hidden, false)
    assert.match(byId('source-status').textContent, /may not list every project.* start it with --project <id>\.$/)
  })

  it('names a project without a name by its key, and takes a name as text', async () => {
    const { byId } = await openPage({ '/source': testiny, '/testiny/status': [200, { ok: true, named: true, projects: [{ id: 1, key: '2SP' }, { id: 4, key: 'DEMO', name: '<img src=x>' }] }] })
    assert.deepEqual(byId('source-project').children.map(option => option.textContent), ['2SP', 'DEMO · <img src=x>'])
    assert.deepEqual(byId('source-project').children[1].children.map(child => child.tag), ['#text'])
  })

  it('shows why Testiny cannot be read, without a search', async () => {
    const { asked, byId, search } = await openPage({ '/source': testiny, '/testiny/status': [502, { error: 'Give the key the right to read projects.' }] })
    assert.equal(byId('source').hidden, false)
    assert.equal(byId('source-title').textContent, 'Open from Testiny')
    assert.equal(byId('source-status').textContent, 'Give the key the right to read projects.')
    assert.equal(byId('source-search').hidden, true)

    await search()
    assert.deepEqual(asked, ['/source', '/testiny/status'])
    assert.equal(byId('source-status').textContent, 'Give the key the right to read projects.')
  })

  it('opens a recording store without asking for projects', async () => {
    const { asked, byId } = await openPage({ '/source': [200, { kind: 'folder', name: 'recordings' }] })
    assert.equal(byId('source').hidden, false)
    assert.equal(byId('source-search').hidden, false)
    assert.equal(byId('source-project-field').hidden, true)
    assert.equal(byId('source-title').textContent, 'Open from the folder recordings')
    assert.equal(byId('to-source').textContent, 'Open from the folder recordings')
    assert.match(byId('source-privacy').textContent, /recording store in the folder/)
    assert.match(byId('source-query').placeholder, /^SCH-TYP-06/)
    assert.deepEqual(asked, ['/source'])
  })

  it('stays hidden without a helper', async () => {
    for (const answers of [{}, { '/source': [404, {}] }, { '/source': [200, { kind: 'another' }] }]) {
      const { asked, byId } = await openPage(answers)
      assert.equal(byId('source').hidden, true)
      assert.deepEqual(asked, ['/source'])
    }

    const site = await openPage({ '/source': testiny }, { connect: 'none' })
    assert.equal(site.byId('source').hidden, true)
    assert.deepEqual(site.asked, [])
  })
})
