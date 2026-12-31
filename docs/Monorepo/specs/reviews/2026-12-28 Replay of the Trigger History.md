# Replay of the Trigger History

## Overview

The review of [424-565](https://linear.app/424fun/issue/424-565/replay-which-commit-started-which-build-with-mrepo-trigger-history), which executes the whole plan of [2026-12-28 Replay of the Trigger History.md](<../2026-12-28 Replay of the Trigger History.md>). `mrepo trigger history` goes through past commits with the planner of `mrepo trigger plan` and says for each one what it changed, what it affected, what it should have started and why, and what it did not start and why not. The answer is a text, a JSON file, or one HTML page that needs no network. The command is read-only: it checks nothing out and runs nothing.

The guide for users is the section [Look back](../../triggers.md#look-back) of `triggers.md`.

## What Was Done

The numbers are the ones of the plan. A section without a remark was built as planned.

### 1. The command

`Commands/Trigger/TriggerHistoryCommand.cs`.

- `@`, `@~1` and `@^` are `HEAD`, as in git. LibGit2Sharp does not know them.
- A revision that is no range is looked up first, so a misspelled name is "no commit of this repository", and `<commit>~1..<commit>` is offered only when the commit has a parent.
- `--branch`, `--target` and `--source` also take the long name of a branch (`origin/main`, `refs/heads/main`). The conditions of the events know only `main`.
- Ctrl+C stops the command within a tenth of a second, and the exit code is 40, as of an aborted command. A file is written as a whole or not at all. The host of the tool catches Ctrl+C, so without this the command went on to its last commit and ended with 0. `trigger plan` still does. Most other commands stop at once, but with 0 too: [424-598](https://linear.app/424fun/issue/424-598).
- `report.json` and `Report.json` can be one file or two for `--json` and `--html`. It depends on the folder and not only on the system: a folder of Windows that is mounted in Linux ignores the case, and a volume of macOS can know it. So the command creates a folder for a moment and looks for it in the other case. It does so only for two names that differ in nothing but their case, and before the replay. Where it cannot create the folder, it asks for other names: a file that exists already could be replaced there.

### 2. The steps of the replay

`Triggers/History/HistorySelection.cs`.

- When a name is a tag and a branch, git takes the tag, and so does the replay. A note says so, and the source of a pull request is unknown then: the commits are not the ones of the branch.

### 3. The context

No deviation.

### 4. One planner

`TriggerPlannerInput.Create`, `Triggers/History/TriggerHistoryService.cs`.

- LibGit2Sharp cannot read a commit with a year after 9999 or a time zone of 15 hours, which git accepts. Such a commit has the author "unknown", the date 1970-01-01 and a note. The replay goes on.
- `"\ud800"`, half of a character, is valid JSON for the parser until somebody reads the text. `TriggersConfigurationReader` and `NpmDependencyProvider` take it as a file that is not valid, also in `trigger plan`.
- `trigger plan` ends when `mrepo.json` cannot be loaded, also when a name is defined twice in a part that the triggers do not read, such as `release`. The replay does not load that file, so `TriggersConfigurationReader` now loads the text of the commit in the same way. Otherwise the history would show builds that never started.
- `EnsureFullHistory` does not take a submodule for a linked worktree. Git keeps the submodules of a worktree in `.git/worktrees/<name>/modules/`.

- Any other exception while one commit is planned is an error of that commit ("mrepo itself failed at this commit"), goes to the log with its place, and does not end the history. The plan wanted only a `TriggerException` there. What git cannot read still ends the command, as planned.
- On Linux, the name of a file can begin with a backslash, which is read as a separator. The folder before it then has an empty name, and `trigger plan` and the replay crashed. `RepositoryItems` now leaves such a folder out.

### 5. Filters

- "No commit of the range has the item" is said only of the commits that can be planned, when some cannot.

### 6. The text

- The notes of a plan are lines too, such as a trailer in the middle of a message, which does not count. Each is written once: a project file that cannot be read has the same note in every commit.

### 7. The JSON

- A step has `notes`, which the example of the plan forgot: what was left out of a merge, or why the author is unknown.

### 8. The page

`Triggers/Output/TriggerHistoryPage.cs` and `Triggers/Output/Timeline/`.

- Not only lists of items but also the texts of the reasons are stored once. The page of 50 commits of this repository has 199 KB, the one of 1,000 commits 3.4 MB. The JSON of the same commits has 406 KB and 9.4 MB.
- A new step starts with its title when that was scrolled out of the window. Who looks at the map below the details keeps it in its place. In a narrow window, where the list is above the details, only the list scrolls and not the page.
- With the forced colours of a system, the current commit has a thick border and a button that does nothing is grey. Both differed only by a colour before.
- The types of commits are in lower case, because the planner makes no difference between `Feat` and `feat`.
- With `--as-one` the page counts steps and not commits.
- A control character, or one that forces the direction of a text, is shown as its escape (`\t`, `\u202E`). The page finds items and files by their paths, so a space instead of it made one item of two.
- The repository is the first item of the map. By the order of the paths, an item such as `-tools` comes before `.`, and was drawn next to the repository.

### 9. A start without the working tree

`Startup` compares the first two arguments without their case, as the parser does. `mrepo @file` has them in a response file, so `Program` puts its lines in the place of the file before the host starts. It reads the file only once, because it can be a pipe. `mrepo` takes no options before a command.

### 10. Speed

`Triggers/Snapshots/GitObjectCache.cs`, `GitEntry.cs`. `ICommitSnapshot.Read<T>(path, parse)` replaces `ReadText`, so there is only one way to read a file.

The times of this repository (8,750 files, 166 project files, Release build, Windows, 24 logical processors), as a whole process:

| Commits | Without the cache | With the cache |
|---|---|---|
| 1 (nearly only the start) | 0.7 s | 0.7 s |
| 100 | 5.1 to 6.6 s | 3.7 s |
| 1,000 | 28.7 to 34.1 s | 20.0 s |

The cache stays: it saves a third, and the JSON of 100 commits is the same with and without it. The fixes of the review changed nothing: under the load of other programs, in turns, 100 commits took 10.4 s without the cache, 5.5 s with it and 5.2 s after the fixes (the averages of three runs). The page and the JSON of 1,000 commits add about 2 s.

What is left of a commit is mostly the difference of two trees by git (7 ms), sorting the paths (7 ms) and looking them up without their case (4 ms).

Neighbours with the same items share one list of them. 1,000 commits with 2,000 items took 585 MB at most, and now take 156 MB.

### 11. Tests

All cases of the plan have a test. The test project has 771 tests now: on Windows all pass but 3, which need the shell of Linux and are skipped; on Linux (`mcr.microsoft.com/dotnet/sdk:10.0.401`, a clean clone) 764 of 765 pass and one is skipped. The two files that differ in case were also tried with a real folder of Windows in Linux, and on Windows with a folder that knows the case. macOS was not tried. The JSON and the page of the same 50 commits are the same on both systems, byte by byte, but for the version of `mrepo` in them.

**Against real runs.** The `mrepo-plan` artifacts of six runs of `Monorepo-triggers` were compared with the replay of the same range:

| Run | Event | Result |
|---|---|---|
| 52194934714 | Push to `main`, 18 commits, 148 items | The same plan, in every member |
| 51993766141, 52009207308, 52011271838, 52190403952, 52190827226 | Pull request 288, 17 to 20 commits, 133 to 135 files | The same files, items, reasons and events. The replay lists one commit more: the merge that GitHub made for the run |

This needs the merge commit of GitHub, which a normal clone does not have. The replay of the branch itself (`<target>..<branch> --as pull-request --as-one`) gave the same plan but for the member `head`.

**With the old configurations.** 23 commits of `main` changed `mrepo.json`. 14 of them can be planned. 8, from 2021 and 2022, cannot: their configuration names `src/Cetris/Cetris.Game` as a dependency, which was no item at that time. The replay says so and goes on. The last one is the first commit of the repository, which has no commit before it, so `<commit>~1..<commit>` does not name it.

**In a browser.** Chromium without a network, by scripts that are not in the repository: one request (the file), no message in the console, keys, focus, filters, play and map, both colour schemes at 1440, 1100 and 390 pixels without a finding of axe and without scrolling to the side, 720 × 450 as with a zoom of 200 %, forced colours, a list of 120,000 files, and a repository whose subjects, authors, files and items are attacks: all of them are shown as text, and nothing ran.

### 12. Documentation

`docs/Monorepo/triggers.md`, `docs/Monorepo/mrepo-cli.md` and `CLAUDE.md` as planned, and a line in `docs/Monorepo/features.md`.

## Review of the Change

Four reviewers with different subjects (the replay, the page, the text and the JSON, the cache) read the branch, and a second one for each subject tried to refute the findings. 21 were left; all are fixed, and what they changed is in the sections above. The worst one came with the cache: in a partial clone (`--filter=blob:none`) the command ended with a `NullReferenceException` instead of the message that says how to get the missing files.

A second round looked only at these fixes and at the documentation. It found nine more, all fixed: the configuration that `mrepo` cannot load (section 4), a map that moved away while somebody looked at it, a jump of the page when the focus was in the details, a wrong text of an empty page for screen readers, and five places of the guide and the help, such as how to look at a merged pull request and which members of the JSON can be missing.

### The Reviews of the Pull Request

CodeRabbit and Grok read the pull request. Every finding was tried out before it was believed, and two more reviewers tried to break the fixes (2026-12-30).

All seven findings of CodeRabbit were right and are fixed: the response file, the two files that differ in case (at first by the operating system, since 2026-12-31 by the file system), the two of the page (section 8), two sentences of the guide (the source of `main~1..main --as pull-request` is unknown, and the same file needs the same clone or all names), and a test that also passed without a plan.

Of the twelve of Grok, five led to a change: the one about the two files, which CodeRabbit had too, and these:

| Finding | Result |
|---|---|
| Only a `TriggerException` is kept to its commit | Right. About 20,000 odd commits, made for this, found one crash: the backslash of section 4. `trigger plan` had it too |
| No cancellation and no progress | Right, and worse: Ctrl+C did nothing (section 1). There is still no progress |
| Each step has a list of all items | Right for a large repository (section 10). In this one it was 11 MB of 172 MB |
| In a submodule, the submodule is read | As planned, and as `git log` does it. The guide says so now |

The other seven change nothing:

| Finding | Why |
|---|---|
| `HeadCommit` can throw | Not possible: the head of every step is in the range. 17,000 random ranges with merges, several roots and wrong dates never did it |
| The key of the cache has no parser | The four types that are read have one parser each, and nothing changes a value after that. 4,300 steps were the same with an empty cache for each |
| Options before `trigger history` | `mrepo` has none, and the parser refuses them |
| `Find(planned.Item)!` can be null | Not possible: an item always covers itself |
| The order of the stages is worked out twice | One line, and the service should not need the output for it. A stage is 1 to 3, so "10" cannot come before "2" |
| `InvalidOperationException` is caught too broadly | Only half of a character throws it today. A narrower catch needs a second walk over the whole file |
| A broken `mrepo.json` is read again for each commit | 1 ms per commit with the file of this repository |

The two reviewers of the fixes found that Ctrl+C still did nothing in a range replayed as one step and in a long text, that a response file with nonsense ended without a proper message, that a defect at one commit was in no log, a wrong sentence about submodules, and two older tests that failed in a fresh checkout on Windows, where git writes CRLF. All of it is fixed.

## What Is Left

- The section "Later" of the issue: a guess of what was pushed together, results of real runs, a replay with another `mrepo.json`, and notes in git.
- A commit whose old configuration names something that is no item cannot be planned. The rule is the one of `trigger plan`, and the replay does not soften it.
- When `<from>` was committed with a clock that is far behind (a year in the test, not a day), the range can have commits that `<from>` already has. LibGit2Sharp walks by date and stops too early. `trigger plan` uses the same walk.
- A commit that git reads and LibGit2Sharp refuses, such as one with a malformed e-mail, ends the history with a message. The library cannot go past it.
- Not new, and for every command of `mrepo`: in a clone made with `git clone --sparse` it ends at its start with "unsupported extension name extensions.worktreeconfig", because this version of LibGit2Sharp cannot open such a repository.
