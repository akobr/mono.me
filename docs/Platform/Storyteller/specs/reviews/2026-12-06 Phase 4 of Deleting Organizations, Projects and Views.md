# Phase 4 of Deleting Organizations, Projects and Views

Linear: [424-390](https://linear.app/424fun/issue/424-390/delete-an-organization-a-project-or-a-view-api-routes-with-a-restore).

## Overview

Phase 4 (§18) of [2026-12-06 Delete an Organization, a Project or a View with a Restore Window and a Background Purge](../2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md), together with the CLI part of Phase 6 (§20): the new `sform` commands, their unit tests, and the twelve new cases of Testiny `2SC` with their automation tests. **Deviation**: the automation cases ship with the commands, because `CommandCoverageTests` (run on every pull request) fails as soon as a command has no `[Covers]`. Commit `582938a03`. `Cli/test` passes (2717), and so do the self tests and coverage checks of `Cli.AutomationTests` (100); the case tests need a deployed API and were not run.

## What Was Done

### 18. Commands

- **`sform account points delete <key>`** (for owners; `-y|--yes`, `--purge-now`, `--wait`, `--timeout <minutes>`, default 60): the key is normalized (trimmed, lower case, split at its first dot like the API, so a legacy dotted project works), the preview is printed (for an organization every project, then the counts), `EnsureInteractive` runs before the typed key (43 without a terminal, nothing deleted), a wrong key aborts with 40, and the canonical key goes as `confirm`. Then the deletion with the date its purge starts and the restore hint, the default project cleared, `--purge-now` and `--wait`.
- **`account points deleted`** (the restorable deletions), **`restore <key>`** (sends `confirm`) and **`purge <key>`** (`-y`, `--wait`, `--timeout`; it reads the deletion first: a restored one exits 2, a purged one 42, a project of a deleted organization names the organization; the typed key only for a pending deletion without a purge request).
- **`sform story views`** (a help-only group): `list [--include-deleted]`, `create <view> [-d|--description]`, `delete <view>` (the same flow; `default` refused with exit 2 before any call; a stored default view goes back to `default`), `restore <view>`. The project comes from the context, the view is the argument, and a `-v` naming another view exits 2; `list` ignores `-v`.
- **Polling**: `JobPolling` is the new base of `TransferPolling` and `DeletionPolling` (2, 3, 5, 10 s, then every 15 s). Purged → 0 with the report, Failed → 3 with the last error and the next attempt, Restored meanwhile → 40, timeout → 40, a 404 without a deletion code while waiting → purged.
- **Defaults**: `DeletedDefaults` clears `access.*` when the deleted project, or a project of a deleted organization, is the stored default, and resets a deleted default view; a default from `SFORM_access__*`, `STORYTELLER_PROJECT` or `STORYTELLER_VIEW` gets a note.
- **Errors**: `DeletionErrors.IsDeletedTarget` (both error shapes, through `ReadError`) and `HintOf` (the three `…Deleted` codes with the restore command and date from `Details`, `DeletionInProgress`, `ExhibitionInUse`, `DefaultViewProtected`, `ConfirmationRequired`, `TargetNotDeleted`), printed by `WriteApiError`, `WriteApiErrorLine` and `Program`. Every command that turns a 404 into "not found" lets the three codes through. Exit codes stay by status.
- **Help**: every new command states the role, the recent sign-in, the restore window and what is removed, with the `(for owners)` and `(for administrators)` notes.
- **Deviations**: `--wait` also stops at Restored; a failed purge under `--wait` exits 3 (the server retries it), not 1; views have no `purge` command (§18 lists none; `delete --purge-now` purges); the restore hints name who may restore ("An Owner can restore it …").
- Tests: `AccessPointDeletionCommandsTests`, `ViewCommandsTests`, `DeletionCommandParsingTests`, `DeletionErrorsTests`, `JobPollingTests`, and the shared suites (`RoleNoteTests`, `RedirectedInputTests`, `ApiRefusalExitCodeTests`, `CommandConstructionTests`). `docs/42for.net/cli/sform.md` has a section on deletion, the redirected-input row, the exit codes and the cleared defaults.

### 20. Cases and tests (the CLI part)

- New Testiny folders of `2SC`: Deletion (124) under Account and Access Points, and a new section Views (125) with List and Create (126), Delete and Restore (127) and Context (128). Cases 523–534 (`ACC-DEL-01`…`06`, `VIW-LST-01`…`02`, `VIW-DEL-01`…`03`, `VIW-CTX-01`); the catalogue has 281 cases. GEN-CLI-03 (393) was not edited in Testiny; its precondition in `test-cases.md` gained a sentence that the owner may copy into Testiny.
- `Tests/Account/AccessPointDeletionTests.cs`, `Tests/Views/*` (a new `Area.Views`), `CreateDisposableOrganizationAsync`, every disposable project and organization deleted and purged at the end of its test (`DisposableTargetCleanup` decides each step from sform's output; a `StepUpRequired` is logged and left to maintenance), `SignInRecentlyAsync`/`EnsureRecentSignInAsync` for the step-up window, and the new `Maintenance/DisposableTargetMaintenance` (off unless `Maintenance:Purge`) that purges old disposable targets.

## Review

A verification pass against §13, §18 and §20 found two defects, both fixed with tests: the cleanup of `ACC-DEL-05` would have failed a passing test (after its own purge the Owner no longer has the organization's key, so the cleanup now goes on to `purge`, which reads the receipt), and sform refused legacy dotted project keys that the API accepts. Left as they are: `purge` of a target that was never deleted ends with the read's 404 (exit 2) rather than the `TargetNotDeleted` hint, a deleter who re-creates the name sees "purged already" for 14 days, and `restore` of an active target prints "Restored". During the help checks, five `sform --help` runs went without `DO_NOT_TRACK=1`, so sform may have sent its anonymous usage events.
