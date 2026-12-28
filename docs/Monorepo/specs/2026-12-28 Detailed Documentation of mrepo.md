# Detailed documentation of mrepo

Issue [424-180](https://linear.app/424fun/issue/424-180/write-better-and-more-detailed-mrepo-documentation-starting-with-the): someone new to `mrepo` can set it up and release with the documentation alone. The release process comes first.

## Problem

The documentation in `docs/Monorepo` does not carry a new user from an empty folder to a finished release:

- The release guide is short, and one of its statements is wrong: it calls the release tag optional.
- Two documents are only a placeholder, and a third one ends with a TODO and a TBC.
- The lists of commands and options are not complete, and nothing says what a command asks, writes or returns.
- There are two road maps with different content.

## Current State

From the code at `233881022` and from runs of its Release build in a pseudo-terminal, in throwaway repositories. Paths of code are relative to `src/Monorepo/Cli/src/`.

### The tag is not optional

The issue asks to confirm this first. It is confirmed:

| Situation | What the next `mrepo release` does |
|---|---|
| The first release `v.1.0.0` is merged, but not tagged | Says "There is no release yet", asks for the first version again, offers `0.1-alpha`, and lists all old changes again |
| `v.1.0.0` is tagged, the release `v.1.1.0` is merged but not tagged, then a fix follows | Offers `v.1.1.0` a second time, with the changes of both, and would overwrite the notes of the first `1.1.0` |
| The same after `git tag v.1.1.0 <release commit>` | Offers `v.1.1.1` with the fix only |

The reason is `Operations/Strategies/AllReleasesOpStrategy.cs:48`: releases are read only from git tags. The release commits in the history are skipped as changes (`Git/GitHistoryService.cs:135`), but they do not stop the walk.

### Documents

| File in `docs/Monorepo` | State |
|---|---|
| `releasing.md` | 55 lines. "Create a release tag (optional)", no word about what can be released, the menu, merge strategies or problems |
| `dependency-management.md`, `coding-standards.md` | "this section is *under construction*" |
| `commit-messages.md` | A short text since 424-179. Does not say which commits count for an item, what happens to other messages, or how links to issues work |
| `good-habits.md` | `TODO: Explain Microsoft.Build.Traversal SDK`, `TBC (mrepo.json)`, no TUnit |
| `mrepo-cli.md` | A list of commands with one line each; almost no arguments, options, questions or exit codes |
| `mrepo-json.md` | One example. Missing: `repo.folders`, `release.createReleaseBranch`, `isSuppressed`, `startupProject`, defaults, and what each option changes |
| `road-map.md` | An older copy of `docs/42for.net/monorepo/road-map.md` |

There is no guide for the first steps. `README.md` starts with links to single topics.

## Proposed Changes

### 1. The code stays as it is

This issue changes documents only. The guides describe what the tool does today: **the release commit and the tag are both needed.**

Making the tag optional is its own issue, [424-206](https://linear.app/424fun/issue/424-206/find-past-releases-from-release-commits-with-tags-only-as-a-shortcut). It needs decisions and tests, and its "Done when" already asks to change `releasing.md` again. Defects found on the way are listed in the review, not fixed here.

### 2. `releasing.md`: the whole flow

A new text with these parts:

1. The flow on one page: prepare, merge, tag, push.
2. What the release commit and the tag each do, and what is missing without them.
3. What has to be there before the first release.
4. What can be released: an item with its own `version.json`, what belongs to it, and the names of the tag, the branch and the notes.
5. The steps, with the real output of the tool and every choice of the menu.
6. How to merge: rebase, merge commit, squash.
7. How the version is calculated, with a link to `versioning.md` for the details.
8. What gets into the release notes.
9. A release by hand, without the automatic commit.
10. When something goes wrong: each message of the tool with its reason and the way out.
11. Limits.

### 3. `getting-started.md` (new)

From an empty folder to the first tagged release, with a repository, a workstead and a project. Every command in it is run once from the start, exactly as written.

### 4. References

- `mrepo-cli.md`: every command with its alias, arguments, options, questions, what it writes, and the exit codes. A table for looking up, not a tutorial.
- `mrepo-json.md`: every key with its type, default and effect, also the ones that have no effect today (`repo.folders`, and `release.createReleaseBranch`, which changes only the preview). The example stays, shortened to what is common.

### 5. The unfinished documents

- `dependency-management.md`: how central package management works, the hierarchy of `Directory.Packages.props`, and the commands for packages.
- `coding-standards.md`: what a new repository gets (`.editorconfig`, StyleCop, Sonar), how to change a rule and how to switch the analyzers off for a project.
- `commit-messages.md`: the exact format, which commits count for an item, unknown and harmless changes, breaking changes, links to issues, merge commits.
- `good-habits.md`: the machine view with `Microsoft.Build.Traversal`, what belongs into `mrepo.json`, and TUnit in the list of test frameworks.

### 6. One road map

`docs/42for.net/monorepo/road-map.md` is the newer one, it is published on the website, and the issues in Linear link to it. It stays. `docs/Monorepo/road-map.md` only points to it, so old links keep working.

### 7. Links and small corrections

- `README.md` lists all guides in the order in which a new user needs them.
- `CLI/package-readme.md` (the readme of the NuGet package) gets the missing commands.
- Statements in other guides that the code contradicts, broken links and wrong names, where they were found while checking.

`docs/Monorepo/specs/` stays untouched, except for this document and its review.

## Checks

- Every command line in the guides is run with the built tool, and the shown output is its real output.
- The lists of commands, options and configuration keys are compared with the code by a script, in both directions.
- Every link to a file or a heading in `docs/Monorepo` exists.
- A reader who knows only the documents follows them from an empty folder to the second release.
