# Phase 4 of the Recording Mode: the Recording Player

Linear: [424-375](https://linear.app/424fun/issue/424-375/ui-automation-recording-mode-with-narrated-test-videos-webvtt-steps).

## Overview

Phase 4 is the viewing row of section 10 of [Recording Mode with Narrated Test Videos](../2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md): "the player page". Section 7 describes it as a static page with no data in it, published with the docs site.

- **What it takes.** The downloaded files of a recording.
- **What it shows.** The video with its captions; a step table with the case's expected results and the verifications, which seeks the video and follows it; and the test's details with links.

This review covers the page, its tests, and one addition to the timeline: the test's source file and line, for the link to the test.

It builds on [phase 3](2026-12-03%20Phase%203%20of%20the%20Recording%20Mode,%20Publishing.md) (PR #239); the branch `feat/424-375-player` starts from it.

| Commit | Content |
|---|---|
| `63d111b3` | The timeline: `TimelineSource` (`test.source`: path and line) from the selection's new `source` and `line`, written by `RecordingSelectionUpdate`; tests |
| `414fa56e` | The player, `docs/42for.net/public/tools/recording-player/` (`index.html`, `player.css`, `player.js`, `recording-set.js`); `docs/42for.net/test/recording-player.test.mjs`; the `test` script and the `Test Job` of `Docs.42for.net.yml` |
| `79b11358` | Docs: the library's readme ("Watching"), `automation-tests.md` ("Watching"), `docs/github/workflows.md`, `CLAUDE.md` |

| Run | Result |
|---|---|
| `src/Libraries/Testing/UI.Automation.Runtime/test` | 344 passed |
| `node --test test/` in `docs/42for.net` | 15 passed |
| A Playwright check (Chromium 1.63, the Playwright image) of the page, served as static files, with the published sets of TC-2 and TC-112 | Every check passed. No console error, and no request other than the page's own files |

The Playwright check covered:

- the empty page;
- a set by the file picker;
- captions showing, with the right active cue at 0:09;
- the current step at 0:09 and at 0:34;
- the list scrolled to the current step without scrolling the page;
- a click on a step seeking to it;
- `N`;
- playing;
- the actions toggle and the details;
- two sets offered by the chooser;
- a set without a timeline (SRT captions, steps from the chapters);
- unknown files;
- a dropped set without a video;
- the phone width in dark mode.

## What Was Done

### 1. The page (spec section 7)

`docs/42for.net/public/tools/recording-player/`. VitePress copies `public/` as it is, so the page is `https://42for.net/tools/recording-player/` with no build of its own. It is plain HTML, CSS and JavaScript modules.

**Opening files.**

- **How.** The viewer chooses files together (the button, or "Open other files" later) or drops files or folders anywhere on the page.
- **Grouping.** `recording-set.js` groups the files into sets by name:
  - a published set: `case-<id>-<yyyyMMdd>-<commit7>.webm`, `.vtt`, `.chapters.vtt`, `.srt`, `.timeline.json`; a second download's ` (1)` is ignored;
  - a test's artifacts folder: `recording.webm`, `recording.vtt`, `chapters.vtt`, `recording.srt`, `timeline.json`, one set per folder.
- **Odd names.** Files of one kind each are one set, whatever their names.
- **Several sets.** A drop with several sets, such as a run's whole artifacts folder (folders are read up to five levels deep), opens a chooser, newest name first.

**Playing.**

- **The video** plays from a `blob:` URL.
- **Captions** come from the `.vtt`, or from the `.srt` converted to WebVTT. Both get the type `text/vtt` and show by default; a checkbox hides them.
- **Chapters.** `.chapters.vtt` becomes a chapters track. Browsers show no menu for it, so the step list and the step strip below the video take its place.
- **Controls.** A speed control (0.5× to 2×).
- **Video size.** The video keeps the frame size of `timeline.video.size`, or of the video's metadata.

**The steps** come from `timeline.json` (`stepsOf`):

- "Preparation" for what the test did before its first step, then each step with its case step number, title, start time and outcome.
- Each step shows the case's expected result and its verifications, each with `✔` or `✘`, the test's `because` sentence or the generated text (the generated one also shows under a `because`), its time, and the error of a failed one.
- Actions are hidden behind a count; the "Actions in the steps" checkbox shows them.
- A step with no verification is flagged ("No verification in this step."): the gap between a case's promise and the evidence that the QA review of section 8 looks for.
- Clicking a step, an event or a segment of the strip seeks the video.
- **Following.** The current step is highlighted in the list and on the strip, through `requestAnimationFrame` while playing. The list scrolls itself to it; the page never scrolls (the "Follow the video" checkbox). `N` and `P` move between steps, and the space bar plays or pauses.
- **Without a timeline,** the steps come from `.chapters.vtt` ("Step 2 · Click …" is step 2), and a notice says what is missing. Without a video, the steps show alone.

**The heading and details.**

- **The title** is the test method in words: `Annotations_CreateResponsibility_AppearsInGrid` reads "Annotations · Create responsibility · Appears in grid". The class and method show below it.
- **Chips:**
  - the outcome;
  - the cases (`TC-2`; only Testiny's);
  - the test's source at the recorded commit (`blob/<commit>/<path>#L<line>`), or, for a set recorded before this phase, a GitHub code search for the method;
  - the commit;
  - the pull request;
  - the time of the recording.
- **"Details of the recording"** lists the test, outcome, time, commit, branch, pull request, target, profile, browser, device, viewport, OS, video length and frame, run and attempt, and the source hash.

**Data-free.**

- **No connections.** The page's Content Security Policy is `default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; media-src blob:; connect-src 'none'; …`. It loads only its own files and cannot connect anywhere, so a bug cannot send a recording away either.
- **Safe rendering.** Everything from a file is rendered as text (`textContent`), never as HTML.
- **Validated links.** A link is built only from values that match what they claim: a hex commit, a numeric pull request and case id, a relative source path without `..`. A forged timeline gets no link (tested).
- **No analytics.** The docs site's analytics start in its VitePress theme, which a file of `public/` does not load.
- **No storage.** Nothing is stored in the browser.

**The logic** (`recording-set.js`: names, grouping, SRT, WebVTT cues, the timeline, steps, the step at a time, times, the humanized name, links, details) has no DOM and no network. `player.js` holds the page. A load that a later open overtakes stops at its next file read, so two quick opens cannot mix their files.

**Deviations from the spec.**

- **A folder of four files, not one `recording-player.html`.** A single file would need inline script and style, which the CSP forbids, and the logic would not be testable on its own.
- **No link to the Testiny case.** Testiny's documentation does not give the web link of a case, and its API returns none. `TestinyCaseUrl` in `recording-set.js` is `null` until the form is confirmed, so a case shows as `TC-2` without a link. The test covers the link with a template.
- **Opening a set straight from Testiny is not possible.** Phase 0 showed that a raw download needs the API key and refuses CORS, as section 7 expected. The viewer downloads the files.

### 2. The test's source in the timeline (spec sections 2 and 7)

- **`TimelineSource(Path, Line)`.** `TimelineTest` gains `Source`, from `TimelineInput.Source`.
- **The selection.** `RecordingSelection.Entry` gains `source` (the test's file, relative to the repository root) and `line`. `RecordingSelectionUpdate` writes `src/Platform/UI.Admin.AutomationTests/src/Tests/<file>` and the method's line.
- **`TestScope.WriteTimelineAsync`** takes both from the session's selection entry, as it does the source hash.
- **Tests.** `TestScopeRecordingTests` checks `test.source` in the published timeline, and `RecordingSelectionTests` checks the round trip.
- **Older sets.** The 34 sets published before this phase have no `source`; their player chip is a code search.

### 3. Tests and CI

- **`docs/42for.net/test/recording-player.test.mjs`.** Fifteen tests on Node's test runner (`node --test test/`, also `npm test`), without an install: names and grouping, SRT and WebVTT, the timeline and its steps, the step at a time, links (also forged values), details and text.
- **`Docs.42for.net.yml`** has a `Test Job` with Node 24 that runs them on a push or pull request to `main` that touches `docs/42for.net/**`. It is separate from the deploy, so a failure does not stop the site's deploy.
- **The browser check** (the table above) ran from a scratch folder that is not committed: a static server and a Playwright script in the Playwright image. A synthetic drop has no folder entries, so the drop of a folder (`webkitGetAsEntry`) is covered by the grouping tests only, not end to end.

### 4. Docs

- **The library's readme, "Watching":** the player, what it shows, the data-free promise and the browsers. The timeline row and `Recording:Tests` name `source` and `line`.
- **`automation-tests.md`, "Watching":** the player between Testiny and the desktop players, including opening a local run's artifacts folder.
- **`docs/github/workflows.md` and `CLAUDE.md`:** the docs workflow runs the player's tests.

## Findings for Later

- **The phone recordings' frame.** A `[PhoneOnly]` recording is a 1280 × 800 frame with the 412 × 839 page at its left: the screencast's size (`Recording:Width`, `Height`) does not follow a portrait viewport. The player shows it as it is. The recorder could size the frame by the viewport's aspect.
- **The Testiny link** of a case, once its form is confirmed: one constant.
- **The case's title** is not in the timeline; the heading shows the test's name. The step source reads the case and could pass its title on (a change of `ITestCaseStepSource`).
