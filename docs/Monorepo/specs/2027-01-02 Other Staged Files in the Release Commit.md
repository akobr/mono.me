# Other staged files in the release commit

Issue [424-507](https://linear.app/424fun/issue/424-507). Paths are relative to `src/Monorepo/Cli/`.

## Problem

`mrepo release` can prepare a branch and a commit. A commit takes everything that is staged, so the command first looks for other staged files. This check has three defects:

1. **It sees only changed files.** A staged new, deleted or renamed file goes into the release commit without a message.
2. **It comes too late.** `version.json` and the release notes are already written when the command stops, and the user has to restore them by hand.
3. **The exit code is 0**, although there is no branch and no commit.

## Current State

`src/Commands/Release/ReleaseCommand.cs`:

| Lines | What happens |
|---|---|
| 271-273 | `release it!` calls `ProcessReleaseAsync` and always returns `ExitCodes.SUCCESS`. |
| 338 | The question `Should I automatically prepare a commit and a new branch`. |
| 342-355 | Writes `version.json` and the notes. |
| 357-366 | Calls `PrepareInGit`. When it returns `false`, the method just ends. |
| 376-383 | The check: `RetrieveStatus().Staged.Any()`. |

In LibGit2Sharp, `Staged` holds only the files with the state `ModifiedInIndex`. Each other kind has a list of its own: `Added`, `Removed`, `RenamedInIndex`. A changed type, for example a file that became a symbolic link, is in none of them.

I checked LibGit2Sharp 0.32 with a small repository per kind. `RetrieveStatus` with `StatusShowOption.IndexOnly` compares only the last commit and the staging area. It reports:

| Staged | State |
|---|---|
| new file, also an ignored one added with `-f`, one that is deleted again in the folder, `git add -N`, or a submodule | `NewInIndex` |
| changed content, or only the executable bit (`git update-index --chmod=+x`) | `ModifiedInIndex` |
| `git rm` | `DeletedFromIndex` |
| `git mv`, also when only the letter case changes | `RenamedInIndex`, with the old path |
| a file that became a symbolic link | `TypeChangeInIndex` |
| a file with a merge conflict | `Conflicted` |
| nothing, with changed, deleted and untracked files in the folder | no entry |

It is also faster, because it does not read the folder: 7 ms in this repository, and about 200 ms for the full status.

The unit tests are in `test/`. `GitSandbox`, `MrepoTool` and `ScriptedConsole` run the command on a real git repository. No test stages a file before `mrepo release`.

## Proposed Changes

### 1. Read the staged changes

`src/Git/StagedChange.cs` (new): a record with the kind and the path of one change, and a method that reads all of them from a repository with `StatusShowOption.IndexOnly`.

- **Every entry counts**, whatever its state is. An unknown state must not get into the release commit in silence again.
- The kinds in the message are `new`, `changed`, `deleted`, `renamed`, `type changed` and `conflict`. A renamed file is written as `old -> new`.
- **A merge conflict counts too.** The issue does not list it. Git cannot commit it, so today the command crashes after it has written the files.

### 2. Check before the first file is written

`ProcessReleaseAsync` does the check right after the question about the commit, and only when the answer is yes. The check in `PrepareInGit` goes away.

```text
? Should I automatically prepare a commit and a new branch: y

! Other changes are staged, and they would get into the release commit:
    new:      draft.txt
    renamed:  docs/a.md -> docs/b.md
  Nothing has been changed. Commit or unstage them, then start the release again.
```

At most 20 changes are listed, then `… and 480 more`. A long list would push the first line out of the terminal.

With the answer `n` there is no check, because the tool makes no commit.

### 3. The exit code

`ProcessReleaseAsync` returns the exit code, and `release it!` passes it on. The stop returns `ExitCodes.WARNING_ABORTED` (40), as the other refused releases do.

### 4. Tests

`test/Commands/ReleaseCommandTests.cs` (new), on a real git repository:

- Each kind of staged change stops the release: new, changed, deleted, renamed, executable bit, type changed, conflict. The exit code is 40, the message names the file, and the commit, the branches, the files and the staging area are the same as before.
- The same for a release of a workstead with a staged file outside of its folder.
- More than 20 staged files: the list ends with the number of the others.
- With the answer `n` a staged file does not stop the command, and it stays staged.
- Changes that are not staged do not stop the release, and the release commit holds only `version.json` and the notes.

Then a run of the built tool with the steps of the issue.

### 5. Documentation

- **`docs/Monorepo/releasing.md`**: "Before the first release", the steps after `release it!`, the row with the message in "All messages", and the paragraph below the table, which describes the defect.
- **`docs/Monorepo/mrepo-cli.md`**: the exit code 40, and the list of differences of the published version.

## Not part of this plan

- **A release branch that already exists** ([424-578](https://linear.app/424fun/issue/424-578)). It needs a check at the same place and the same exit code, so it becomes small after this change.
- **A merge in progress without a staged change.** Nothing foreign gets into the files of the commit then.
