# Recording Mode with Narrated Test Videos

> **Status:** agreed plan, before implementation. The decisions are in [Decisions](#decisions).

## Problem

The automation suites (`UI.Admin.AutomationTests`, 246 tests for the 245 cases of Testiny project `2SP`, and `Cli.AutomationTests` for the 269 cases of `2SC`) show that a flow works. They do not show what the flow looks like, and they do not let a person check what the automation checks. The people who would use that:

- **QA** reviews whether a test does what its case says: does each step's expected result have an assertion behind it?
- **Designers** see the real UI content of each flow.
- **Developers** see a flow before they change it.
- **Product** gets demos and examples for the user documentation.

The goal is a recording mode. A test runs in a real browser and produces two things:

- a video;
- a time-coded narration: the steps (start and end), and what each step verifies, where the test verifies it.

The narration is a separate, machine-readable artifact. WebVTT captions and chapters, and an SRT, are rendered from it.

Each Testiny case holds exactly one reference recording: its video and the narration files, attached to the case itself. A new test adds them; a changed test replaces them. Whoever changes a test in a pull request (usually an agent) re-records it and publishes it from their machine. A pipeline run by hand re-records the whole suite.

## Current State

What exists already, in `src/Libraries/Testing/UI.Automation.*` (docs: `docs/Libraries/Testing/UI.Automation/readme.md`):

- **Video per test.** `Execution:Video` (`Off` / `OnFailure` / `Always`) records the test's page through the context option `RecordVideoDir`:
  - `ContextOptionsFactory.Create` sets the directory, and `RecordVideoSize` to the viewport (1440×900 by default);
  - `TestScope.KeepVideoAsync` saves the result as `video.webm` in the test's artifact folder (`TestScope.cs:586`).
  - The video starts at the context's creation, has no cursor (headless) and runs at machine speed. Nobody can follow it.
- **Trace per test.** `Execution:Trace` starts Playwright tracing with screenshots and snapshots (`TestScope.cs:194`) and keeps it as `trace.zip`. The trace already holds every action and every `Expect` call with its selector, expected value and timing. This is the narration's raw material.
- **Artifacts.** Per attempt, `<ArtifactsPath>/<RunId>/<class>/<method>/`, collected by `ArtifactCollector` and listed in `results.jsonl`. Text passes through the session's and the scope's `Redact`.
- **Testiny.**
  - `[TestCase(id)]` links a test to its case.
  - `TestinyTestRunReporter` uploads the artifacts of failures to their results in a test run (`TestinyClient.UploadResultAttachmentAsync`, `POST testrun/upload-attachment/{run}/{case}`; at most 25 MB each).
  - The Testiny API also has `POST testcase/upload-attachment/{case}`, an attachment on the case itself, and blobs can be (soft-)deleted. The client has neither yet.
  - The organization's quota is **50 GB** (Starter), with at most 100 MB per upload.
  - Testiny shows images inline and opens other attachments in the browser or as a download. It has no player that pairs a video with a subtitle track.
- **Settings.** Layered `testsettings*.json` profiles (`UITESTS_PROFILE`). `Browser:SlowMoMs` exists.
- **CI.** `Platform.UI.Admin.AutomationTests.yml` runs by hand or when called. With `use_mock_ui`, it builds and serves the admin UI's mock e2e build (`127.0.0.1:4174`), with no secrets. The repository is **public**: PR comments and Actions artifacts can be seen by anyone.
- **Playwright pin.** `Microsoft.Playwright` is pinned to **1.63.0**, the newest version BrowserStack runs. It has the **Screencast API** (since 1.59):
  - `Page.Screencast.StartAsync(Path, Size, Quality, OnFrame)` / `StopAsync`;
  - `ShowActionsAsync(Position, Duration, Cursor)`: highlights the element an action targets, shows the action's title, and moves a pointer cursor (since 1.61);
  - `ShowChapterAsync(title, Description, Duration)`: a title card over the page;
  - `ShowOverlayAsync(html, Duration)`;
  - `OnFrame` frames carry a `Timestamp` (since 1.61).

  Version 1.64 adds `Fps`, `ShowActions` `Style` and VP9 encoding. Those wait for BrowserStack.
- **Tests.**
  - The tests call Playwright's static `Expect(...)` directly: 2,942 assertions in 246 tests. They have no step structure.
  - Each Testiny case already has numbered steps in the form "action → expected result", with the exact UI strings. Example: ANN-BLK-01 in `docs/Platform/UI.Admin.AutomationTests/specs/2026-11-02 Initial Test Cases of the Admin UI and Their Automation.md`.
  - The comment above each test is a prose version of those steps.
- **CLI.** `Cli.AutomationTests` runs the real `sform` out of process (`Running/SformRunner.cs`, ConPTY / `script` for prompts). It has no browser, so a "video" there means a terminal recording.

### Measured video size (2026-12-02)

The 10 Elementary tests ran against the mock UI (`npm run dev:mock`) with `Execution:Video Always` and `Browser:SlowMoMs 300`, at today's settings:

- local headless Chromium;
- 1440×900, VP8, 25 fps (Playwright 1.63's `RecordVideoDir` encoder).

| Test | Video | Size | Bitrate |
|---|---|---|---|
| `SignIn_ShowsOrganizations` | 3.1 s | 80 KB | 209 kb/s |
| `Settings_OpenAsAdministrator_ShowsEverySection` | 2.7 s | 132 KB | 398 kb/s |
| `Monitor_SwitchTabs_ShowsUsageAndAudit` | 5.2 s | 377 KB | 598 kb/s |
| `Project_Create_OpensSettings` | 5.2 s | 561 KB | 876 kb/s |
| `KeyValues_CreateAndRead` | 5.4 s | 593 KB | 905 kb/s |
| `Navigation_MobileMenu_OpensPages` | 6.1 s | 723 KB | 973 kb/s |
| `Annotations_CreateResponsibility_AppearsInGrid` | 9.3 s | 788 KB | 692 kb/s |
| `Graph_FocusOnCreatedTree_OpensNodeByKeyboard` | 9.8 s | 988 KB | 829 kb/s |
| `Schemas_CreateAnnotationSchema_ListsVersionOne` | 10.4 s | 889 KB | 700 kb/s |
| `Configurations_SetDocument_EffectiveShowsIt` | 11.0 s | 904 KB | 672 kb/s |
| **Total** | **68 s** | **6.0 MB** | **≈ 730 kb/s ≈ 5.4 MB per minute** |

The bitrate follows the motion on screen:

- mostly static pages: about 200–400 kb/s;
- typing, opening dialogs and page changes: up to about 1 Mb/s (Playwright's encoder targets 1 Mb/s).

Recording mode adds mostly static time (chapter cards, pauses), which is cheap.

## Proposed Changes

### 1. Narration: steps in the test, verifications from the trace

There are three sources of narration, and each is used for what it is good at:

| What | Source | Cost |
|---|---|---|
| **Steps** (chapters): start, end, title, the Testiny step it covers | A flat step marker in the test: `await Step(1, "Open the Annotations page");` | One line per Testiny step: about 1,700 lines over 246 tests, mechanical, written by an agent from the Testiny steps |
| **Expected result** of a step | The Testiny case's step n (fetched with `TestinyClient` at recording time and cached), or nothing when the run has no Testiny | None |
| **Verifications** (what is checked, where, with which value, passed or failed) | The trace: every `Expect` call (`before`/`after` events with selector, expression, expected value and times), every action (click, fill, press, goto) | None in the tests |
| **Readable target names** | `Locator.Describe("…")` (Playwright 1.53+) in page objects, where the generated name reads badly | Incremental, per locator, and every test benefits |

The step API lives on `TestScope` (engine-neutral) and is exposed on `AutomationTest`:

```csharp
// Ends the previous step (if any) and starts step `caseStep` of the linked case. Flat, so tests are not re-indented.
protected Task Step(int caseStep, string title, CancellationToken cancellationToken = default);
protected Task Step(string title, CancellationToken cancellationToken = default);   // a step with no case step
```

What a step does:

- Records its start and end on the scope's timeline. A step ends at the next step or at the end of the test; a failure ends it as `Failed`.
- Opens a `Context.Tracing.GroupAsync(title)` group, and closes it at the step's end. The trace viewer then shows steps in **every** run, not only in recordings.
- In recording mode, shows the step as a chapter card (section 3).
- Is cheap (one protocol call) outside recording mode. It also improves normal reporting: "failed in step 4 *Click Create 1 annotation*" goes into the TUnit message and the Testiny comment.

There is no wrapper around assertions. 2,942 `Expect` calls stay as they are. A test may add an optional sentence where the generated one is not enough:

```csharp
Because("no toast is shown");  // the caption of the next verification
await Expect(App.Notifications.Locator("li")).ToHaveCountAsync(0);
```

A new self test in each suite (like `CatalogueTests`) checks the step numbers in the source against the Testiny step count of the case (from a committed snapshot of the cases, so it runs without Testiny). Steps are then optional per test at first, and required once an area is narrated.

### 2. The timeline: one machine-readable artifact

`timeline.json` is the source of truth. The VTT and SRT files are views of it. Schema `42.ui-automation.timeline.v1`:

```json
{
  "schema": "42.ui-automation.timeline.v1",
  "test": { "class": "AnnotationBulkCreateTests", "method": "Annotations_CreateResponsibility_AppearsInGrid",
            "sourceHash": "sha256:…",
            "cases": [ { "system": "testiny", "project": "2SP", "id": "2", "reference": "ANN-BLK-01", "title": "…" } ] },
  "run": { "runId": "…", "commit": "…", "branch": "…", "pullRequest": 123, "target": "mock", "browser": "chromium",
           "device": null, "viewport": { "width": 1440, "height": 900 }, "startedAt": "…" },
  "video": { "file": "recording.webm", "durationMs": 41250, "width": 1280, "height": 800 },
  "outcome": "Passed",
  "steps": [
    { "index": 1, "caseStep": 1, "title": "Open the Annotations page",
      "expected": "The grid \"Annotations\" and the box \"Filter annotations\" are shown.",
      "startMs": 0, "endMs": 5320, "outcome": "Passed",
      "events": [
        { "kind": "action", "action": "goto", "target": "/acme/billing/default/annotations", "startMs": 120, "endMs": 1830 },
        { "kind": "verification", "assertion": "toBeVisible", "target": "grid \"Annotations\"", "negated": false,
          "expected": null, "startMs": 1840, "endMs": 2410, "passed": true, "because": null }
      ] }
  ]
}
```

`test.sourceHash` is the hash of the test method's normalised syntax (body and attributes) and of the page-object members it references. CI uses it to tell whether a case's recording is current (section 6).

How it is built (a `TimelineBuilder` in `Runtime`, at `EndAsync`, before the trace is dropped or kept):

1. **Time base.** The video's first frame is `0 ms`. `OnFrame`'s `Timestamp` of the first frame (or the moment `StartAsync` returned, if per-frame callbacks are too costly; the spike decides) maps wall-clock time to video time. The trace's monotonic times map to wall time through its `context-options` event (`wallTime` and `monotonicTime`).
2. **Steps** come from the scope's own records, which are exact.
3. **Events** come from `trace.trace` in `trace.zip`:
   - `before`/`after` pairs of the page's calls;
   - `tracingGroup` entries are matched to the steps;
   - internal calls (the framework's own, the sign-in) are dropped.

   Recording mode always traces: the trace is the input. Whether it is kept as an artifact still follows `Execution:Trace`.
4. **Targets** are humanised from Playwright's internal selectors. Examples:
   - `internal:role=button[name="Create 1 annotation"s]` → `button "Create 1 annotation"`;
   - `internal:testid=[data-testid="x"s]` → `test id "x"`;
   - `internal:describe="Bulk create summary"` → `Bulk create summary`;
   - `>> nth=0` → `first …`.

   This needs a small, tested renderer, with unit tests from the selectors the page objects produce.
5. **Values** pass through `Redact` (the pool's passwords, the scope's secrets). Values typed into a field whose selector names a password are replaced by `***`.

### 3. Recording mode in the framework

A new settings section, `Recording`, and a profile `testsettings.recording.json`. It combines with others, e.g. `UITESTS_PROFILE=mock,recording`.

| Key | Default (profile) | Meaning |
|---|---|---|
| `Enabled` | `false` (`true`) | The recording mode |
| `Size` | `1280×800` | `Screencast.StartAsync` `Size`, scaled from the 1440×900 viewport, which is about 20 % fewer pixels; the device's size for a phone |
| `Quality` | `80` | `StartAsync` `Quality` |
| `ShowActions` | `true` | `ShowActionsAsync` with `Cursor = Pointer`, `Position = Bottom`, `Duration` from below |
| `ActionDurationMs` | `800` | How long an action's annotation stays |
| `ChapterCards` | `true` | `ShowChapterAsync(title, Description = expected result)` at each `Step` |
| `ChapterPauseMs` | `1800` (+ 40 ms per character of the expected result, at most 5 s) | The test waits while the card is shown, so the viewer can read it |
| `EndPauseMs` | `1500` | The last frame stays |
| `SlowMoMs` | `300` | Sets `Browser:SlowMoMs` for the session (paces clicks, fills, navigations; `Expect` is not slowed) |
| `Tests` | empty (all) | A file of test ids to record; every other test is skipped with "not selected for recording" (used by the pipeline, section 6) |
| `Publish` | `false` | Uploads each recording to its Testiny case at the end of the test (section 4); the recording script sets it (section 6), a plain preview run does not |

In `TestScope`:

- **`BeginAsync`.**
  - In recording mode, the context gets **no** `RecordVideoDir`.
  - Tracing starts with `Screenshots = false`. Otherwise the trace's screencast is "already active", and its frame size wins over the recording's.
  - The page opens, then `Page.Screencast.StartAsync` starts recording, then `ShowActionsAsync`.

  The video therefore starts on the signed-in, empty page, not on a blank context.
- **`EndAsync`.** Pause, then `StopAsync` (`recording.webm`), then stop the trace, then `TimelineBuilder`, then render `recording.vtt`, `chapters.vtt`, `recording.srt` and `timeline.json`. Every file goes through `ArtifactCollector`, with two new `ArtifactKind` values: `Subtitles` and `Timeline`.
- **Retries.** Only the final attempt's recording is kept. A test that does not pass is **not** published as the reference; the recording script exits non-zero instead (section 6).

Rendering. Nothing is burned into the picture; the video stays clean.

- **`recording.vtt`** (WebVTT, the main format; a browser's `<track kind="captions">`):
  - step cues on top (`line:0`): "Step 1 · Open the Annotations page";
  - verification cues at the bottom: `✔ grid "Annotations" is visible`, `✘ …` for the failing one.

  Overlapping cues are allowed in WebVTT and are stacked. A cue stays on screen at least 1.2 s; a burst of checks is shifted, not dropped.
- **`chapters.vtt`** (WebVTT, `<track kind="chapters">`): one cue per step, titled "1 · Open the Annotations page", so each step is a seekable chapter.
- **`recording.srt`** (on the side, for desktop players and video editors): the content of `recording.vtt`, with overlapping cues merged into one cue per interval. Many players handle overlaps in SRT badly.

### 4. Publishing: one reference recording per Testiny case

Each case holds exactly one set of reference files, attached to the **test case** itself (`POST testcase/upload-attachment/{case}`):

| Attachment | Content |
|---|---|
| `recording.webm` | The video, Playwright's own output (VP8). It is not re-encoded. |
| `recording.vtt` | Captions: steps and verifications (WebVTT) |
| `chapters.vtt` | Chapters: one per step (WebVTT) |
| `recording.srt` | The captions for desktop players (SRT) |
| `timeline.json` | The timeline: the machine-readable source of the three above, with the commit, the PR and the `sourceHash` |

A `[PhoneOnly]` case is recorded on the phone profile, and its files carry the same names.

**Replace, never add.**

1. The publisher lists the case's attachments.
2. It uploads the new set.
3. It deletes the attachments of the previous set, recognised by these five file names.

Uploading before deleting means a failed upload leaves the old set in place. A test whose case already has a set from a newer commit is not overwritten by an older one (the commit in `timeline.json` is compared through `git merge-base --is-ancestor`).

The publisher is a `TestinyRecordingPublisher` in `UI.Automation.Reporting.Testiny`. It is a new use of `TestinyClient`, with three new methods:

- `UploadCaseAttachmentAsync`;
- `ListCaseAttachmentsAsync` (through the blob mapping);
- `DeleteBlobsAsync`.

It runs in `TestScope.EndAsync` when `Recording:Publish` is on and the test passed, so a long run publishes as it goes.

Recordings are published from developer machines (section 6), so the publisher refuses in two situations:

- **The working tree is not clean.** The recording must match a commit.
- **`HEAD` is not on the remote** (`git branch -r --contains HEAD`). The commit in `timeline.json` must be one anyone can open.

`timeline.json` also records where the recording was made: the machine, the OS, and whether it ran in the container image.

The repository is public. Recordings therefore never go to PR comments or Actions artifacts, only to Testiny, behind its sign-in.

### 5. The CLI: terminal recordings (a later phase)

`Cli.AutomationTests` gets the same steps and timeline. The medium is an **asciicast v2** file (`recording.cast`) instead of a video:

- one line per event: output (`o`), input (`i`) and markers (`m`) for the steps, with times relative to the start;
- the command line is typed as synthesized input;
- `sform`'s output chunks keep their real relative timing, capped and paced in recording mode;
- prompts come from the PTY;
- verifications on `SformResult` (exit code, output) come from a small `Verify` helper there. The CLI tests use their own assertions, not Playwright's, and they are fewer, so explicit captions are affordable.

The case gets the same set of files:

- `recording.webm`, rendered from the cast by `agg` and ffmpeg, so every case plays the same way;
- `recording.cast` itself (kilobytes, for `asciinema play`);
- the VTT, SRT and timeline files.

A CLI case needs about 50–300 KB.

### 6. The routine: changed tests in the PR, the whole suite by hand

Both routes use one entry point, the recording script `src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1` (PowerShell 7, so it runs on Windows, Linux and macOS). The local route and the pipeline therefore behave the same.

**The script, in order:**

1. **Selection** (a small Roslyn tool, `RecordingSelector`, in the automation project's tooling).
   - `-Selection Changed` (the default) diffs the C# files of `origin/main...HEAD`. It selects:
     - added or changed test methods (body or attributes);
     - for changed page-object members, the test methods that reference them (syntactic within the project, which is enough there).
   - `-Cases`, `-Area` and `-All` select by case, by area or everything.

   The tool also computes each selected test's `sourceHash`. It writes the `Recording:Tests` file, split by target: mock, deployed, phone.
2. **Checks** before anything runs, when publishing:
   - a clean working tree;
   - `HEAD` pushed (section 4);
   - the Testiny key: `Reporting:Testiny:ApiKey` in the user secrets of the test project, or `UITESTS_Reporting__Testiny__ApiKey`;
   - Docker, unless `-NoContainer`.
3. **Targets.**
   - Cases of mode `B` and `M` run on the **mock UI**: the admin UI's e2e mock build of the working tree, served as in the `use_mock_ui` job.
   - The cases the mock cannot run (`P`, the real AuthKit sign-in) run on the **deployed target**, when its settings and the pool's passwords are in the user secrets. Without them, the script lists these cases as *pending*, to be recorded by the pipeline (`-f selection=cases`).
   - `[PhoneOnly]` cases run on the phone profile.
4. **Recording in the container.** The tests run in `mcr.microsoft.com/playwright/dotnet:v1.63.0-noble` with the repository mounted, as the admin UI's `npm run test:visual:docker` does for its screenshots. Every reference is then rendered by the same Linux Chromium with the same fonts, whether it comes from a Windows laptop, a Mac or the pipeline. `-NoContainer` runs on the host for a quick preview, and never publishes.
5. **Publish** (section 4), with `Recording:Publish=true`, unless `-Preview`.
6. **Report.** The script prints a Markdown list of the recorded cases: reference, title, Testiny link, duration, steps and verifications. It also lists the pending cases. The list goes into the PR description. A test that does not pass stops the publishing of that case and makes the script exit non-zero.

**The PR routine** (guidance for every agent and person). It goes into `CLAUDE.md` (the UI automation bullet of Testing) and into `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`. When a PR adds or changes an automated test, or a page object that tests use:

1. Add or adjust the test's `Step(n, "…")` markers from the case's Testiny steps.
2. While working, preview without publishing:

   ```sh
   pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Preview
   ```

3. After the PR's last change to its tests, commit and push, then record and publish:

   ```sh
   pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1
   ```

4. Put the script's list of recorded and pending cases in the PR description.

A reference recorded from a PR branch shows that branch. If the PR changes again, the routine runs again. If the PR is abandoned, the next recording of that test, or the full refresh, records over it. `timeline.json` names the commit and the PR, so the source of any reference is always visible.

**The safety net:** a PR check, `Platform.UI.Admin.Recordings-check`, in the existing PR workflows. It needs the Testiny key only and no browser. For every test the PR changed, it compares the `sourceHash` of the PR's head with the one in the case's `timeline.json` in Testiny. A missing or different hash is a **warning** annotation that names the command above; it does not fail the PR. This makes a forgotten re-recording visible without relying on memory.

**The pipeline**, for the full refresh and for the cases no machine could record. It is a new workflow, `Platform.UI.Admin.Recordings.yml`, run only by hand (`workflow_dispatch`, also through `gh workflow run`). Its name follows `docs/github/naming-convention.md`, and it is listed in `docs/github/workflows.md`. Later, the CLI gets the same as `Platform.Cli.Recordings.yml`.

- **Inputs:**
  - `selection`: `all` (the full refresh), `cases`, `area` or `changed`;
  - `ref`: the branch, `main` by default;
  - `include_deployed` (default `true`).
- **What it runs:** the recording script in the same image as its job container. The Testiny key and the deployed target's settings come from the existing `ui-admin-automation` environment, given to the run step only, as in `Platform.UI.Admin.AutomationTests.yml`.
- **Summary:** the job summary carries the script's list. A test that does not pass fails the pipeline, and its reference is not replaced.

### 7. How people watch a recording

Testiny opens an attachment in a browser tab or downloads it. A tab with the bare `recording.webm` plays the video **without** the captions: a browser pairs a video with WebVTT only inside a page with `<video>` and `<track>`. There are two ways to see the narration:

1. **The player page.** A static page with no data in it, published with the docs site (`docs/42for.net/public/tools/recording-player.html`, plain HTML and JavaScript, no build). It opens the downloaded `recording.webm`, `recording.vtt`, `chapters.vtt` and `timeline.json` from the viewer's disk; nothing is uploaded. Files can be dropped onto it or picked together. It shows:
   - the video with its captions (`<track kind="captions">`) and a chapter menu (`<track kind="chapters">`);
   - a step table next to the video: time, step, Testiny's expected result, and the verifications made, each passed or failed. Each row seeks the video, and the current step is highlighted while it plays;
   - the test's details from the timeline: the case reference, the commit, the PR, the target and the outcome, with links to the case in Testiny and to the test's source on GitHub.

   This is the view for QA's "promise against evidence" review, and for designers and product people.
2. **A desktop player.** Download `recording.webm` and `recording.srt` (or `recording.vtt`) into one folder. VLC, mpv and MPC-HC load a subtitle file of the same base name automatically. Video editors take the SRT the same way, for documentation.

The tracks are not embedded into the video file. The spike checks one more thing: whether Testiny serves attachments inline from its own origin in a way that the player page could load the files straight from the case. That would spare the download.

### 8. Agents in the routine

Agents fit three places:

1. **Writing the narration.** When a test is added or changed, the agent that writes it adds the `Step(n, "…")` markers from the case's Testiny steps. It adds `Describe` to page-object locators whose humanised names read badly in the timeline. The self test of section 1 makes a forgotten step visible.
2. **Recording and publishing.** Following the PR routine of section 6, the agent runs the recording script on its machine after its last change to the tests, and puts the script's list in the PR description. The script's checks (a clean, pushed commit, the container) keep the references consistent. The warning of the safety-net check catches the case where it did not run.
3. **The QA review** (later). An agent reads `timeline.json` and the case's Testiny steps; it does not need the video. It reports each step: what the case promises, which verifications back it, and the gaps ("step 6 promises the URL gets `q=key:…`; no verification of the URL in step 6"). The timeline makes this a cheap text review. The recording script can run it and add the result to its list.

### 9. Size and the Testiny quota

**Estimate per recorded test**, from the measurement in Current State:

- **Actions.** Recording mode adds steps and pauses but keeps the action pacing. Measured: 3–11 s of action per Elementary test. The other cases have more steps: about 15 s on average, at about 0.75 Mb/s, which is about 1.4 MB.
- **Chapter cards and pauses.** About 7 steps × 2.2 s + 1.5 s, which is about 17 s of nearly static picture at about 0.25 Mb/s, about 0.5 MB.
- **Total:** about **30 s and 1.9 MB per test**, between about 0.3 MB (short) and 6 MB (long, many steps).
- **Small files:** the VTT, SRT and JSON files together are under 50 KB.

**Totals.** There is one set per case, replaced on change:

| | Storage |
|---|---|
| All 245 admin UI cases | ≈ 0.5 GB (0.3–0.8 GB) |
| All 269 CLI cases | ≈ 0.05 GB |
| Both suites | **≈ 0.5–0.9 GB, under 2 % of the 50 GB quota** |

Replacing a set deletes the old one, but Testiny's delete is a soft delete. If soft-deleted blobs still count against the quota, each replacement adds its size until Testiny purges them. Even 1,000 re-recordings would be about 2 GB. No budget is needed now; the spike confirms how Testiny counts.

### 10. Phases and effort

| Phase | Content | Estimate |
|---|---|---|
| 0. Spike | The Screencast API with `ShowActions` and `ShowChapter` in headless Chromium at 1.63. Also: trace and screencast together, `Expect` in .NET traces (title and params), the time alignment, what `ShowActions` shows for a `fill` (secrets), case attachments in Testiny (upload, list, delete, quota after a delete, inline serving) | 1–2 days |
| 1. Framework | `Step`, `Because`, the timeline builder and selector renderer, the `Recording` section and profile, the VTT/SRT/JSON renderers, unit tests, docs | 3–5 days |
| 2. Narration | Steps in the admin UI tests, one area per PR, by an agent from the Testiny steps; the step self test; `Describe` where needed | 1–2 days of agent work + review per area |
| 3. Publishing and the routine | `TestinyRecordingPublisher` and the client's new methods, `RecordingSelector` with `sourceHash`, the recording script (container, checks, targets, report), `Platform.UI.Admin.Recordings.yml` for the full refresh, the PR routine in `CLAUDE.md` and the docs, the safety-net check (warning only) | 3–5 days |
| 4. Viewing | The player page | 1 day |
| 5. CLI | asciicast, markers, `Verify`, `agg`, publishing, the CLI's recording script and `Platform.Cli.Recordings.yml` | 2–3 days |
| 6. AI QA review | The agent step of section 8.3 | 1–2 days |

Risks:

- **Video quality at 1.63.** No `Fps`, no `ShowActions` `Style`, VP8. It is good enough for flows. 1.64 waits for BrowserStack. The recording mode runs local Chromium only, so it could take 1.64 the day the central pin moves.
- **Pacing.** `SlowMo` does not slow `Expect`. A step full of checks passes quickly in the video, and its subtitles stack up. Mitigations: chapter pauses and the minimum cue duration.
- **Secrets.**
  - On a deployed target, a recording can show what the UI shows: revealed key/value secrets of test data, e-mails of pool users.
  - `ShowActions` may print a `fill`'s value; the spike checks this. Tests that type a real password (`SignedIn => false`) record with `ShowActions` off, or are excluded (`[NoRecording]`).
  - Recordings go to Testiny only, behind its sign-in. Nothing goes to the public repository.
- **Publishing from developer machines.**
  - Every machine that publishes holds a Testiny key.
  - A recording made outside the container (`-NoContainer`) would look different. The script therefore never publishes one.
  - Requiring a clean, pushed commit keeps every reference traceable.
- **References from PR branches.** A reference may show a PR that was not merged yet. `timeline.json` says so, and the next recording of the test, or the full refresh, corrects it.
- **A forgotten re-recording.** It is only a warning on the PR, so a reference can lag behind its test until someone records it. The warning names the command, and the full refresh catches up on everything.
- **Viewers need Testiny seats.** Designers and product people who should watch the recordings need a Testiny account.

## Decisions

Taken on 2026-12-02:

1. **Storage: Testiny only, one reference set per test case.**
   - The set is the video, the WebVTT captions and chapters, an SRT and the timeline.
   - It is attached to the case itself. A new test adds it; a changed test replaces it.
   - There are no recordings per PR or per test run, and no budget.
2. **Formats.** WebVTT is the main format: captions and a chapter track, so steps are seekable chapters. An SRT is generated on the side and attached too. Nothing is burned into the video, and the tracks are not embedded into it.
3. **Targets.** The mock UI build, and the deployed target for the cases the mock cannot run.
4. **Step texts.** `Step(n, "title")` in the test code; the expected result is fetched from the Testiny case's step n.
5. **Routine.**
   - The PR that adds or changes tests re-records only those tests. Guidance in the repository makes every agent do it.
   - The agent records and publishes **from its own machine**, through the recording script. The script runs the tests in the Playwright container image, so the rendering is the same everywhere.
   - The whole suite is re-recorded only by hand, through a dedicated pipeline, which is part of this plan.
6. **Phone recordings** only for the `[PhoneOnly]` cases.
7. **The CLI.** In this plan, as a later phase (phase 5).
8. **Watching.** The data-free player page, plus desktop players with the SRT or VTT.
9. **The safety-net check** warns on a PR whose changed tests have no current recording. It does not fail it.

## Open Questions

None at the moment. The spike (phase 0) answers the technical unknowns:

- the Screencast API with the trace;
- `Expect` in the .NET trace;
- what `ShowActions` prints;
- Testiny's case attachments: upload, list, delete, quota after a delete, inline serving.