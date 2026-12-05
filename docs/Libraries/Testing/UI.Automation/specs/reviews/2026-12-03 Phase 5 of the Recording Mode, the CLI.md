# Phase 5 of the Recording Mode: Terminal Recordings of the CLI Tests

Linear: [424-375](https://linear.app/424fun/issue/424-375/ui-automation-recording-mode-with-narrated-test-videos-webvtt-steps).

## Overview

Phase 5 is the CLI row of section 10 of [Recording Mode with Narrated Test Videos](../2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md), with section 5 as its plan:

- **The same steps and timeline** for `Cli.AutomationTests` as for the admin UI tests.
- **Media:** an asciicast `recording.cast` and a `recording.webm` rendered from it.
- **Captions** from the assertions on `SformResult` and from a `Verify` helper.
- **Publishing** to the cases of project `2SC`, with a pipeline.

This review covers the terminal recording in the runtime library, the hooks in the CLI tests, the recording profile and the first narrated CLI test, and the pipeline.

It builds on [phase 4](2026-12-03%20Phase%204%20of%20the%20Recording%20Mode,%20the%20Player.md) (PR #240); the branch `feat/424-375-cli` starts from it.

| Commit | Content |
|---|---|
| `8073513e` | The runtime: `Recording/Terminal/` (`TerminalRecorder`, `TerminalComposer`, `AsciicastWriter`, `TerminalTimeline`, `TerminalRenderer` with the embedded `terminal.html`, the records), `Recording:Terminal` (`TerminalRecordingSettings`, validated), `TestScope.Terminal` and its end; `recording.cast` published by Testiny (`.cast`, `application/x-asciicast`); tests |
| `9fed7bc8` | The CLI tests: `SformRunnerOptions.Finished` and `Verified`, `SformResult`'s assertions as verifications, `CliTest` feeding the scope's terminal, the implicit sign-ins left out, `Verify`; `RecordingSelfTests` and the explicit `TerminalRecordingDemo` |
| `69b5ac8c` | `testsettings.recording.json` of the CLI tests, the narration of GEN-CLI-02, the `record` input of `Platform.Cli.AutomationTests.yml`, and `Platform.Cli.Recordings.yml` |
| `119bc989` | Docs: the library's readme ("Terminal recordings", `Recording:Terminal`), `automation-tests.md` of the CLI tests ("Record a test"), `docs/github/workflows.md`, `CLAUDE.md` |

| Run | Result |
|---|---|
| `src/Libraries/Testing/UI.Automation.Runtime/test` | 353 passed (7 new) |
| `src/Libraries/Testing/UI.Automation.Reporting.Testiny/test` | 128 passed |
| CLI self tests (`--treenode-filter "/**[Category=SelfTest]"`) and coverage checks | 84 and 9 passed (3 new: `RecordingSelfTests`) |
| `TerminalRecordingDemo` on Windows (the local Chromium of Playwright 1.63) | An 11.4 s video of 1.1 MB, a 3 KB cast, the timeline and captions, for three steps of the real sform: `--version`, `--help`, `storytelr` |
| The demo's video in Chromium 1.63 (the Playwright image), played and sought through a `blob:` URL as the player loads it | The typed command, the output, the step's caption at the top and the verification's at the bottom; seeking to 9.8 s shows step 3 |

## What Was Done

### 1. The terminal in the runtime (spec section 5)

**Recording.** A recorded scope without a browser (`TestScopeOptions.Browser` false, `Recording:Enabled`, `Record`) has `TestScope.Terminal`, a `TerminalRecorder`:

- `Run(TerminalRun)` takes a finished run: the command line, its `TerminalLine`s (plain text with the time since the command started), its exit code and duration.
- `Verification(sentence, passed, error)` takes a check.
- `Step` is the start of a step; `StepAsync` marks it, and looks up the case step's expected result as for a page (`IsRecording` is true for a terminal too).

**Composing.** `TerminalComposer` puts the entries on the recording's own clock (`Recording:Terminal`: `LeadMs`, `TypingMs`, `MaxTypingMs`, `CommandPauseMs`, `MaxIdleMs`, `RunPauseMs`, `VerificationMs`):

- A step is an `m` marker.
- A run is the prompt and its command typed character by character (a long command faster, at most `MaxTypingMs`), then its lines with the real gaps cut to `MaxIdleMs`. Its action spans the typing and the output, with `exit <code>` as its value.
- A verification is an event that holds the frame for `VerificationMs`.
- The real waits between the runs do not count.
- The command lines, lines and verifications pass through the scope's `Redact`.

**Writing.**

- `AsciicastWriter` writes `recording.cast`: the asciicast v2 header (size, timestamp, duration, title, env) and one `[seconds, kind, data]` line per event, the text readable (`·`, accents) and quotes and control characters escaped.
- `TerminalTimeline` builds the `RecordingTimeline` from the composition: the scope's steps in the order of the markers, the events per step, the last step of a failed test `Failed`, everything moved by the rendering's offset. The captions, chapters and SRT come from `CaptionWriter` as for a page.

**Rendering.** `TerminalRenderer` renders the composition in the scope's browser, acquired for it from the session's provider (the CLI tests' local Chromium of the device page):

1. A context at `Recording:Width` × `Height` loads the embedded `terminal.html`: a window with the test's name and a screen of `Columns` × `Rows` characters, sized to leave room for the captions above (the step) and below (three verifications).
2. The screencast starts, and the page replays the cast's output events on their clock (`play(events)`).
3. After `EndHoldMs` the screencast stops.

The offset of the replay on the video is measured and added to the timeline.

**Ending.** `TestScope.EndAsync` writes the cast, renders the video and writes the timeline and captions for a terminal that has a run. It does this before the browser is released, then publishes a passing test's set as for a page, with `recording.cast` among its files. Testiny attaches it as `case-<id>-<date>-<commit7>.cast` ("terminal (asciicast)").

**Deviations from the spec.**

- **Rendered in Chromium, not by `agg` and ffmpeg.** Neither is in the Playwright images, and ffmpeg's packages need root, which the CI job (user 1001) does not have. The browser is already there: the CLI tests use it for the device page, and the recording images ship it. The video is then the same VP8 WebM as a page's recording, at the same frame size, through the same screencast.
- **The page draws the lines as plain text.** It is not a terminal emulator (no xterm.js): the runner's lines are plain (`SformLine.Text`, escape sequences removed), and sform runs with `NO_COLOR`. The cast keeps the same plain lines.
- **No `i` (input) events.** The typed command is output, as a terminal shows it. The keys a test sends to a prompt reach the cast through the terminal's echo, in the run's lines.
- **A paced clock, not the real one.** The spec kept the output's real rhythm "capped and paced"; the composition does that per run, and also drops the real time between the runs. A test that waits for the API's cache (`EventuallyAsync`) makes no long video.

### 2. The CLI tests (spec section 5)

- **The runner** gets `Finished` (each finished run, after its secrets were registered) and `Verified`. Every `SformResult` it gives carries `Verified`.
- **The assertions are verifications.** Each assertion of `SformResult` (`ShouldSucceed`, `ShouldExitWith`, `ShouldExitWithAnyOf`, `ShouldFail`, `ShouldContain`, `ShouldNotContain`, `ShouldMatch`, `ShouldNotMatch`, `ShouldHaveLine`) goes through `Check`. Check reports its sentence ("sform succeeded (exit 0)", "the standard output contains \"rst.x\"") and, for a failure, the first line of its message, then throws as before.
- **`CliTest`** feeds the scope's terminal: each run's command line ("sform …"), its lines (both streams in their order, or the terminal's screen), code and duration, and each verification.
- **Implicit sign-ins are left out.** The sign-in a run needs first (`EnsureSignedInFor`) and the renewal of an expired session are not recorded (`UnrecordedAsync`): they are not part of the case. A test that signs in on purpose (`SignInAsync`) is recorded. The device code it shows has expired by the time anyone watches.
- **`Verify(sentence, check)`** records any other check (Shouldly on a run's JSON) and rethrows its failure.
- **Self tests.** `RecordingSelfTests` checks:
  - the runner reports each finished run;
  - the assertions report their sentences, a failure with its first line;
  - a composition of a real run.
- **The demo.** The explicit `TerminalRecordingDemo` records a whole set of the real sform without a target, into `RECORDING_DEMO_OUTPUT`.

**Deviation:** the spec named the helper `Verify` on `SformResult`. The assertions themselves are the verifications, so no test needs to change to get captions; `Verify` is on `CliTest` for the checks that are not assertions of the result.

### 3. The profile and the narration

- **`testsettings.recording.json`** of the CLI tests: `Recording:Enabled`, no chapter cards (the admin UI's choice), and `Reporting:Testiny` with project 2 (`2SC`) for the expected results, titles and links. It is combined with a target profile (`dev,recording`, `ci,recording`).
- **The first narrated area:** General. GEN-CLI-02 (TC-392) came first; then the other 9 cases of the area (`CommandLineTests`, `ContextTests`) were narrated from their Testiny steps. GEN-CLI-03 loops over its 23 commands with a step each, named by the command without its `-p` and `-v`. Then SignIn (14 cases): a device code sign-in is one run, so the steps of its prompt and its approval mark the checks of each, and SGN-DEV-01's check of the prompt became a `Verify`. Then the other eight areas (Account, Annotations, Configurations, KeyValues, Machines, Schemas, SharedCertificates, Templates; 245 cases) at once, one agent per area from the cases' Testiny steps: all 269 tests of a case have their steps, 845 `Step` calls. Where the code does not follow the case one to one, the steps keep the code's order and the checks fall under the step that runs before them:
  - **Several steps in one call.** A device code sign-in, or a check of an earlier step that runs later, falls under a later step.
  - **Steps that cannot be placed.** A few case steps have no call, because placing them would need the code reordered: SGN-ACC 295 step 3, MCH 305 step 5, the audit case 460 steps 5, 16 and 26, and the teardown's revoke of 321.
  - **Loops** number their steps per pass. Cases 425 and 441 run the same steps once per type or option, so their numbers repeat, and 425's go out of order.
  - **Changed lines.** The few changes beyond added lines are loop headers that carry a step number, a moved check in the three schema history tests, a `for` over tuples in 360, and the steps of 448 and 449 in their shared helper.

### 4. The pipeline (spec section 6)

- **`Platform.Cli.AutomationTests.yml`** has a `record` input (also for `workflow_call`). It adds the `recording` profile and sets `Recording:Publish`, `Commit` (`GITHUB_SHA`) and `Branch`. It passes the Testiny key and project of the environment `cli-automation`, and counts the published cases in the job summary. A failed run's artifact has no recordings (`recording.*`, `chapters.vtt`, `timeline.json` removed): the repository is public.
- **`Platform.Cli.Recordings.yml`** runs by hand. It calls the workflow above with `record`, a `filter` (empty for every test) and a `target_url`. Its secrets come from the environment.

**Deviations from the spec.**

- **No local recording script for the CLI, and no selection of changed tests.** The admin UI's `Record-Tests.ps1` records against the mock UI, which any machine can serve. The CLI tests need a deployed API and the pool's passwords, which this machine does not have, and CI does. Publishing therefore runs in the pipeline. A preview runs locally with `UITESTS_PROFILE=dev,recording` and a target.
- **No PR freshness check for the CLI.** The selector and the check of phase 3 read the admin UI's tests; the CLI's would follow with its narration.

### 6. The full log of a terminal recording (asked for after the review)

- **The file.** `recording.log` (`TerminalLog`) is the whole record of a terminal recording as text, on the real clock, unlike the cast:
  - each step;
  - each command with its working directory and the names of its variables;
  - what the test sent and every line of output, each with its time since the command started and its stream (`out`, `err`, `tty`, `in`; a key as `[Down]`, Enter as `⏎`, Ctrl+C as `^C`);
  - the exit code and duration;
  - each verification, with the first line of its failure.
- **Redaction and publishing.** Everything passes through the scope's `Redact`. The file is written next to the cast and published to the Testiny case as `case-<id>-<date>-<commit7>.log` ("log", `text/plain`).
- **The runtime.** `TerminalRun` gains `Input`, `WorkingDirectory` and `Variables`, and `TerminalLine` gains `Stream`.
- **The CLI tests.**
  - `SformProcess` records what a test sends (`SformResult.Inputs`, `SformInput`): text as sent, a key by name.
  - The runner sets `SformResult.VariableNames`.
  - The log lists `SformVariableNames` only (`SFORM_*`, `STORYTELLER_*`, `GITHUB_*`, `VISUAL`, `EDITOR`); the machine's whitelist would drown them.
- **The player.** A **Log** tab next to the steps shows a set's `.log`; the picker takes `.log`.
- **Tests.**
  - `TerminalLogTests` checks the whole format with redaction.
  - `RecordingSelfTests.Runner_RecordsWhatTheTestSent_AndTheVariableNames` checks the recorded input and variable names.
  - The scope's tests list `recording.log` among the published files.
  - The player tests check the `.log` names.
  - A Chromium check of the Log tab used the demo set.

### 5. Docs

- **The library's readme.** "Terminal recordings": the recorder, the clock, the rendering, the files. The `Recording:Terminal` keys, `recording.cast` among the artifacts, and the cast in "Publishing".
- **`docs/Platform/Cli.AutomationTests/automation-tests.md`, "Record a test":** what a test gives, the local preview, the demo, publishing.
- **`docs/github/workflows.md` and `CLAUDE.md`:** the `record` input and `Platform.Cli.Recordings`.

## Left for Later

- **The first published CLI recordings.** Run `Platform.Cli.Recordings` from `main` after the merge (or the CLI workflow with `record`), with the environment `cli-automation`. No recording of a real 2SC case was made here, for want of a target and the pool's passwords on this machine.
- **The narration of the other CLI tests**, and a selection and freshness check for the CLI as in phase 3.
- **Phase 6**, the AI QA review.
