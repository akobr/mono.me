# Implementation of the Commit-Based Trigger System

Linear: [424-179](https://linear.app/424fun/issue/424-179/add-a-git-based-trigger-system-for-cicd-builds). This document turns the design in [2026-11-06 Commit-Based Trigger System for CI-CD](2026-11-06%20Commit-Based%20Trigger%20System%20for%20CI-CD.md) ("the design") into work that can be built now. Where the two differ, this one applies.

## Problem

The design is seven weeks old, was written without running `mrepo`, and leaves four decisions open. Before any code, its claims were checked: against the code, on Windows and in a Linux container, against LibGit2Sharp and against GitHub's documentation. Most of it holds. Some parts would skip builds without a word, and some rules contradict each other. They are settled here.

### Scope

| Phase of the design | This work |
|---|---|
| 0 Prerequisites | Yes |
| 1 Affected items | Yes |
| 2 Events and plan | Yes |
| 3 Action and parent workflow | Yes. The workflow really runs `verify` for `src/Monorepo`, and nothing else (section 10) |
| 4 Migration of this repository | No. No existing workflow changes |
| 5 Precision | No |

### The open decisions of the design

The recommended answer is taken for each.

1. A failure in a stage stops the later stages for all items.
2. The range of a push is `before..after`. No state is stored.
3. Secrets reach a script through `MREPO_SECRETS`.
4. The commit trailer `Mrepo-Trigger` is kept.

## Current State

What the check found, beyond the "Current State" of the design. Paths are under `src/Monorepo/Cli/src/`.

**The repository.** The model of `mrepo` has 145 items: 7 top-level worksteads, 36 worksteads below them and 102 projects. 45 of the projects have a `test/` project, so the design's `verify` on the type `dotnet-project` with the script `test` would fail for the other 57. Reading the XML of the project files gives exactly the project references MSBuild evaluates: 190 between items. Another 25 links to single files of other items (`EmbeddedResource`, `Compile`, `None`, `Import`) have no project reference. There are 22 workflows now, not 6.

**Scripts** (`Scripting/ScriptingService.cs`).

- `pwsh` refuses the way the script is passed today (exit 64), `bash` and `sh` too. Only Windows PowerShell accepts it.
- PowerShell returns 1 for any failed native command, not its exit code, and 0 when another statement follows the failed one.
- A script that ends quickly can return 40 instead of its own exit code (`process.HasExited` right after the start; seen in 4 of 25 runs on a busy machine).
- The scripts of a type are not in the script tree. `mrepo run test` in `src/Monorepo/Cli` does not find the script that `types.dotnet-project` defines.
- The scripts folder and the paths of `ProjectReference` contain backslashes, which are no separators on Linux. Every project reference is lost there.

**Configuration.** `Microsoft.Extensions.Configuration` drops what the triggers need: `"verify": false` and `{ "push": {} }` disappear without an error, a misspelled property too. An exception in the constructor of any service breaks every command, `--version` included.

**Git.** The CLI runs on LibGit2Sharp 0.27.0-preview (through `42.Monorepo.GitVersioning.Core`), not on the 0.32.0 of `Directory.Packages.props`. The default diff depends on the `diff.renames` setting of the machine and reports only the new path of a moved file.

**Console output.** `WriteHeader`, `WriteTable` and the other rendered output crash on Windows when the output is redirected, and print blank lines on Linux without `TERM`.

**GitHub.** On `pull_request` the checked-out commit is a merge commit: its first parent is the tip of the target, its second the head of the pull request. `pull_request.base.sha` of the payload is neither that tip nor the merge base. `toJSON(secrets)` in a job sends every secret of the repository to the runner of that job.

## Proposed Changes

### 1. The plan comes from one commit

Everything that decides a plan is read from the commit `HEAD` through git: the list of files, `mrepo.json`, the project files. The working tree is not read. So the same commit always gives the same plan, on every machine, and a deleted folder is no special case. Uncommitted changes do not count; a local run says so when there are any.

`--head` of the design is dropped: check the commit out instead.

New folder `Triggers/`, namespace `_42.Monorepo.Cli.Triggers`:

| Type | Responsibility |
|---|---|
| `ICommitSnapshot`, `GitCommitSnapshot` | The files of one commit and their text |
| `ITriggerContextProvider`: `GitHubActionsContextProvider`, `LocalContextProvider` | What happened (a pull request or a push, the branches) and the range |
| `IChangeDetector` | The changed files and the commits of a range, as plain data |
| `TriggersConfigurationReader` | Reads and checks the triggers of `mrepo.json` |
| `RepositoryItems` | The items of a snapshot and the item that owns a path |
| `IDependencyProvider`: `MsBuildDependencyProvider`, `NpmDependencyProvider`, `ManualDependencyProvider` | Fill the `DependencyGraph` |
| `AffectedItemsCalculator` | Changed files to affected items, with reasons. Pure |
| `TriggerPlanner` | Affected items, events and commits to a `TriggerPlan`. Pure |
| `ITriggerPlanService` | Puts the parts above together |
| `TriggerPlanWriter` | The plan as text and as Markdown |

`RepositoryItems` applies the rules of `MonorepoDirectoryFunctions` to the list of files: a folder directly in `src/` is a top-level workstead, a folder with a `src` folder or a `*.??proj` file is a project, every other folder is a workstead, folders named `.*`, `bin` and `obj` are left out. Entries of `items` outside of `src/` are special items. Files that belong to no other item belong to the repository, `.`.

### 2. The range

| Context | Changed files | Commits |
|---|---|---|
| Pull request on GitHub | `HEAD^1` to `HEAD` (the merge commit) | `HEAD^1..HEAD^2` |
| Push on GitHub | `before` to `after` | `before..after` |
| Local | merge base with the target, to `HEAD` | the same range |

- GitHub: `HEAD` must be `GITHUB_SHA`, and a merge commit on a pull request. A shallow clone is an error that names `fetch-depth: 0`. Other events (tags, `pull_request_target`, `merge_group`, `schedule`, `workflow_dispatch`) are an error: a trigger is a commit on a branch or in a pull request.
- A push whose `before` is all zeros, missing, or no ancestor has an unknown range. On the default branch every item then counts as affected. (The design falls back to the merge base with the default branch, which is empty there: nothing would run.) On another branch the merge base with the default branch is used. When the range is unknown, only the message of the last commit counts for types and trailers.
- A push that deletes a branch gives an empty plan.
- Local: the target is the default branch (`origin/HEAD`, then `origin/main`, `origin/master`, `main`, `master`). On the default branch the run stands for a push, on any other for a pull request. `--base <revision>` sets another base, and its branch as the target when it names one; this covers stacked pull requests.
- Files are compared without rename detection, so a move counts for the old and for the new place.
- Each commit is also compared with its parent, for its own files. A merge commit has only the files that differ from every parent.

### 3. Affected items

For every changed file, in this order:

1. Items that declare the file as an input (a link in a project file, or `dependencies`) are affected. Always, also when the file is ignored.
2. `ignore` matches: nothing more.
3. `shared` matches: every item.
4. The file name is in `inherited`: the item that owns the file and every item below the folder.
5. Otherwise the deepest item that contains the file.

Step 1 comes first because the design's `"ignore": ["**/*.md"]` would otherwise drop Markdown files that a build embeds.

**The graph is one of project files, not of items.** Its nodes are the project files and `package.json` files, its edges their references. The change of a file starts at the project files whose folder contains it, or at all project files of the item when there is none. When `A/test` references `B`, a change of `B` reaches `A/test` but not the users of `A/src`, exactly as in MSBuild. The closure over items in the design would run about twice as much (21 instead of 12 projects for a change of the CLI Toolkit), and has cycles.

| Provider | Edges |
|---|---|
| `MsBuildDependencyProvider` | `ProjectReference` of every `*.??proj` file; and as inputs all files outside of the project's folder that an item or an `Import` names with a relative path or a pattern |
| `NpmDependencyProvider` | `file:` and `link:` in the dependencies of every `package.json` |
| `ManualDependencyProvider` | `items[].dependencies`: the path of an item (that item or anything below it), or a file, a folder or a pattern as an input |

A reference with an MSBuild property cannot be followed and becomes a note in the plan. An entry of `dependencies` that matches no item and no file is an error.

**Reasons.** Each affected item has its reasons: `changed`, `input`, `shared` or `inherited` with the file and the newest commit of the range that touched it, `dependency` with the item it comes from (`via`) and the project file that references it (`from`), or `everything` for an unknown range. Following `via` gives the chain.

### 4. Configuration

A reader over the JSON of the commit, not the configuration binder. It reports all problems at once with their JSON path, and refuses unknown and duplicate properties, wrong types and undefined events inside of `triggers` and `events`. Other sections stay as tolerant as today. It runs only in the trigger commands.

The format is the one of the design, section 4, with these rules:

| Property | Rule |
|---|---|
| `triggers.shared`, `inherited`, `ignore` | Replace the default when present. Defaults: `shared` = `global.json`, `nuget.config`, `mrepo.json`; `inherited` = `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props`, `version.json`, `.editorconfig`, `.globalconfig`, `stylecop.json`; `ignore` = nothing |
| `triggers.events.<name>` | The name is lower case letters, digits and dashes. `stage` (1 to 3) and `on` (not empty) are required |
| `on[]` | Exactly one of `pullRequest` (`source`, `target`, `commitTypes`) and `push` (`branches`, `commitTypes`). A missing filter means any. One matching entry is enough |
| `events.<name>` of a type or an item | An object with `script`, `on`, `environment`, `secrets`, `runner`, `requires`; or, on an item, `false` |
| `secrets` | Needs an `environment` |

Patterns know `*` (without `/`), `**` and `?`, and are case-sensitive. Braces, brackets and `!` are refused, so nobody expects them to work.

**Which declaration covers an item.** The nearest declaration on the item or on an item above it. When there is none, the one of its type, and then of the types above it. `false` removes the declaration of the type for that item. An event starts once per declaration, when anything it covers is affected.

This replaces the validation error of the design ("the same event on an item and on one of its ancestors"), which its own example breaks. With this rule the example works as it was meant: `src/Platform` runs one job for everything but `ui.admin`, and `ui.admin` runs its own with Node.

The script of every declaration is checked too: it must exist on the item, above it, in the repository or in `.mrepo/scripts`, or on the type.

### 5. Commit types, releases and trailers

- **`commitTypes`** reduces the range: only the files that commits of these types touched count, and only if they still differ at the end of the range. The affected items are calculated from these files.
- **A `release` commit** names its item: `release: release of Monorepo/v.1.2.0`. That item and the items below it are affected, and not the ones that depend on them. A release whose files no longer differ at the end of the range (it was reverted) does not count.
- **The trailer** `Mrepo-Trigger: <event> <item path>` requests an event. It replaces the conditions on files and on commit types, never the branches. The path is an item that a declaration covers, or one with declarations below it. When the declaration has an environment, the path must be the declaring item, so a deployment never starts for more than was asked.
- Trailers are read from the end of the message: every last paragraph that consists only of `Key: value` lines. Git itself reads only the very last one, and would miss a trailer above a separate `Co-Authored-By` paragraph, which most commits here have. A `Mrepo-Trigger:` line anywhere else is a note in the plan.
- A trailer with an unknown event or item is a *problem*. In a pull request it fails the plan, before the merge. On a push the commit cannot change any more, so the other events run and the `gate` job fails.

The scope of a conventional commit may contain dots, slashes and commas (`fix(ui.admin): …`). `ConventionalParser` does not accept them today, so such a commit would have no type.

### 6. Commands

```
mrepo trigger plan [--base <revision>] [--context auto|local|github] [--json <file>] [--markdown <file>] [--explain]
mrepo trigger run  --event <name> --item <path> [--plan <file>] [--base <revision>] [--context …]
```

- Output is plain text without the document renderer. Text from commits and file names is made harmless for the log of GitHub Actions (control characters, `::command::`, `##[command]`).
- `plan` exits with 0, also when nothing starts; with 2 for an invalid configuration, a range that cannot be read, more than 256 jobs, or problems outside of a push.
- `run` takes the plan from `--plan` or creates it again. It refuses an event and item that are not in the plan.
- `run` sets `MREPO_EVENT`, `MREPO_AFFECTED` (one item path per line; the declaring item itself means all of it) and `MREPO_TRIGGER_REASON`, and returns the exit code of the script.
- `run` removes `MREPO_SECRETS` from the environment of the script and adds the declared secrets as variables. A declared secret without a value is an error before the script starts. This keeps secrets out by accident, not on purpose: on Linux a script can read the environment of its parent process. The boundary stays the GitHub environment.
- `mrepo trigger` alone prints the help.

The plan file is the one of the design, section 6, and also has: `commits`, `changedFiles`, `ignoredFiles`, `skipped` (declarations that did not start, each with the reason), `problems` and `notes`. A stage entry also has `secrets`, `affected` and `reason`.

### 7. Prerequisites in the existing code

- `Scripting/ScriptShell.cs`: starts a script per shell. PowerShell: `-NoLogo -Command` with `$ErrorActionPreference = 'Stop'` before and `exit $LASTEXITCODE` after the script. `bash`: `-eo pipefail -c`. `sh`: `-e -c`. `cmd`: `/d /s /c`. Any other: `-c`. The default is `powershell` on Windows and `pwsh` elsewhere.
- `ScriptingService`: no `HasExited` check, a forward slash in the scripts folder, script files called with `& '<path>'`, extra environment variables in `IScriptContext`, and `FindScript(item, name)`, which also knows the scripts of the type.
- `ProjectReference` paths work on Linux in `show usages` and `show dependency-tree`.
- `MonorepoDirectoryFunctions.GetRecord` returns the repository for `.`, also when `items` has an entry for it.
- `src/Monorepo/Cli/test`, `42.Monorepo.Cli.UnitTests`, xUnit v3 with Shouldly, in `42.mono.slnx`.

**This changes `mrepo run` and `mrepo build` for existing users:** a script that fails returns its real exit code, and a failing cmdlet ends a PowerShell script.

### 8. The GitHub Action

`src/Monorepo/GitHubAction/action.yml`, composite, on the pattern of `src/Platform/GitHubAction`: check the inputs, find or set up .NET 10, install the exact version of `42.Monorepo.Cli` into a folder of its own, run.

| Input | Meaning |
|---|---|
| `command` | `plan` or `run` |
| `cli-version`, `cli-source` | The exact version of the tool, and an additional NuGet source |
| `event`, `item`, `requires` | For `run` |
| `node-version` | For `requires: ["node"]` |

- `plan` writes the outputs `stage1` to `stage3` (always a JSON array, `[]` when empty) and `problems`, adds the Markdown to the job summary, and uploads `plan.json` as the artifact `mrepo-plan`.
- `run` downloads that artifact and runs `mrepo trigger run --plan`. So a job runs what the plan says, also when it is run again.
- The matrix has only `event`, `item`, `runner`, `environment` and `requires`. The rest comes from the plan file.

### 9. The parent workflow

`.github/workflows/Monorepo-triggers.yml` (the name follows `docs/github/naming-convention.md`), with the jobs `plan`, `stage1`, `stage2`, `stage3` and `gate` of the design, and these corrections:

- `pull_request` with the types `opened`, `synchronize`, `reopened` and `edited`. A changed target branch sends only `edited`.
- `fetch-depth: 0` in all jobs. The version of a build needs the history too.
- A stage starts with `needs.plan.outputs.stageN != '' && != '[]'`, and later stages only when the plan succeeded and no earlier stage failed or was cancelled.
- `gate` passes only when the plan succeeded without problems, and every stage succeeded or was skipped.
- The tool is packed from the source of the commit and passed to the jobs as an artifact. This repository tests the `mrepo` it changes, and needs no published version.
- No job gets secrets. The guide shows how to pass them to `stage3` alone: an expression with `toJSON(secrets)` sends all of them to the runner, so a job that runs the code of a pull request must not have it.

### 10. This repository

- `mrepo.json`: the `triggers` section, one event `verify` in stage 1 (every pull request, and pushes to `main`), and one declaration: `src/Monorepo` with the script `test`.
- The design wants phase 3 to only plan. `verify` of `src/Monorepo` runs for real, because its new tests have no other CI, it needs no secret and replaces no workflow. This also makes the first point of the issue true and testable: a build that starts through a git change.
- The `gate` check is not made a required check. That is a setting of the repository and belongs to phase 4.
- The inputs of other projects that only a running test reads (listed by the check) are added with their events in phase 4.

### 11. Documentation

New `docs/Monorepo/triggers.md` with the concepts, the configuration, an example pipeline and the setup of environments and secrets. Updated: `mrepo-json.md`, `mrepo-cli.md`, `building.md` (`dependencies` is no longer under development; the shells), `commit-messages.md` (the trailer), `releasing.md`, `features.md`, `road-map.md`, `mrepo.schema.json`, `docs/github/workflows.md`, `docs/github/naming-convention.md` and `CLAUDE.md`.

### 12. Tests

- Pure unit tests from in-memory snapshots: patterns, items, configuration errors, providers, closure, planner, trailers, releases, output.
- Real temporary git repositories: a pull request merge commit, a push, a new branch, a force push, a reverted change, a moved file, an empty commit with a trailer, a shallow clone.
- A golden plan of a fixture repository.
- Scripts run by the shells that the machine has: exit codes, quotes, several lines.
- On this repository: the number of affected projects compared with MSBuild's own graph, and the plans of recent commits compared with the path filters of today's workflows.

### 13. Left for later

- Phase 4: the migration of the other workflows, `workflow` on an event (its first use is the deployment to Static Web Apps), the required check.
- Phase 5: precision for `Directory.Packages.props` and `mrepo.json`, scaffolding by `mrepo new repository`.
- Publishing the action and a new version of `42.Monorepo.Cli` to NuGet.
