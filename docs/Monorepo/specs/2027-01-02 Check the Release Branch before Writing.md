# Check the release branch before writing

Issue [424-578](https://linear.app/424fun/issue/424-578). Paths are relative to `src/Monorepo/Cli/`.

## Problem

`mrepo release` creates a branch such as `release/v.0.2.0` for the release commit. When git cannot create it, the command crashes with `Total mayhem, the tool is broken!` and the text of an exception. At that time `version.json` and the release notes are already written, but there is no commit, so the user has to restore the files by hand.

It happens easily: prepare a release, find out that one more fix is needed, and prepare the same release again.

## Current State

`src/Commands/Release/ReleaseCommand.cs`:

| Lines | What happens |
|---|---|
| 271-273 | `release it!` calls `ProcessReleaseAsync` and always ends with `ExitCodes.SUCCESS`. |
| 338 | Asks `Should I automatically prepare a commit and a new branch`. |
| 342-353 | Writes `version.json` and the release notes. |
| 359 | Calls `PrepareInGit`. |
| 386 | `repository.CreateBranch(preview.Branch)` throws. Nothing has checked the name before. |

Git keeps a branch as a file: `release/v.0.2.0` is the file `v.0.2.0` in the folder `release`. So three kinds of local branches are in the way. Checked with a script on LibGit2Sharp 0.32.0 and Windows:

| Existing branch | Exception |
|---|---|
| The same: `release/v.0.2.0` | `NameConflictException: … a reference with that name already exists` |
| Above: `release`, for a workstead also `release/Shop` | `LibGit2SharpException: could not remove directory '…'` |
| Below: `release/v.0.2.0/fix` | `LibGit2SharpException: cannot lock ref '…', there are refs beneath that folder` |

More results of the script:

- **The case of the letters matters only on some systems.** With `core.ignorecase = true`, which git sets on Windows and macOS, `Release/v.0.2.0`, `RELEASE` and `Release/V.0.2.0/fix` fail in the same way. `repository.Branches["release/v.0.2.0"]` does not find the first one when the branches are packed. Git then gets two branches with one file name.
- **Similar names are fine:** `release/v.0.2`, `release/v.0.2.0-beta.1` and `release/other`. An empty folder that is left from a deleted branch is fine too.

## Proposed Changes

### 1. Find the branches in the way

New `src/Extensions/RepositoryExtensions.cs`:

```csharp
public static IReadOnlyList<string> GetBranchesInTheWayOf(this IRepository repository, string branchName)
```

It returns the names of the local branches that are the same as `branchName`, above it or below it. It compares whole parts between the slashes, and ignores the case when `core.ignorecase` is `true`. It only reads, so it can be tested without the command.

A try to create the branch before the files are written would also work, but the exceptions do not say which branch is in the way, and the text for `release` is misleading.

### 2. Check before the files are written

In `ProcessReleaseAsync`, right after the question about the commit, and only when the answer is yes. When a branch is in the way:

- nothing is written,
- the command prints a message and ends with `ExitCodes.WARNING_ABORTED` (40).

`ProcessReleaseAsync` returns the exit code for this. With the answer `n` the tool creates no branch, so there is no check.

### 3. The messages

| Case | Message |
|---|---|
| The same | `The branch release/v.0.2.0 already exists, so the release is aborted. Nothing has been changed.` |
| | `Delete the old branch, or run the command again and pick 'change version'.` |
| Below, or the same with another case | `The branch release/v.0.2.0 cannot be created next to release/v.0.2.0/fix, so the release is aborted. Nothing has been changed.` |
| | `Delete the old branch, or run the command again and pick 'change version'.` |
| Above | `The branch release/v.0.2.0 cannot be created next to release, so the release is aborted. Nothing has been changed.` |
| | `Rename or delete the branch release. Another version does not help.` |

The issue asks for "delete the old branch, or pick another version" in all cases. Above the release branch this is wrong: a branch `release` is in the way of every version, and it can be a branch that somebody needs. So the advice there is different.

### 4. Tests

- **`test/Extensions/RepositoryExtensionsTests.cs`** (new): a table of names for the same, above, below and similar branches, with both values of `core.ignorecase`, and for a branch that is only on the server.
- **`test/Commands/VersionCommandTests.cs`**: for each kind of branch the exit code 40, the message, a clean `git status` and the old branch at the same commit. Also the answer `n`, another version picked with `change version`, and a workstead with a branch `release/Shop`.
- A run of the built tool in a terminal with the steps of the issue.

### 5. Documentation

- **`docs/Monorepo/releasing.md`**: `The release branch already exists`, a new row in `All messages`, and the comment at `git branch -D` in `Take a release back`.
- **`docs/Monorepo/mrepo-cli.md`**: the exit code 40, and the crash in the list of the published version.

## Not part of this plan

- **A branch that is only on the server.** The tool does not talk to the server. The guide says what to do when the push is rejected.
- **Staged files** ([424-507](https://linear.app/424fun/issue/424-507)). It is worked on at the same time in its own branch, and it needs a check at the same place and the same return value. This plan does not change what happens with staged files. The second of the two pull requests has to merge the few lines in `ProcessReleaseAsync`.
- **The crash with `merge.conflictStyle = zdiff3`** ([424-599](https://linear.app/424fun/issue/424-599)). It comes from the checkout after the branch is created.
- **A folder with a name that git does not allow in a branch**, such as `src/My Shop`. The tag of such an item is not allowed either, so it cannot be released at all.
