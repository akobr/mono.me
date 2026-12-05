# Phase 3 of the Recording Mode: Publishing and the Routine

Linear: [424-375](https://linear.app/424fun/issue/424-375/ui-automation-recording-mode-with-narrated-test-videos-webvtt-steps).

## Overview

Phase 3 is the publishing row of section 10 of [Recording Mode with Narrated Test Videos](../2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md). It covers:

- `TestinyRecordingPublisher` and the client's new methods;
- `RecordingSelector` with `sourceHash`;
- the recording script with its container, checks, targets and report;
- `Platform.UI.Admin.Recordings.yml` for the full refresh;
- the PR routine in `CLAUDE.md` and the docs;
- the safety-net check, which only warns.

A recording now goes from a test to its Testiny case in one command. The first reference set is on TC-2 (ANN-BLK-01), published by the script from this branch.

It builds on [phase 2](2026-12-03%20Phase%202%20of%20the%20Recording%20Mode,%20Annotations.md) (PR #238). The branch `feat/424-375-publishing` starts from it.

| Commit | Content |
|---|---|
| `b53be5da` | The runtime: `Recording:Tests`, `Publish`, `Commit`, `Branch`, `PullRequest`; `RecordingSelection`, `RecordingPublisherFactory`, `ITestRecordingPublisher(Provider)`, `RecordingSubmission`, `RecordingPublication`; publishing in `TestScope`, `recordings.jsonl` in `AutomationSession`, the selection in `AutomationTest`; tests |
| `b96f0137` | Testiny: `UploadCaseAttachmentAsync`, `FindBlobsAsync`, `DownloadBlobTextAsync`, `TestinyRecordingPublisher`, the provider as a publisher provider; tests |
| `d6bd8b94` | The admin project: `RecordingSelector` and the source hash in `TestNarration`, `RecordingSelectionUpdate`, `RecordingFreshnessCheck`, `scripts/Record-Tests.ps1`, `.recordings/` in `.gitignore` |
| `575002a6` | `Platform.UI.Admin.Recordings.yml` and `Platform.UI.Admin.Recordings-check.yml` |
| `881cfffa` | Docs: the library's readme, `automation-tests.md` ("Record a test"), `docs/github/workflows.md`, `CLAUDE.md` |
| `d05f2053` | The pull request and the OS in the timeline's run, `-PullRequest` in the script |

| Run | Result |
|---|---|
| `src/Libraries/Testing/UI.Automation.Runtime/test` | 344 passed |
| `src/Libraries/Testing/UI.Automation.Reporting.Testiny/test` | 121 passed (6 new) |
| `--treenode-filter "/**[Category=Narration]"` (no target) | 6 passed (3 new: the selector) |
| `Record-Tests.ps1 -Selection Cases -Cases 2` on Windows (containers) | ANN-BLK-01 passed and published to TC-2: `case-2-20261203-d6bd8b9.{vtt,chapters.vtt,srt,timeline.json,webm}`, about 51 s for the test run |
| The same with `-InImage -Preview` in `mcr.microsoft.com/playwright/dotnet:v1.63.0-noble` with a full clone, against the mock UI container (the pipeline's path) | Passed, exit 0 |
| `RecordingFreshnessCheck` with `RECORDING_BASE=69a680548~1` (the commit before the pilot narration) | 147 changed tests, 146 warnings; none for TC-2, whose newest recording has the source hash of the test as it is |

## What Was Done

### 1. Publishing in the framework (spec section 4)

**The contract (Abstractions).**

- `ITestRecordingPublisher` has `System` and `PublishAsync(RecordingSubmission, CancellationToken)`. It returns one `RecordingPublication` per case: system, case, title, files, and `AlreadyPublished`.
- `ITestRecordingPublisherProvider` creates a publisher from its `Reporting:<System>` section, like `ITestCaseStepSourceProvider` in phase 1.
- `RecordingSubmission` carries the test, the commit, the time and the artifacts.

**The runtime.**

- **Settings.** `Recording:Publish` publishes, and `Recording:Commit`, `Branch` and `PullRequest` say what the recordings are of. `Publish` without `Commit` is a settings error, so a published set always names its commit.
- **Publishers.** `RecordingPublisherFactory` takes every reporter provider that also implements `ITestRecordingPublisherProvider` and whose section is configured. With `Publish` and no such provider, the session does not start.
- **When it publishes.** `TestScope.EndAsync` publishes after the timeline of a test that **passed** is written. It sends `recording.webm`, the subtitles (`recording.vtt`, `chapters.vtt`, `recording.srt`) and `timeline.json`, never the trace or the console log. A failed or skipped test publishes nothing. A publisher that fails is logged and does not stop the others or fail the test; the script then reports the case as not published.
- **The log.** `AutomationSession.LogPublications` appends one JSON line per published case to `recordings.jsonl` in the run's folder. The script reads it for its report.
- **The selection.** `Recording:Tests` names a `recording-selection.json`, read by `RecordingSelection`. `AutomationTest.SkipWhenAsked` skips every test that is not in it ("Not selected for recording (Recording:Tests)."). An entry marked `phone` is taken by a phone session only. The entry's `sourceHash` goes into `timeline.json` (`test.sourceHash`).
- **The timeline's run** gained `pullRequest` and `os`, in `d05f2053`.

**Testiny.**

- `TestinyClient` gained three methods:
  - `UploadCaseAttachmentAsync`: `POST testcase/upload-attachment/{id}` with the title, file name and MIME type;
  - `FindBlobsAsync`: `POST blob/find` filtered by project and by a `like` pattern of the file name, newest first;
  - `DownloadBlobTextAsync`: `GET blob/raw/{id}/{blobId}`.
- `TestinyRecordingPublisher` attaches the set to each Testiny case of the test. It skips cases of other systems.

**Deviations from the spec.**

- **"Replace, never add" became "every set stays".** The spike showed that the API key cannot delete a blob (`blob_no_modify`). The decision taken after phase 0 was to let the sets pile up, with the date in each title. A set is named `case-<id>-<yyyyMMdd>-<commit7>`:
  - The video, captions and SRT share the base name, so a desktop player pairs them after a download.
  - The titles read `Recording <date> <commit7> · <kind>`.
  - The video goes last, so a set whose video is there is complete. A set of the same day and commit whose video exists is not uploaded again (`AlreadyPublished`), so a rerun costs nothing.
  - `DeleteBlobsAsync` and `ListCaseAttachmentsAsync` are not needed.
- **No "older commit" guard.** The spec planned one with `git merge-base --is-ancestor`. With sets piling up, nothing is overwritten, and the newest set (by blob id) is the reference. An older commit recorded later becomes the newest; the freshness check then warns if its source differs.
- **The checks of a clean tree and a pushed commit are in the script, not in the publisher.** The framework only requires `Recording:Commit`. The script owns the git checks, so the library does not run git.
- **Size.** A file over `Reporting:Testiny:MaxAttachmentBytes` (25 MB by default, the limit of the reporter's attachments) is left out of the set.
- **No machine name in the timeline.** The timeline records the OS (`RuntimeInformation.OSDescription`). A recording from the container reads as Linux, which shows whether it came from the image. The machine name of a laptop is not uploaded.

### 2. The selection: `RecordingSelector` with `sourceHash` (spec section 6, step 1)

`Narration/RecordingSelector.cs` in the admin project reads the tests through Roslyn, as `TestNarration` does for the narration checks.

- **The source hash.** `TestNarration.HashOf` is the SHA-256 of a method's tokens joined by spaces (attributes included). Comments and layout do not change it, a renamed variable does.
- **Each test** also carries `Phone` (`[PhoneOnly]` on the method or its class) and the identifiers it uses.
- **`Changed(base)`:**
  1. takes the merge base with `HEAD`;
  2. lists the changed files (`git diff --name-only`) and the untracked ones;
  3. compares the tests in changed files under `Tests/` by hash: "new test", "test changed";
  4. for other changed C# files of the project (except `Narration/`), compares their members by hash and selects the tests whose identifiers use a changed member's name ("uses FilterCount").
- **`All()`, `Cases(ids)` and `Area(folder)`** select from the source as it is.
- **Only tests with a case** are selected; maintenance tests have no case to publish to.
- **Explicit tools.** `RecordingSelectionUpdate` writes `recording-selection.json` from `RECORDING_*` variables. `RecordingFreshnessCheck` is the PR check. Both are `[Explicit]`, so a plain run skips them.

**Deviations from the spec.**

- **Matching by name over-selects.** A changed member is matched by name across the project, not by symbol. A change to a common member such as `Root` selects every test that uses some `Root`: against `origin/main`, this branch selects 147 tests. The script therefore stops above `-MaxTests 25` unless `-Force`. A semantic model would need the whole compilation; the name match never misses a test.
- **The split by target is desktop or phone only.** Every automated case is of mode `B` (mock and deployed) or `M` (mock only) in `test-cases.md`, so every case runs on the mock and there are no deployed or pending lists. In the cases' table `P` means a disposable project, not the real sign-in that the spec assumed, and those cases run on the mock too.

### 3. The recording script (spec section 6, steps 2–6)

`src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1`, PowerShell 7.2+:

1. **Checks**, when publishing:
   - a clean working tree (not with `-InImage`, the pipeline's checkout);
   - the commit on a remote branch;
   - the Testiny key from `UITESTS_Reporting__Testiny__ApiKey` or the user secrets. It is passed to the container by name (`-e NAME`), never printed.
2. **Selection.** It builds the project and runs `RecordingSelectionUpdate`. `-Selection Changed` (the default, against `-Base origin/main`), `All`, `Cases -Cases …` or `Area -Area …`. More than `-MaxTests` (25) tests need `-Force`.
3. **The mock UI in a container.**
   - It builds the tests for Linux (`-p:PlaywrightPlatform=linux-x64`, into the run folder).
   - In `mcr.microsoft.com/playwright:v1.63.0-noble` it copies the SDK and the admin UI from the working tree, runs `npm ci` and `build:e2e` (dataset `default`) and serves the build on `127.0.0.1:4174`.
   - The npm cache is a named volume (`recording-npm-cache`), so the second run is quicker.
4. **The tests in `mcr.microsoft.com/playwright/dotnet:v1.63.0-noble`**, with `--network container:<ui>`.
   - The UI is on `localhost`, where MSW's service worker runs; a browser refuses a service worker on a host name that is not secure.
   - It runs one pass per layout: `mock,recording`, and `mock,mobile,recording` for the `[PhoneOnly]` tests.
   - `Recording:Commit`, `Branch` and `PullRequest` come from git and from `gh pr view` (or `-PullRequest`).
5. **Report.** A Markdown table of test, case, outcome and published title, from `results.jsonl` and `recordings.jsonl`. It goes to `report.md`, to the console and to `GITHUB_STEP_SUMMARY` in a job. The script exits 1 when a selected test did not pass or a set was not published.

The run folder is `.recordings/<time>/`, ignored by git. `-Preview` records without publishing (uncommitted work allowed). `-NoContainer` runs on the host against a mock UI that is already served, as a preview only.

**Deviations from the spec.**

- **The script builds and copies; it does not mount the repository into the test container.** The Windows build of the working tree cannot run in the Linux image: its `obj/` has Windows paths and Playwright's Windows driver. The tests are therefore built for `linux-x64` on the host and mounted read-only. The admin UI's sources are copied with `tar`, without `node_modules`, `dist`, `bin` and `obj`.
- **The report has no Testiny link, duration or step counts.** It lists the cases with the set's title, which names the date and the commit. The case is one search away in Testiny.

### 4. The pipeline and the PR check (spec section 6)

**`Platform.UI.Admin.Recordings.yml`** (by hand, `workflow_dispatch`):

- **Inputs:** `selection` (`all` by default, `cases`, `area`, `changed`), `cases`, `area` and `base`.
- **The job** runs in the Playwright .NET image as user 1001, like `Platform.UI.Admin.AutomationTests.yml`. It checks that the image matches the pinned Playwright, builds and serves the mock UI in the job, and runs the script with `-InImage -Force`.
- **The key** comes from the environment `ui-admin-automation`, given to the record step only. That environment is restricted to `main`, so the pipeline runs from `main`.
- **No artifact.** The repository is public; the job summary lists the cases.
- **Spec inputs dropped:** `ref`, because `workflow_dispatch` picks the branch, and `include_deployed`, because there are no deployed cases.

**`Platform.UI.Admin.Recordings-check.yml`** (pull requests that touch `Tests/**`, `Pages/**` or `PlatformTest*.cs`):

- It builds the project and runs `RecordingFreshnessCheck` against `origin/<base>`.
- For each case of a changed test, it reads the newest `case-<id>-%.timeline.json` on Testiny and compares its `test.sourceHash` with the test's hash.
- A missing or older set is a `::warning` on the test's line that names the script, and it goes to the job summary. The job is `continue-on-error`.
- **Deviation:** a workflow of its own, not a job in an existing PR workflow, because it needs an environment with a Testiny key. `ui-admin-automation` is restricted to `main`. The check therefore uses a new environment, `test.42.Platform.UI.Admin.Recordings`, open to every branch, with a key that may only read. Without the key (the environment not set up, or a fork), the check passes with a notice.

### 5. The routine and the docs (spec sections 6 and 8)

- **`CLAUDE.md`.** The row of `UI.Admin.AutomationTests` states the routine: a pull request that adds or changes an automated test, or a page object the tests use, narrates it, pushes, runs the script after its last change to the tests, and puts the script's table in its description. The CI list names both workflows.
- **`docs/Platform/UI.Admin.AutomationTests/automation-tests.md`, "Record a test".** What the script does, the commands, the routine, the full refresh and how to watch a set in Testiny or in a desktop player.
- **The library's readme.** The keys `Tests`, `Publish`, `Commit`, `Branch` and `PullRequest`, the timeline's run, and "Publishing" with the names, titles, deduplication and size limit of the Testiny sets.
- **`docs/github/workflows.md`.** The pipeline among the runs by hand, and the check in a new section for pull requests.

## Left for Later

- **The environment `test.42.Platform.UI.Admin.Recordings`** with a read-only Testiny key (`UITESTS_TESTINY_API_KEY`, and `UITESTS_TESTINY_PROJECT_ID` as a variable when it differs from the profile's). Until it exists, the check passes with a notice.
- **The pipeline's first run** from `main`, after the merge. Its path was run locally in the same image (section "Run" above), but not on GitHub.
- **Phase 4**, the player page; **phase 5**, the CLI; **phase 6**, the AI QA review; and the narration of the nine other areas, one per PR.
