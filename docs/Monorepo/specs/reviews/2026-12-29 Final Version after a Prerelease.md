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

- **Deviation: the tool still stops when nothing has changed since the last stable release.** The plan let it go on after every prerelease. The highest prerelease can be in another branch, or older than the last stable release of this one. The tool then offered an empty `2.0.0`. Now it ends with `No changes has been detected`, as before.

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

## Checks

- `dotnet test --project src/Monorepo/Cli/test -c Release`: 615 tests, 612 passed, 3 skipped (POSIX shells on Windows), 0 failed. Before the change there were 573.
- The built tool was run in a terminal from `1.0.3` over two betas and their tags to `2.0.0` without a new commit, and then to `2.0.1`.
- Three reviewers read the code, the guides and the tests against the running tool, and a second one checked the findings on the code and the guides. The deviation in part 1 comes from there. For the tests, the code was changed on purpose in several places to see if a test fails.
- Not checked: Linux and macOS.

## Not part of this change

- A version in `version.json` that is higher than the last tag: [424-564](https://linear.app/424fun/issue/424-564).
- A support branch such as `support/1.x` gets the offer `2.0.0` after `2.0.0-beta.1` on `main`: [424-580](https://linear.app/424fun/issue/424-580).
- The other defects without an issue from [the review of 424-180](2026-12-28%20Detailed%20Documentation%20of%20mrepo.md) are now the issues 424-577 to 424-592.
