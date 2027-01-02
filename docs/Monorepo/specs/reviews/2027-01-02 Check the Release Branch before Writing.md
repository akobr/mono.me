# Check the release branch before writing

## Overview

This review covers [the plan](../2027-01-02%20Check%20the%20Release%20Branch%20before%20Writing.md) for issue [424-578](https://linear.app/424fun/issue/424-578), delivered in one phase. `mrepo release` now checks its branch before it writes a file. When the branch cannot be created, the command names the branch in the way, says what to do, changes nothing and ends with exit code 40. Before, it crashed after `version.json` and the release notes were written.

**What to know before the merge:**

- **The pull request of [424-507](https://linear.app/424fun/issue/424-507) changes the same lines.** It adds a check of the staged files at the same place, and the same return value. The second one to merge has conflicts in `ReleaseCommand.cs`, `releasing.md` and `mrepo-cli.md`. The solution is to keep both checks. One place has no conflict but needs a change too: the sentence `With **yes** the tool first checks that nothing else is staged` in `releasing.md` then has to name the check of the branch as well.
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

## After the review of the pull request

A bot reviewed the pull request. Each finding was tried on real repositories first. Three led to a change, none of them in the behaviour of the tool.

**Changed:**

- **The guide could miss a merged release.** `git log --grep "^release:"` finds nothing when a squash replaced the message of the release commit. The reader then deletes the branch and releases the same version twice. The command that the bot suggested, `--grep "release of Shop/v.1.1.0"`, misses the release too when the body of the squash is empty. The guide now looks for the commits of the release notes, which the release commit always adds. The same command was in `A release has no tag`, so it is changed there too.
- **The guide said nothing about the letter case.** Now it does.
- A comment in `CanCreateBranch` says why the length of a name decides the advice.

**Not changed:**

| Finding | Why not |
|---|---|
| Follow `core.ignorecase = false` on Windows and macOS | It brings the crash after the files are written back, or moves an old branch without a message. It does not help on a disk that tells the letters apart either, because git leaves the setting out there and does not write `false`. |
| A branch that is only in `packed-refs` is not in the way | It is. The new branch becomes a file, and the old name then points to the same file. `git branch -D` of the old branch deleted the release branch too. |
| One method for this check and the one of 424-507 | Not needed. In a trial merge both checks stand one after the other, and the old check in `PrepareInGit` is already removed by 424-507. |
| No check in a `DEBUG` build without `TESTING` | There is no such build. `Cli.csproj` sets both for `Debug`, and with another platform the tool does not compile. |
| Back to the menu instead of the end | The issue asks for an exit code. The menu also keeps the commits it has read at the start, so after a `git pull` in another terminal it would prepare a wrong release. |
| `already exists` for a branch in another letter case | The message is right and names the branch to delete. |
| A branch that appears between the check and its creation | It needs another process in the same moment. |

**Known limit:** on a disk of Windows or macOS that tells the letters apart, the tool stops for `Release/V.1.0.1` although git could create the branch. Such a disk has to be set up on purpose, and the answer `n` or another name of the old branch solves it.

## Checks

- All tests of `src/Monorepo/Cli/test` in a Release build on Windows: 867 tests, 864 passed, 3 skipped (POSIX shells), 0 failed. Before the change there were 835.
- The built tool was run in a terminal with the steps of the issue, with a branch `release`, with the answer `n`, and in a linked worktree. The exit code is 40, `git status` is clean and the old branch is at the same commit. With `n` the files are written and the exit code is 0.
- The code was changed on purpose in 23 places. The tests missed 4 of them, and the new tests cover these.
- The first version of the new tests passed in a Linux container. The final one runs on Linux in the pull request. Not checked: macOS.
