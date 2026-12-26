# Implementation of the Commit-Based Trigger System

## Overview

The review of [424-179](https://linear.app/424fun/issue/424-179/add-a-git-based-trigger-system-for-cicd-builds), which executes the whole plan of [2026-12-26 Implementation of the Commit-Based Trigger System.md](<../2026-12-26 Implementation of the Commit-Based Trigger System.md>): phases 0 to 3 of the design. `mrepo trigger plan` reads the commits of a pull request or a push, finds the affected items, and says which events run and why. `mrepo trigger run` runs the script of one of them. One parent workflow does both on every pull request and push to `main`; so far it runs the tests of `src/Monorepo`, and no other workflow changed.

The guide for users is [triggers.md](../../triggers.md).

## What Was Done

The numbers are the ones of the plan. A section without a remark was built as planned.

### 1. The plan comes from one commit

`Triggers/` has the types of the plan in sub-folders: `Snapshots`, `Ranges`, `Configuration`, `Dependencies`, `Planning`, `Output` and `Execution`. Only `GitCommitSnapshot`, `ChangeDetector` and the two context providers know git; the rest works on plain data.

### 2. The range

- When two branches were merged into each other, git has several merge bases. The commits are then the ones that the target branch does not have (`CommitRange.KnownCommit`), and the plan has a note, because the changed files can differ from the ones of GitHub.
- The subject of a commit comes from its message, not from LibGit2Sharp, which finds no end of the subject in a message with Windows line ends.
- The note about uncommitted changes also counts new files.

### 3. Affected items

- **`GlobPattern` is a matcher of its own, not a regular expression.** It follows all places of the pattern at once, so no crafted pattern can slow it down. .NET has that as `RegexOptions.NonBacktracking`, which the first version used, but such an expression takes up to 1.2 MB: see "Memory" below.
- **The case of a path in a project file makes no difference.** `..\lib\Lib.csproj` builds on Windows when the folder is `Lib`, and a lookup by the exact case lost the reference without a word. Patterns follow the rules of MSBuild too (`GlobPattern.CreateForMsBuild`): no case, and `*.*` is any file.
- A path that is in no commit any more (a deleted file, a removed submodule) is looked up without its case, so that the project that forgot to change its reference is still built.
- **A file in a git submodule counts as the submodule**, which is one entry of the commit.
- A `ProjectReference` to a build script (`generate.proj`) makes the script an input.
- `$(MSBuildThisFileDirectory)` and `$(ProjectDir)` are followed. Every other property makes the path unknown, and the plan has a note, also for links and imports. There is none for a path inside of the project's own folder, which counts anyway, nor for the places of the SDK, the packages and the build output. A `ProjectReference` to a list of items (`@(Plugins)`) is a note too.

### 4. Configuration

- An entry of `items` whose path exists only in another case is an error with a suggestion. The real item would otherwise lose its type and its events. An entry whose folder is gone stays allowed, as `mrepo.json` has two of them, and so does an entry for a submodule.
- An unknown `type` is a note. `items` that is no array, `types` that is no object, a script name with `:` and white space around a pattern or a commit type are errors.
- The check of the scripts follows `ScriptingService.FindScript` exactly: an empty script (also `null`) hides the one above it, and a file in `.mrepo/scripts` counts only when the shell is PowerShell.

### 5. Commit types, releases and trailers

- **Items below a released one that have a `version.json` of their own are not released with it.** The plan said that all items below are. `mrepo release` gives them their own versions, so a publish for them would be wrong.
- The patterns that read a subject run in linear time (`RegexOptions.NonBacktracking`). A crafted subject of 32 KB kept the first version busy for more than 100 seconds.

### 6. Commands

- `plan` also exits with 2 for problems in a **local** run that stands for a push: the commit can still be changed.
- `run` refuses a plan of another commit than the checked-out one.
- An option with a wrong value and a broken `mrepo.json` now end with a message and an input error, for every command. Both were a crash before.

### 7. Prerequisites in the existing code

- The PowerShell script runs as a block in a loop that runs once, `do { . { … } } while ($false)`, with `$LASTEXITCODE` reset before it and `$Host.SetShouldExit($LASTEXITCODE)` after it. So `return`, `break` and `continue` keep the exit code, `param` works, a table at the end is written, and a profile leaves no exit code behind. The plan had `exit $LASTEXITCODE`, which loses that table. It remains only where a policy such as AppLocker limits the language of PowerShell, because no method can be called there. A script with `using` statements has to be a file.
- The files in `.mrepo/scripts` are found in any case of the letters, also on Linux.
- `-NoProfile` and `-NonInteractive` are not used: scripts of existing users can rely on their profile and on questions.
- `ItemOptionsProvider` normalises the paths of `items`, so `./docs/site/` is the item `docs/site`. A path that is `null` or defined twice is an input error.

### 8. The GitHub Action

The action has one more input, `secrets`: a JSON object that becomes `MREPO_SECRETS` for the script.

### 9. The parent workflow

- `gate` accepts a skipped stage only when the plan has nothing for it (`[]`). GitHub empties an output that contains the value of a secret; the stage was then skipped, and the first version of the gate was green.
- A stage starts only when every stage before it succeeded or had nothing to run.
- A newer commit or a changed target cancels the older run. An edited title or description runs nothing. GitHub sends the same type `edited` for it as for a changed target, so the plan would otherwise run again for every edit, also for the ones of CodeRabbit. Such a run is a concurrency group of its own, because it could cancel the waiting run of a commit, and its skipped `gate` has another name, because GitHub takes a skipped check as passed.

### 10. This repository

The workflow file is a `dependency` of `src/Monorepo` instead of a `shared` file: a change of it runs the tests of the tool, not the events of every item. The action is in `src/Monorepo` anyway.

### 11. Documentation

As planned. The guide also has a section "Limits", with the ones that only a real use shows: a commit with `[skip ci]`, a failed run, and deployments that have no order.

### 12. Tests

`42.Monorepo.Cli.UnitTests` has 417 tests, in the folders of the code. They cover what the plan lists, with one difference: there is no golden file of a fixture repository. `TriggerPlanServiceTests` makes the whole plan of a temporary git repository instead and compares its parts, which says more when it fails.

Three groups are more than the plan asked for: `TriggerCommandTests` run the two commands with their exit codes, `ProgramTests` start the real tool with a broken `mrepo.json`, and `ItemOptionsProviderTests` cover the normalised paths.

## Checks

| Check | Result |
|---|---|
| Unit tests on Windows | 417 tests: 414 passed, 3 skipped (they need a POSIX shell), 0 failed |
| Unit tests in a Linux container (.NET SDK 10), started by `mrepo trigger run` | 412 tests: 411 passed, 1 skipped (it needs `cmd`), 0 failed |
| The jobs of the workflow simulated in that container: the merge commit of a pull request, the real steps of the action, the tool packed from the commit | `verify src/Monorepo` is planned and runs; an event that is not in the plan is refused with 2 |
| A changed file in each of the 102 projects of this repository, compared with the graph that MSBuild evaluates | 101 equal. The other one, `sdk.typescript`, also reaches the two npm packages that use it, which MSBuild does not know |
| The last 60 commits of `main`, compared with the path filters of 8 workflows | No build is lost without a good reason. 4 times only the workflow would start, because its filter names more than its tests use. 4 times only the plan would start, because `Directory.Packages.props` also reaches npm items (phase 5) |
| `mrepo trigger plan` on this branch | `verify src/Monorepo`, no notes and no problems |
| `actionlint` 1.7.12 on the workflow and on the example of the guide | Clean, but for `queue` of `concurrency`, which it does not know yet |
| The schema with a full configuration and 18 wrong ones | Accepted, and all refused |

## The review of the code

Independent reviewers read the branch three times, and others tried to refute each finding by reproducing it.

| Review | Findings | Confirmed | What it was mostly about |
|---|---|---|---|
| 1, of the whole branch | 35 | 35 | Builds that would silently not start: paths in another case, submodules, build scripts, a green gate for a skipped stage |
| 2, of the fixes | 15 | 14 | An entry for a submodule that stopped every plan, `break` in a script that returned 0, `$(ProjectDir)\..` |
| 3, of the last fixes | 6 | 6 | The memory of large plans, two kinds of missing or false notes, PowerShell under a policy, a `null` path |

None of the findings was of high severity. All confirmed ones are fixed.

### Memory

The fixes of the second review turned every path that a project names and the commit does not have into six regular expressions. A plan of a generated repository with 500 projects, each with 10 imports from `packages/`, took about 28 GB (57 MB for each project). This repository has hardly any such paths, so its own plan stayed at about 110 MB, and the tests did not show it.

| `mrepo trigger plan --base main` | Before | Now |
|---|---|---|
| 500 projects, 10 imports of missing files each | 28 GB (calculated from 25, 50 and 100 projects; a run was stopped at 9 GB) | 33 MB |
| 500 projects, 10 links with wildcards each | 3.0 GB | 34 MB |
| This repository, 1163 commits | 111 MB | 75 MB |

Missing paths are now looked up in a dictionary, and the matcher replaced the regular expressions. Both matchers gave the same answer in 61 million random cases. A test limits the memory that a graph may allocate.

## Left open

- `mrepo.schema.json` still refuses this repository's `mrepo.json` in five places that are older than this work ([424-183](https://linear.app/424fun/issue/424-183)). The new parts are accepted.
- In `ItemFullOption` the scripts and the custom values of a type win over the ones of the item. `FindScript` asks the item first, so the triggers are not affected.
- Rendered output (`mrepo list -w`, `mrepo run` without a name) still crashes on Windows when it is redirected. The new commands write plain lines.
- Phases 4 and 5 of the design, the required check, and publishing a version of `42.Monorepo.Cli` that has `mrepo trigger`.
