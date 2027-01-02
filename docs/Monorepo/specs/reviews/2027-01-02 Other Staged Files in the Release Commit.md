# Other staged files in the release commit

## Overview

This review covers [the plan](../2027-01-02%20Other%20Staged%20Files%20in%20the%20Release%20Commit.md) for issue [424-507](https://linear.app/424fun/issue/424-507), delivered in one phase. Any staged change now stops the automatic commit of `mrepo release` before a file is written. The message names the staged files, and the exit code is 40.

**What to know before the merge:**

- **The branches of [424-578](https://linear.app/424fun/issue/424-578) and [424-181](https://linear.app/424fun/issue/424-181) change the same lines** of `ReleaseCommand.cs`, and the first one also the same rows of the guides. Git reports a conflict. For 424-578, keep both checks, one after the other: they return the same exit code.
- **One kind of staged file is still missed**: a new file with the mark `assume-unchanged`, see [Not part of this change](#not-part-of-this-change).

## What Was Done

### 1. Read the staged changes

As planned, in `Git/StagedChange.cs`. Every entry of the status counts, so a state that nobody thought of stops the release too.

### 2. Check before the first file is written

As planned, in `HasOtherStagedChanges` of `ReleaseCommand.cs`. `PrepareInGit` has no check any more.

```text
! Other changes are staged, and they would get into the release commit:
    new:          draft.txt
    renamed:      docs/a.md -> docs/b.md
  Nothing has been changed.
  Commit or unstage them, then start the release again.
```

Deviations, all from [the review](#after-the-review):

- **The paths are written as plain text**, without the layout of the console.
- **During a merge the advice is another one**: `Finish or abort the merge, then start the release again.`
- The list ends with `... and 5 more`, with three dots, because the character `…` is not in every code page of Windows.

### 3. The exit code

As planned. `ProcessReleaseAsync` returns it.

### 4. Tests

`test/Commands/ReleaseCommandTests.cs` as planned, 18 tests. In addition to the plan: a renamed file with another content, a rename that changes only the letter case, a new file that is deleted again in the folder, a staged `version.json`, a staged file in the folder of the notes, and a merge without a conflict.

### 5. Guides

`releasing.md` and `mrepo-cli.md` as planned. In addition, the section about a release without the automatic commit says that the tool does not look for staged files there.

## After the review

Three reviewers checked the code, the tests and the texts, and for each of them another one tried to refute the findings. All findings were real.

**Fixed:**

- **Long paths were shown wrong.** The console lays a text out in lines, and it cut up to two characters out of a path that is longer than a line, or that just fits: `compare-base.js` was shown as `compare-base.`. This defect of the CLI toolkit is older.
- **The advice led to a lost merge.** When somebody unstages the files of a merge in progress, as the message said, the next release commit is a merge commit without the changes of the other branch. Git then takes that branch as merged.
- **Tests:** the message is compared with its letter case, a merge in a test does not depend on `merge.ff` of the machine, and a staged file of the release itself is covered.
- **The guide** said that the tool always stops at staged files. With the answer `n` it does not.

**Not changed:** the letters in the names of files that the code page of a Windows console does not have. This is the same in the whole tool.

## Checks

- `dotnet test --project src/Monorepo/Cli/test -c Release` in five parts: 853 tests, 850 passed, 3 skipped (POSIX shells on Windows), 0 failed.
- The steps of the issue with the built tool, in a terminal on Windows and in a Linux container: a new, changed, deleted and renamed file, a file that is not staged, and the answer `n`. After the review the run was repeated on Windows, at 80 columns, with long paths and with a merge.
- Before the last fixes, the new tests also passed on Linux, and a reviewer changed the code on purpose in 43 places. 36 changes were caught. Two of the others led to the better tests above, and the rest changed nothing that this issue is about.
- 1,500 random staging areas were compared with `git diff --cached`. Only the file with the mark `assume-unchanged` was missed.
- Not checked: macOS.

## Not part of this change

These defects are older, and I found no issue for them:

- **A merge in progress with nothing staged** does not stop the release. The release commit is then a merge commit, and the changes of the other branch are lost.
- **Files with the mark `assume-unchanged`.** LibGit2Sharp does not report a staged new file that has it. Git sets the mark with `core.ignoreStat = true`, and then a release does not work anyway: its commit misses `version.json`.
- **The layout of the console** in `42.CLI.Toolkit` cuts characters out of long lines in all commands.
- `ChangeDetectorTests.AMergeHasOnlyTheFilesItChangedItself` fails on a machine with `merge.ff = only`.
