# Checked uploads, the player's fallback and three input models

Linear: [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed).

## Overview

This review covers the whole [spec of 2026-12-25](../2026-12-25%20Checked%20Recording%20Uploads,%20the%20Player%20Without%20a%20Project%20List%20and%20Input%20Models%20of%20Three%20Admin%20Tests.md), a follow-up of pull request #274: the publisher of recordings checks an upload whose answer was lost, the recording player opens Testiny with a key that may not list the projects, and three long tests of the admin suite take their data from an input model.

## What Was Done

### 1. The publisher checks a lost upload

`TestinyRecordingPublisher` (`src/Libraries/Testing/UI.Automation.Reporting.Testiny/src/`):

- **Look first, then send.** After a failure that may have lost only the answer (`TestinyTransientException.MayHaveBeenApplied`: a timeout, a `5xx` other than `503`), the publisher looks the file up by its whole name (CodeRabbit's finding on the pull request: a look-up of the whole set returns 100 files at most, and files of other variants could fill them). A file that is there with the right size counts as uploaded and the set goes on; one that is missing, or that arrived only in part, is sent again. Without an answer to the look-up the file is not sent again, and the error says so. Testiny's `size` is in bytes: it was compared with 80 local files of published sets, and all were equal.
- **A refusal before the work** (`429`, `408`, `503`, a connection that never opened) is sent again without a look-up, unless an earlier try of the file may have arrived. Any other refusal fails at once, as before.
- **The bounds.** Three tries of a file with waits of 2 s and 4 s, or the longer `Retry-After`; three requests of a look-up; and `MaxRetryTime`, three minutes for all retries of one case. Only the time from a file's first wait until it is uploaded counts. The first version let the clock run on, so slow uploads after an early hiccup could take the video's retries (Grok's finding on the pull request). The first look-up of a set is tried again too.
- **Deviation from the spec: `MaxRetryTime`.** The spec takes `Retry-After` as the wait and gives no bound. One of an hour would hold a worker of the run for an hour per test, so a wait that ends after the bound is an error at once.
- **The clock** is an optional fourth constructor parameter (`TimeProvider`), so the tests wait for nothing (`test/Fakes/SkippingTimeProvider.cs`).
- **What the check of the change found:** the first version decided about the look-up from the last failure alone. A lost answer followed by a `429` then sent the file a third time without looking. Now one failure that may have arrived makes every later failure of the file look first, with a test of its own.

### 2. The player falls back to the configured project

- **The helper** (`docs/42for.net/tools/recording-player-server.mjs`) still asks for all projects first, so nothing changes for a key that may list them. Only on a `403` it reads the projects it was told of one by one (`GET project/<id>`), and leaves out those that the key may not read. The ids come from the first of these that has one: `--project <id>[,<id>…]`, `TESTINY_PROJECT_ID`, `Reporting:Testiny:ProjectId` of the user secrets, and the same setting in the `testsettings*.json` files of `--secrets-project`, nested or joined with colons, as .NET reads them. A key of the admin suite's own project therefore needs no option.
- **The page** (`public/tools/recording-player/player.js`) shows a hint when its list holds only the named projects. When Testiny cannot be read, the panel stays visible with the reason and without its search. It used to disappear, which is what hid the cause.
- **What the check of the change found:** the body of a raw file was read after the head of the answer was written, so a download that Testiny cut ended the helper's process. The body is read first now. An error text never holds the key, and a settings file that cannot be parsed names no project.
- **An addition to the spec: the helper refuses arguments it does not know.** Some versions of npm in PowerShell take the `--` of `npm run player -- --project 2` away, so the helper got only `2`, ignored it, and repeated the error that names `--project` as the remedy. It now stops and says how to quote the separator (`optionsOf`). It stops at an option that is given twice, too, because the second value was dropped.

### 3. Three admin tests take their data from an input model

| Case | Test | Model file | Records |
|---|---|---|---|
| ANN-DET-04 (177) | `AnnotationDetail_Lineage_LinksAncestorsAndDescendants(six-executions)` | `Tests/Annotations/AnnotationDetailTests.json` | `AnnotationLineageModel` |
| MOD-SCH-07 (105) | `Schemas_VersionsAndDelete_KeepHistoryToRestore(maximum-raised)` | `Tests/Modeling/ModelingSchemaTests.json` | `SchemaHistoryModel`, `SchemaVersions` |
| KV-IEX-04 (193) | `KeyValues_ImportReplaceUnderPrefix_UndoRestores(one-kept-one-dropped)` | `Tests/KeyValues/KeyValueImportExportTests.json` | `KeyValueReplaceModel`, `KeyValueEntry` |

- **The names are those of the case.** The lineage test names the parts it generates, `s`, `r`, `u` and `c1` to `c6`, and not its keys, so the model holds `uxe.<s>.<r>.<c1>.<u>` as the case writes it. The import test names `prefix` and its two halves, `root` and `name`, because the nested document has them as two levels of property names.
- **What follows from the data is computed from it.** The counts of the lineage test (6 contexts, 6 executions, 14 descendants, `Show all 6`) come from the number of the model's executions, the two pairs of the import test, with their whole keys, from its two documents, and the maximum of each schema version from its document (`MaximumOf`). The counts of the import (`2 row(s)`, `1 delete`) stay literal: the test takes exactly one kept and one dropped pair from the documents.
- **Deviation from the spec: no pairs in the import model.** The spec's table lists the kept and the dropped pair. The first version declared them next to the documents that hold them, which made them expected values in the model, against decision 11. A review found it, and the model holds only what the test gives the product.
- **Nothing else of the three classes changed.** The steps, their narration, the roles and the `[TestCase]` links are as before. The helper of the schema test has a name of its own, because an overload of `Maximum` would have selected another test for a new recording.
- **The snapshot** `Narration/case-steps.json` was read again from Testiny with `CaseStepsSnapshotUpdate`. Only the names of the three tests and the day changed, so no case's steps moved since 2026-12-17.
- **The docs.** The guide's chapter 10 has the section "One case with a model" with the lineage test as its example. The index of the guide, `tholistic.md`, the suite's `automation-tests.md` and `test-cases.md`, and `CLAUDE.md` name the three tests.

### 4. Tests and evidence

- `UI.Automation.Reporting.Testiny/test`: 219 tests passed (184 before the change).
- `docs/42for.net`, `npm test`: 94 tests passed.
- The admin suite's target-free checks (`Checks`, `Narration`, `ChromiumChecks`): 128 passed. They include the guide's excerpts and links and the model files.
- The CLI suite (`SelfTest`, `Coverage`): 143 passed. The journeys (`Checks`): 53 passed. Both reference the Testiny library.
- The three rewritten tests on the admin UI's mock build: passed on desktop and on the phone profile. Two recordings of each gave the same output model, without a generated name in it.
- The helper against the real Testiny with the key that may not list the projects: it answered the project `2SP`, found a case and listed its recordings.
- The recordings of the three variants are published to their cases, with their QA reviews in the pull request (#284). Their output models were compared with those of 2026-12-24: each step observed the same pages, and only the names of the placeholders differ. The five gaps of the reviews (URL queries that nothing checks, in cases 105 and 177) are older than this change.

## Notes

- **The cause in the run of 2026-12-24** ([51473727396](https://github.com/akobr/mono.me/actions/runs/51473727396)): Testiny stored both files in the second they were sent, and only the answers were lost. The video of case 65 is complete there. Case 203 lost its video, because its `review.json` counted as failed and ended the set. Its set `case-203-20261224-3e91e25` stays without a video; a run from a newer commit makes a full one.
- **A Testiny that answers nothing** costs a case 96 s instead of 30 s: three look-ups of 30 s and their waits. For 249 tests, 4 at a time, that is about 100 minutes, within the job's limit of 300.
- **Not changed:** a set recorded again on the same day and commit keeps the files that are there, so it can hold files of two recordings.
- **Seen on the way, not part of this change:** `dotnet build` warns that YamlDotNet 18.1.0 has a known vulnerability of high severity (`NU1903`, GHSA-r5w3-c3gf-w53h).
