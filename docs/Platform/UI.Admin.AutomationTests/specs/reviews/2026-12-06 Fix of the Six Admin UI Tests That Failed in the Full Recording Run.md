# Fix of the Six Admin UI Tests That Failed in the Full Recording Run

## Overview

This review covers the whole fix of [424-381](https://linear.app/424fun/issue/424-381/fix-the-six-admin-ui-tests-that-failed-in-the-full-recording-run), done in one phase as planned in [the spec](../2026-12-06%20Fix%20the%20Six%20Admin%20UI%20Tests%20That%20Failed%20in%20the%20Full%20Recording%20Run.md). Six admin UI tests failed in the full recording run of 2026-12-03, in three groups:

1. **A regex option.** TC-118, TC-124 and TC-78 failed on a regex option that Playwright refuses.
2. **A chained shortcut.** TC-121 and TC-116 pressed a chained shortcut too slowly under the recording pace.
3. **An outdated expectation.** TC-105 expected the empty history that 424-221 replaced with restorable versions.

Each group is fixed at its root cause:

- **Groups 1 and 2: the test code.** A new source check keeps the first group from coming back.
- **Group 3: the test and its case.** TC-105 and its Testiny case now follow 424-221. Fixing it also exposed an admin UI bug, which is fixed too: a just-deleted schema or template still marked its last version "current" and did not offer to restore it.

All six tests pass on the mock UI with and without the `recording` profile.

## What Was Done

### 1. Group 1: no regex option that Playwright refuses

- **`Pages/DateFormatSelect.cs`.** `ExpectFormatAsync` builds its regex without `RegexOptions.CultureInvariant`.
- **Three other regexes.** The same no-op option is gone from `PlatformAutomationSetup.cs` (`ScenarioPattern`), `Tests/Maintenance/AutomationDataTests.cs` (`GeneratedName`) and `Automation.Shared/src/PlatformNames.cs` (`Pattern`). None of them has `IgnoreCase`, so matching is unchanged.
- **New `Checks/` folder in the test project, category `PlatformCategories.Checks` (`"Checks"`):**
  - `RegexOptionsCheck` reads the sources with Roslyn's syntax only. It reports every `RegexOptions.<Name>` outside the list `PlaywrightOptions`, which is `None`, `IgnoreCase`, `Multiline`, `Singleline` and `Compiled`. A probe of `Microsoft.Playwright` 1.63.0's `RegexOptionsExtensions.GetInlineFlags` confirmed this list.
  - The check finds plain, fully qualified and `[GeneratedRegex]` uses, and skips `nameof(…)`. It also reports every string literal that starts with an inline option group that turns on `n` or `x` (`(?n)…`, `(?x)…`): Playwright reads a leading group as options (`GetSourceAndFlags`, probed: `(?i)` gives `i`, `(?n)` and `(?x)` throw). It skips `bin/` and `obj/`.
  - Its class comment says what the check cannot see: an option given by a cast, a `using static`, an alias of `RegexOptions`, or code that an `#if` leaves out.
  - `RefusedRegexOption` (file, line, option, how the source writes it) is its result.
  - `RegexOptionsTests` (`[Unreported]`) checks the sources of the project and of `Automation.Shared`, and tests the check on a sample source and on a `MockFileSystem` with build output.
  - Putting the old `DateFormatSelect` line back makes `TheRegexOptions_OfTheTestCode_ArePlaywrights` fail with `Pages/DateFormatSelect.cs:88: RegexOptions.CultureInvariant …`.
- **Decision: a plain test, not an analyzer.** The project already parses its sources with Roslyn for the narration checks, so the check needs no new package or analyzer project.
- **Not in the plan: the recording selector.** `RecordingSelector.Changed` took every member of a changed file outside `Tests/` and `Narration/` as a page object's. The new `RegexOptionsCheck.Parse` therefore selected six unrelated tests that use another `Parse`. `Checks/` is now left out like `Narration/` (`CheckFolders`), and `RecordingSelectorTests` covers it with a new check file whose member has a page object's name.
- **Not in the plan: a workflow.** The independent review of the branch found that no workflow ran the new check. A change that brought a refused option back would still have failed only when the call ran. The new `.github/workflows/Platform.UI.Admin.AutomationTests-checks.yml` runs the categories `Checks` and `Narration` on Ubuntu. It needs no target or secret, and it runs on every pull request and push to `main` that touches the tests, `Automation.Shared`, the UI.Automation libraries or `Directory.Packages.props`. Its first run on the pull request passed. It is listed in `docs/github/workflows.md` and `CLAUDE.md`.
- **Docs.** `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` has:
  - the rule under "Write a test", with the command of the `Checks` category and the workflow;
  - a row in the troubleshooting table for "Unsupported RegularExpression flags".

### 2. Group 2: a chained shortcut in one keyboard call

- **`App.PressShortcutAsync` (`Pages/App.NAV.cs`):**
  - It presses a single key as before.
  - It types a chain of single characters in one call, `Keyboard.TypeAsync(string.Concat(keys))`.
  - A chain with a longer key is refused with an `ArgumentException`.
  - The comment explains the timing: the app drops a chain 800 ms after its last key, and under the recording profile each Playwright call takes `SlowMoMs` plus the 800 ms action label. The failure trace showed 1,130 ms between `g` and `c`.
- **The recording.** It shows the chain as one action, `type "gc"` (checked in the timeline of TC-116's local recording).
- **Docs.** `automation-tests.md` ("Write a test") and the library readme (`docs/Libraries/Testing/UI.Automation/readme.md`, "Recording mode") explain why keys that the app times together go in one call.

### 3. Group 3: TC-105 follows the restorable delete of 424-221

- **Admin UI (`SchemaDetail.vue`, `TemplateDetail.vue`).** The version source's `current` is `undefined` while the document is missing.
  - **Before.** The failed refetch after the delete kept TanStack Query's last data, so the deleted version stayed badged "current" and could not be restored until the page loaded again.
  - **Configurations.** `ConfigurationVersions.vue` takes its version from `useConfiguration` and is not changed.
- **Vitest (`test/unit/configuration/version-restore.test.ts`).** Two new tests, for a schema and for a template:
  - Each opens the history of an existing document and deletes the document under it.
  - Each then expects the deleted alert, no "current" badge, and `Restore v<newest>`.
  - Both fail without the fix (checked by reverting it).
  - The whole suite passes: 153 files, 3,135 tests. `vue-tsc --build`, ESLint, oxlint and Prettier are clean.
- **Test `ModelingSchemaTests`.**
  - **The name.** `Schemas_VersionsAndDelete_ShowHistoryThenNone` is now `Schemas_VersionsAndDelete_KeepHistoryToRestore`.
  - **Step 7.** After the history loads, it expects:
    - the alert "The schema is deleted" with "Restore one of its versions to bring it back.";
    - v2 above v1, with no "current" badge on v2;
    - `Restore v2` and `Restore v1`.
  - **`VersionsView`.** The page object has `RestoreButton(version)`, `DeletedAlert(document)` and `DeletedAlertDescription(document)`, and its header comment describes Restore and the deleted state.
  - **`NoHistory`.** Its comment in `ModelingSchemaPage.MOD.cs` now says it is the state of a schema that was never saved.
- **The case in Testiny (TC-105).** Edited as `xml` with its `_etag`:
  - the title is "Schema versions show the history and a comparison, and a typed delete keeps them restorable";
  - the precondition's "Automated:" names the new test;
  - step 7 expects the deleted alert and the restorable versions;
  - step 8 is "Close the detail", expecting no "Discard changes?" and no row in "Annotation schemas". The note of the 424-152 bug is gone, because 424-158 fixed that bug.
- **The snapshot and the catalogue.** `CaseStepsSnapshotUpdate` read `Narration/case-steps.json` again; only case 105 and `readOn` changed. `docs/Platform/UI.Admin.AutomationTests/test-cases.md` has the new title and test.

- **A finding left as it is.** The review also noted that the fix relies on `missing`, which holds only while the error is a `404`. If the detail of a just-deleted document later refetches and fails with another error (a `500`, a timeout), the stale version would show as current again. Treating every error as "no current version" would instead hide the badge of an existing document on any transient error. The narrow case is left as it is.
- **A follow-up.** A pre-existing issue with the same cause: after "Create template" on a deleted template, the editor's version badge reads the stale data too. It is outside this fix.

### 4. Verification

- **The checks.** `Checks` (3 tests) and `Narration` (6 tests) pass, locally and in the new workflow on Linux.
- **Without recording.** The six tests pass on the mock profile against the e2e mock build on `127.0.0.1:4174`: 6 passed, 0 failed.
- **With recording.** The six tests pass with `mock,recording` (QA review off) against the same build: 6 passed, 0 failed.
- **Publishing.** `Record-Tests.ps1 -Selection Cases -Cases 118,124,78,121,116,105` ran on commit `698c0c2` in Playwright's Linux images. All six passed and were published to their cases as "Recording 2026-12-06 698c0c2", with Claude's QA reviews. The first attempt stopped before any test ran, because Docker Desktop had quit; Docker Desktop was started again.
- **The reviews' gaps** are listed in the pull request. Most of them are checks the tests make outside Playwright's `Expect`, which the trace-based review cannot see:
  - the query of the URL, checked by `App.ExpectQueryAsync` (a `WaitForFunctionAsync`), also inside `AnnotationsPage.FilterAsync`;
  - today's date in the date format select, compared in C# by `DateFormatSelect.ExpectFormatAsync`.

  One gap is real and predates this change: TC-118 step 4 does not read the stored preferences.
