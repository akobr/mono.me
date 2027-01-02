# Check the release branch before writing

## Overview

This review covers [the plan](../2027-01-02%20Check%20the%20Release%20Branch%20before%20Writing.md) for issue [424-578](https://linear.app/424fun/issue/424-578), delivered in one phase. `mrepo release` now checks its branch before it writes a file. When the branch cannot be created, the command names the branch in the way, says what to do, changes nothing and ends with exit code 40. Before, it crashed after `version.json` and the release notes were written.

**What to know before the merge:**

- **The pull request of [424-507](https://linear.app/424fun/issue/424-507) changes the same lines.** It adds a check of the staged files at the same place, and the same return value. The second one to merge has conflicts in `ReleaseCommand.cs`, `releasing.md` and `mrepo-cli.md`. The solution is to keep both checks.
- **With a branch `release`, the advice differs from the issue.** The issue suggests another version in all cases. Here it does not help, because `release` is in the way of every version. The message says to rename or delete the branch.

## What Was Done

### 1. Find the branches in the way

As planned. `GetBranchesInTheWayOf` in the new `Extensions/RepositoryExtensions.cs` returns the local branches with the same name, above it or below it.

- **Deviation: on Windows and macOS the case of the letters is always ignored**, not only when `core.ignorecase` is `true`. LibGit2Sharp does not find this setting in a linked worktree. There the tool still crashed with a branch `Release`, and it moved an existing branch `Release/V.1.0.1` to the new release commit without a message.

### 2. Check before the files are written

As planned. `ProcessReleaseAsync` calls the new method `CanCreateBranch` right after the question about the commit, and returns the exit code. With the answer `n` there is no check.

### 3. The messages

| Case | Message |
|---|---|
| The same | `The branch release/v.0.2.0 already exists.` |
| | `Nothing has been changed. Delete the branch release/v.0.2.0, or start the release again and pick 'change version'.` |
| Below, or the same with another case | `The branch release/v.0.2.0 cannot be created because of the existing branch release/v.0.2.0/fix.` |
| | `Nothing has been changed. Delete the branch release/v.0.2.0/fix, or start the release again and pick 'change version'.` |
| Above | `The branch release/v.0.2.0 cannot be created because of the existing branch release.` |
| | `Nothing has been changed. Rename or delete the branch release, another version does not help.` |

**Deviation: other words than in the plan.** The reason and the advice now have a line each, and the advice always names the branch to delete. It can differ from the branch of the release.

### 4. Tests

As planned, 32 new tests. Additions:

- `RepositoryExtensionsTests` also tries to create the branch after each check, so the check and git have to agree.
- A release that is prepared, stopped at the second try, and prepared again without the old branch.
- Two branches in the way, and the branch of the release in another case.

### 5. Guides

As planned in `releasing.md` and `mrepo-cli.md`, with two additions:

- **Another branch is in the way** is a part of its own, with the advice for each kind of branch. The server has the same limit, so a branch `release` has to be renamed there too.
- **The old release can be merged already.** When its tag was forgotten, the tool offers the same version again, and the old branch is still there. So the guide first looks at `main`. The reader should then create the tag, and not delete the branch and release twice.

## After the code review

Three reviewers read the code, the tests and the guides and tried them on real repositories. Another one confirmed each finding with a run of its own.

**Fixed:**

- The case of the letters in a linked worktree, see part 1.
- **A file that is no branch stopped every release.** Tools that sync folders leave copies such as `.git/refs/heads/main 2`. The first version of the check crashed there, before this change the release worked. Now such a file is ignored.
- Five places in the guides where the advice was wrong or could lose work: an old branch that is only on the server, a branch `release` on the server, commits that are only in the old branch, a release that was taken back, and the files after a crash of the published version.
- Three gaps in the tests.

**Not changed:**

- **A damaged branch file or a lock file** that a killed git process left at the release branch. The tool does not see it and still crashes after the files are written. Git itself refuses this branch too, and it is not an existing branch.

## Checks

- All tests of `src/Monorepo/Cli/test` in a Release build on Windows: 867 tests, 864 passed, 3 skipped (POSIX shells), 0 failed. Before the change there were 835.
- The built tool was run in a terminal with the steps of the issue, with a branch `release`, with the answer `n`, and in a linked worktree. The exit code is 40, `git status` is clean and the old branch is at the same commit. With `n` the files are written and the exit code is 0.
- The code was changed on purpose in 23 places. The tests missed 4 of them, and the new tests cover these.
- The first version of the new tests passed in a Linux container. The final one runs on Linux in the pull request. Not checked: macOS.
