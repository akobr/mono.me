# Phase 1 of the Recording Mode

Linear: [424-375](https://linear.app/424fun/issue/424-375/ui-automation-recording-mode-with-narrated-test-videos-webvtt-steps).

## Overview

Phase 1 is the framework row of section 10 of [Recording Mode with Narrated Test Videos](../2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md). It covers sections 1 to 3 of the spec:

- the steps and `Because` in the tests;
- the timeline built from the trace;
- the `Recording` settings section;
- recording in `TestScope`;
- the WebVTT, chapters and SRT renderers.

It also includes the reading of the expected results from Testiny, which section 1 needs for the chapter cards. It builds on the findings of the [Phase 0 spike](2026-12-02%20Phase%200%20Spike%20of%20the%20Recording%20Mode.md).

To check it on the real admin UI:

- one test is narrated: ANN-BLK-01, `Annotations_CreateResponsibility_AppearsInGrid`, with its seven Testiny steps;
- the Elementary set was recorded on the mock UI with the new `recording` profile.

Publishing (section 4), the routine and pipeline (section 6), the player page (section 7) and the CLI (section 5) are later phases.

| Commit | Content |
|---|---|
| `3a8cd616` | The runtime: `Recording/`, `RecordingSettings`, `TestScope`, `AutomationSession`, `TestScopeOptions.Record`, the validator and the settings description; the abstractions (`ArtifactKind`, `TestCaseStep`, `ITestCaseStepSource`, `ITestCaseStepSourceProvider`); `AutomationTest.Step`, `Because` and `HideActionsAsync`; the runtime's tests |
| `803183ed` | Testiny: `TestinySteps`, `TestinyStepSource`, `TestinyClient.GetTestCaseAsync`, the provider as a step source provider, the tests |
| `5a5c35e7` | The admin UI tests: ANN-BLK-01 narrated, `testsettings.recording.json` |
| `82f41d7f` | `CLAUDE.md`, the library's readme ("Steps", "Recording mode", the `Recording` section), `automation-tests.md` (the profile, narrating a test) |

| Project | Tests | Passed |
|---|---|---|
| `src/Libraries/Testing/UI.Automation.Runtime/test` | 335, of them 72 new in `Recording/` and 3 new in `SettingsLoaderTests` | 335 |
| `src/Libraries/Testing/UI.Automation.Runtime.TUnit/test` | 38 | 38 |
| `src/Libraries/Testing/UI.Automation.Reporting.Testiny/test` | 115, of them 4 new in `TestinyStepsTests` | 115 |
| `src/Platform/UI.Admin.AutomationTests` (mock UI, `UITESTS_PROFILE=mock,recording`) | the 10 Elementary tests, ANN-BLK-01 among them | 10 |

## What Was Done

### 1. Narration: steps in the test, verifications from the trace (spec section 1)

**`TestScope.StepAsync(title, caseStep, ct)`** (exposed as `Step(int caseStep, string title)` and `Step(string title)` on `AutomationTest`) works as planned:

- It is flat: it ends the step before and starts the next.
- It is a tracing group named by `RecordedStep.Label`, `Step <n> · <title>`, where `n` is the case step, or the step's own position when no case step is given.
- `TestScope.Steps` lists the steps.
- It throws for a case step below 1, and before `BeginAsync`.
- A test without a page (or without a trace) still records its steps, for the report.

**The failing step in the report.** `EndAsync` prefixes the failure's message with the last step: `Step 4 · Click "Create": Boom`. The message reaches the Testiny comment and `results.jsonl`. TUnit's own message of the exception stays as it was.

**`Because(text)` became asynchronous: `await Because("…")`.** The spec showed it synchronous. It writes a marker into the trace, an empty tracing group `Because: …`. The builder gives the sentence to the first verification that starts after the marker. This is exact in the trace's own order, also against a remote browser. Without a trace it does nothing.

**`HideActionsAsync()`** returns a handle that shows the action labels again when disposed. Nested handles are counted. It does nothing outside recording mode. This is the scope helper that phase 0 asked for.

**The step self test** (step numbers against the Testiny cases) is not in this phase. It belongs with the narration of the areas (phase 2).

### 2. The timeline (spec section 2)

The types are in `Runtime/Recording/`:

- **`TraceReader`** reads the `*.trace` entries of `trace.zip` (not `*.network` or `*.stacks`). It pairs `before` and `after` by `callId`, keeps `context-options`, and skips lines that are not JSON. Errors are read in both the new form (`error.message`) and the old (`error.error.message`). The result is `TraceLog` with `TraceCall`s.
- **`TimelineBuilder.Build(log, input, redact)`**:
  - Video time 0 is the end of `Page.screencastStart`, as the spike found. There is no `OnFrame`.
  - The duration runs to `Page.screencastStop`.
  - The steps are the tracing groups that are not `Because:` markers, zipped in order with the scope's `RecordedStep`s.
  - An event belongs to the step whose group is among its parents (`parentId`).
  - Events of no step are the timeline's `Events`.
  - The last step of a test that did not pass is `Failed`.
  - It is null without a traced `screencastStart`.
- **`CallText`** (into `CallDescription`) keeps, besides the actions and verifications the spec listed:
  - more actions: double-click, tap, hover, uncheck, upload, drag, and the keyboard;
  - verifications of every Playwright expression, with negated forms ("is not visible", "does not contain"), counts ("has no matches"), regular expressions (`/…/`) and empty values ("is empty").
  - The assertion's name comes from the .NET title (`Expect "ToHaveTextAsync"` gives `toHaveText`).
  - A navigation shows its address without the query and fragment, because the mock scenario and a sign-in's codes are there.
- **`SelectorText`** writes the targets: roles with their names, labels, texts, test ids, placeholders, alt texts and titles.
  - Beyond the spec: filters attach to the part before them, e.g. `(first)`, `(last)`, `(#n)`, `(visible)`, and the nested selectors of `internal:or`, `internal:and`, `internal:has` and `internal:has-not` ("button "Reload the catalog" or heading "The catalog could not be loaded"").
  - The first recording of the real UI showed why: the page objects use `Or` and `Has` a lot.
  - A `Locator.Describe` description replaces what comes before it.
- **Redaction.** Values, expected texts, targets, texts, errors and the case's expected results pass through the scope's `Redact`. Fills into a field whose selector names a password are `***`. Targets are redacted too, which the spec did not plan: a locator can be built from a value the test typed.
- **The model.** `RecordingTimeline` and its records serialize through `TimelineJsonContext`: web names, indented, nulls left out. The shape is the spec's. `test.sourceHash` exists but stays null until phase 3. `video.size` is the asked frame size.

### 3. Recording mode in the framework (spec section 3)

**The `Recording` section** (`RecordingSettings`) differs from the spec's table:

- `Width` and `Height` replace `Size`.
- `ActionPosition` is a setting.
- `MinCaptionMs` is a setting; it was a rule of the renderer.
- `ChapterDurationMs` became `1200`, `+30` per character and at most `4000`, instead of 1800, 40 and 5000. With the spec's values, the cards of the pilot's long expected results lasted 5 s each and the video 45.6 s; with these it is 38.6–42.6 s.
- `Recording:SlowMoMs` was dropped: the profile sets `Browser:SlowMoMs`, which already exists.
- `Tests` and `Publish` wait for phase 3.

The validator:

- refuses `Recording:Enabled` with a provider other than `Local`;
- checks the ranges of the values while the section is on;
- warns that `Execution:Video` is not used.

`Describe()` lists the section, so the log shows it.

**`TestScope` in recording mode** follows the order that phase 0 confirmed:

1. Tracing always, with `Screenshots = false`.
2. The page.
3. `Screencast.StartAsync` to `recording.webm` (`Width`×`Height`, `Quality`).
4. `ShowActionsAsync` (pointer cursor, `ActionPosition`, `ActionDurationMs`).

**A test that signs in itself gets no action labels.** That is a leased user, `SignedIn` false, and a sign-in flow.

**The chapter card is the pause** (`ShowChapterAsync` blocks for its `Duration`), with `Expected: …` when the case step has one.

**Each step.** `StepAsync` holds `StepHoldMs` before it ends the step before.

**At the end**, before the screenshot:

1. Hold the last frame (`EndHoldMs`).
2. End the last step's group.
3. Stop the screencast, then list `recording.webm` as the test's `Video`.
4. Stop the trace into the artifacts folder.
5. Build the timeline and write the four files.
6. Delete `trace.zip` unless `Execution:Trace` keeps it.

A recording without a trace or a screencast start logs a warning and writes no timeline.

**`TestScopeOptions.Record` (new)** is false for a scope that is not a test of its own. The target check sets it, so it is not recorded; the first pilot run had recorded it.

**`AutomationSession.CaseSteps`** is the session's `TestCaseStepCatalog`, created in recording mode only:

- It takes every reporter provider that is also an `ITestCaseStepSourceProvider` and whose `Reporting:<System>` section exists, whether reporting is on or not.
- It reads each case once and caches it.
- A source that cannot be created, or a case that cannot be read, gives a warning and no expected results. It never fails a test.

**The renderers** (`CaptionWriter`) work like this:

- **Verification captions start when the check was decided** (the end of the `Frame.expect` call), not when it started. A wait of several seconds for a grid would otherwise caption "✔ grid is visible" before the grid shows.
- **At most three captions show at once**; a burst waits for a free line instead of being cut short.
- **The step is the top cue** for the whole step (`line:0 align:center`).
- **Cue texts are escaped** (`&`, `<`, `>`), and `-->` becomes `→`.
- **The SRT snaps boundaries closer than 100 ms**, the problem the spike found, and merges equal neighbours.
- **`chapters.vtt`** has one cue per step.

**MIME types.** `.vtt` is `text/vtt`, `.srt` is `application/x-subrip`.

### 4. Testiny: the steps of a case (spec sections 1 and 2)

**The Testiny API** (checked read-only on TC-2) gives a STEPS case's steps through `POST testcase/find` with `omitLargeValues: false`. They are a Slate document in `content_text`: a table with a row per step and two cells, the action and the expected result, as paragraphs of text leaves. `steps_text` and `expected_result_text` are empty for such a case.

**What was added:**

- `TestinyClient.GetTestCaseAsync(projectId, id)` and `TestinyFindRequest.OmitLargeValues`.
- `TestinySteps.Parse`:
  - The first table gives one step per row that is not empty. Paragraphs are joined by a new line. Marks such as inline code lose their marks, keeping their text.
  - A TEXT case is one step.
  - Text that is not Slate is plain text.
- `TestinyStepSource` reads one project's cases; ids that are not Testiny ids have no steps.
- `TestinyReporterProvider.CreateStepSource` validates the section as `Create` does, and uses the `IHttpClientFactory` client when there is one.

On the pilot, the cards showed the expected results of TC-2's seven steps. One example: "Expected: The grid "Annotations" (phone: the list "Annotations") and the box "Filter annotations" are shown".

### 5. The pilot on the admin UI

**ANN-BLK-01 is narrated**: `await Step(n, "…")` before each of the seven Testiny steps, with `Because("the result replaces the form")` and `Because("no toast is shown")`.

**`testsettings.recording.json`** contains:

- `Browser:SlowMoMs` 300;
- `Execution:Video` `Off`, `Trace` `OnFailure`;
- `Recording:Enabled` and the frame size;
- `Reporting:Testiny:BaseUrl` and `ProjectId` 1, for the expected results, with the API key of the user secrets. Reporting itself stays off.

The Elementary set, recorded on the mock UI (`npm run dev:mock`) with `UITESTS_PROFILE=mock,recording`:

| Test | Video | Size | Bitrate |
|---|---|---|---|
| `Settings_OpenAsAdministrator_ShowsEverySection` | 3.9 s | 0.14 MB | 297 kb/s |
| `SignIn_ShowsOrganizations` | 5.7 s | 0.16 MB | 223 kb/s |
| `Monitor_SwitchTabs_ShowsUsageAndAudit` | 9.8 s | 0.53 MB | 427 kb/s |
| `KeyValues_CreateAndRead` | 10.4 s | 0.95 MB | 734 kb/s |
| `Project_Create_OpensSettings` | 10.8 s | 0.92 MB | 682 kb/s |
| `Navigation_MobileMenu_OpensPages` | 11.4 s | 1.19 MB | 837 kb/s |
| `Graph_FocusOnCreatedTree_OpensNodeByKeyboard` | 16.9 s | 1.61 MB | 759 kb/s |
| `Schemas_CreateAnnotationSchema_ListsVersionOne` | 21.0 s | 1.75 MB | 664 kb/s |
| `Configurations_SetDocument_EffectiveShowsIt` | 23.1 s | 1.96 MB | 678 kb/s |
| `Annotations_CreateResponsibility_AppearsInGrid` (narrated, 7 steps) | 42.6 s | 4.24 MB | 796 kb/s |

**What this shows:**

- **The tests that are not narrated still get a timeline.** Their events have no step (the timeline's `Events`), and their captions show the verifications.
- **The narrated pilot is larger than the estimate**: about 40 s and 4 MB instead of 30 s and 1.9 MB. Chapter cards are not as cheap as expected, about 800 kb/s. The whole library of narrated cases would be about 1 GB, at the top of the range that was accepted, and well within the quota.

### 6. What the pilot showed for the next phases

- **Phase 2 (narration).** Some generated targets read badly, e.g. the bulk create result is `text /^(Created \d|No annotations were created)/ or dialog "Bulk create annotations" › alert (first) (first)`. Page objects should describe such locators (`Locator.Describe("the result")`). The step self test belongs there too.
- **Phase 3 (publishing).** The decision of 2026-12-02 after phase 0 holds: Testiny keeps every recording a case gets (the API key cannot delete them). So each set's titles carry the date, and the newest is the reference. `Recording:Tests`, `Recording:Publish` and `test.sourceHash` come with the publisher and the recording script.
- **Phase 4 (player page).** Chromium's native player draws the captions large enough to cover much of a 1280×800 frame. The page should style `::cue` smaller, and build its own chapter list (`chapters.vtt` has no native menu).
