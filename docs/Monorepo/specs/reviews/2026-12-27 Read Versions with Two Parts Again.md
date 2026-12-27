# Read versions with two parts again

## Overview

This review covers [the plan](../2026-12-27%20Read%20Versions%20with%20Two%20Parts%20Again.md) for issue [424-502](https://linear.app/424fun/issue/424-502/mrepo-release-and-new-version-crash-since-the-update-to-semver-3), delivered in one phase. `mrepo` reads versions such as `1.0` and `0.1-alpha` again, so `release`, `new version` and `update version` work. A release or an update keeps the number of parts in `version.json`, and the version from the command line is used. All nine steps of the issue pass with the built tool.

**What to know before the merge:**

- With three parts in `version.json`, the tool now offers three: step 9 of the issue offers `1.1.0`, not `1.1`.
- `mrepo release` still calculates from the last tag only. When `version.json` is ahead of it, for example after `mrepo update version 2.0.0`, it offers the lower version. See "Found and not fixed".

## What Was Done

### 1. One place that reads a version

As planned: `Versioning/VersionText.cs`, and all 22 calls go through it.

- **Addition: a number above 2147483647 is refused.** Semver 3 has no limit, but the version library reads the numbers as `int`. A typed `1.0.99999999999` was written to `version.json`, and then `show versions` crashed. Semver 2 refused it too.

### 2. The next version

As planned: `GetNextMajor`, `GetNextMinor` and `GetNextPatch` in `Extensions/SemVersionExtensions.cs`, and the suffix in `ExactVersionsOpStrategy`.

- **Deviation: `ToVersion` is now `ToNumericVersion`.** Semver 3 has its own method `SemVersion.ToVersion()`, which hid the extension of the CLI and throws for a prerelease and for metadata.

### 3. `version.json` keeps its number of parts

As planned: `IVersionTemplate.HasPatch` and `VersionTemplate.CreateLike`. The constructor of `VersionTemplate` that takes only a `SemVersion` is gone. It dropped the patch number, and nothing used it any more.

- **Deviation: a release compares the text of `version.json`, not the version.** The old check compared the new version with the one that git counts. On a public branch both can be `1.0.2` while the file holds `1.0`, and then a typed `1.0.2` was not written. The new check is `ReleasePreview.IsVersionFileOutdated`. When the text stays the same, the file is not written, so it keeps its comments. The release commit still takes a `version.json` that `update version` or `new version` wrote without a commit.
- **Addition: a `version.json` without `version`** (`"inherit": true`) takes the version of the parent in `DefinedVersionOpStrategy`. It threw a `KeyNotFoundException`, and `release` now reads this value.
- **Addition: a trailing comma in `version.json`** no longer crashes `release` and `update version`. Reading accepted it, writing did not.

### 4. Questions about a version

As planned: a validator in `ConsoleExtensions.AskForVersionTemplate`, also used by `new project` and `new workstead`, and the next patch version for a release with only harmless or unknown changes.

- **Addition:** when `1.0` was offered for `1.0.4`, it means `1.0.4` again also after another version was typed in between. Before, the second `1.0` was `1.0.0`, which was already released.

### 5. The version from the command line

As planned, for `new version` and `update version`.

- **Addition: `update version` works in the root.** It looked for changes in the folder `.`, which no commit has, so it always said "There are no changes". It now counts the changes of `src`, as `release` does. The bug is older than Semver 3, but the issue asks for the next version after a fix, and most repositories have their only `version.json` in the root.
- **Addition: `new version` without any `version.json`** says that the root needs one first. It said that there is already one.

### 6. Tests

`src/Monorepo/Cli/test` with 109 tests. 68 of them run the commands on a real git repository, with the services of `Startup` and a console that answers from a script.

- The tool keeps the root of its repository in a static field. The tests set it by reflection and put it back, and they do not run in parallel.
- The tests for the additions above were also run on the code without them: all of them fail there.

### 7. Documentation

`versioning.md`, `mrepo-cli.md` and `CLAUDE.md` as planned. Also `CLI/package-readme.md`, which has the same list of commands, and the example in `releasing.md`.

## Checks

| Check | Result |
|---|---|
| Unit and command tests on Windows | 109 passed |
| The same on Linux (Ubuntu 22.04 in WSL, Release build) | 109 passed |
| The nine steps of the issue in a pseudo-terminal | Before: all fail as described. After: all pass |
| 54 more scenarios in a pseudo-terminal: releases with two and three parts, prereleases, public branches, six releases in a row with `release tag`, wrong texts, a `version.json` that is missing, not committed or has comments | All pass |
| Together with [PR 288](https://github.com/akobr/mono.me/pull/288) (424-179), all tests of the CLI one after another | 573: 570 passed, 3 skipped (POSIX shells) |

The merge with PR 288 has one conflict, in the line about `Cli/` in `CLAUDE.md`. The line needs the texts of both.

Not checked: macOS, and the other test projects of the solution. Nothing else references the CLI. No workflow on `main` runs the tests of the CLI. PR 288 adds one.

## Code review

Three reviewers checked the code, the behaviour of the built tool, and the tests and documents. Three others tried to refute what they found, and could refute nothing. Most additions above come from there.

A second round checked these fixes. It found one regression: the release commit left out a `version.json` that was written but not committed. It is fixed and has a test.

Another reviewer tried to show that a point of the issue is not met, with 414 scenarios on the build before the review of the PR: releases, first releases and `update version` in the root, a workstead and a project, on public and other branches. None failed, and every point is met.

### Found and not fixed

All of these are older than this change or outside of the issue:

| Problem | Example |
|---|---|
| `release` ignores a `version.json` that is ahead of the last tag | `2.0.0` in the file and the tag `v.1.0.3`: a feature offers `1.1.0`, and Enter lowers the file. A first release always offers `0.1-alpha` |
| `update version` and `release` replace a version with `{height}` | `1.0.0-beta.{height}`: `update version` offers `0.1-alpha`, or the version of the parent. Before, both crashed. The user sees the version and must confirm it. `new version` next to such a file also names the other version |
| A `version.json` that `System.Text.Json` cannot read ends `release` and `update version` with "Total mayhem", after all questions | `{ 'version': '1.0' }`, which the version library reads. Nothing is written and no branch is created |
| A new `version.json` always has `"inherit": true` | `new project` and `new workstead` in a repository without a `version.json` in the root create a file that the version library refuses |
| Releases named only in the annotation of a tag are not found | The tag `v.1.0.0` with the text `Shop/v.1.4.0`: `release` in `src/Shop` says "There is no release yet" |
| With two parts in the file, the patch number of a build differs from the tag of the release | Named in the issue under "Decide after the fix" |

### Review of PR #293 by CodeRabbit and Grok

Every finding was checked first, with the built tool where the tool shows it. Two reviewers then tried to refute the verdicts and looked for regressions in the fixes. Five findings led to a change, one of them only in part. Of the 13 new test cases, 12 fail without the fixes. The other one guards a case that already worked.

| Finding | Verdict |
|---|---|
| CodeRabbit: an empty version, `mrepo update version " "` or `new version " "`, starts the questions | **Right, fixed.** A script with an empty variable waited for an answer. The commands now refuse every text that is no version, with exit code 2 |
| CodeRabbit and Grok: the version after `1.0.2147483647` is too high for the tool | True, not changed. It needs a tag with exactly this number, because every higher one is refused. The conversion to `int` in `ToNumericVersion` is safe: all its versions come from `VersionText` or from `System.Version` |
| Grok: no workflow runs these tests, so merge together with PR 288 | True, no change needed. The order does not matter: both ways give the one conflict in `CLAUDE.md`, and `Cli.UnitTests.csproj` and `42.mono.slnx` are the same in both |
| Grok: a `version` that is no text is read in two ways | **Right in part, fixed.** `null` crashed `update version` and `release`, and a version without quotes crashed `update version`. Both places read it in the same way now. `show versions` and `release` still crash for `"version": 1.0`, because the version library refuses such a file |
| Grok: `ReadVersionText` should return `null` for a file that it cannot read | Declined. `null` means that the version comes from the parent. A release would compare the parent's version and could leave the broken file without a word |
| Grok: `update version` writes the file again when nothing changed, and drops its comments | **Right, fixed** in `ReleaseHelper.UpdateVersionFile` |
| Grok: `update version 2.0` shows a wrong current version for `1.0-beta.{height}` | **Right, fixed.** It showed the version of the parent, or "unknown". It shows the text of the file now |
| Grok: the result of `UpdateVersionFile` is ignored | True, but harmless. It is only false for a file with the content `null`, and the commands crash before they get there, as they did before |
| Grok: "There are only unknown changes [0]", "processed", and `1.0.0` for `1.0` in `new version` | **Right, fixed.** All three are older than this change |
| Grok: `ItemOpsStrategy` is not used | True, but older and not part of this issue |
| Grok: the release commit always takes `version.json` | Intended, see "What Was Done", section 3 |
| Grok: a `GitSandbox` takes at most 59 commits, and leaves its folder when the constructor fails | True, but no test comes close: the largest has a handful of commits |
| Grok: `NuGetFeedManager` reads each version twice | True, but older and without an effect |
| Grok: build metadata of a typed version is in the tag, the branch and the path of the notes | True, and it works: `release`, `release tag` and the next release with `1.0+build.1` pass. The version is written as typed |
