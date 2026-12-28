# Replay of the Trigger History

Linear: [424-565](https://linear.app/424fun/issue/424-565/replay-which-commit-started-which-build-with-mrepo-trigger-history). It builds on the trigger system of [2026-12-26 Implementation of the Commit-Based Trigger System](<2026-12-26 Implementation of the Commit-Based Trigger System.md>), called "the planner" here.

## Problem

A build starts only because of a commit, so the git history knows what started and why. But nobody can read it back:

- `mrepo trigger plan` explains only the checked-out commit.
- Outside of GitHub Actions a commit that is not on the default branch is always planned as a pull request. No option plans it as a push, and events with a `push` condition need one.
- The summary and the `mrepo-plan` artifact of a workflow run answer for one run, and GitHub deletes them.

`mrepo trigger history` replays past commits with the planner and prints for each one what it changed, what it affected, what it started and why, and what it did not start and why not. It can also write the answer as JSON, and as one HTML file to step through.

### What git cannot know

The replay shows what **should have started**, not what **really ran**. Results, pushes of several commits at once, the version of `mrepo` that made the real plan, and workflows outside of `mrepo.json` are not in git. The text, the JSON and the page all say so.

### Scope

Everything under "Done when" of the issue. Nothing of its section "Later": no guess of what was pushed together, no results from GitHub, no replay with another `mrepo.json`, nothing stored in git.

## Current State

Paths are under `src/Monorepo/Cli/src/`.

- `Triggers/TriggerPlanService.cs`: the private `CreatePlan(context, changes, snapshot)` makes a plan for any commit. Only the public method is bound to the checked-out one, through `ITriggerContextProvider`.
- `Triggers/Ranges/ChangeDetector.cs` reads a range from the git objects. Without a base it returns no files and only the last commit, and the planner takes every item as affected.
- `Triggers/Ranges/RepositoryExtensions.cs` has what a range needs: `FindCommit`, `FindDefaultBranch`, `FindRange` and `EnsureFullHistory`, which refuses a shallow clone.
- `Triggers/Ranges/RangeCommit.cs` has the subject, the message, the type and the files of a commit, but no author and no date.
- `MonorepoDirectoryFunctions` looks for the repository by its `mrepo.json`, and goes on above the root of the git repository when there is none. In a worktree inside another mono-repository, which has lost its `mrepo.json`, every command silently works on the outer one.
- `EnsureFullHistory` does not see that a linked worktree belongs to a shallow clone: git keeps that only in the folder of the main one.
- `Triggers/Output/` has the texts of the reasons (`ReasonText` in `Planning/`), the text of a plan (`TriggerPlanWriter`), its JSON (`TriggerPlanSerializer`), and `LogText`, which makes a line safe for a log.
- `Commands/Trigger/BaseTriggerCommand.cs` has the output of the commands together with the options `--base` and `--context`, which make no sense for a history.
- `Startup.cs` loads `mrepo.json` of the working tree before any command runs. A file that is broken there ends every command with 2. `BaseCommand` also refuses to run where the working tree has no `mrepo.json`.

**Measured** with a scratch program: the last 100 commits of `main` (8,750 files, 166 project files), planned one by one in one process with the existing classes, take 5.8 s, so 58 ms for a commit. 23 ms of it list the files of the commit, 25 ms make the plan, 9 ms compare the trees. Nearly all of it is read again for each commit although it did not change.

## Proposed Changes

### 1. The command

```sh
mrepo trigger history [<from>..<to>]
```

| Option | Meaning | Default |
|---|---|---|
| `<from>..<to>` | The commits that `<to>` has and `<from>` has not, as in `git log`. A missing side is `HEAD` | What `HEAD` has and the default branch has not |
| `--as <kind>` | `push` or `pull-request` | `push` |
| `--branch <name>` | The branch of the push | The default branch |
| `--target <name>` | The target branch of the pull request | The default branch |
| `--source <name>` | The source branch of the pull request | `<to>` when it names a branch, also one of the remote (`origin/feat/a` is `feat/a`); the checked-out branch for `HEAD`; else unknown |
| `--as-one` | The whole range as one push or pull request | Commit by commit |
| `-i\|--item <path>` | Only commits that affected this item, or something in it | |
| `-e\|--event <name>` | Only commits that started this event | |
| `-x\|--explain` | Every affected item with its reasons, all changed files and all skipped events, as in `trigger plan` | |
| `-j\|--json <file>`, `--html <file>` | Write the history into a file | |

The exit code is 0 when the replay came to its end, also with commits that cannot be planned: they are a part of the history. It is 2 for a wrong value, an unknown revision, a shallow clone, a repository that cannot be read, and a file that cannot be written. As for every command, it is 3 outside of a repository, and -1 for a command line that cannot be parsed.

These are errors with a message that says what to write instead:

- a range that is one revision or has three dots;
- another value for `--as`. The command reads it as a text, because the parser knows only the names of the enum, and no dash;
- `--branch` for a pull request, `--source` or `--target` for a push;
- a default branch that is needed and unknown (no `origin/HEAD`, `main` or `master`). A push to no branch would start nothing, and look like a quiet history;
- the same file for `--json` and `--html`.

### 2. The steps of the replay

`Triggers/History/HistorySelection.cs` turns the range into commits. It follows the **first parents** from `<to>` and stops at the first commit that `<from>` has too. Everything before such a commit is in `<from>` as well, so one check of each commit is enough. The newest commit comes first.

| Step | Range of the planner |
|---|---|
| A commit | Its first parent to the commit |
| A merge commit | The same. The planner takes the commits that came with the merge for its reasons, trailers and types, so a merged branch is one step |
| The first commit of a repository | No base: "every item counts as affected, because there is no commit before it" |
| `--as-one` | The commit where `<from>` and `<to>` parted, to `<to>`: `FindRange`, as for a local plan |

**What `<from>` has never counts.** "Update branch" of a pull request and `git pull` merge the other way round: the first parent is the own work, and the merge brings in what `<from>` already has. Such commits are taken out of the step, and of the changed files only the ones stay that a remaining commit touched. The step says so in a note. Without this, the history of a branch would show the builds of `main` as its own.

**Without a range**, `HEAD` is compared with `FindDefaultBranch`, so with `origin/main` before `main`, exactly as a local `trigger plan` does. When the default branch itself is checked out and has nothing new, the last **50** commits are replayed. With `--as-one` their range starts at the parent of the oldest one. On any other branch an empty range stays empty. A note always says which of these commits are shown, and how to name others.

**`--as-one` is not always what the CI system plans**, and a note says so in both cases:

- `<from>` has commits that `<to>` has not. GitHub plans a pull request with them merged, so a newer configuration or reference of the target counts there. A push would be a forced one, which starts everything on the default branch.
- The range includes the first commit, so there is no base. The planner takes every item as affected and reads only the message of the last commit, as for the first push of a branch.

### 3. The context

A step is planned as `new TriggerContext(kind, range)` with the branches of the options. `IsLocal` stays `false`: the replay looks back at a push, it is no preview of one. The context providers are not asked, so nothing of the environment, the working tree or a job of GitHub Actions gets in.

A pull request without a known source gets a note: an event with a condition on `source` does not start, and `--source` names the branch. To find the name, `FindBranchName` moves from `LocalContextProvider` to `RepositoryExtensions`.

### 4. One planner

`CreatePlan(context, changes, snapshot)` of `TriggerPlanService` becomes `TriggerPlannerInput.Create`. It reads and checks a commit; `TriggerPlanner.CreatePlan` makes the plan of it. `TriggerPlanService` and the replay both use it, so they cannot differ.

`Triggers/History/TriggerHistoryService.cs` (`ITriggerHistoryService.Replay(HistoryRequest)`) opens the repository once and plans the steps one after another. Of each step it keeps only plain data: the plan, the commits, the changed files, the paths of all items (for the map of the page), and the items that each started event covers (for the filters). The snapshot, the graph and every git object end with the step.

- A `TriggerException` of a step becomes its `Errors`, and the replay goes on. This is a commit without `mrepo.json`, with one that this version refuses, or with too many events.
- A `LibGit2SharpException` ends the command. The repository cannot be read, and "nothing started" would be a wrong answer. In a partial clone (`--filter`) the message says how to get the missing objects.

`EnsureFullHistory` also refuses a linked worktree of a shallow clone.

A `HistoryCommit` has the subject, the type, the name of the author (no e-mail address) and two dates with their own offsets: when it was written, and when it was **committed**. The second is the one that every output shows first. After "Rebase and merge" it is the time the commit came to `main`. The two differ for each of the last 300 commits there, for the newest one by 27 hours.

### 5. Filters

The steps are filtered after they were planned, and every output gets the same steps.

- `--item src/Shop` matches a step that affected `src/Shop` or anything below it. A change of `src/Shop/Web` affects the item `src/Shop/Web` and not the workstead, but whoever asks for the workstead wants to see it. An item that only a trailer or a release names counts too, because an event started for it.
- `--event deploy` matches a step that started the event.
- Both together match a step that started the event for the item, by the items that the event **covers**, affected or not. An event of a workstead runs for all of it, so `src/Shop/Web` was built as well when only `src/Shop/Api` changed. A deployment of `src/Shop/Api` that is declared there does not cover it, and does not match.
- A commit that cannot be planned matches no filter, because its answer is unknown. The output says how many were left out for this reason.
- When no commit of the range knows the item or the event, the output says that too. A misspelled name would otherwise look like a quiet history.

### 6. The text

`Triggers/Output/TriggerHistoryWriter.cs`; every line goes through `LogText`. An example with invented commits:

```
Replayed as pushes to 'main', commit by commit. This is what should have started, not what really ran.
Commits 3c1d9e0..a41f7b2: 2 commits, 1 started something.

a41f7b2  2026-12-28 01:26  fix(shop): round the total
  2 changed files, 1 affected item: src/Shop/Web
  verify src/Shop
    src/Shop/Web: src/Shop/Web/src/Cart.cs changed in a41f7b2 "fix(shop): round the total"

9be2055  2026-12-27 18:03  docs(shop): describe the cart
  1 changed file, no affected item
  No event starts.
```

- Three affected items are named, more are counted ("and 9 more"). With `--item`, the ones that match are named instead, each with its chain of reasons: they are what somebody asked for, and the first three of the alphabet can be others.
- An event that did not start although something it covers is affected is a line `not started: deploy src/Shop: it starts on a pull request`. Problems with trailers are lines too.
- `--explain` writes the whole text of the plan below each commit. `TriggerPlanWriter` gives the part after its first two lines for this, so both commands use the same words.
- With `--as-one` the title is the range and the number of commits.

### 7. The JSON

`Triggers/Output/TriggerHistorySerializer.cs`, with the options of `TriggerPlanSerializer` and line feeds on every system.

```json
{
  "schema": 1,
  "tool": "1.2.0-beta.7+4c1f0a9",
  "notice": "This is what should have started, not what really ran.",
  "context": { "kind": "push", "branch": "main", "local": false },
  "asOne": false,
  "range": { "from": "<commit>", "to": "<commit>" },
  "filter": { "item": "src/Shop", "event": "verify" },
  "notes": [],
  "replayed": 50,
  "unplanned": 1,
  "steps": [
    {
      "base": "<commit>",
      "head": "<commit>",
      "commits": [{ "id": "<commit>", "subject": "fix: x", "type": "fix", "author": "Ann", "written": "2026-12-26T17:52:07+01:00", "committed": "2026-12-28T01:26:46+01:00" }],
      "changedFiles": ["src/Shop/Web/a.cs"],
      "plan": { "schema": 1 },
      "errors": []
    }
  ]
}
```

`plan` is the JSON of `trigger plan`, unchanged and with its own schema number.

| Member | Missing when |
|---|---|
| `range.from` | The range starts with the first commit. Otherwise it is the commit that somebody named, while `base` of a step is the one that was compared |
| `filter.item`, `filter.event` | The option is not used |
| `steps[].base` | There is no commit to compare with. `changedFiles` then has all files of the commit, while the ones of the plan are empty |
| `steps[].commits[].type` | The commit is not conventional |
| `steps[].plan` | `errors` has something |

Everything else is always there. `kind` is `push` or `pullRequest`, as in the plan. New members can come without a new schema number. There is no time of creation and no path of the machine in it, so the same commits give the same bytes.

### 8. The page

`Triggers/Output/TriggerHistoryPage.cs` puts three embedded files together: `timeline.html`, `timeline.css` and `timeline.js` in `Triggers/Output/Timeline/`. No package, no build step.

**Its data** are not the JSON of section 7 but a smaller form with ready texts from `ReasonText`, so the script has no second version of the wording. A list of items is stored once for all steps that have the same one. As in the text of a plan, at most 5 reasons of an item are written, and the number of the others.

**Safety.** Anybody who can open a pull request can choose the texts.

- The data are in `<script type="application/json">`, written by an encoder that escapes `<`, `>`, `&` and quotes. `</script>` in a subject cannot end it.
- The script writes texts only with `textContent`. A test refuses `innerHTML` and its relatives in the file.
- The characters that change the direction of a text, such as U+202E, are taken out as in every other output (`LogText`). They are no HTML, but they hide what a line really says.
- `Content-Security-Policy`: `default-src 'none'; script-src '<hash>'; style-src '<hash>'; base-uri 'none'; form-action 'none'`. Every request is forbidden, and so is every other script. The filters are in no `<form>`, which would load the page again on Enter.
- The three files are read with line feeds before they are hashed, and the page is written with line feeds. Git checks them out with CRLF on Windows, the browser hashes them without, and the script would be blocked.

**What it shows.**

- The header: the range, how it was replayed, the filters, the version of `mrepo`, and the note about real runs.
- The timeline: the commits with subject, author, date and type, the newest first. A mark and a text show which ones started something, and which ones cannot be planned.
- The step: started events by stage, skipped events with the reason, affected items with their chains, problems, notes, the changed files, and the commits of a merge or of `--as-one`. The files that `ignore` of `mrepo.json` leaves out are marked: a third of the commits of `main` change nothing else.
- The map: the tree of the items of that commit, with a mark in text for each reason:

  | Mark | Reasons of the planner |
  |---|---|
  | changed | `Changed`: a file of the item |
  | input changed | `Input`, `Shared`, `Inherited`: a file that it uses, such as `Directory.Packages.props` |
  | uses it | `Dependency` only |
  | counts as changed | `Everything`: there is no commit to compare with |
  | asked for | Only an event has it, by a trailer or a release |

  Below, the events that started there. A commit that cannot be planned has no map.
- Filters by item, event and commit type, and "only commits that started something". The first two follow the rules of section 5. A step has a type when one of its commits has it, because a merge commit has none itself. When the filter hides the current step, the nearest one is shown.
- Previous, next and play. Time goes forward: next is the newer commit, and play goes from the old to the new.

**Keyboard and screen readers.**

- `←` and `→` work everywhere but in a form field, and `↑`, `↓`, `Home` and `End` in the list; never together with Alt, Ctrl, Meta or Shift. The list is one stop of the Tab key.
- When the focus was in the details that a new step replaces, it goes to their heading.
- Every step by hand stops play. A live region names the current step, but not while it plays, and not when the focus moved to it in the list.

Colours follow `prefers-color-scheme`, movement follows `prefers-reduced-motion`.

### 9. A start without the working tree

- `Startup` does not load `mrepo.json` of the working tree for `trigger history`. It knows the command by the first two arguments. So a file that somebody is just editing does not stop a command that never reads it.
- `TriggerHistoryCommand` does not ask for a mono-repository in the working tree.
- It asks git for the repository of the current folder, and never looks for a `mrepo.json`: `IGitRepositoryService.DiscoverRepository()`. The other commands keep `BuildRepository()`.
- `BaseTriggerCommand` keeps the output and gets `WriteFile`; `--base` and `--context` move to a class between it and the two existing commands. Their options and their behaviour stay the same.

### 10. Speed

`GitCommitSnapshot` gets an optional cache of git objects that belongs to one replay:

- the names, kinds and ids in a folder, by the id of its tree. No paths: two folders with the same content are one tree, as the images of the two web applications here;
- what a file means, by the id of its blob and what it was read as: the references of a project file or a `package.json`, and the configuration. `{}` can be both. `ICommitSnapshot` gets `Read<T>(path, parse)` for it, and the providers split into reading a text (cached) and resolving its paths (against each commit).

It keeps only what the last two steps used, because neighbours share nearly everything. So its size is the one of a commit, not the one of the range. The time for 100 and 1,000 commits is measured before and after, and the cache stays only when it is worth it.

### 11. Tests

In `src/Monorepo/Cli/test`, on real git repositories in temporary folders as the tests of the planner.

| Area | Cases |
|---|---|
| Selection | A range by hash, branch and tag; parted branches; an open side; a merged branch as one step; `main` merged into a branch, and by a pull; the first commit; an empty range; the last 50; a detached `HEAD`; a branch of the remote; an unknown default branch; wrong ranges |
| Parity | The plan of a step equals the one of `TriggerPlanService` for a push of the same commit, and with `--as-one` the one of a push and of a pull request, compared as JSON |
| Replay | A commit without `mrepo.json`, with a broken one and with a refused one, between valid ones; conditions on branches; `--as-one` with a change that was taken back; a shallow clone, also through a linked worktree |
| Read-only | `HEAD`, the refs, the index and the working tree are the same before and after, with uncommitted changes and a broken or deleted `mrepo.json`, also from a subfolder and in a worktree inside another mono-repository |
| Filters | Below an item, by a trailer, an event of the workstead, both together, unknown names, commits that cannot be planned |
| Output | The whole text; the JSON with its names and line ends; the same bytes twice; the page with `</script>` and U+202E in a subject, an author and a path, its hashes, line feeds only, and no address in it |
| Cache | Two folders with the same tree; one blob as two kinds of file; the same history with and without it |
| Command | Options that do not fit, exit codes, the files; the real tool as a process |

In a browser, by hand: keys, play, filters, map, both colour schemes, a narrow window, no request with the network off. In the review document: the times, and a comparison with the `mrepo-plan` artifacts of real runs.

### 12. Documentation

`docs/Monorepo/triggers.md` gets a section about the history with the JSON and with what git cannot know, `docs/Monorepo/mrepo-cli.md` the command, and `CLAUDE.md` its mention.

## Compared with the plan of CodeRabbit

Its [coding plan](https://app.coderabbit.ai/plan/d47f9f6d-bb04-4cd5-aacb-fc60c0f375de) was read as a second opinion. Most of it fits: first parents, one shared planner, errors for each commit, a start without the working tree, the policy with hashes. Different here:

| CodeRabbit | Here | Why |
|---|---|---|
| `--item` matches the path of an affected item exactly | Also everything below it | `--item src/Monorepo` would miss both commits of the example in the issue: they affect `src/Monorepo/Cli` |
| Both filters apply to the same commit | The event has to cover the item | See section 5 |
| The text always has everything | Short, and everything with `--explain` | The issue shows the short one, and `trigger plan` works the same way |
| All messages of a range that includes the first commit | Only the last, as the planner | The replay must not differ from the plan |
| The JSON has the list of items | Only the data of the page | Nothing but the map needs it |
| The page shows the exported JSON | Its own smaller data with ready texts | One wording, a smaller file |

## Phases

1. The replay and the command with its text (sections 1 to 6 and 9).
2. The JSON and the page (7 and 8).
3. The speed (10).
4. The documentation and the review (12).
