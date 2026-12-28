# Detailed documentation of mrepo

## Overview

This review covers [the plan](../2026-12-28%20Detailed%20Documentation%20of%20mrepo.md) for issue [424-180](https://linear.app/424fun/issue/424-180/write-better-and-more-detailed-mrepo-documentation-starting-with-the), delivered in one phase. The guides in `docs/Monorepo` now lead from an empty folder to the second release, and the lists of commands, options and configuration keys match the code. Only documents changed.

**What to know before the merge:**

- **The release tag is not optional.** The old guide said so, and it was wrong: without the tag the next `mrepo release` offers the same version again and overwrites the release notes. The guide now says that the release commit and the tag are both needed. [424-206](https://linear.app/424fun/issue/424-206/find-past-releases-from-release-commits-with-tags-only-as-a-shortcut) can change that in the code.
- **The guides describe the tool as it is, with its defects.** Where a step fails today, the guide shows the way around it. These places have to change together with the fix. See "Found and not fixed".

## What Was Done

### 1. The code stays as it is

As planned.

### 2. `releasing.md`: the whole flow

As planned, with all eleven parts. The output in the guide is the real output of the tool.

- **Addition: a release with a merge commit or a squash.** All ways to merge were run. A squash works only when the first line of the message stays `release: release of <tag>`. GitHub adds ` (#12)` to it by default, and then `mrepo release tag` crashes. The guide shows the `git tag` command for this case.
- **Addition: prerelease versions**, and fixes of old versions.
- **Addition: how to take a release back**, before and after the push of the tag.

### 3. `getting-started.md` (new)

As planned: a repository, a workstead, a project, the first release and the second one. The steps were run as one script, with the current build and with the published version 1.2.0.

- A generated repository needs small corrections by hand before it builds and tests. The guide has them as a step, with the reason.
- **Addition: the steps to add `mrepo` to an existing repository.**

### 4. References

As planned, for `mrepo-cli.md`, `mrepo-json.md` and `CLI/package-readme.md`.

- Keys and options without any effect are marked as such, so nobody has to find it out by trying.

### 5. The unfinished documents

As planned. No "under construction", TODO or TBC is left.

- **Addition: `building.md` is rewritten too.** The plan did not name it. It did not say which script runs when, how a traversal file or a profile is found, or which variables a script gets, and the other guides need to link to that.
- `why-centralized-dependencies.md` got only small corrections.

### 6. One road map

As planned: `docs/Monorepo/road-map.md` points to the one of the website.

### 7. Links and small corrections

As planned. `README.md` lists all guides in the order of use.

- **Addition: `structure.md`** says how the tool finds worksteads and projects in the folders.
- **Addition: `versioning.md`** had wrong numbers in its examples.

### 8. Changes after the review

Six reviewers read the documents against the running tool, one of them as a newcomer who knew nothing else. They found 72 points, some of them twice. The important ones, all corrected:

- **An existing repository could not be released with the guide.** It needs a `version.json` in the root, and `mrepo new version` cannot create the first one. "Add mrepo to an existing repository" now has all steps.
- **Prereleases were missing.** After `2.0.0-beta.1` the tool never offers `2.0.0`. `releasing.md` has a new part for it.
- Some blocks of commands mixed the root of the repository with the folder of the item, so they failed in both. They now say where they run.
- `mrepo release tag` can find an older release commit when the history has merge commits. The guide says to run it right after the merge, and to check the version in the message.
- `dotnet add package` fails in a workstead with its own `Directory.Packages.props`, when the root already has the package.
- Two traversal files with the default pattern in one folder break every build.
- The list of differences of the published version 1.2.0 was too short, for example `build` and `run` do not work on Linux there.
- **TUnit needs only one setting**, the runner in `global.json`. The first text named two.

Three new reviewers then checked every corrected statement and followed the guides once more. They found 11 smaller points, all corrected too. Because of one of them, the guide was also run on Linux:

- `mrepo new repository` writes `src\Directory.Build.proj` as a file name into the root there, and a build needs PowerShell 7 or `"shell": "bash"`. `getting-started.md` has a part "Linux and macOS" with both corrections.
- The published version 1.2.0 cannot build on Linux at all. `mrepo-cli.md` shows how to install the code of `main` as a tool.
- A `version.json` without `publicReleaseRefSpec`, its own or an inherited one, gives every package a suffix with the commit. The examples now have it.

## Checks

| Check | Result |
|---|---|
| All steps of `getting-started.md` as one script on Windows, in an empty folder | Pass with the current build and with the published 1.2.0 |
| The same on Linux (Ubuntu 22.04 in WSL) with the current build and bash, up to the tag and the package of the first release | Pass, with the two corrections of the guide |
| Packing and installing the tool from a clone, as in `mrepo-cli.md` | Pass |
| Releases: rebase, merge commit, squash with and without a suffix, two and three parts, an existing branch, changed notes, a removed tag, a shallow clone, a prerelease | As the guide says |
| The examples of `mrepo-json.md`, `coding-standards.md` and `building.md` in throwaway repositories | Pass |
| Commands, options, keys, features and exit codes compared with the code by a script, in both directions | None is missing, except two keys of the tool's own `app.config.json` (`logging.logFilePath`, `logging.sentryDsn`), which are not part of `mrepo.json` |
| Links to files and headings in `docs/Monorepo` and `docs/42for.net` | 0 broken |
| New links to other websites | All answer with 200 |
| Beta and final version, the same release for the second time, taking a release back: every block of commands as written | Pass |
| Six reviewers, each with own runs in throwaway repositories | 72 points, corrected, see part 8 |
| Three reviewers for the corrected text | 11 points, corrected, see part 8 |

Not checked: macOS, PowerShell 7 on Linux, and a real GitHub repository. The merge methods were run with git in local repositories.

## Found and not fixed

Only documents change here. The guides describe these defects or show a way around them.

### With an issue

| Issue | Defect | Guide that has to change with the fix |
|---|---|---|
| [424-206](https://linear.app/424fun/issue/424-206) | Releases are found only by their tags | `releasing.md` |
| [424-564](https://linear.app/424fun/issue/424-564) | A `version.json` that is ahead of the last tag is ignored | `releasing.md`, `versioning.md` |
| [424-507](https://linear.app/424fun/issue/424-507) | Other staged files go into the release commit | `releasing.md` |
| [424-508](https://linear.app/424fun/issue/424-508) | A breaking commit is listed twice in the notes | `releasing.md`, `commit-messages.md` |
| [424-509](https://linear.app/424fun/issue/424-509) | `release tag` crashes on a squashed release commit | `releasing.md` |
| [424-510](https://linear.app/424fun/issue/424-510) | `new repository` crashes without StyleCop, and writes wrong file names on Linux | `getting-started.md`, `mrepo-cli.md` |
| [424-513](https://linear.app/424fun/issue/424-513) | The generated script `dotnet run src` fails | `getting-started.md`, `mrepo-json.md` |
| [424-503](https://linear.app/424fun/issue/424-503), [424-504](https://linear.app/424fun/issue/424-504), [424-505](https://linear.app/424fun/issue/424-505), [424-506](https://linear.app/424fun/issue/424-506) | The package commands change, lose or hide packages | `dependency-management.md`, `mrepo-cli.md` |
| [424-511](https://linear.app/424fun/issue/424-511), [424-512](https://linear.app/424fun/issue/424-512) | `build` with a wrong `--path` or an unknown profile | `building.md`, `mrepo-cli.md` |
| [424-514](https://linear.app/424fun/issue/424-514), [424-515](https://linear.app/424fun/issue/424-515) | `exclude` with `version` or `release` has no effect | `mrepo-json.md` |
| [424-183](https://linear.app/424fun/issue/424-183) | Keys without effect (`repo.folders`, `createReleaseBranch`), and a schema file that does not match the code | `mrepo-json.md` |
| [424-501](https://linear.app/424fun/issue/424-501) | Generated test projects do not build; `build` in the root looks for the traversal file in the wrong folder | `getting-started.md`, `building.md` |

### Without an issue

| Area | Defect |
|---|---|
| Release | After a prerelease the final version is never offered, and without a new commit in the folder it cannot be released at all |
| Release | `release tag` can find an older release commit in a history with merge commits (`Git/GitHistoryService.cs`, `FindFirstCommit` goes into the merged branch first) |
| Release | When the release branch already exists, the tool crashes after it has written `version.json` and the notes |
| Release | The next version comes from the highest tag of all branches, so a fix in `support/1.x` gets a version after `2.0.0` |
| Release | A merged branch that is older than 100 commits brings released changes back. A change that is merged while a rebased release waits is in no release notes |
| Release | Comments in `version.json` are lost |
| Commit messages | A word such as `API-key` at the start of a description is taken as an issue and removed from the notes. Without `issueUrlTemplate` it is lost completely |
| Commit messages | The emoji codes that `new repository` writes to `mrepo.json` never match a commit |
| New content | A new `mrepo.json` has no `chore` in the harmless types, and `useFullProjectNames` instead of `useFullProjectName` |
| New content | `new version` cannot create the first `version.json` of a repository |
| New content | A new test project has no reference to the tested one |
| Packages | `new package` and `update package` crash without a connection, also when the version is given |
| Packages | `update package` with an unknown id writes the version to the package that is picked from the list |
| Configuration | A wrong value of `createReleaseBranch`, or a list instead of a text, crashes every command, also `--help` |
| Configuration | The value of a type wins over the one of the item |
| Build | `build --run` without a script fails when the path of the repository has a space (`Commands/BuildCommand.cs`, no quotes around the project file) |
| Published package | The code in `main` has the version `1.1.x`, the package on nuget.org is `1.2.0-g946c3335e0`. After a release of `main`, `--prerelease` would still install the old one |

Outside of these documents: the root `README.md` links to `docs/Texo/README.md` and `docs/Cetris/README.md`, which do not exist, and `CLAUDE.md` says that `mrepo` enforces the conventional commits, but nothing is enforced.
