# Recording Player: Links to Cases and the Comparison of Two Recordings

> **Status:** plan, before implementation. It extends the recording player of [Recording Mode with Narrated Test Videos](2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md) (section 7, built in [phase 4](reviews/2026-12-03%20Phase%204%20of%20the%20Recording%20Mode,%20the%20Player.md)) and its local Testiny helper.

## Problem

Two things are missing when QA reviews recordings with the local helper (`npm run player` in `docs/42for.net`):

1. **No link to a case.** A reviewer has to open the page, pick the project, search the case, choose it and choose its newest recording. Nobody can send a link that opens TC-181's newest recording, and a reload loses the recording that was open.
2. **No comparison.** Each change to a test or to the admin UI publishes a new set on the case. The useful question for a reviewer is often "what changed since the previous recording?", and today the only way is to watch both videos one after the other and spot the difference by eye.

The helper has a third problem: a Testiny API key that may read only some projects (the current key reads `2SP` but not `2SC`) makes `project/find` answer `403`. `/testiny/status` then fails and the page hides the whole "Open from Testiny" panel.

## Current State

- **The page** (`docs/42for.net/public/tools/recording-player/`): `index.html` with the views `empty` (the drop area and the Testiny panel), `chooser` and `player`; `player.js` (the DOM: opening files, the player, the steps, the review, the log, and the Testiny panel: `findCases`, `findSets`, `openSet`, `startTestiny`); `recording-set.js` (the logic without DOM, tested by `docs/42for.net/test/recording-player.test.mjs`). The page's CSP allows `script-src 'self'`, `media-src blob:` and `connect-src 'none'`. The helper serves it with `connect-src 'self'`.
- **The helper** (`docs/42for.net/tools/recording-player-server.mjs`): `GET /testiny/status` (`project/find`), `/testiny/cases`, `/testiny/sets` (a case's sets, newest first: `{ base, date, commit, title, files }`), `/testiny/raw/<id>/<blobId>`. Tested by `docs/42for.net/test/recording-player-server.test.mjs`.
- **A recording**: a VP8 WebM by Playwright's screencast. The published ones are 1280 × 800 at 25 frames per second, with a key frame every 128 frames (5.12 s). Captions are a separate track and are not drawn into the frames. The chapter cards and the action labels are.
- **Opening a set from Testiny** downloads every file of the set each time. Nothing is cached.

## Proposed Changes

### 1. Links: the URL's fragment

The fragment names what the page shows when the helper serves it:

| Fragment | Opens |
|---|---|
| `#2SP/TC-181` | the newest recording of the case |
| `#2SP/TC-181/20261208-2b20650` | that recording (its set name without `case-<id>-`) |
| `#2SP/TC-181/compare` | the comparison of the newest recording with the one before |
| `#2SP/TC-181/compare/20261208-2b20650/20261203-5ecc948` | the comparison of these two (newer first) |

- **The project** is its key (`2SP`, any case) or its id. **The case** is `TC-181` or `181`.
- **The page keeps the fragment in step** with what it shows (`history.pushState`): opening a set or a comparison from the panel writes it, and so does "Open from Testiny" (an empty fragment) and opening dropped files (also empty). Back and forward move between them (`hashchange`). A link opened later, or pasted into the address bar, opens its recording.
- **On the public site** (no helper) a fragment with a case shows a problem: such a link opens only through the helper.
- **Errors** (no such project, case or recording) show in the panel's status line.
- `recording-set.js` gets `parseLink(hash)` and `linkOf(link)`, which are pure and tested.

### 2. Downloads are cached

`openSet` keeps the downloaded files of the last few sets in memory, by blob id. This covers going back, opening a comparison after the newest set, and comparing with a third set.

### 3. The helper: a key that may read only some projects

On `API_ACCESS_DENIED` from `project/find`, `/testiny/status` reads the projects one by one (`GET project/<id>`, ids 1 up, in batches of 8). It stops after a batch with no project and at most 64 ids, and keeps the projects the key may read. The search, the sets and the raw files are unchanged.

### 4. Reading the frames: `webm.js` and `frames.js`

- **`webm.js`** (pure: an `ArrayBuffer` in, no DOM): a minimal WebM (EBML) demuxer. It returns the first video track's codec, size, duration and frames (`timestamp` in µs, `key`, `data`). It reads `SimpleBlock` and `BlockGroup` without lacing, and clusters of known and unknown size. Anything else throws.
- **`frames.js`** (browser): `sampleVideo(file, { step })`. It takes one frame every `step` seconds, the frame on screen at that time, as a signature (section 5).
  - **First choice: WebCodecs.** The demuxed chunks go to a `VideoDecoder` (`vp8`; also `vp9` and `av1`). Only the frames at the sample times are drawn onto a 320-pixel-wide canvas. The decoder runs through every frame once, which takes about a second for a 30 s recording and never seeks.
  - **Fallback: seeking.** Without WebCodecs, or when the file is not a WebM it can read (e.g. an `.mp4`), a hidden `<video>` seeks to each sample time and draws the frame. This is slower because each seek decodes from the previous key frame, so the step is at least 0.25 s.
- **The sample step** is 0.1 s (10 per second) when both recordings decode with WebCodecs, and 0.25 s otherwise. Long recordings use a longer step, so that neither has more than 1,500 samples.

### 5. Comparing: `recording-diff.js` (pure, tested in Node)

- **Signature of a frame.** The frame's luma (Rec. 601) at 320 × h (h a multiple of 8, the video's aspect). A *fine* grid averages 2 × 2 pixels (160 × 100 for 16:10). A *coarse* grid averages 8 × 8 (40 × 25). Averaging is an area average, so encoder noise fades and a small change still moves a cell.
- **Difference of two frames.** The share of cells whose luma differs by more than a threshold: coarse for the alignment, fine for the verdict and the highlight.
- **Alignment.** The two recordings run at different speeds (network, animations, waits), so frame *k* of one is not frame *k* of the other. A dynamic-programming alignment, like a diff of two texts but over frames, runs with three states:
  - **match**: a frame of each, cost = their coarse difference. A frame may match several frames of the other recording (a *hold*: one waited longer), at a small extra cost.
  - **removed**: a frame of the previous recording with no counterpart, cost = the gap cost.
  - **new**: a frame of the latest recording with no counterpart, cost = the gap cost.

  The result is a path of steps. Each step moves one or both recordings on by one sample, and the steps form a common clock for the two videos. Distances of equal frames are cached (static screens repeat), and the costs keep two rows, so a 1,500 × 1,500 alignment needs a few MB.
- **Verdict of each step.** A matched pair is *same* when its fine difference is at most the tolerance, else *modified*. A gap is *new* or *removed*.
- **Changes.** Runs of steps that are not *same* are changes. Two runs at most 0.2 s apart merge into one, and a change shorter than the tolerance's shortest change is dropped as noise (a caret, a transition caught at a different moment). A change is *new* (only new steps), *removed* (only removed steps) or *modified* (anything else). It carries its time range in each recording.
- **Tolerance**, a choice on the page that changes the verdicts at once, without reading the frames again:

  | Tolerance | Changed share of the picture | Shortest change |
  |---|---|---|
  | Strict | 0.05 % | 0.1 s |
  | Normal (default) | 0.2 % | 0.3 s |
  | Loose | 1 % | 0.5 s |

  The values are calibrated on the published recordings of TC-2, TC-112 and TC-181. The review records the values used.
- **Mapping.** For a time on the common clock, the time in each video and whether that video moves there (its local slope).

### 6. The comparison view: `compare.js`

A fourth view, `compare`:

- **The heading**: the case's title; the chips with the case link, each recording's date, commit and outcome, and a link to the commits' difference on GitHub (`compare/<previous>...<latest>`).
- **The toolbar**:
  - the two recordings to compare, when they come from Testiny (newer and older, both choices from the case's sets);
  - the layout: **side by side** or **one above the other**;
  - the tolerance;
  - **Play together** (on by default);
  - **Highlight the differences** (on by default);
  - captions.
- **The two videos**, the latest first (left or above), each labelled with its recording. An overlay canvas tints the changed cells of the pair on screen. A badge says *New*, *Removed* or *Modified* while the common clock is in a change. A video that waits (its counterpart is new or removed there) is dimmed.
- **Playing together**: the common clock drives both videos. Each follows its mapped time: it plays at the speed × its local slope, a small rate correction keeps it within a frame or two, a larger drift seeks, and it pauses where it holds. Without **Play together** each video has its own controls, a click on the timeline seeks both, and the timeline follows the video that last played.
- **The timeline of differences** on the common clock, with two lanes:
  - *Latest*: new (green), modified (amber), and absent where the previous recording had removed frames (hatched);
  - *Previous*: removed (red), modified (amber), and absent where the latest has new frames (hatched).

  The steps of each recording (from its timeline) show as ticks. A playhead moves on the timeline. A click or the arrow keys seek (the timeline is a slider).
- **Navigation**: *Previous change* and *Next change* buttons with "Change 2 of 5 · Modified · latest 0:12–0:15, previous 0:11–0:13 · Step 3 Click "Create"", and the keys `N` and `P`. `Space` plays or pauses, and `,` and `.` step one sample. A list of the changes below the timeline seeks to each one.
- **Progress** while the frames are read and aligned. Both videos play in the meantime. The analysis of a pair, and the signatures of each video, are cached for the session.
- **Opening it**:
  - from the Testiny panel: *Compare the newest two*, and *Compare with the newest* on each older set;
  - from the player of a Testiny set: *Compare with the previous*;
  - from the chooser of dropped files with two or more recordings: a pair of choices and *Compare*;
  - from a link (section 1).

  Each pane has *Open* to watch that recording in the player with its steps.

### 7. Docs

- `docs/Libraries/Testing/UI.Automation/readme.md` ("Watching"): the links, and the comparison with its tolerance.
- `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` ("Watching"): the links.

### 8. Tests

- `test/recording-player.test.mjs`: `parseLink` and `linkOf`.
- `test/recording-diff.test.mjs` (new): signatures and differences; alignment of equal sequences, holds (one recording slower), inserted and removed runs, a modified run; changes with merging, the shortest change and the tolerance; the mapping.
- `test/webm.test.mjs` (new): a WebM built in the test (EBML), with simple blocks, a block group, unknown-size clusters and a laced block (refused).
- `test/recording-player-server.test.mjs`: the projects of a key that may read only some of them (a fake `testiny`).
- A Playwright check of the page through the helper with the published sets of TC-181, TC-2 and TC-112:
  - a link opens the newest recording;
  - a comparison link opens the comparison;
  - the changes are found and the navigation seeks both videos;
  - playing together keeps the videos in step;
  - the layouts;
  - back and forward.
