# Checked recording uploads, the player without a project list, and input models of three admin tests

Linear: [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed) (a follow-up of pull request #274).

## Problem

The first full recording of the admin suite after the merge of #274 and the first local use of the player with Testiny showed two faults, and the suite does not use its new input models yet.

1. **A lost answer fails a publication.** The run [51473727396](https://github.com/akobr/mono.me/actions/runs/51473727396) (`Admin UI recordings (all)`, commit `3e91e2510`) passed all 249 cases and still ended red. Two of its uploads to Testiny got no answer within 30 seconds: `review.json` of TC-203 and the video of TC-65. The publisher took both as failures and stopped there. Testiny had stored both files within the first second of the request:

   | File | Stored by Testiny (`created_at`) | Given up by the publisher |
   |---|---|---|
   | `case-203-20261224-3e91e25.review.json` | 01:03:30.497Z | 01:04:00.4Z |
   | `case-65-20261224-3e91e25.webm` | 01:14:59.315Z | 01:15:29.09Z |

   So TC-65 was reported as failed with a complete set, and TC-203 has no video, because the publisher never tried to upload it.
2. **The player hides Testiny.** With an API key that is restricted to one project, the panel "Open from Testiny" of the recording player does not show, and nothing says why.
3. **No admin test has an input model of its own.** The suite can run JSON models since #274, but its tests keep their data in the code: a generated key here, a document in a helper there. The recording's Model tab shows the names a run generated, and no declared data.

## Current State

- `src/Libraries/Testing/UI.Automation.Reporting.Testiny/src/TestinyRecordingPublisher.cs`, `PublishCaseAsync`: looks for the set's files (`FindBlobsAsync`), uploads those that are missing in the order of `RecordingSetFiles`, the video last, and returns at the first exception with `<file>: <message>`. It never retries.
- `Api/TestinyTransientException.cs` already tells what may be tried again, and with `MayHaveBeenApplied` whether Testiny may have done the work although its answer was lost (a timeout, a network failure after the connection was made, a 5xx other than 503). The reporter of test runs uses it: it never sends the creation of a run blindly again. Testiny's API key cannot delete an attachment, so a blind retry of an upload would leave a second file of the same name for good.
- `docs/42for.net/tools/recording-player-server.mjs`, `GET /testiny/status`: `POST project/find {}`. The page's `startSource` (`public/tools/recording-player/player.js`) catches every error of it and leaves the panel hidden, as if there were no helper.
- Testiny's answers to a key that is restricted to project 1, in an account that has a project 2:

  | Request | Answer |
  |---|---|
  | `POST project/find {}` | 403, because project 2 may not be read |
  | `POST project/find {"ids":[1]}`, `GET project/1` | 200 |
  | `GET project/2` | 403 |
  | `GET project/3` (does not exist) | 404 |

- `Reporting:Testiny:ProjectId` of the admin suite is committed in `testsettings.reporting-testiny.json` and `testsettings.recording.json`, the project of the recordings.
- The scenario models are described in chapter 10 of the guide; the CLI's `SchemaRestoreTests` is their only user. `UI.Admin.AutomationTests.csproj` embeds `Tests\**\*.json`, and the suite's narration checks, case snapshot, recording selector and freshness check read variants.

## Proposed Changes

### 1. The publisher checks a lost upload, and sends again only what did not arrive

In `TestinyRecordingPublisher`:

- A file gets up to three attempts. After a `TestinyTransientException`:
  - with `MayHaveBeenApplied`, the publisher looks the file up by its exact name, a few times with a short pause. When it is there, the file is uploaded, and the set goes on. When it is not, the publisher waits and sends it again;
  - without it (429, 408, 503, a connection that never opened), Testiny did nothing: the publisher waits and sends again;
  - the wait grows with each attempt and is at least the `RetryAfter` of the answer.
- When the look-up itself fails, the publisher does not know whether the file is there. It never sends the file blindly: the look-up is tried again, and when it stays unanswered, the file is an error that says so.
- Another refusal (`TestinyApiException`: 400, 401, 403, 404, 413) fails at once, as today.
- The first look-up of the set is a read, so it is retried on every transient failure.
- What stays: the video goes last, and a file that finally fails ends its set, because the video marks a set as complete.
- Each attempt opens the file again (the client disposes the content). The pauses go through a `TimeProvider`, an optional parameter of the constructor, so the tests do not wait.
- The number of attempts and the pauses are constants of the publisher, not settings.

### 2. The player falls back to the configured project

In the helper:

- `GET /testiny/status` asks for every project, as today. Only when Testiny refuses that with 403, it reads the projects it was told of, one by one, and lists those it may read.
- The projects it was told of are, in this order: `--project <id>[,<id>…]`, `TESTINY_PROJECT_ID`, `Reporting:Testiny:ProjectId` in the user secrets of `--secrets-project`, and the same key in the committed `testsettings*.json` of that project.
- With a key that may list the projects, nothing changes: every project is listed.
- When no project can be read, the answer is an error with the reason and what to do about it. The key is never part of an answer.

In the page: when the helper runs and Testiny cannot be read, the panel shows with the reason in its status line, instead of staying hidden. Without a helper the panel stays hidden, as today.

### 3. Three admin tests take their data from an input model

Three of the six longest tests of the admin suite, the ones with the most data, in three areas:

| Case | Test | Data in the model |
|---|---|---|
| ANN-DET-04 (177) | `AnnotationDetailTests.AnnotationDetail_Lineage_LinksAncestorsAndDescendants` | The unit of execution and the five other executions it creates |
| MOD-SCH-07 (105) | `ModelingSchemaTests.Schemas_VersionsAndDelete_KeepHistoryToRestore` | The annotation and the two versions of its schema |
| KV-IEX-04 (193) | `KeyValueImportExportTests.KeyValues_ImportReplaceUnderPrefix_UndoRestores` | The pair outside the prefix, the two imported documents, the prefix of the replace, the kept and the dropped pair |

- Each class gets its `<Class>.json` with one variant of the method, a record for its model next to the tests, and a data source with `JsonModels.Read`. The other tests of the classes stay as they are.
- The model names what a run generates by the letters of the case: `uxe.<s>.<r>.<c1>.<u>`, `<rst>`, `<prefix>.keep`. The test names the generated parts with `Placeholders.Set` and fills the model once. So the output model reads like the case, too.
- The method keeps its `[TestCase]`, so the case link stays where every other test of the suite has it; a variant with a case of its own can come later with `$case`.
- A model holds data, not expectations (decision 11 of [the plan](../tholistic-plan.md#decisions)). What the product should show stays in the steps, computed from the model's data where it follows from them (a value, a count), and literal where it is a text of the product.
- The steps and their narration do not change.

What changes with a variant: the test's name (`…(six-executions)`), so its id, its seed and its artifact folder; and the name of its recording set (`case-177-<day>-<commit>-six_executions`), so its first recording has no base for the output diff.

`Narration/case-steps.json` and `test-cases.md` name the variants, and the guide's chapter 10 gets a section on a single test with a model, with one of the three as its example.

### 4. Tests and evidence

- Unit tests of the publisher against the fake Testiny: a lost answer whose file arrived (one upload), one whose file did not (two uploads, one file), a look-up that fails, a refusal before the work, the last attempt, a `RetryAfter`, and the set that goes on after a recovered file.
- Node tests of the helper with a fake Testiny (the list, the fallback, its sources, no readable project, no key in any answer) and of the page's panel.
- The three tests on the mock build of the admin UI, on the desktop and on the phone layout, and their recordings by the routine of the suite.
