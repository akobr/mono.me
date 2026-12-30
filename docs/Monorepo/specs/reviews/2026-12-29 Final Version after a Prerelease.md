# Final version after a prerelease

## Overview

This review covers [the plan](../2026-12-29%20Final%20Version%20after%20a%20Prerelease.md) for issue [424-576](https://linear.app/424fun/issue/424-576), delivered in one phase. After `2.0.0-beta.1`, `mrepo release` now offers `2.0.0`, also without a new commit. The release notes of a final version have the changes of all its betas.

**What to know before the merge:**

- **The notes of a final version are longer than before.** They have all changes since the last stable release, not only the ones since the last beta.
- **The next beta is still typed by hand**, with `change version`. The tool prints a line about it.
- **`mrepo update version` is not changed.** It still offers `1.0.1-beta.1` for a fix after `1.0.0-beta.1`.
- The branch starts from `feat/424-180`, because the guide text that it changes is only there.

## What Was Done

### 1. The offered version

As planned. `GetNextStable` in `Extensions/SemVersionExtensions.cs` holds the rule, and the new enum `ReleaseChange` is the greatest change. After a stable release everything works as before.

- **Deviation: the tool still stops when nothing has changed since the last stable release.** The plan let it go on after every prerelease. The highest prerelease can be in another branch, or older than the last stable release of this one. The tool then offered an empty `2.0.0`. Now it ends with `No changes have been detected`, as before.
- **Deviation: a prerelease of another branch does not count.** This comes from [the code review](#after-the-code-review).

### 2. The changes in the preview and in the notes

As planned. The new class `ReleaseChanges` sorts the commits, and `ReleasePreview.Changes` picks the list by the version in the preview. The option `show unknown changes` follows it too.

### 3. The messages

As planned.

### 4. Tests

As planned, with these additions:

- Three rows of `Release_TheNextOne` had the old behaviour, not two. The one with two parts in `version.json` is the third.
- `ScriptedConsole` now writes the change list of the preview. Before this, no test could see it.
- Tests for the newest of several stable releases, for a prerelease in another branch, and for a release with only harmless or only unknown changes.

### 5. Guides

`releasing.md` and `versioning.md` as planned. The steps around the old behaviour are removed.

- **Addition: `mrepo-cli.md`** says that the published version `1.2.0-g946c3335e0` does not have this yet, and what to do there.
- **Addition: the rule for `0.x`** has its own row and sentence, because `0.9.1-beta.1` with a breaking change gives `1.0.0` and not `0.10.0`.

## After the code review

Done on 2026-12-30. The review of the pull request found one mistake of this change and several smaller points.

**Fixed:**

- **The tool offered the final version of a beta that the branch does not contain.** With the tags `v.1.0.3` on `main` and `v.2.0.0-beta.1` in the branch `next`, a fix on `main` was offered as `2.0.0`, without the changes of the beta. Before this change the offer was `2.0.1-beta.1`, so it got worse. Now such a prerelease is left out, the offer is `1.0.4`, and a line says why. `GetReleasesToCountFrom` in `ReleaseCommand.cs` looks for the commits of the prereleases in the history of `HEAD`.
  - The review suggested to go on as after a stable release. That would offer `2.0.1-beta.1` again, and the notes would miss the changes from before the start of the branch `next`. So the prerelease is not used at all, also not as the place where the changes start.
  - A stable release of another branch still counts, see 424-580 below.
  - After a squash or a rebase, the tag of the beta is on an old commit, so the beta does not count. The offer can then be lower than the version in `version.json`. This is in the guide. [424-564](https://linear.app/424fun/issue/424-564) is about the version in the file.
- **The changes of a beta were lost when it was merged after its stable version.** This is older than this change. With `2.0.0-beta.1` in `next` and then `2.0.0` on `main`, a merge of `next` was offered as `2.0.1`, and the breaking change of the beta was in no notes. Now the changes of a stable version always start at the last stable release, and the offer is `3.0.0`.
- **A commit of the type `:sparkles:` was in the notes twice.** This is older than this change. It happens only with a second colon, such as `:sparkles:(api): add a search`, because the tool does not know `:sparkles: add a page`. That part stays open in [424-585](https://linear.app/424fun/issue/424-585).
- **An empty beta.** After `2.0.0-beta.1` without a new change, `2.0.0-beta.2` can be typed. The tool now says `There are no changes since 2.0.0-beta.1.`, and still lets you release it.
- The enum `ReleaseChange` is now in `Versioning`, because `SemVersionExtensions` uses it. The comment about `0.x` in `GetNextStable` says what happens when the final version is too low. `No changes has been detected` is now `No changes have been detected`. In `mrepo-cli.md` the old text stays, because it describes the published version.

**Found by CodeRabbit in the second round, and fixed:**

- **Released changes were listed again after the merge of an old branch.** The tool looked only 100 commits back from the last release. A branch that started before them led to changes that are already released, so `2.0.0` was offered and not `1.1.0`. This limit is older than this change, but this change made it worse for a merged beta: the beta was no longer a place where the reading stops. Now `CreateStopSet` in `GitHistoryService.cs` takes the whole history of the release. This was the first case of [424-581](https://linear.app/424fun/issue/424-581). The second case stays open.
- **A breaking change behind many unknown changes was missed.** The tool stopped reading after 1,001 unknown changes, without a message. This matters more now, because the final version reads back to the last stable release. The limit is removed. The report still has at most 200 commits without a type.
- **The check of each commit is much faster.** The limits also kept the tool quick, so it now compares the ids of the folder in two commits (`CommitExtensions.cs`) and does not make a diff. All 2,960 commits of this repository, for the folder `src`, take 0.4 seconds, before 8 to 10 seconds. The list of changes is the same, checked for seven folders.
- `mrepo update version` uses the same code, so it gets all three.

**Not changed:**

- **The history is read twice after a prerelease.** The second walk stops earlier than the first one, and it happens only after a prerelease.
- **`ReleaseChanges` searches in arrays and not in sets.** They hold the few types of `mrepo.json`.
- **`ShowVersionAfterPrerelease` compares the offered version with the final one.** It only picks the text of the message, the rule stays in `GetNextStable`. The tests cover both texts.

## Checks

- `dotnet test --project src/Monorepo/Cli/test -c Release`: 637 tests, 634 passed, 3 skipped (POSIX shells on Windows), 0 failed. Before the change there were 573.
- The built tool was run in a terminal from `1.0.3` over two betas and their tags to `2.0.0` without a new commit, and then to `2.0.1`.
- Three reviewers read the code, the guides and the tests against the running tool, and a second one checked the findings on the code and the guides. The deviation in part 1 comes from there. For the tests, the code was changed on purpose in several places to see if a test fails.
- After the code review, three more reviewers did the same for its fixes. They found that the first version of the fix could miss a beta when a commit has a wrong date, and that some tests were too weak. Both are corrected, and eight changes on purpose are now caught. For the findings of CodeRabbit, each new test fails without its fix.
- The tests run on Linux in the pull request. Not checked: macOS.

## Not part of this change

- A version in `version.json` that is higher than the last tag: [424-564](https://linear.app/424fun/issue/424-564).
- A support branch such as `support/1.x` gets the offer `2.0.1` after the stable release `2.0.0` on `main`: [424-580](https://linear.app/424fun/issue/424-580).
- The other defects without an issue from [the review of 424-180](2026-12-28%20Detailed%20Documentation%20of%20mrepo.md) are now the issues 424-577 to 424-592.
- Two older defects that the last review found, both without an issue: `mrepo release` crashes when the git configuration has `merge.conflictStyle = zdiff3`, after it has written the files and created the branch. And a release that is listed in an annotated tag of a parent item is never found.
