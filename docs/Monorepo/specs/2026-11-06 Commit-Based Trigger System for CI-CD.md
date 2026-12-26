# Commit-Based Trigger System for CI/CD

Linear: [424-179](https://linear.app/424fun/issue/424-179/add-a-git-based-trigger-system-for-cicd-builds). Roadmap: Version 1.1, "trigger system for CI/CD builds realized as git changes (traceable and transparent)".

## Problem

Every deliverable in a mono-repository needs its own CI/CD setup, and that setup repeats what the repository already knows.

- **Dependencies are copied by hand.** `storyteller-conformance.yml` repeats a list of about 17 paths for `push` and for `pull_request`. A new dependency that is not added twice skips the suite without any warning ([424-114](https://linear.app/424fun/issue/424-114)).
- **Branch rules differ per workflow.** Filters such as `pull_request: branches: [main]` mean stacked pull requests get no CI at all ([424-111](https://linear.app/424fun/issue/424-111)).
- **Path filters and required checks conflict.** A check from a workflow skipped by a path filter stays pending and can block the merge, so per-project workflows cannot safely be required checks.
- **The reason for a build is not visible.** Nothing says "this ran because of that commit, through that dependency".

### Goal

One workflow, the same for every repository, runs on every pull request and every push to `main`. It asks `mrepo` what to do. The answer comes only from the commits, the repository structure and `mrepo.json`.

### Decisions already made

1. **A trigger is always a commit.** There are no trigger files, manual dispatches or external state.
2. **`mrepo` understands the hierarchy and dependencies** of projects and libraries, and also triggers the projects that use a changed one.
3. **Manual and custom dependencies**, triggers and events are defined in `mrepo.json`.
4. **Triggers depend on where commits are:** for example only on `main` (trunk development with feature flags), or on `feat/XXX` when a pull request to `main` is open.

## Current State

All paths are under `src/Monorepo/Cli/src/` unless stated otherwise. The findings come from reading the code; `mrepo` was not run.

### What can be reused

| Need | Existing code | Gap |
|---|---|---|
| Repository hierarchy | `Model/Items/*`, `Repository.GetAllProjects`, `MonorepoDirectoryFunctions.GetRecord` | `GetRecord` only returns a special item (such as `docs/42for.net`) for its exact path, not for a file inside it (`MonorepoDirectoryFunctions.cs:102`) |
| Project references | `Operations/Strategies/InternalDependenciesOpStrategy.cs` | Reads only the project in `src/` (`ProjectStrategyHelper.cs:12`). 28 test projects have their own references, which are invisible today |
| Who uses a project | `Commands/Show/ShowUsagesCommand.cs:62` | Direct usages only, loops over all projects, and is mixed with console output |
| Manual dependencies | `ItemOptions.Dependencies` (`Configuration/ItemOptions.cs:16`), described in `docs/Monorepo/building.md:10` as under development | Bound from config and exposed by `ItemFullOption.cs:32`, but nothing reads it |
| Item and type settings | `ItemFullOptionsProvider`, `TypeOptions` | No events or triggers |
| Scripts per item, inherited down the tree | `Scripting/ScriptingService.cs`, `ScriptTree` | See prerequisites below |
| Commit parsing | `ConventionalCommits/ConventionalParser.cs` | Reads type and message; no use for triggers yet |
| Git access | `Operations/GitRepositoryService.cs` (LibGit2Sharp) | `CommitExtensions.IsRelevantCommit` diffs per commit, which is the wrong shape here |

### Problems to fix first

- **Scripts cannot run on Linux runners.** `ScriptingService.cs:104` defaults to `powershell`, which Linux runners do not have, and passes the script as the first argument. `pwsh` treats that argument as a file (`-File` is its default), so setting `repo.shell` to `pwsh` does not help. `SCRIPTS_DIRECTORY_REPO_PATH` in `Constants.cs:17` also contains a backslash.
- **No tests.** There are no test projects under `src/Monorepo`.
- **Dependencies MSBuild hides.** `InternalDependenciesOpStrategy` parses XML, so it misses references added by imports and conditions. A real example is `src/Crumble/Playground/Examples/src/Examples.csproj:29`, which compiles files of another folder with no `ProjectReference`.
- **`mrepo.schema.json`** does not accept the configuration this repository already uses (see [424-183](https://linear.app/424fun/issue/424-183)).

### This repository today

Six workflows, 1,066 lines. Of those, `ui-admin.yml`, `storyteller-conformance.yml` and the Azure Static Web Apps workflow run on commits. `storyteller-sdk-release.yml`, `storyteller-action-release.yml` and `ui-admin-automation.yml` are started by hand or called. There is one real non-.NET dependency: `ui.admin` uses `file:../../Storyteller/sdk.typescript/src` in `package.json:32`.

## Can a single parent workflow do this?

**Yes, with two limits that shape the design.** The rest of the spec follows from this.

| Fact about GitHub Actions | Consequence |
|---|---|
| A matrix can come from a job's output, up to 256 jobs per run; outputs can be up to 1 MB per job | A `plan` job decides, generic jobs execute. The plan fails loudly above the limit and never truncates |
| A job skipped by a condition reports success; a workflow skipped by a path filter stays pending | The parent has no path filters, and only one always-running `gate` job needs to be a required check |
| **`uses` cannot contain expressions** | **Limit 1:** a matrix cannot choose which action or reusable workflow runs. Generic jobs can only run scripts. Anything that needs a marketplace action needs a static job in the parent (section 7) |
| Matrix cells cannot depend on each other | **Limit 2:** ordering needs a fixed number of stage jobs, and a failure stops a whole stage rather than one item (section 6) |
| `environment` accepts matrix values; a secret must still reach the job | Deployment protection keeps working per item, and secrets need a defined path (section 8) |
| Events from `GITHUB_TOKEN` create no new runs, except `workflow_dispatch` and `repository_dispatch` | A commit `mrepo` pushes itself does not loop. Child workflows through dispatch would be possible, but are rejected (see Alternatives) |
| An empty matrix fails the job | Stage jobs need `if: outputs != '[]'` |

### Alternatives considered

| Option | Why not |
|---|---|
| One workflow per project with path filters | Today's problem |
| Parent dispatches child workflows (`workflow_dispatch`) | Separate runs, so no single check; the parent would have to poll; every item still has a workflow file |
| `mrepo` generates workflow files from `mrepo.json` | Removes limit 1 because generated `uses` are static, but brings generated files, review noise and drift checks. **It is the fallback if the generic job proves too limiting** |
| Static stage per pipeline kind with a reusable workflow | Works, but each new kind needs a workflow edit. Kept only as the escape hatch |
| Adopt Nx or a similar tool | Not .NET-first, and would duplicate the model `mrepo` already has. Its `affected` idea is the direct inspiration |

## Proposed Changes

### 1. Concepts

| Term | Meaning |
|---|---|
| **Commit range** | The commits being processed. It is the only input that starts anything |
| **Affected item** | An item whose content changed, or which depends on one that did |
| **Event** | A named thing to do: `verify`, `deploy`, `publish`, or any other name. Defined in `mrepo.json` |
| **Trigger** | The condition on an event that says when it fires: which git context and which commits |
| **Plan** | The list of event and item pairs to run. **The same commits and configuration always produce the same plan** |

### 2. Commit range

The range comes from the git context, not from any stored state.

| Context | Base | Head |
|---|---|---|
| Pull request | `merge-base(target, source head)` | Source head |
| Push | `before` of the push | `after` of the push |
| Local run | `--base`, default the merge base with the default branch | `HEAD` |

Rules:

- The set of changed files is **one tree diff of base and head**. A change made and reverted in the same range therefore triggers nothing, and no per-commit diff is needed.
- The commits are walked only for commit types and trailers (section 5).
- If `before` is all zeros or is not an ancestor (a new branch or a force push), the base falls back to the merge base with the default branch. If that is also missing, every item counts as affected and the plan says why.
- Using the merge base also handles stacked pull requests, because the base is whatever the pull request targets.
- The workflow needs a full history (`fetch-depth: 0`). The cost is measured in phase 3.

**Known gap:** on a push, if run A fails and later run B does not touch that item, B does not retry it. Commit-only ranges accept this. Failed runs are fixed by re-running them, and "re-run failed jobs" keeps the same plan. See open decision 2.

### 3. Affected items

```
changed files
  -> drop trigger.ignore matches
  -> shared file?              every item is affected
  -> inherited file?           every item below its folder is affected
  -> otherwise                 the deepest item that contains the file
  -> transitive closure over reverse dependencies, recording each reason
```

**Hierarchy.** A file directly in a workstead affects the workstead only, unless its name is in `inherited` (`Directory.Build.props`, `Directory.Packages.props`, `version.json`, and so on). These apply to everything below them, the same way MSBuild picks them up. So `src/Platform/version.json` affects the Platform projects, and `src/Platform/README.md` affects none.

**Dependency graph**, built at the head commit, from these providers:

| Provider | Source |
|---|---|
| `MsBuildDependencyProvider` | `ProjectReference` in **all** project files of a project (`src`, `test`, `testint`, and so on), mapped to items |
| `NpmDependencyProvider` | `file:` dependencies in `package.json` |
| `ManualDependencyProvider` | `items[].dependencies`: an item path adds a graph edge; a glob of repository paths adds a file match to that item |

Static XML reading is used deliberately: it is fast, needs no restored SDK, and matches existing code. Its blind spots (imports, conditions, `Compile Include` links) are covered by manual dependencies and documented. If they prove common, an MSBuild evaluation provider can be added behind the same interface.

Cycles are safe because the closure tracks visited items. An unknown path in `dependencies` is an error, not a warning, so a typo cannot silently skip a build.

`PackageReference` to a package built in this repository is **not** an edge: the consumer gets a published version and changes only when that version does.

### 4. Configuration in `mrepo.json`

A new top-level `triggers` section, plus `events` on types and items.

```jsonc
{
  "triggers": {
    // A change here affects every item.
    "shared": ["global.json", "nuget.config", "src/.stylecop/**", ".github/workflows/mrepo.yml", "mrepo.json"],
    // A change here affects every item below the file's folder.
    "inherited": ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "version.json", ".editorconfig", "stylecop.json"],
    // A change here affects nothing.
    "ignore": ["**/*.md"],
    "events": {
      "verify": {
        "stage": 1,
        "on": [
          { "pullRequest": { "source": ["feat/**", "fix/**"], "target": ["main"] } },
          { "push": { "branches": ["main"] } }
        ]
      },
      "deploy": {
        "stage": 3,
        "on": [{ "push": { "branches": ["main"] } }]
      },
      "publish": {
        "stage": 3,
        // Only when a release commit reaches main.
        "on": [{ "push": { "branches": ["main"], "commitTypes": ["release"] } }]
      }
    }
  },
  "types": {
    "dotnet-project": {
      "scripts": { "test": "dotnet test --project test" },
      // Every project of this type gets a verify job.
      "events": { "verify": { "script": "test" } }
    }
  },
  "items": [
    {
      "path": "src/Platform",
      // Declared on a workstead: one job for all of it, if anything below is affected.
      "events": { "verify": { "script": "test" } }
    },
    {
      "path": "src/Platform/ui.admin",
      "dependencies": ["src/Platform/Storyteller/sdk.typescript"],
      "events": {
        "verify": { "script": "test", "requires": ["node"] },
        "deploy": {
          "script": "deploy",
          "environment": "ui-admin",
          "secrets": ["AZURE_STATIC_WEB_APPS_API_TOKEN_UI_ADMIN"],
          // An item can replace when the event fires.
          "on": [{ "push": { "branches": ["main"] } }]
        }
      }
    }
  ]
}
```

| Item event field | Meaning | Default |
|---|---|---|
| `script` | Script to run, resolved by the existing script tree | The event name |
| `on` | Replaces the event's triggers for this item | The event's `on` |
| `environment` | GitHub environment of the job | None |
| `secrets` | Secret names passed to the script (section 8) | None |
| `runner` | `runs-on` value | `ubuntu-latest` |
| `requires` | Toolchains to set up: `dotnet`, `node` | `dotnet` |
| `false` instead of an object | Turns off an inherited event | |

**Where an event runs.** It runs once per item that declares it. A declaring item counts as affected if it or anything below it is. This one rule is how job count is controlled: declared on a type it means one job per project, on a workstead one job for the group, and on the repository one job in total. This repository has 111 project files, so per-project jobs would be slow and could approach the matrix limit.

The declared job gets the affected list in `MREPO_AFFECTED`, so a workstead-level script can narrow its work.

Declaring the same event on an item and on one of its ancestors is a validation error. An item declaration replaces a type declaration.

### 5. Commits as explicit triggers

Everything is still a commit, so these two additions keep the model intact:

- **`commitTypes`** on a trigger limits it to ranges that contain commits of those types. This is how `publish` runs for `release:` commits, and links to [424-181](https://linear.app/424fun/issue/424-181) and [424-206](https://linear.app/424fun/issue/424-206). For a release commit, the item comes from its message (`release: release of Monorepo/v.1.2.0`) rather than from the changed files.
- **A commit trailer** forces an event when no file changed, which replaces the usual manual "run it again" button with something visible in history:

```
ci: redeploy the admin UI after the Azure outage

Mrepo-Trigger: deploy src/Platform/ui.admin
```

A conventional commit type alone never skips work, because a `docs:` commit can still change code.

### 6. Commands and output

New namespace `_42.Monorepo.Cli.Triggers`.

```
mrepo trigger plan [--base <sha>] [--head <sha>] [--context auto|local|github] [--json <file>] [--explain]
mrepo trigger run  --event <name> --item <path>
```

- `plan` also runs locally, so a developer can see what CI will do before pushing. `--explain` prints the reason chain.
- Neither command ever prompts.
- An empty plan exits `0`. `ExitCodes.WARNING_NO_WORK_NEEDED` (42) would fail the CI step.
- `run` calls `ScriptingService`, adds `MREPO_EVENT`, `MREPO_AFFECTED` and `MREPO_TRIGGER_REASON`, and returns the script's exit code.
- `plan` does not calculate versions, so it avoids the `VersionOracle` cost per item noted in [424-182](https://linear.app/424fun/issue/424-182).

```jsonc
{
  "schema": 1,
  "context": { "kind": "pullRequest", "source": "feat/x", "target": "main" },
  "base": "<sha>",
  "head": "<sha>",
  "items": [
    {
      "path": "src/Monorepo/Cli",
      "reasons": [
        { "kind": "dependency", "via": "src/Libraries/CLI/Toolkit" },
        { "kind": "changed", "file": "src/Libraries/CLI/Toolkit/src/BaseCommand.cs", "commit": "<sha>" }
      ]
    }
  ],
  "stages": {
    "1": [{ "event": "verify", "item": "src/Monorepo/Cli", "script": "test", "runner": "ubuntu-latest", "environment": "", "requires": ["dotnet"] }],
    "2": [],
    "3": []
  }
}
```

**Stages** are numbered `1` to `3`, and stage jobs exist in the workflow in that fixed order. Matrix cells cannot depend on each other, so **a failure in a stage stops the later stages for all items** in that run (open decision 1). Inside one stage, order is not guaranteed.

New types, registered in `Startup.cs`:

- `TriggerOptions`, `EventOptions`, `TriggerConditionOptions`, `ItemEventOptions`, and `ConfigurationSections.TRIGGERS`; `events` added to `ItemOptions`, `TypeOptions` and `ItemFullOption`.
- `ITriggerContextProvider` with `GitHubActionsContextProvider` and `LocalContextProvider`.
- `IChangeDetector` (range to classified files), `IDependencyProvider` (one per source above), `IAffectedItemsCalculator`, `ITriggerPlanner` (pure: its inputs are data, so it needs no git to test).
- `ItemPathResolver`, which finds the deepest item for a path and fixes the `GetRecord` gap for special items.
- `TriggerCommand`, `TriggerPlanCommand`, `TriggerRunCommand`, and `CommandNames.TRIGGER`.

GitHub-specific code is only in `GitHubActionsContextProvider` and the action, so another CI system (the docs mention `.azuredevops/pipelines`) later needs only a new provider and a small pipeline file.

### 7. The GitHub Action and the parent workflow

`src/Monorepo/GitHubAction/action.yml` is a composite action, following the pattern of `src/Platform/GitHubAction`: a thin wrapper with a `cli-version` input that installs `42.Monorepo.Cli`, runs `mrepo`, and writes outputs and the job summary. The logic and tests stay in the CLI.

`.github/workflows/mrepo.yml` is the only workflow an ordinary repository needs. `mrepo new repository` can scaffold it.

```yaml
name: mrepo

on:
  pull_request:          # no branch or path filters: mrepo decides
  push:
    branches: [main]

# Newer commits cancel older runs of a pull request. On main the group is unique, so nothing is cancelled.
concurrency:
  group: mrepo-${{ github.event.pull_request.number || github.run_id }}
  cancel-in-progress: true

permissions:
  contents: read

jobs:
  plan:
    runs-on: ubuntu-latest
    outputs:
      stage1: ${{ steps.plan.outputs.stage1 }}
      stage2: ${{ steps.plan.outputs.stage2 }}
      stage3: ${{ steps.plan.outputs.stage3 }}
    steps:
      - uses: actions/checkout@v4
        with: { fetch-depth: 0 }
      - id: plan
        uses: ./src/Monorepo/GitHubAction
        with: { command: plan, cli-version: "<version>" }

  stage1:
    needs: plan
    if: needs.plan.outputs.stage1 != '[]'
    name: ${{ matrix.event }} ${{ matrix.item }}
    runs-on: ${{ matrix.runner }}
    environment: ${{ matrix.environment }}
    strategy:
      fail-fast: false
      matrix:
        include: ${{ fromJSON(needs.plan.outputs.stage1) }}
    steps:
      - uses: actions/checkout@v4
      - uses: ./src/Monorepo/GitHubAction
        with:
          command: run
          cli-version: "<version>"
          event: ${{ matrix.event }}
          item: ${{ matrix.item }}
          requires: ${{ toJSON(matrix.requires) }}
        env:
          MREPO_SECRETS: ${{ matrix.environment && toJSON(secrets) || '{}' }}

  # stage2 and stage3 are the same, with:
  #   needs: [plan, stage1]    (stage3: [plan, stage1, stage2])
  #   if: always() && !contains(needs.*.result, 'failure') && !contains(needs.*.result, 'cancelled') && needs.plan.outputs.stageN != '[]'
  # always() is required: without it, a skipped earlier stage would also skip this one.
  # stage3 also sets a job-level concurrency with queue: max, so a pending deployment is not replaced by a newer one.

  # The only required status check of the repository.
  gate:
    needs: [plan, stage1, stage2, stage3]
    if: always()
    runs-on: ubuntu-latest
    steps:
      - if: contains(needs.*.result, 'failure') || contains(needs.*.result, 'cancelled')
        run: exit 1
```

**What still needs a workflow edit.** Because of limit 1, anything that must run a marketplace action through `uses:` cannot run in a generic job. Two workflows here use `Azure/static-web-apps-deploy@v1`. In order of preference:

1. Run the tool from a script instead, such as the SWA CLI for Static Web Apps.
2. Set `"workflow": "<name>"` on the item's event. The plan lists it in a `workflows` output, and the parent has one static job for it: `if: contains(fromJSON(needs.plan.outputs.workflows), '<name>')`, with `uses: ./.github/workflows/<name>.yml`. This is one small edit per special pipeline, still driven by the plan.

Hand-run workflows are outside this feature until [424-181](https://linear.app/424fun/issue/424-181) covers them.

### 8. Secrets and trust

`mrepo.json` and the parent workflow on a pull request come from that pull request, so **a pull request can change its own triggers**. The configuration therefore cannot be the security boundary.

- **The boundary is the GitHub environment.** Deploy secrets live only in environments with a deployment branch policy (for example only `main`) and optional reviewers. A pull request that adds `"environment": "production"` to its own event then gets no secrets. This must be documented as required setup.
- **Secrets reach only jobs with an environment** (`matrix.environment && toJSON(secrets)`). `verify` jobs on pull requests get none. Secrets are not available to pull requests from forks either way.
- **The script sees only declared secrets.** `mrepo trigger run` reads `MREPO_SECRETS` and passes only the event's `secrets` names to the child process.
- **`pull_request_target` is never used.**
- Any repository-level secret is visible to a job with an environment, so deploy secrets should be moved to environments.

### 9. Traceability

Every run shows, in the job summary and in a `plan.json` artifact: the range, the changed files, each affected item with its reason chain, and each event that fired or did not with the reason. Example:

```
src/Monorepo/Cli  verify
  because it depends on src/Libraries/CLI/Toolkit
  which changed in abc1234 "fix(toolkit): ..."
```

The same output is available locally through `mrepo trigger plan --explain`.

### 10. Delivery phases

Each phase gets a review file in `docs/Monorepo/specs/reviews/`.

**Phase 0: Prerequisites.**
- Add `src/Monorepo/Cli/test` (xUnit v3, in `42.mono.slnx`).
- Make scripts run on Linux: an explicit command argument per shell, and a forward slash in the scripts path.

**Phase 1: Affected items, local only.**
- `ItemPathResolver`, `IChangeDetector`, the three dependency providers, `IAffectedItemsCalculator`.
- `mrepo trigger plan --explain`, reporting affected items.
- Docs: `items[].dependencies` no longer "under development".
- **Check:** replay recent history of this repository, and compare the result with what today's path filters would have run. Differences must be explained.

**Phase 2: Events and plan.**
- `triggers` section, item and type `events`, schema update, validation.
- Trigger matching, `commitTypes`, trailers, `ITriggerPlanner`, `mrepo trigger run`.

**Phase 3: Action and parent workflow in shadow mode.**
- `src/Monorepo/GitHubAction`, `.github/workflows/mrepo.yml`, publish a new `42.Monorepo.Cli`.
- **The workflow only plans and writes the summary, next to the existing workflows.** Nothing depends on it.
- Run the spike items below.

**Phase 4: Migration of this repository.**
1. `verify` for `src/Monorepo` and the conformance suite, with no `branches` filter. This resolves [424-111](https://linear.app/424fun/issue/424-111) and the path list of [424-114](https://linear.app/424fun/issue/424-114). Make `gate` a required check.
2. `ui-admin.yml` and its deployment.
3. The docs deployment.
4. Delete each old workflow once its replacement has run green.

**Phase 5: Precision, once real usage shows it matters.**
- Compare `Directory.Packages.props` between base and head, and affect only projects using a changed package.
- Compare resolved `mrepo.json` options per item instead of treating the file as shared.
- `mrepo new repository` scaffolds the workflow and documents the environment setup.

**Docs**, in the phases that change behaviour: a new `docs/Monorepo/triggers.md`, plus `mrepo-json.md`, `mrepo-cli.md`, `building.md`, `features.md` and the roadmap.

**Tests:**
- Pure unit tests for the planner and the closure, from in-memory data.
- Real temporary git repositories for ranges: merge base, force push, new branch, revert inside a range, trailers.
- A golden plan for a fixture repository.

### 11. Verify in the phase 3 spike

These are not confirmed by GitHub's documentation or by this repository's use, and the design depends on them:

- `runs-on: ${{ matrix.runner }}` and an empty `environment` value together in a matrix job. (`ui-admin-automation.yml:121` already uses an expression that can give an empty environment.)
- `toJSON(secrets)` in `env` with an environment: masking, multi-line values.
- `queue: max` on a job-level concurrency group using matrix values.
- That "re-run failed jobs" keeps the `plan` outputs.
- Time cost of `fetch-depth: 0` plus installing the tool on every run.
- The SWA CLI as a replacement for `Azure/static-web-apps-deploy@v1`.

### 12. Open decisions

1. **What a failure stops.** Recommended: any failure stops later stages for all items, which is simple, and keeps `main` honest. The alternative is per-item isolation, which GitHub matrix jobs do not support directly and would mean running `verify` and `deploy` in one job, so deploy secrets would be present during tests.
2. **The push range.** Recommended: `before..after` plus re-running failures, as there is no stored state. If missed deployments become a real problem, add markers for deploy events, stored in git as `refs/mrepo/events/<event>/<item>`. This stays git-only and portable, but needs `contents: write`. Nx solves the same problem by asking the CI API for the last successful run, which ties it to the CI system.
3. **Secrets through `MREPO_SECRETS`** (section 8). Recommended, to avoid editing the workflow per secret. The alternative is listing secrets in the workflow, which is more visible but brings back per-item workflow edits.
4. **The trailer** `Mrepo-Trigger`. Recommended, so that forced runs stay in history. It does let anyone with push access force an event, but environment protection still applies.

## Sources

- [Reuse workflows](https://docs.github.com/en/actions/how-tos/reuse-automations/reuse-workflows): `uses` and expressions, matrix with reusable workflows, secrets, environments
- [Actions limits](https://docs.github.com/en/actions/reference/limits): 256 matrix jobs per run, concurrent jobs
- [Workflow syntax](https://docs.github.com/en/actions/reference/workflows-and-actions/workflow-syntax): 1 MB outputs per job, `environment` expressions
- [Troubleshooting required status checks](https://docs.github.com/en/pull-requests/collaborating-with-pull-requests/collaborating-on-repositories-with-code-quality-features/troubleshooting-required-status-checks): skipped jobs and path filters
- [Control workflow concurrency](https://docs.github.com/en/actions/how-tos/write-workflows/choose-when-workflows-run/control-workflow-concurrency): pending replacement, `queue: max`
- [Trigger a workflow](https://docs.github.com/en/actions/how-tos/write-workflows/choose-when-workflows-run/trigger-a-workflow): `GITHUB_TOKEN` events
- [dorny/paths-filter#66](https://github.com/dorny/paths-filter/issues/66): empty matrix error (community source)
- [gh-actions-lock#99](https://github.com/github/gh-actions-lock/pull/99): expressions rejected in `uses` (secondary source; GitHub's docs state it for same-repository references)
- [nrwl/nx-set-shas](https://github.com/nrwl/nx-set-shas): base and head from the last successful run
