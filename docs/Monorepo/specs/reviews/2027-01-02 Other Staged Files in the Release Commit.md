# Other staged files in the release commit

## Overview

This review covers [the plan](../2027-01-02%20Other%20Staged%20Files%20in%20the%20Release%20Commit.md) for issue [424-507](https://linear.app/424fun/issue/424-507), delivered in one phase. Any staged change now stops the automatic commit of `mrepo release` before a file is written. The message names the staged files, and the exit code is 40. Since [the review of the pull request](#after-the-review-of-the-pull-request), a merge or another git operation in progress stops it too ([424-625](https://linear.app/424fun/issue/424-625)).

**What to know before the merge:**

- **The branches of [424-578](https://linear.app/424fun/issue/424-578) and [424-181](https://linear.app/424fun/issue/424-181) change the same lines** of `ReleaseCommand.cs`, and the first one also the same rows of the guides. Git reports a conflict. For 424-578, keep both checks, one after the other: they return the same exit code.
- **One kind of staged file is still missed**: a new file with the mark `assume-unchanged`, see [Not part of this change](#not-part-of-this-change).

## What Was Done

### 1. Read the staged changes

As planned, in `Git/StagedChange.cs`. Every entry of the status counts, so a state that nobody thought of stops the release too.

### 2. Check before the first file is written

As planned, in `CanCommit` of `ReleaseCommand.cs`. `PrepareInGit` has no check any more.

```text
! Other changes are staged, and they would get into the release commit:
    new:          draft.txt
    renamed:      docs/a.md -> docs/b.md
  Nothing has been changed.
  Commit or unstage them, then start the release again.
```

Deviations, from the [first review](#after-the-review) and the [review of the pull request](#after-the-review-of-the-pull-request):

- **The paths are written as plain text**, without the layout of the console.
- **A git operation in progress has its own message**, and it is checked before the staged files. At first only the advice was another one during a merge.
- The list ends with `... and 5 more`, with three dots, because the character `…` is not in every code page of Windows.

### 3. The exit code

As planned. `ProcessReleaseAsync` returns it.

### 4. Tests

`test/Commands/ReleaseCommandTests.cs` as planned, 28 tests. In addition to the plan: a renamed file with another content, a rename that changes only the letter case, a new file that is deleted again in the folder, a staged `version.json`, a staged file in the folder of the notes, and the git operations in progress.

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

## After the review of the pull request

A bot reviewed the pull request. Each of its findings was checked against the code, the log of the CI and real git repositories.

**Fixed:**

- **A merge in progress with nothing staged** did not stop the release, and the changes of the other branch were lost ([424-625](https://linear.app/424fun/issue/424-625)).
- **The advice knew only the merge.** During a cherry-pick of several commits it said `Commit or unstage them`. After that the release passed, and git forgot the other commits of the cherry-pick.
- **Both have one cause:** the commit of LibGit2Sharp ends every git operation in progress. So now every operation stops the release, whether something is staged or not:

  ```text
  ! A merge, a rebase or another git operation is in progress.
    The release commit would end it, so nothing has been changed.
    Finish or abort it, 'git status' shows how. Then start the release again.
  ```

  Different from the bot, a bisect does not stop the release: it can go on after the commit, only its log is lost, and a forgotten one is no reason to refuse a release. The message does not name the operation, because a plain `git rebase` is `RebaseInteractive` in LibGit2Sharp.
- **Two cases that the bot did not see**, from a second review of these changes:
  - During a merge with nothing staged, `git merge --continue` loses the changes too. The message then says to stage the files again first.
  - After `git commit` or `git reset` in a conflict of a cherry-pick of several commits, LibGit2Sharp reports no operation, but the next commits still wait. The tool finds them by the folder `.git/sequencer`.
- **The method** has the name `CanCommit`, like `CanCreateBranch` of 424-578. It was `HasOtherStagedChanges`, and it does more now.
- **The row of exit code 40** in `mrepo-cli.md` could be read as "no other staged files".

**Not changed, because it is wrong:**

- "No CI job runs the tests": the job `verify src/Monorepo` ran them on the same commit, on Linux.
- "A conflict with pull request 304": it was merged before this branch was created.
- "The indent in the description is not printed": the console of the tool adds it, only the console of the tests does not.
- "`Count < 1` should be `Count == 0`": `< 1` is the style of the whole tool.
- "A conflict of a renamed file has the wrong label": LibGit2Sharp has no such entry. Real merges and 200 random staging areas were tried.

**Not changed, because it is a matter of taste or gives nothing:** a helper for plain lines, another namespace for `LogText`, an enum for the kind of a change, a calculated width of the column, and a sorted state in the tests.

## Checks

- `dotnet test --project src/Monorepo/Cli/test -c Release` in five parts: 863 tests, 860 passed, 3 skipped (POSIX shells on Windows), 0 failed.
- After the review of the pull request, the built tool was run on Windows in a terminal with 80 columns: a merge with nothing staged, a merge with a conflict, a cherry-pick of two commits, the same after a commit by hand, `git am`, a rebase, a bisect, a staged file and a clean repository.
- The steps of the issue with the built tool, in a terminal on Windows and in a Linux container: a new, changed, deleted and renamed file, a file that is not staged, and the answer `n`. After the review the run was repeated on Windows, at 80 columns, with long paths and with a merge.
- Before the last fixes, the new tests also passed on Linux, and a reviewer changed the code on purpose in 43 places. 36 changes were caught. Two of the others led to the better tests above, and the rest changed nothing that this issue is about.
- After the review of the pull request, the check and its messages were changed on purpose in 24 places, and the tests caught 20. Each of the other four let one rare kind of operation through, such as a cherry-pick of several commits. The check has no list of the kinds, so it was not worth more tests.
- 1,500 random staging areas were compared with `git diff --cached`. Only the file with the mark `assume-unchanged` was missed.
- Not checked: macOS.

## Not part of this change

These defects are older:

- **Files with the mark `assume-unchanged`.** LibGit2Sharp does not report a staged new file that has it. Git sets the mark with `core.ignoreStat = true`, and then a release does not work anyway: its commit misses `version.json`.
- **The layout of the console** in `42.CLI.Toolkit` cuts characters out of long lines in all commands: [424-626](https://linear.app/424fun/issue/424-626), pull request 317 has the fix.
- `ChangeDetectorTests.AMergeHasOnlyTheFilesItChangedItself` fails on a machine with `merge.ff = only`.
