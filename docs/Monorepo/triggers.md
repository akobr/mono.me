# Triggers

A build, a deployment or a release starts because of a **commit**, and for no other reason. `mrepo` reads the commits of a pull request or a push, finds the items of the mono-repository they affect, and says which events run. So the git history answers two questions: what was built, and why.

Nobody lists paths in workflow files any more. There is one workflow for the whole repository, and [`mrepo.json`](mrepo-json.md) says what an item needs.

## See it first

Every developer can see before a push what will run after it:

```powershell
mrepo trigger plan
```

```
Local run, planned as a pull request from 'fix/toolkit' to 'main'
Commits 7fd34b6..9a6653e: 1 commit, 1 changed file, 13 affected items.

Stage 1
  verify src/Monorepo
    script 'test' on ubuntu-latest
    src/Monorepo/Cli: src/Monorepo/Cli/src/Cli.csproj uses src/Libraries/CLI/Toolkit; src/Libraries/CLI/Toolkit/src/BaseCommand.cs changed in 9a6653e "fix(toolkit): keep the exit code of a cancelled command"
```

Nothing in `src/Monorepo` changed here. Its tests run because its CLI uses a library that did.

[`mrepo trigger history`](#look-back) answers the same for commits of the past.

## Concepts

| Term | Meaning |
|---|---|
| **Range** | The commits that are being processed. The only input that starts anything |
| **Affected item** | A workstead or a project that changed, or that uses something that changed |
| **Event** | Something to do, with a name you choose: `verify`, `deploy`, `publish` |
| **Declaration** | An item (or a type of items) that says: this event runs this script for me |
| **Plan** | What runs, with the reasons. The same commits always give the same plan |

The plan is made of commits only. It reads `mrepo.json` and the project files from the last commit, not from your working folder, so uncommitted changes do not count. `mrepo trigger plan` says so when you have some.

### The range

| Context | What counts |
|---|---|
| Pull request | Everything the pull request changes in its target branch |
| Push | The commits of the push |
| Local run | The commits since the default branch; `--base <revision>` compares with something else |

- The files are compared at the two ends of the range. A change that a later commit of the same range takes back starts nothing.
- A new branch, or one whose history was rewritten, is compared with the default branch. When there is nothing to compare with, every item counts as affected, and the plan says why.
- In a stack of pull requests, each one is compared with the branch directly below it.

## Which items are affected

A project that **reads** a changed file from outside of its own folder is always affected, also when the file is ignored: its project file names the file, or an entry in `dependencies` does. For everybody else the first rule that fits the file counts:

| Rule | Who is affected |
|---|---|
| The file is in `ignore` | Nobody |
| The file is in `shared` | Every item |
| The name of the file is in `inherited` | The item with the file, and everything below its folder |
| Otherwise | The deepest item that contains the file |

An ignored file in the folder of a project stays ignored, also when the project embeds or packs it. Add it to the `dependencies` of the item when it should count.

After that come the items that **use** an affected one, directly or through others. `mrepo` knows them from:

- `ProjectReference` in every project file, also the ones of tests;
- files outside of the project that a project file names (`Compile`, `None`, `EmbeddedResource`, `Import`, also with a pattern);
- `file:` and `link:` dependencies in every `package.json`;
- `dependencies` of the item in `mrepo.json`, for everything that no project file says.

The project files are what depends on each other, not the items. When only the tests of `A` use `B`, a change of `B` affects `A`, but not the projects that use `A`.

In a project file the case of a path makes no difference, as on Windows. A file in a git submodule counts as the submodule, whose new version is the only thing a commit knows of it.

A path with an MSBuild property (`$(SomeFolder)/…`) cannot be followed, and neither can a `ProjectReference` to a list of items (`@(Plugins)`). The plan has a note about it, unless it is a place of the SDK, the packages or the build output, or a file of the project itself; add the file or the item to `dependencies`. A `PackageReference` is no such dependency either, also when the package comes from the same repository: a published version does not change.

## Configuration

```json
{
  "triggers": {
    "shared": ["global.json", "nuget.config", "mrepo.json", "src/.stylecop/**"],
    "ignore": ["**/*.md"],
    "events": {
      "verify": {
        "stage": 1,
        "on": [{ "pullRequest": {} }, { "push": { "branches": ["main"] } }]
      },
      "deploy": {
        "stage": 3,
        "on": [{ "push": { "branches": ["main"] } }]
      }
    }
  },
  "items": [
    {
      "path": "src/Shop",
      "scripts": { "test": "dotnet test" },
      "events": { "verify": { "script": "test" } }
    },
    {
      "path": "src/Shop/Web",
      "dependencies": ["src/Shop/Api/openapi.json"],
      "scripts": { "test": "npm test", "deploy": "./deploy.ps1" },
      "events": {
        "verify": { "script": "test", "requires": ["node"] },
        "deploy": {
          "environment": "prod.Shop.Web",
          "secrets": ["DEPLOYMENT_TOKEN"],
          "requires": ["node"]
        }
      }
    }
  ]
}
```

A change below `src/Shop` runs one job with its tests, and `src/Shop/Web` has a job of its own, because it needs Node.js. On `main` the web is also deployed, when something affected it.

### `triggers`

| Property | Meaning | Default |
|---|---|---|
| `shared` | Patterns of files that affect every item | `global.json`, `nuget.config`, `mrepo.json` |
| `inherited` | Names of files that affect everything below their folder | `.editorconfig`, `.globalconfig`, `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props`, `stylecop.json`, `version.json` |
| `ignore` | Patterns of files that affect nobody | Nothing |
| `events` | The events by their names (lower case letters, digits and dashes) | |

Your value replaces the default, it is not added to it.

In a pattern `*` stands for anything but a slash, `**` for anything, and `?` for one character. Patterns are case-sensitive. Braces, brackets and `!` are not supported and are an error.

### An event

| Property | Meaning |
|---|---|
| `stage` | `1`, `2` or `3`. A stage starts after the ones before it, and only when nothing in them failed |
| `on` | A list of triggers. One that fits is enough |

| Trigger | Filters |
|---|---|
| `pullRequest` | `source` and `target` (patterns of branches), `commitTypes` |
| `push` | `branches` (patterns), `commitTypes` |

A filter that you leave out allows everything.

`commitTypes` counts only what commits of these [conventional types](commit-messages.md) changed. Without it every commit counts, whatever its type is: a `docs:` commit can change code too.

### A declaration

`events` of an item, or of a type in `types`. The name is one from `triggers.events`.

| Property | Meaning | Default |
|---|---|---|
| `script` | The [script](building.md) to run in the folder of the item | The name of the event |
| `on` | Replaces the triggers of the event | |
| `environment` | The GitHub environment of the job | None |
| `secrets` | Names of the secrets that the script gets as environment variables. Needs an `environment` | None |
| `runner` | The label of the runner | `ubuntu-latest` |
| `requires` | What to set up: `dotnet`, `node` | `["dotnet"]` |

An item is covered by the **nearest** declaration: its own one, or the one of the closest item above it. Only when there is none, the one of its type counts. An event runs once for each declaration, when anything it covers is affected. This is how you decide the number of jobs: a declaration on a type is a job for every project, one on a workstead is one job for all of it.

`"verify": false` on an item turns off the event of its type.

### Mistakes

`mrepo trigger plan` checks all of this and names every problem with its place, such as an unknown property in `triggers` or `events`, an event that is not defined, a script or a dependency that does not exist. A misspelled trigger would otherwise be a build that never runs. What is allowed but probably wrong, such as an item with an unknown `type`, is a note of the plan.

## The script

It runs in the folder of the item, as with [`mrepo run`](building.md), and knows why:

| Variable | Value |
|---|---|
| `MREPO_EVENT` | The name of the event |
| `MREPO_AFFECTED` | The affected items the declaration covers, one path per line. The path of the declaring item means that all of it is affected; after a release, except the items with a `version.json` of their own, which are released only when they are in the list too |
| `MREPO_TRIGGER_REASON` | The reason, as in the plan |

Its exit code is the result of the job.

## Start something without a change

Sometimes a build has to run again although no file changed, for example a deployment after an outage. Ask for it in a commit, which can be empty:

```bash
git commit --allow-empty -m "ci: deploy the shop again after the outage" -m "Mrepo-Trigger: deploy src/Shop/Web"
```

The trailer is `Mrepo-Trigger: <event> <path of the item>`, and a commit can have more of them.

- It has to be at the **end of the message**. Other trailers, such as `Co-Authored-By`, can stand next to it, also in a paragraph of their own.
- It replaces the conditions on files and commit types, but not the ones on branches: a deployment that starts only on `main` does not start in a pull request.
- For an event with an `environment` the path must be the item that declares it, so a deployment never does more than was asked for.
- An unknown event or item is a problem. A pull request with one fails before it is merged. After a push the other events still run, and the workflow fails at the end.

When GitHub squashes a pull request, it joins the messages of its commits. A trailer then counts only when it is still at the end: usually the one of a single commit, or of the last one of several. The plan has a note about the others. So look at the message before you merge: write the trailer at its end when the event should start on `main`, and remove it when not. Or merge by rebase.

## Releases

An event can start for the commit that [`mrepo release`](releasing.md) creates, such as `release: release of Shop/Web/v.1.2.0`:

```json
"publish": {
  "stage": 3,
  "on": [{ "push": { "branches": ["main"], "commitTypes": ["release"] } }]
}
```

The item comes from the message, not from the changed files. The items below it are released with it, except the ones with a `version.json` of their own. Projects that use the released item are not released.

A release commit that was reverted in the same range does not count.

A pipeline can create this commit too, see [release from a pipeline](releasing.md#release-from-a-pipeline). When it pushes with the token of GitHub Actions, GitHub starts no workflow for the commit, so no event starts either.

## GitHub Actions

The composite action [`src/Monorepo/GitHubAction`](../../src/Monorepo/GitHubAction/README.md) runs `mrepo` in a workflow. A repository needs one workflow, which never changes when you add an item or an event:

```yaml
name: Triggers

on:
  # Without a filter of paths or branches. A changed target branch sends only the type edited, and so does a changed title or
  # description, which runs nothing: see the condition of plan.
  pull_request:
    types: [opened, synchronize, reopened, edited]
  push:
    branches: [main]

# A newer commit or a changed target cancels the older run of a pull request. An edited title or description is a group of its
# own; it would otherwise cancel the run of a commit.
concurrency:
  group: triggers-${{ (github.event.action != 'edited' || github.event.changes.base != null) && github.event.pull_request.number || github.run_id }}
  cancel-in-progress: true

permissions:
  contents: read

env:
  MREPO_VERSION: "<version>" # an exact version of 42.Monorepo.Cli

jobs:
  plan:
    # Not for an edited title or description: the commits are the same. All other jobs are skipped with this one.
    if: github.event.action != 'edited' || github.event.changes.base != null
    runs-on: ubuntu-latest
    outputs:
      stage1: ${{ steps.plan.outputs.stage1 }}
      stage2: ${{ steps.plan.outputs.stage2 }}
      stage3: ${{ steps.plan.outputs.stage3 }}
      problems: ${{ steps.plan.outputs.problems }}
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0 # the plan compares commits
      - id: plan
        uses: akobr/mono.me/src/Monorepo/GitHubAction@<commit>
        with:
          command: plan
          cli-version: ${{ env.MREPO_VERSION }}

  stage1:
    needs: plan
    if: needs.plan.outputs.stage1 != '' && needs.plan.outputs.stage1 != '[]'
    name: ${{ matrix.event }} ${{ matrix.item }}
    runs-on: ${{ matrix.runner }}
    environment: ${{ matrix.environment }}
    strategy:
      fail-fast: false
      matrix:
        include: ${{ fromJSON(needs.plan.outputs.stage1) }}
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0
      - uses: akobr/mono.me/src/Monorepo/GitHubAction@<commit>
        with:
          command: run
          cli-version: ${{ env.MREPO_VERSION }}
          event: ${{ matrix.event }}
          item: ${{ matrix.item }}
          requires: ${{ toJSON(matrix.requires) }}

  stage2:
    needs: [plan, stage1]
    # With !cancelled(), because a skipped stage would otherwise skip every later one.
    if: >-
      !cancelled() && needs.plan.result == 'success'
      && (needs.plan.outputs.stage1 == '[]' || needs.stage1.result == 'success')
      && needs.plan.outputs.stage2 != '' && needs.plan.outputs.stage2 != '[]'
    name: ${{ matrix.event }} ${{ matrix.item }}
    runs-on: ${{ matrix.runner }}
    environment: ${{ matrix.environment }}
    strategy:
      fail-fast: false
      matrix:
        include: ${{ fromJSON(needs.plan.outputs.stage2) }}
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0
      - uses: akobr/mono.me/src/Monorepo/GitHubAction@<commit>
        with:
          command: run
          cli-version: ${{ env.MREPO_VERSION }}
          event: ${{ matrix.event }}
          item: ${{ matrix.item }}
          requires: ${{ toJSON(matrix.requires) }}

  stage3:
    needs: [plan, stage1, stage2]
    if: >-
      !cancelled() && needs.plan.result == 'success'
      && (needs.plan.outputs.stage1 == '[]' || needs.stage1.result == 'success')
      && (needs.plan.outputs.stage2 == '[]' || needs.stage2.result == 'success')
      && needs.plan.outputs.stage3 != '' && needs.plan.outputs.stage3 != '[]'
    name: ${{ matrix.event }} ${{ matrix.item }}
    runs-on: ${{ matrix.runner }}
    environment: ${{ matrix.environment }}
    # One deployment of an item at a time, and none of the waiting ones is dropped. The order is not guaranteed, see "Limits".
    concurrency:
      group: triggers-${{ matrix.event }}-${{ matrix.item }}
      queue: max
    strategy:
      fail-fast: false
      matrix:
        include: ${{ fromJSON(needs.plan.outputs.stage3) }}
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0
      - uses: akobr/mono.me/src/Monorepo/GitHubAction@<commit>
        with:
          command: run
          cli-version: ${{ env.MREPO_VERSION }}
          event: ${{ matrix.event }}
          item: ${{ matrix.item }}
          requires: ${{ toJSON(matrix.requires) }}
          # Only here, see "Secrets".
          secrets: ${{ matrix.environment != '' && toJSON(secrets) || '' }}

  # The one check to require. It always runs, because GitHub takes a skipped check as passed. For the same reason a stage with
  # something to run has to end with success. An edited title or description skips it too, so it has another name there: a failed
  # gate of the same commit has to stay failed. (GitHub shows the name of a skipped job as it is written here.)
  gate:
    needs: [plan, stage1, stage2, stage3]
    if: always() && (github.event.action != 'edited' || github.event.changes.base != null)
    name: ${{ needs.plan.result == 'skipped' && 'gate (skipped)' || 'gate' }}
    runs-on: ubuntu-latest
    steps:
      - if: >-
          needs.plan.result != 'success' || needs.plan.outputs.problems != '0'
          || (needs.plan.outputs.stage1 != '[]' && needs.stage1.result != 'success')
          || (needs.plan.outputs.stage2 != '[]' && needs.stage2.result != 'success')
          || (needs.plan.outputs.stage3 != '[]' && needs.stage3.result != 'success')
        run: exit 1
```

Keep all three stages, also when you use only one now: an event of a stage without a job would never run.

An edited title or description of a pull request starts a run too, because GitHub has only one type of event for it and for a changed target branch. All jobs of that run are skipped, so it costs nothing, and the checks of the commit stay as they are.

The summary of the job `plan` shows what started, what did not, and why. The whole plan is the artifact `mrepo-plan`, also when the job fails because of a request in a commit that cannot be followed. The jobs run what this file says, so also a job that you run again days later does the same.

The workflow of this repository is [`Monorepo-triggers.yml`](../../.github/workflows/Monorepo-triggers.yml). It packs `mrepo` from its own source instead of using a published version.

> The commands need a version of `42.Monorepo.Cli` that has `mrepo trigger`. It is not published yet.

### Secrets

A pull request can change `mrepo.json` and the scripts, so **the configuration protects nothing**. The [environment](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments) does:

1. Create an environment for each deployment, and restrict it to the branch `main` ("Deployment branches and tags"). Add reviewers when a person has to approve.
2. Store the secrets in the environment. A secret of the repository or of the organization is visible to every branch.
3. Declare the `environment` and the names of the `secrets` on the event of the item.
4. Give the input `secrets` only to the stage that deploys, as above. `toJSON(secrets)` sends every secret the job can read to its runner, so a job that runs the code of a pull request must not have it.

The script gets only the secrets its event declares. This protects against mistakes, not against a script that wants to read more.

An event with an environment that allows only `main` must not start on pull requests, because GitHub refuses the job. Do not use `pull_request_target` for this workflow; `mrepo` refuses it.

## Look back

`mrepo trigger history` goes through past commits and says what each one should have started, and why. Nothing runs, and nothing is checked out: it reads the git history, so uncommitted changes make no difference and no network is needed.

```powershell
mrepo trigger history v1.4..main
```

```
Replayed as pushes to 'main', commit by commit. This is what should have started, not what really ran.
Commits 7fd34b6..4b0c9d2: 2 commits, 1 started something.

4b0c9d2  2026-12-28 09:40  docs(monorepo): describe the exit codes
  1 changed file, no affected item
  No event starts.

9a6653e  2026-12-28 09:12  fix(toolkit): keep the exit code of a cancelled command
  1 changed file, 13 affected items: src/Libraries/CLI/Toolkit, src/Monorepo/Cli, src/Platform/Cli and 10 more
  verify src/Monorepo
    src/Monorepo/Cli: src/Monorepo/Cli/src/Cli.csproj uses src/Libraries/CLI/Toolkit; src/Libraries/CLI/Toolkit/src/BaseCommand.cs changed in 9a6653e "fix(toolkit): keep the exit code of a cancelled command"
```

It reads the git repository of the current folder, as `git log` does. In a submodule that is always the submodule. `mrepo trigger plan` takes the mono-repository around it when the submodule has no `mrepo.json`.

Every commit is planned as `mrepo trigger plan` does it, with the `mrepo.json` and the project files that it had. An old commit without a valid configuration cannot be planned; the replay says why and goes on.

| Option | Meaning |
|---|---|
| `<from>..<to>` | The commits that `<to>` has and `<from>` has not; a missing side is `HEAD`. Without a range: what the default branch does not have. When it is checked out and has nothing new, its last 50 commits |
| `--as push` | Every commit is a push to the default branch, or to `--branch <name>`. This is the default |
| `--as pull-request` | Every commit is a pull request to the default branch, or to `--target <name>`. `--source <name>` is its branch; the default is the branch that the range ends with. When that is no branch, or the target itself as in `main~1..main`, the source is unknown, and no event with a condition on it starts until you name it |
| `--as-one` | The whole range is one push or one pull request |
| `-i\|--item <path>` | Only the commits that affected this item, or something in it |
| `-e\|--event <name>` | Only the commits that started this event. With `--item`: for this item |
| `-x\|--explain` | The whole plan of every commit |
| `-j\|--json <file>` | Write the history as [JSON](#the-json-of-a-history) |
| `--html <file>` | Write the history as a page |

- A **merged branch is one step**, because it came to its target in one push.
- What `<from>` already has does not count. So take `<target>..<branch>` for a branch that merged its target into itself, and the commits of the target are left out.
- To see one commit, write `<commit>~1..<commit>`.
- To see what an open pull request starts, write `<target>..<branch> --as pull-request --as-one`. After the merge the target has these commits, and the range is empty. For a merge commit, `<merge>~1..<merge>^2 --as pull-request --as-one --source <branch>` shows them again.

The **page** is one file that you can send to somebody or attach to a run. It loads nothing. It has the commits as a timeline, what each one started and why, and a map of all items with a mark on the affected ones. Filter it, go from commit to commit with `←` and `→`, or let it play.

### What git does not know

The history is a calculation and no record. It can differ from what really ran:

- **Which commits were pushed together.** Commit by commit, the history shows a run for each of five commits that were pushed at once, although there was one for all. Take them as one with `--as-one`.
- **What happened.** A run can fail, be cancelled, wait for an approval, or never start, for example with `[skip ci]` in the message.
- **What a pull request was merged with.** GitHub plans it together with its target branch. When the target has newer commits than the branch, `--as-one` has a note about it.
- **What is gone.** After a squash or a rebase, the commits of the pull request are no longer in the history of its target.
- **The version of `mrepo` at that time.** The history always uses the rules of the version that you run.

The clone needs all of the history. A shallow one is refused: `git fetch --unshallow` gets the rest. So is a partial one, such as of `git clone --filter=blob:none`, when it lacks the files of an old commit: `git fetch --refetch --no-filter` gets them.

### The JSON of a history

| Member | Meaning |
|---|---|
| `schema` | The version of this format: `1`. New members can come without a new version |
| `tool` | The version of `mrepo` that wrote the file |
| `notice` | That this is what should have started, not what really ran |
| `context` | `kind` (`push` or `pullRequest`) with `branch`, or with `target` and `source`, which is missing when it is unknown; `local` is always `false` |
| `asOne` | Whether the range is one step |
| `range` | The commits `from` and `to`; `from` is missing when the range starts with the first commit of the repository |
| `filter` | `item` and `event`, each only when it was used |
| `notes` | What to know about the whole history |
| `replayed`, `unplanned` | The number of all steps, and of the ones that cannot be planned; also of the ones that the filter leaves out |
| `steps` | The steps that fit the filter, the newest first |

A step has:

| Member | Meaning |
|---|---|
| `base`, `head` | The commits that are compared; `base` is missing when there is nothing to compare with |
| `commits` | The commits of the step, the newest first, or only the last one without a `base`: `id`, `subject`, `author`, `written`, `committed`, and `type` when the commit is a conventional one |
| `changedFiles` | The changed files; without a `base`, all files of the commit |
| `notes` | What to know about this step |
| `plan` | The same as the file of `mrepo trigger plan --json`, with a `schema` of its own; missing when the commit cannot be planned |
| `errors` | Why the commit cannot be planned; otherwise empty |

The same commits, branches and options give the same file with the same version of `mrepo`, on every system. What you leave out comes from the clone: `HEAD`, the default branch, and the source of a pull request, which can be the checked-out branch. Name the commits and the branches when you want to compare two files.

## Limits

- **No run, no build.** GitHub starts no workflow for a commit with `[skip ci]`, nor for a push with the `GITHUB_TOKEN` of another workflow. The next push does not make up for it. Ask for the event with a trailer.
- **A failed run is not repeated** by the next push when that one does not affect the item. Run the failed jobs again, or use a trailer.
- **A failure stops the later stages for all items**, not only for the one that failed.
- **Deployments have no order.** The runs of two pushes do not know each other, so a slow older one can deploy after a newer one, and a job that you run again deploys its old commit. When this matters, let the script refuse a commit that is older than the deployed one (`git merge-base --is-ancestor`), and ask for a new deployment with a trailer instead of running an old job again.
- A plan with more than 256 events is an error; that is the most GitHub runs in one matrix. Declare events on worksteads.
- A generic job runs a script. A marketplace action needs a job of its own in the workflow.
- `mrepo` reads project files as text, without MSBuild. Conditions are not evaluated: a reference under a condition always counts. A pattern that starts above a git submodule does not reach into it. In a project file, start the pattern in the submodule (`..\..\external\lib\**\*.json`); in `dependencies`, name the submodule itself (`external/lib`).
