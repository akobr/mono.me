# Recording Player: Links to Cases and the Comparison of Two Recordings

## Overview

This review covers [Recording Player: Links to Cases and the Comparison of Two Recordings](../2026-12-17%20Recording%20Player%20Links%20and%20Comparison.md). All of it was done on 2026-12-17, in the working tree of `main` and not committed. It adds three things to the recording player (`docs/42for.net/public/tools/recording-player/`) and its local Testiny helper (`docs/42for.net/tools/recording-player-server.mjs`):

- **links**: the URL's fragment opens a case's recording or a comparison;
- **the comparison** of two recordings: both videos, a timeline of what is new, removed or changed, and the way from change to change;
- **a helper that works with a Testiny key that may read only some projects.** The current key reads `2SP` but not `2SC`. Before this change, `/testiny/status` answered `502` and the page hid the Testiny panel.

| Check | Result |
|---|---|
| `node --test "test/*.test.mjs"` in `docs/42for.net` | 55 passed: 15 of them before this change, plus the new tests below |
| Playwright 1.64 (Chromium) against the helper with the published sets of TC-181, TC-2 and TC-112 | Every check passed, with no console error (list below) |
| The same comparison in Firefox (Playwright's build) | Analysed in 3.2 s, the same 3 changes as Chromium |
| Chromium without `VideoDecoder` (the seeking fallback) | Analysed in 7 s (16 s of video, 250 ms samples), with the notice |
| The page served as plain static files (no helper) with `#2SP/TC-181` | The problem message. No request other than the page's own files |

The Playwright check covered:

- a link to the newest recording (`#2SP/TC-181`) and to an older one (`#2SP/TC-2/20261203-6eeca7d`);
- *Compare with the previous*, the two choices, and a choice given newer-last (it is put in order);
- Back and Forward across four entries;
- links to a missing recording, a missing project and a case without recordings;
- the three tolerances;
- *Play together* off and on;
- *Compare with the newest* and *Compare the newest two* in the panel;
- dropped files of two sets, compared from the chooser, and *Open* back to the player;
- `N` five times;
- playing together for 4 s, sampled every 0.5 s: both videos within 0.05 s of their mapped times;
- the stacked layout, and a phone width in dark mode.

## What Was Done

### 1. Links: the URL's fragment

- **`recording-set.js`**:
  - `parseLink(hash)` reads `#<project>/TC-<id>`, `…/<yyyyMMdd>-<commit>`, `…/compare` and `…/compare/<newer>/<older>`;
  - `linkOf(link)` writes them back;
  - `setKeyOf(base, caseId)` gives a set's key (`case-181-20261208-2b20650` is `20261208-2b20650`).

  The project is its key or its id, and the case is `TC-181` or `181`. Anything else is not a link, including an undecodable fragment and the same set twice.
- **`player.js`**:
  - `route()` opens what the fragment names. It finds the project among the helper's projects (by key, any case, or by id), fills the panel's search, reads the case and its sets (`caseContext`, reused for a minute), lists them, and opens the set or the comparison. Each failure says what is missing in the panel's status line, for example "TC-2 has no recording 20991231-abcdef0."
  - `go(link)` pushes the fragment (`history.pushState`) and routes. `hashchange` routes Back, Forward and a pasted link.
  - Every way to open something from Testiny goes through `go`. A row of the panel links to its set, and the newest row links to the case alone (`#2SP/TC-181`), so that link keeps opening the newest recording.
  - Dropped or chosen files and *Open from Testiny* push an empty fragment (`leaveLink`), so Back returns to the link.
- **On the public site** (`connect-src 'none'`), a link shows a problem that names `npm run player`.
- **The bar** gained *Copy link* (`navigator.clipboard`) next to a recording or a comparison opened by a link, and *Compare with the previous* in the player of a Testiny set that has an older one.

### 2. Downloads are cached

`download(item)` keeps a promise of each blob's `File`, the last 60. A failed download leaves the cache. Opening the comparison right after the newest recording, going back, or comparing with a third set downloads only what is new.

### 3. The helper: a key that may read only some projects

- **`TestinyError`** carries Testiny's status and code. The helper reads the code from the answer's JSON.
- **`projectsOf(find, read)`** first asks `project/find`. On `API_ACCESS_DENIED` it reads `GET project/<id>` from 1 up, eight at a time. It keeps the projects, skips the denied ids, stops after a batch where every id is missing (`404`) and goes no further than id 64. Any other error goes on to the caller.
- With the current key, `/testiny/status` answers `{ ok: true, projects: [{ id: 1, key: '2SP', … }] }`.
- When the helper is there but cannot read Testiny (`startTestiny`), the page now shows the panel with the error. Before, it hid the panel as if there were no helper.

### 4. Reading the frames

- **`webm.js`**, `demuxWebm(buffer)`:
  - It walks the EBML elements flatly, so clusters and segments of unknown size need nothing special.
  - It reads `SimpleBlock` (the key frame from its flag) and `BlockGroup` (a key frame when it has no `ReferenceBlock`). It refuses laced blocks.
  - It returns the first video track's codec (`V_VP8` is `vp8`; also VP9 and AV1), size, duration and frames.
  - A published recording parses in about 2 ms.
- **`frames.js`**:
  - `probeVideo` tells whether WebCodecs can decode the file.
  - `sampleVideo` gives one signature per sample. With WebCodecs it feeds every chunk to a `VideoDecoder`, waiting on `dequeue` beyond 8 chunks in its queue, and draws only the frames shown at sample times. A sample takes the last frame shown by its time.
  - Without WebCodecs a hidden `<video>` seeks to each sample, with a time limit on each event.
  - A published recording of 28 s (695 frames, a key frame every 5.12 s) decodes in about 1.4 s.
- **`sampleStepMs`**: 100 ms when both recordings decode frame by frame, 250 ms otherwise, and longer for recordings over 150 s (at most 1,500 samples).

### 5. Comparing: `recording-diff.js`

- **Signatures** as planned: 320 × h luma, *fine* 160 × 100 (2 × 2), *coarse* 40 × 25 (8 × 8). The drawing uses `imageSmoothingQuality = 'high'`. The averaging is done in code, so it does not depend on the browser's scaling.
- **`difference`**:
  - Thresholds: 24 luma levels for the fine grid and 16 for the coarse grid.
  - It stops counting at a limit, so the alignment stops at 2 × the gap cost.
  - `alike` (no cell beyond the threshold) groups the frames of a static screen (`groupsOf`). The alignment computes each pair of groups once, in a cache of up to 8 M pairs.
- **`align`**:
  - Three states per cell (match, removal, insertion) with two rows of costs and a way back per cell. A match may come from the diagonal (any state) or hold a frame (from a match above or to the left, `HoldCost` 0.004).
  - Each step names its op (`both`, `older`, `newer`, `removed`, `new`) and the sample of each recording. A removed or new step keeps the other recording on the sample it showed before.
  - **Deviation:** `GapCost` is 0.15, not the 0.3 first written. With 0.3, nothing in the published pairs was ever a gap, which was too strict for a new step. With 0.08, single transition frames became gaps. With 0.15, the published pairs (where no step changed) have no gaps, and three or more frames that differ from their neighbours by more than 15 % of the coarse grid are new or removed.
  - TC-181 (278 × 190 samples) aligns in 5–12 ms.
- **`changesOf`**: the verdicts, then runs of non-*same* steps merged across at most `MergeMs` (200 ms) of *same*. A run is kept when it has at least `ceil(shortestMs / stepMs)` non-*same* steps, and the kind and the spans follow from its steps. **Deviation:** the shortest change rounds up, so a change of one 250 ms sample is dropped by the *Normal* tolerance when the frames are seeked.
- **The tolerances** are as planned (0.05 % and 0.1 s, 0.2 % and 0.3 s, 1 % and 0.5 s). They were calibrated on the published pairs of TC-2, TC-112 and TC-181:
  - Frames the eye sees as the same differ in 0 % to 0.14 % of the fine cells.
  - A transition caught at another moment differs in 1.5 % to 5 %, for one to three samples.
  - A generated name (`at-<time>-…`) differs in 4 % to 7 %, for as long as it is on screen.
  - For TC-112, *Strict* finds 15 changes, *Normal* 3 and *Loose* 1. For TC-181, *Normal* finds 7. Six of them are the generated name and a transition at the start.
- **The clock**:
  - `timesAt` interpolates each recording's time between samples;
  - `slopesAt` gives the pace of each over the next 5 steps;
  - `positionOf` (a binary search) finds the step of a recording's time;
  - `changeAt` finds the change at a position, or the next one.

### 6. The comparison view: `compare.js`

- **`showComparison(options)` and `stopComparison()`**.
  - A call to `showComparison` cancels the one before it: a token stops its reading of frames, and its videos and `blob:` URLs are freed.
  - The signatures of each `File` are cached per step and size for the visit (a `WeakMap`), so a third recording compared with one of the two reads only its own frames.
  - Both videos play on their own (native controls) while the frames are read. **Deviation:** when the analysis ends, the comparison carries on from the position of the video that played last, instead of going back to the start.
- **The layout, tolerance, *Play together*, *Highlight the differences* and *Captions*** are kept in `localStorage` (`recording-player.compare`).
- **Playing together.** A clock (`performance.now()` × the speed) gives the position, and each animation frame drives both videos:
  - at the pace × its slope, corrected by ±50 % of twice the drift;
  - a seek when the drift is over 0.6 s;
  - a pause where the video holds (a slope below 0.2).

  A seek that the viewer asks for always goes through, even while the video is still seeking. Waiting for that first seek to end lost the target of fast `N` presses, which the Playwright check showed. A video that waits for frames it does not have is dimmed, and a badge says *New*, *Removed*, *Not in the latest*, *Not in the previous* or *Changed*.
- **The highlight** compares the two samples on screen (from each video's `currentTime`), so it is right in both modes. When they differ by more than the tolerance, it tints the cells that differ, and their neighbours fainter, on a canvas over each video.
- **The timeline** (`role="slider"`):
  - a lane per recording, with a tick per step from its timeline;
  - a transparent button over each change, which goes to the change's start;
  - a click elsewhere seeks to that point;
  - the arrows move one sample, Page Up and Page Down 5 s, Home and End to the ends.
- **The changes**: *Previous change* and *Next change*, disabled at the ends. A label reads, for example, "Change 5 of 7 · Changed · latest 0:13.2–0:13.6 · previous 0:09.6–0:09.9 · Step 1 · Open the subject and click "Preview" of "Description"". The list below the timeline scrolls to the current change.
- **Keys**: `N`, `P`, `Space`, `,` and `.`, routed from the page's key handler while the comparison shows.
- **The heading**: the case's title and link, and *Commits 5ecc948…2b20650*, a link to GitHub's compare view.
- **`dom.js`** now holds `byId`, `element` and `link`, which were in `player.js`, for both modules.
- **Hidden pages.** In the Enjoy preview, which the viewer had not opened, the analysis stood still until the page was shown. The step between reading and aligning waited for an animation frame, and a hidden page has none. It now waits for a timer.

### 7. Docs

- `docs/Libraries/Testing/UI.Automation/readme.md`, "Watching":
  - the key that may read only some projects;
  - **Links**;
  - **Compare**: how it finds the changes, the tolerance, the timeline, moving between changes, playing together, the highlight, and the changes to expect that are not regressions.
- `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`, "Watching": the two links.

### 8. Tests

- `test/recording-player.test.mjs`: `parseLink` (each form, and ten fragments it refuses), `linkOf` (four links, written and read back) and `setKeyOf`.
- `test/recording-diff.test.mjs` (new, 19 tests):
  - the signature sizes and their averaging;
  - `difference`, `differenceMask`, `alike` and `groupsOf`;
  - `align` of equal recordings, holds both ways, new and removed runs, modified and replaced runs, and empty recordings;
  - `changesOf`: the share, the merging, the shortest change, the tolerance names and `runsOf`;
  - the clock: `timesAt`, `slopesAt`, `positionOf`, `changeAt` and `sampleStepMs`.
- `test/webm.test.mjs` (new, 3 tests): a WebM built in the test with clusters and a segment of unknown size, simple blocks, block groups with and without a reference, and an audio track. Also an `ArrayBuffer`, and the refusals (a laced block, not EBML, no video track).
- `test/recording-player-server.test.mjs`: `projectsOf` with a key that reads every project, one that reads only some (ids 1 and 3 kept, 2 denied, it stops after the empty batch 4–6), and the errors it passes on.

The Playwright scripts were one-off checks against the live helper and Testiny, and they are not in the repository. Nothing in CI runs the page in a browser. That is the same as for the player in phase 4.
