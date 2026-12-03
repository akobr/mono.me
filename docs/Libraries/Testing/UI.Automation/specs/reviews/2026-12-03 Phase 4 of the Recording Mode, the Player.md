# Phase 4 of the Recording Mode: the Recording Player

Linear: [424-375](https://linear.app/424fun/issue/424-375/ui-automation-recording-mode-with-narrated-test-videos-webvtt-steps).

## Overview

Phase 4 is the viewing row of section 10 of [Recording Mode with Narrated Test Videos](../2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md): "the player page". Section 7 describes it as a static page with no data in it, published with the docs site.

- **What it takes.** The downloaded files of a recording.
- **What it shows.** The video with its captions; a step table with the case's expected results and the verifications, which seeks the video and follows it; and the test's details with links.

This review covers the page, its tests, and two additions to the timeline:

- the test's source file and line, for the link to the test;
- each case's title and link, read from Testiny, for the heading and the link to the case.

It builds on [phase 3](2026-12-03%20Phase%203%20of%20the%20Recording%20Mode,%20Publishing.md) (PR #239); the branch `feat/424-375-player` starts from it.

| Commit | Content |
|---|---|
| `63d111b3` | The timeline: `TimelineSource` (`test.source`: path and line) from the selection's new `source` and `line`, written by `RecordingSelectionUpdate`; tests |
| `414fa56e` | The player, `docs/42for.net/public/tools/recording-player/` (`index.html`, `player.css`, `player.js`, `recording-set.js`); `docs/42for.net/test/recording-player.test.mjs`; the `test` script and the `Test Job` of `Docs.42for.net.yml` |
| `79b11358` | Docs: the library's readme ("Watching"), `automation-tests.md` ("Watching"), `docs/github/workflows.md`, `CLAUDE.md` |
| `856a9c7c` | Each case's title and link: `TestCaseDetails` and `ITestCaseStepSource.GetCaseAsync`, `TestCaseStepCatalog.FindCaseAsync`, `TimelineCase.Title` and `Url`; Testiny's project key and `CaseUrlTemplate` (first with the case's folder, then without it); the player's case link and heading; a preview of `Record-Tests.ps1` with the Testiny key; tests and docs |

| Run | Result |
|---|---|
| `src/Libraries/Testing/UI.Automation.Runtime/test` | 346 passed |
| `src/Libraries/Testing/UI.Automation.Reporting.Testiny/test` | 128 passed (7 new: the case's title and link, `CaseUrlTemplate`) |
| `node --test test/` in `docs/42for.net` | 15 passed |
| A Playwright check (Chromium 1.63, the Playwright image) of the page, served as static files, with the published sets of TC-2 and TC-112 | Every check passed. No console error, and no request other than the page's own files |
| `Record-Tests.ps1 -Preview -Selection Cases -Cases 181,112` (not published) | Both passed. Their timelines name the case's title and link (`https://app.testiny.io/2SP/testcases/tcf/62/tc/181`, `…/tcf/55/tc/112`), the test's source and line, and PR 240. In the player, TC-181 heads with its case's title and links its case |
| `UITESTS_Recording__ChapterCards=false` `Record-Tests.ps1 -Preview -Selection Cases -Cases 2` (not published) | Passed: a 10.8 s video of 1.2 MB, the seven steps 1.1 to 1.5 s apart, the last caption ending at 10.5 s |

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

- **The title** is the case's title from the timeline (section 3). Without one it is the test method in words: `Annotations_CreateResponsibility_AppearsInGrid` reads "Annotations · Create responsibility · Appears in grid". The class and method show below it.
- **Chips:**
  - the outcome;
  - the cases (`TC-2`; only Testiny's), linked to the case's page when the timeline has its link (section 3);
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
- **The link to the Testiny case comes from the timeline, not from a template in the page.** Testiny's documentation gives no web link of a case, so the form was asked for: `https://app.testiny.io/2SP/testcases/tc/181`. It names the project's key, which only Testiny knows, so the recording writes the link (section 3). `TestinyCaseUrl` in `recording-set.js` stays `null`: a case of a recording made before has no link.
- **Opening a set straight from Testiny is not possible.** Phase 0 showed that a raw download needs the API key and refuses CORS, as section 7 expected. The viewer downloads the files.

### 2. The test's source in the timeline (spec sections 2 and 7)

- **`TimelineSource(Path, Line)`.** `TimelineTest` gains `Source`, from `TimelineInput.Source`.
- **The selection.** `RecordingSelection.Entry` gains `source` (the test's file, relative to the repository root) and `line`. `RecordingSelectionUpdate` writes `src/Platform/UI.Admin.AutomationTests/src/Tests/<file>` and the method's line.
- **`TestScope.WriteTimelineAsync`** takes both from the session's selection entry, as it does the source hash.
- **Tests.** `TestScopeRecordingTests` checks `test.source` in the published timeline, and `RecordingSelectionTests` checks the round trip.
- **Older sets.** The 34 sets published before this phase have no `source`; their player chip is a code search.

### 3. The case's title and link in the timeline

- **The contract.** `TestCaseDetails(Id, Title, Url, Steps)` in the Abstractions, and `ITestCaseStepSource.GetCaseAsync`. Its default implementation gives the steps alone, so a source that knows no titles or links needs no change.
- **The runtime.**
  - `TestCaseStepCatalog` reads `GetCaseAsync` once per case (it was `GetStepsAsync`). `FindAsync` takes the steps from it, and the new `FindCaseAsync(link)` gives the case.
  - `TestScope.WriteTimelineAsync` writes each case of the test with its title and link: `TimelineCase.Title` and `Url`, through `TimelineInput.Cases`. A case without them keeps its system and id.
- **Testiny.**
  - `TestinyStepSource` takes the options.
  - Its `GetCaseAsync` reads the case as before, with its title.
  - It reads the project's `project_key` once (`GET project/{id}`), and fills `CaseUrlTemplate` (default `{AppUrl}/{ProjectKey}/testcases/tc/{CaseId}`, validated like `RunUrlTemplate`): case 181's link is `https://app.testiny.io/2SP/testcases/tc/181`.
  - The first version also put the case's folder in the link (`…/testcases/tcf/62/tc/181`, read through the map `testcase` and `testcase_folder` of `testcase/find`). A link of the case alone opens it too, so the folder lookup was removed: `{FolderId}`, the map and `TestinyTestCase.FolderId()` are gone.
  - A link that needs an unknown value (the project cannot be read) is left out; it never fails the steps.
- **The player** takes a case's `url` when it is an `https` link without quotes, spaces or angle brackets (tested with forged values), and its `title` for the heading and the chip's tooltip.
- **The recording script** reads the Testiny key also for a preview (`-Preview`), when it is at hand: a preview then has the cases' expected results, titles and links too. Only publishing requires the key.

### 4. Recordings without step cards

`Recording:ChapterCards` (since phase 1) turns the step cards off. Off, the recorder now also skips `StepHoldMs` between the steps, which only made room for a card's captions. With the steps in the captions, the chapters and the timeline, and the expected results in the recording player, a video without cards is about a third as long. TC-2 (ANN-BLK-01) takes 10.8 s and 1.2 MB without cards, against 37.5 s and 3.7 MB with them.

- **Testing.** `Recording_WithoutChapterCards_ShowsNoCard_AndDoesNotHoldBetweenSteps` checks this with a step hold of a minute on a fake clock.
- **The recording script** passes every `UITESTS_*` variable of its caller to the test container, unless it sets that variable itself. So `UITESTS_Recording__ChapterCards=false` works for one run.
- **The default** of the library stays on. The admin UI's `recording` profile turns the cards off (`"ChapterCards": false` in `testsettings.recording.json`), chosen after comparing TC-2 both ways. Its size estimate for all the cases drops from about 1.1 GB to about 0.4 GB.

### 5. Tests and CI

- **`docs/42for.net/test/recording-player.test.mjs`.** Fifteen tests on Node's test runner (`node --test test/`, also `npm test`), without an install: names and grouping, SRT and WebVTT, the timeline and its steps, the step at a time, links (also forged values), details and text.
- **`Docs.42for.net.yml`** has a `Test Job` with Node 24 that runs them on a push or pull request to `main` that touches `docs/42for.net/**`. It is separate from the deploy, so a failure does not stop the site's deploy.
- **The browser check** (the table above) ran from a scratch folder that is not committed: a static server and a Playwright script in the Playwright image. A synthetic drop has no folder entries, so the drop of a folder (`webkitGetAsEntry`) is covered by the grouping tests only, not end to end.

### 6. Docs

- **The library's readme, "Watching":** the player, what it shows, the data-free promise and the browsers. The timeline row and `Recording:Tests` name `source` and `line`.
- **`automation-tests.md`, "Watching":** the player between Testiny and the desktop players, including opening a local run's artifacts folder.
- **`docs/github/workflows.md` and `CLAUDE.md`:** the docs workflow runs the player's tests.

### 7. Open from Testiny (an addition after the review)

The player can also find a case's recordings in Testiny and open one, without downloading the files by hand. It is not in the spec: it was asked for after the page was done.

- **Why a local helper.** Testiny's API answers a browser only on its own origin: a request from any other origin gets `403` with no `Access-Control-Allow-Origin` (checked with `Origin: http://localhost:4180` and `https://42for.net`). The published page cannot call it, and a key typed into a public page would be a risk anyway. So a helper on the viewer's computer serves the page and reads Testiny for it.
- **`docs/42for.net/tools/recording-player-server.mjs`** (Node 22 or later, no dependencies; `npm run player`). It serves `public/` on `127.0.0.1:4180` (`--port`), with the page's CSP changed from `connect-src 'none'` to `connect-src 'self'`, and four reads:
  - `GET /testiny/status`: the projects the key sees (`project/find`);
  - `GET /testiny/cases?project&q`: a case by its id (`12`, `TC-12`) or by words of its title (`testcase/find`, at most 50);
  - `GET /testiny/sets?project&case`: the case's attachments by name (`blob/find`, `case-<id>-%`), grouped into sets by `case-<id>-<date>-<commit>`, newest first;
  - `GET /testiny/raw/<id>/<blobId>?name`: a file's content (`blob/raw`).
- **The key** comes from `TESTINY_API_KEY`, or else from `Reporting:Testiny:ApiKey` in the user secrets of the admin UI's automation tests (`dotnet user-secrets list`; `--secrets-project` names another project). It stays in the helper.
- **Its guards.** It listens on `127.0.0.1` only, answers only `GET`, and refuses a `Host` other than `localhost` or `127.0.0.1` on its port (a DNS rebinding). Its routes only read.
- **The page.** On `localhost` or `127.0.0.1` it asks `/testiny/status`; when the helper answers, the empty view shows the panel "Open from Testiny" (a project, a search, the cases, the case's sets) and the bar a button that returns to it. Opening a set downloads its files through the helper and hands them to the same code as a drop. On the docs site the panel stays hidden and the page connects nowhere, as before.
- **Testing.** `docs/42for.net/test/recording-player-server.test.mjs` (4 tests: the sets, the `Host` check, the CSP, the case id); `node --test test/` passes 19. In a browser, against Testiny's project `2SP`: TC-181 found by its id, its two sets listed, the newest opened with its title, case link, commit, pull request and five steps.
- **Docs.** The library's readme and `automation-tests.md` ("Watching").

## Findings for Later

- **The phone recordings' frame.** A `[PhoneOnly]` recording is a 1280 × 800 frame with the 412 × 839 page at its left: the screencast's size (`Recording:Width`, `Height`) does not follow a portrait viewport. The player shows it as it is. The recorder could size the frame by the viewport's aspect.
- **The 34 sets published before** have no case link or title: the next recording of each test, or the full refresh, adds them.
