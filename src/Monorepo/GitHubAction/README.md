# mrepo triggers

A composite GitHub Action that lets the commits of a pull request or a push decide which builds of a mono-repository run. It installs the tool [`mrepo`](../../../docs/Monorepo/mrepo-cli.md) and runs one of its two commands:

- `plan` runs `mrepo trigger plan` once per workflow run. Its outputs `stage1` to `stage3` are the matrices of the jobs, and the job summary says what starts and why.
- `run` runs `mrepo trigger run` in a job of such a matrix: the script of one event of one item.

The concepts, the configuration in `mrepo.json`, the parent workflow and the setup of secrets are described in [Triggers](../../../docs/Monorepo/triggers.md). The parent workflow of this repository is [`Monorepo-triggers.yml`](../../../.github/workflows/Monorepo-triggers.yml).

## Inputs

| Input | Default | Meaning |
|---|---|---|
| `command` | required | `plan` or `run` |
| `cli-version` | required | The exact version of `42.Monorepo.Cli` to install |
| `cli-source` | | An additional NuGet source of the tool: a URL or an absolute path |
| `event`, `item` | | For `run`: the event and the path of the item, from the matrix |
| `requires` | `[]` | For `run`: a JSON array of `dotnet` (the SDK of the `global.json` in the root) and `node` |
| `node-version` | `24.x` | For `run`: the version of Node.js |
| `secrets` | | For `run`: a JSON object of secrets, for jobs with an environment only |

## Outputs of `plan`

| Output | Meaning |
|---|---|
| `stage1`, `stage2`, `stage3` | A JSON array for `strategy.matrix.include`, with `event`, `item`, `runner`, `environment` and `requires`; `[]` when nothing starts |
| `problems` | The number of requests in commits that cannot be followed. A workflow has to fail when it is not `0` |

The whole plan is the artifact `mrepo-plan` (`plan.json`), which `run` reads.

## Requirements

- `actions/checkout` with `fetch-depth: 0` and without a `ref`, before the action.
- The events `pull_request` and `push` of branches. Any other event is an error.
- `bash` and `jq`, which the runners of GitHub have.
