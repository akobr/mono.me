# Comparing two recordings of a case

Linear: [424-490](https://linear.app/424fun/issue/424-490/recording-player-compare-two-recordings-of-a-case-side-by-side-step-by).

## Problem

Every pull request that changes an automated test records it again, so a case has several recordings. Nothing shows what changed between two of them:

1. **The player shows one recording.** To compare two, a reviewer opens the page twice, seeks both by hand and looks for the difference with their eyes.
2. **The recording's change is told in pieces.** The pull request has the changed output of each test (`output-diff.md`), cut to 40 lines per change. The changed actions, checks, titles and expected results are nowhere, and no line leads to the moment in the video.
3. **The output diff counts what is no change.** It pairs steps by their number, so a step inserted into a case makes every later step look changed (TC-19). A placeholder that a test registers under another name changes 98 lines of TC-105 although the product answered the same. A block of a page that changed once is told again in every step that shows the page.
4. **The prototype compares pictures only.** The branch `spike/recording-player/compare` reads both videos frame by frame and finds "7 changes" in TC-166, one of which covers the preparation and four steps, without a word about what changed.

The owner's request: two recordings of one case side by side, step by step, with what changed in the transcript, in the input and output models, and in the picture. All decisions of the issue are settled (its section "Decisions"); this spec does not repeat their alternatives.

## Current State

### The player (`docs/42for.net/public/tools/recording-player/`)

A static page without a build, plain ES modules, with the Content Security Policy `default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; media-src blob:; connect-src 'none'`.

- `recording-set.js` (560 lines): the pure logic (files of a set, timeline, models, review, WebVTT, links). `groupFiles` (l. 83) joins files of one folder and one kind each into one recording **whatever their names**, so the timeline of one set and the video of another become one recording.
- `player.js` (926 lines): the page. It keeps one recording in module variables (l. 42–53), binds its elements by id at import, queries the whole document for `[data-index]` (l. 543), and downloads every file of a set before it shows anything (`openSet`, l. 784). The address never names what is shown. The keys stop while a checkbox has the focus (l. 907). The Review tab writes `TC-` before every case id (l. 406), also before one of repository mode.
- `index.html`, `player.css`: one page with the views `empty`, `chooser` and `player`.

### The helper (`docs/42for.net/tools/recording-player-server.mjs`, 895 lines)

Serves the page on `http://localhost:4180` with `connect-src 'self'`, and reads one source per run: Testiny (`/testiny/…`), or a recording store (`/store/…`). The names of sets are parsed here (`CaseId`, `SetFile`, `setFileOf`, l. 73–97). `/testiny/sets` lists every set, `/store/sets` only those with a video (`completeSetsOf`, l. 166).

### The tests

`docs/42for.net/test/*.test.mjs`: Node's test runner, no install, job `Test Job` of `.github/workflows/Docs.42for.net.yml`. They cover the pure functions, the helper, and the helper's panel in a hand-made document. No test opens a recording, seeks, changes a tab or presses a key.

### The output diff (`src/Libraries/Testing/UI.Automation.Runtime/src/Models/Diff/`)

`OutputModelDiff.Compare(before, after)` pairs steps by `step:<caseStep>` and occurrence, observations by name, and gives one `OutputChange` per value with both sides whole. `OutputDiffReport.RunAsync` finds the base of each test and writes `output-diff.json` and `output-diff.md` (`OutputDiffMarkdown`, `LineDiff`). `scripts/Record-Tests.ps1` of the admin suite (step 7) puts the count into the table's Output column and the text under the table. Neither `timeline.json` nor `input.json` is read.

### What was measured

The issue's two attachments hold the investigation: 249 cases, 792 sets, 543 pairs of consecutive sets. The numbers this spec rests on:

| | |
|---|---|
| Pairs whose steps the number alone pairs right | 337 of 338, and none of the steps after an insertion in the other |
| Edited pairs (1,160 per kind of edit) with every step paired right, by likeness / by number | 97.7 to 100 % / 0 to 9.7 % for insertions, deletions and swaps |
| Events equal as recorded / after the normalisation below | 73.8 % / 98.5 % |
| Changed output lines of TC-105, 177, 193, by today's rules / after filling the placeholders back | 98, 630, 158 / 0, 0, 0 |
| Changed page lines of PR #287, raw / each block once, near ones together | 1,015 / 87 |
| Time of an event in the other recording, error p50 / p90: same time / same share of the step | 2.8 / 7.3 s, 0.09 / 0.39 s |
| The video's clock against the timeline's | −408 to +425 ms, moving within a recording |

## Proposed Changes

Five phases, one commit or more each. Phases 1 and 2 do not change what the page shows.

### 1. A player that can hold two recordings

**1.1 A browser test first.** `docs/42for.net/test/browser/` with `@playwright/test` (exactly `1.64.0`, the version of the repository's other browser suites) as a development dependency, `playwright.config.mjs`, and the script `test:browser`. Chromium only. The tests start the helper's own server (`createHelper`) on a free port over a folder store that the test fills, and a plain static server for the public page.

- **The recordings are generated**, no binary is committed: `test/browser/support/recordings.mjs` writes a timeline, models, captions, and a WebM. Its frames are drawn on a canvas in the test's own Chromium, encoded with WebCodecs (`VideoEncoder`, `vp8`) and muxed by `support/webm-writer.mjs`, the counterpart of `webm.js`.
- The first tests describe **today's** behaviour and run against today's page before it is split: opening dropped files and a set of the store, seeking by a step, the strip, the tabs with their arrow keys, `Space`, `N`, `P`, the chooser of a run's folder, a set without a video, a broken timeline.
- CI: a job `Browser Test Job` in `Docs.42for.net.yml`, in the image `mcr.microsoft.com/playwright:v1.64.0-noble`, `npm ci` and `npm run test:browser`. The job `Test Job` stays without an install.

**1.2 Modules.** No DOM access and no state at import, except in `player.js`, because the Node tests import `player.js` afresh for each page while its modules are evaluated once.

| Module | Holds |
|---|---|
| `dom.js` | `byId`, `element`, `link` |
| `files.js` | `hasFiles`, `droppedItems`, their limits |
| `recording-set.js` | today's, plus `CaseId`, `SetFile`, `setFileOf` (moved from the helper, which imports and re-exports them), `setKeyOf`, `isComplete` |
| `recording-link.js` | `parseLink`, `linkOf`, `helperLink` (1.4) |
| `source.js` | `createSource({ fetch })`: the client of the helper with its cache (1.5) |
| `recording.js` | `readRecording(set, { signal })`: the files of a set read and parsed, without the DOM: `{ base, name, timeline, rows, durationMs, size, input, output, model, review, captions, chapters, log, video, notices }` |
| `pane.js` | `createPane(video, { onTime, … })`: one `<video>` with its tracks, object URLs, animation frame and rate |
| `panels.js` | the step list, the strip, the review, the model, the heading's chips and the details, as nodes; seeking is a callback |
| `tabs.js` | `createTabs(root, names)` |
| `player.js` | the page: views, links, drop, the helper's panel, the keys of the shown view |

**1.3 Small corrections on the way.** The keys work while a checkbox, a radio button or a button has the focus (only text fields and selects keep them; `Space` stays with the focused control). `caseLabel` names the cases in the Review tab. The step list is a list inside its tab panel (axe: `listitem`). `scrollTo` is smooth only without `prefers-reduced-motion`. The speed stays when another set opens.

**1.4 Links.** The address names what is shown, and opens it again, also with the browser's Back.

```
#<project>/<case>                                    the newest recording
#<project>/<case>/<set>[/<step>]                     one recording, at a step
#<project>/<case>/compare[/<step>]                   the newest with its default older one (3.2)
#<project>/<case>/compare/<newer>/<older>[/<step>]   these two
```

- `<project>` is the Testiny project's key or id, or `~` for a recording store. `<case>` is `TC-166` or `166` in Testiny, and the case id in a store (`#~/SCH-TYP-06/…`), compared without regard to case.
- `<set>` is the set's name without `case-<id>-`: `<yyyyMMdd>-<commit7>[-<variant>]`. No limit on the variant's length.
- `<step>` is the row's key in the newer recording: `preparation` or `step-<index>` (the timeline's index, unique also when two steps narrate one case step). In a comparison `older-step-<index>` and `older-preparation` name a row that only the older recording has.
- `parseLink` returns the link or null, `linkOf` writes it; `parseLink(linkOf(x))` equals `x` for every form.
- A fragment that is no link says so ("This address is not a link to a recording: …") with the forms. A link of the other source says how to start the helper for it. A project that the helper does not list, a case without recordings and a set that is not there each have their own sentence.
- **Copy link** (a button of the player and of the comparison) writes the full form with the sets' names, also when the address is the short one.
- **The public page** cannot reach a recording. A link there shows the case it names, the command that starts the helper, and a button that opens the same link on `http://localhost:4180/tools/recording-player/`.

**1.5 Downloads.** `source.fileOf(caseId, file, { signal })` shares one download between everybody who waits for it, keeps finished files (the newest 400 MB; the key is the path, and for a store also the size and time, because a store may hold another file under the same name), aborts a download that nobody waits for any more, and runs at most four at a time. A failed one is not kept.

**1.6 Incomplete recordings.** Both endpoints list every set; `completeSetsOf` becomes `storeSetsOf`. The page marks a set without a video, a timeline or models ("no video", "no steps"), and a link to a case takes the newest set that has a video and a timeline, else the newest.

**1.7 `groupFiles` never mixes sets.** Files whose names are of two different sets (`setFileOf`), are never joined. Files with other names (`recording.webm` beside a renamed timeline) are still joined as today.

### 2. The comparison without a page

Pure modules, no DOM, no network; every function takes parsed JSON.

| Module | Holds |
|---|---|
| `comparison-rules.js` | the constants and patterns of 2.6, a copy of `rules.json` that a test keeps equal |
| `recording-compare.js` | `normalizerOf`, `similarity`, `lcs`, `alignByScore`, `rowsOf`, `pairSteps`, `borrowSteps`, `diffEvents`, `explain`, `compareRecordings` |
| `output-compare.js` | `compareOutputs`, `blocksOf`, `groupBlocks`, `lineDiff` |
| `input-compare.js` | `compareInputs` |
| `compare-base.js` | `olderOf` (3.2) |

**2.1 The result.** `compareRecordings(older, newer)`, each `{ timeline, input, output, variant }` with any part null, gives:

```
{
  rows: [{
    key,                      // the link's step key
    status,                   // same | changed | added | removed | moved | replaced | not-reached
    replaces,                 // the key of the removed row that this added one replaces, and the other way round
    older, newer,             // { index, caseStep, label, title, expected, startMs, endMs, outcome } or null
    title, expected,          // whether they differ
    events: [{ change, why, parts, older, newer }],
    output: { page, blocks, again, cut },
  }],
  inputs: [{ label, older, newer, lines, muted }],
  borrowed: null | 'older' | 'newer',
  notices: [],
  counts: { changed, added, removed, moved, replaced, notReached, same },
}
```

**2.2 Steps.** As the issue's rule 1. `stepScore = 0.35 · title + 0.25 · expected + 0.40 · common events`, an order-preserving pairing with the greatest sum above `StepThreshold` 0.30 and `SameNumberBonus` 0.05 for an equal case step and occurrence, then moved pairs of the rest at `MovedThreshold` 0.60, the best first. The preparation pairs only with the preparation. An unpaired older and an unpaired newer step of one number in the same gap are one *Replaced* step: two rows that name each other. When exactly one side has no steps, `borrowSteps` gives its events the steps of the other side, and the result says so. When neither has any, there is one row for the whole test.

*Not reached*: when a recording failed, the unpaired rows of the other one after its last row were not reached. They are not removed or added.

**2.3 Transcript.** As rule 3. The key of an event is `kind|text|passed` after the normalisation, with repeated events folded. `diffEvents` gives `kept`, `changed` (`EventThreshold` 0.65), `added`, `removed`, `moved`; `explain` gives a changed one its reason `generated`, `data` or `follows`, which are shown muted and not counted. The generated names of both sides are mapped one to one by the votes of all equal lines, and an equal line that breaks the map becomes `changed` with the reason `name`; except when its names only stand in another order in the same step, as in a list sorted by names, which is muted (`order`).

**2.4 Output.** As rule 4.

- The steps are those of 2.2, found in `output.json` by their `index`. A borrowed step has no output.
- Both sides are made equal first: each placeholder of `input.json` that is no name of the target becomes its value again, then the normalisation of 2.6 applies. The page shows the lines as the files have them.
- Observations pair by name, commands left over by their leading words. A value compares property by property with JSON paths, an array as lines, a missing stream as an empty one, another `kind` as one whole change (the rules of `OutputModelDiff` today). A renamed command with an equal output is one change.
- `truncated` is no value to compare. When either side has it, the change says that lines behind the cut are not compared.
- **Another page:** when the `url` observations of a paired step differ, one line says so with both addresses, and the snapshot of the page is not compared.
- **Blocks:** the runs of changed lines of a longest common subsequence. A block that comes again in a later step (its lines without their common indent) is shown at its first step only ("also in steps 3 to 7"). One that is nearly the same (`BlockThreshold` 0.80 for the removed and for the added lines) is told as "nearly so in step 4", and the later steps say "2 changes from step 1 again".
- **Toasts:** lines inside a region whose name starts with `Notifications` are shown and not counted. This is how another suite names its toasts: the toast viewports of Reka UI (Nuxt UI, the admin UI) and Radix UI have the name `Notifications (<key>)` by default, and a suite with another toast library gives that region an accessible name that starts with `Notifications`. A setting for other names waits until a suite needs one.

**2.5 Input.** As rule 5: rows for the variant, the declared model (a line diff of its JSON when the hashes differ), the test's name, the target and its names, the profile, the browser, the device, the viewport, the layout and the outcome; "not known" for a missing value; and muted rows for other generated words (`testSeed`) and renamed, new and gone placeholders. `test.sourceHash` tells whether the test's code is the same, not known, or changed.

**2.6 Shared rules and vectors.** `src/Libraries/Testing/conformance/`, in the pattern of `src/Platform/Storyteller/conformance`:

| File | Kind | Vectors |
|---|---|---|
| `suite.json` | | name, version, the files with their kinds; a runner fails on a kind that it does not know |
| `rules.json` | `rules` | the constants of 2.2 to 2.4, the normalisation patterns, the names of toast regions |
| `normalize.json` | `normalize` | a text, the facts of its run, its normalised form |
| `steps.json` | `steps` | the rows of two timelines, their pairs, moved and replaced ones |
| `outputs.json` | `outputs` | two recordings with output models, the changes, what counts |
| `comparisons.json` | `comparisons` | pairs of the folder `recordings/`, the rows and their differences as the issue's phase 2 lists them |
| `recordings/<set>/` | | the timelines and models of real sets |
| `schema/` | | a JSON Schema per file |

- `rules.json` is embedded in `42.Testing.UI.Automation.Runtime`; the page has a copy in `comparison-rules.js`, because its policy allows no request for a JSON file. Patterns are written in the part of the regular expression syntax that .NET and JavaScript read alike: `[0-9]` for `\d`, look-arounds for `\b`.
- The normalisation, in this order: the names of the target (`input.json`: the names in `run` with their placeholders, whole words, never `default`), the target's address (`<base-url>`), generated names (`at-<date>-<time>-<4>…` with their kind: `<prj>`; `at_<date>_…`: `<kv-root>`, `<kv>`), the run id (`<run>`), ISO times (`<time>`), GUIDs (`<guid>`), then the patterns.
- **The recordings committed:** TC-19 `2b20650`, `dde5190`; TC-166 and TC-141 `3e91e25`, `6de347e`; TC-105 `3e91e25`, `e9d67c1-maximum_raised`; TC-77 `5ecc948`, `2b20650`; and one terminal recording in two versions made by `TerminalRecordingDemo`. Only timelines and models, no video. A script of the investigation reads every string of them first; they are committed only when they hold mock data alone (the repository is public). `allEvents`, which repeats the events, is taken out.
- Runners: `docs/42for.net/test/comparison-conformance.test.mjs` and `UI.Automation.Runtime/test/Models/Diff/ComparisonConformanceTests.cs`. The .NET library compares steps and outputs, so it runs `normalize`, `steps`, `outputs`, and the steps and outputs of `comparisons`; the page runs everything.
- The folder joins the paths of `Docs.42for.net.yml` and of `Platform.UI.Admin.AutomationTests-checks.yml`.

### 3. The comparison in the player

**3.1 The view.** `compare.js` draws a new section `#compare`; `compare.css` has its styles.

- **Heading:** the case, the two recordings with date, commit, variant, branch or pull request, and outcome; a select for each side; swap; the GitHub comparison of the two commits; Copy link; "open alone" on each side. The older one chosen by the page says that it is a guess and why.
- **What was given:** the rows of 2.5, or one line when nothing differs.
- **Step list:** a row per step with the word of its status, both numbers when they differ, and small marks for title, expected result, transcript, output and picture. A filter "changes only" hides *Same*, never a row whose picture differs.
- **Two videos** under one clock, or one above the other in a narrow window or by choice, each with its caption and, while it waits, "Not in this recording".
- **Differences of the chosen step:** title and expected result, the transcript with a click for the raw text of each side, the output with three lines of context, and, from phase 4, the picture.
- **Timeline of steps** under the videos: two lanes, one segment per step, coloured and named by status. Segments are buttons next to a separate slider, never inside it.
- **Controls:** play, speed, previous and next step, previous and next change, captions, play together or alone, `,` and `.` for one frame. **Keys:** `N`/`P` step, `J`/`K` next and previous change, `Space`, `,`, `.`. Settings are kept in `localStorage` under `recording-player.compare`.
- The status text is written only when it changes, never per frame.

**3.2 The default older recording** (`olderOf(newer, candidates)`, rule 8). The candidates are the sets of the case, newest first, each with a function that reads its `timeline.json` and `output.json` when they are needed. Only a set that started before the newer one (`run.startedAt`, else the day in its name) and has a timeline counts.

1. the same variant and layout, another commit, not of the same pull request or feature branch;
2. a set without a variant, with a notice;
3. any older one, with a notice.

A layout that a set does not tell is no difference. `main` is no feature branch.

**3.3 One clock** (`compare-clock.js`, pure). Rows in their order, each with its range in both recordings (a step lasts until the next one starts, the last until the end). Inside a paired row the starts of kept events are anchors, and time runs between them in proportion, at the pace of the slower side; a row of one side only lets the other wait. Positions are milliseconds of the common clock: `timesAt(position)`, `positionOf(side, ms)`, `ratesAt(position)`, `rowAt(position)`. A moved step plays with its counterpart, so the older time may jump there. The clock works from the timelines before any video is loaded; times are cut to `video.duration`.

**3.4 Loading.** The list, then timelines and models of both, then the differences on the screen, then the videos. A part whose download fails says so in its place. A later choice wins and aborts the earlier one.

**3.5 Special cases.** As the issue's table (rule 10): one recording only opens alone with "nothing older to compare with"; one recording twice is refused; a missing video, model or timeline is named and the rest is compared; dropped files with two recordings of a case offer their comparison, and files of two different tests get a warning; a failed recording has *not reached* steps.

**3.6 Entry points.** "Compare with an older recording" in the player and on each set of the helper's list, "Compare" with two choices in the chooser of dropped files, and links. Dropped files have no link.

### 4. The picture

**4.1 Reading.** `webm.js`, `frames.js` and the signatures of `recording-diff.js` from the prototype, by hand, with their tests. A shared reading is bound to no comparison: it ends when nobody waits for it (the prototype's first bug). A browser without WebCodecs seeks a hidden video.

**4.2 The clock of the video.** The recorder draws each action's label in a grey band at the bottom (y ≥ 752 of 800). The first frame of each label is compared with the start of its action, and the difference moves the timeline's times, linearly between two labels (`clockOf`).

**4.3 Stills** (`stills.js`). Per paired step the last settled frame before the step ends: no label, no movement against its neighbours, not blank. Without one the row says that no settled picture was found. The share of the picture that differs (the fine grid of 160 × 100 cells, `FineThreshold` 24, without the label's band and the toasts' box where a toast is in the picture) is shown in percent. Above the threshold, 1 % by default and chosen in percent, the row *differs in its picture*: a mark of its own, counted apart, the word of the row only when nothing else changed. Both stills are drawn next to each other with the differing cells tinted, larger on a click.

**4.4 While playing.** `align` of the prototype gets `blocked(row, column)`: samples of rows that are not paired never meet, with 500 ms of slack at the borders. `changesOf` ends a change where the row ends and keeps those of 0.5 s or more. They are marks on the timeline and the tint over both videos while they play. The clock of 3.3 stays the clock.

**4.5 Terminal recordings** have no percentage: their pictures scroll. Both logs stand side by side.

### 5. The pull request

**5.1 The output report follows the same rules.** `OutputModelDiff.Compare` takes a `ComparedRecording` per side (output model, and the timeline and the input model when they are there) and implements 2.2 and 2.4 in .NET, checked by the shared vectors:

- `Models/Diff/`: `ComparisonRules` (reads the embedded `rules.json`), `ComparisonText` (the normalisation), `TextSimilarity`, `StepPairs`, `OutputBlocks`. `Recording/TimelineFile` reads a `timeline.json` tolerantly.
- `OutputChange` becomes one difference as the player shows it: its first step, the observation, the path, its lines with context, the steps where it comes again and nearly again, and whether it counts. The count of a test is the number of those that count.
- The report reads `timeline.json` and `input.json` of the head from its folder and of the base from its set. When a side has no timeline or its timeline has no steps, the steps pair by their numbers as today, and a note says so.
- A base is still of the same variant only.
- `output-diff.json` keeps its schema; `changes` is the new count, and each test gets `older` and `newer`, the keys of the two sets when they are known.

**5.2 The table links to the player.** In the table of `Record-Tests.ps1` the Output cell of a published row links to its comparison, `https://42for.net/tools/recording-player/#2SP/TC-166/compare/<newer>/<older>`; without a base to `…/compare`; a preview, a failed or an unpublished test has no link. The project's key comes from the case links of the settings (`CaseUrlTemplate`), else its id. The link is built by a function with Pester tests.

### 6. Documents

`docs/Libraries/Testing/UI.Automation/readme.md` ("Watching", the output diff), guide chapters 9 and 14, `tholistic-languages.md` (the link's form), `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`, `docs/github/workflows.md`, and `CLAUDE.md`. A review document per phase under `specs/reviews/`.

## Tests

| Phase | Checked by |
|---|---|
| 1 | the browser tests of 1.1 before and after the split, Node tests of the links (each form written and read back), the cache, the grouping of files, both endpoints |
| 2 | the shared vectors in Node, and properties over them (a recording compared with itself has no change; swapping the sides swaps added and removed) |
| 3 | Node tests of the clock, the default and the special cases; browser tests of the view, its keys, links and each special case; the real sets of TC-166 through the helper, by hand |
| 4 | the prototype's tests, Node tests of the clock and the choice of a still; a browser test with a generated video whose changed area is known; the twelve pairs of the investigation, by hand |
| 5 | the shared vectors in .NET, the tests of the report and its Markdown, Pester tests of the link |

## Not in This Change

Opening Testiny recordings on the public page without the helper, a comparison in CI and its ranking, `plan.json`, changes of the recorder (stills at the end of each step, normalised event texts), and a comparison of the AI reviews' texts.
