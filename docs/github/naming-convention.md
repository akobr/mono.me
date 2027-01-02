# GitHub Naming Convention

The mono repository holds many projects, so its GitHub workflows, their YAML files and its GitHub environments follow
the same dotted structure as the source code: the workspace (area) and the project, as in the assembly names
`42.<Area>.<SubProject>` (see [CLAUDE.md](../../CLAUDE.md)).

## The dotted path

The dotted path of a workspace or project is its path under `src/` with `/` replaced by `.`, written in the casing of
its assembly name:

| Source folder | Dotted path |
|---|---|
| `src/Crumble` | `Crumble` |
| `src/Platform` | `Platform` |
| `src/Platform/Storyteller` | `Platform.Storyteller` |
| `src/Platform/Storyteller/Api.Functions` | `Platform.Storyteller.Api.Functions` |
| `src/Platform/ui.admin` | `Platform.UI.Admin` |
| `src/Platform/Cli` | `Platform.Cli` |
| `src/Platform/Exhibition` | `Platform.Exhibition` |

A workflow, file or environment belongs to the narrowest workspace or project it serves: a workflow of a single
project uses the project's path, a workflow that spans a whole area uses the area's path.

## Workflows

| Item | Format | Example |
|---|---|---|
| Workflow name (`name:`) | `<dotted-path>[-<suffix>]` | `Platform.UI.Admin`, `Platform.Storyteller-conformance` |
| YAML file | `<dotted-path>[-<suffix>].yml` | `Platform.UI.Admin.yml`, `Platform.Storyteller.Sdk-release.yml` |

- Workflows and their files do not carry the `42` prefix: it is used only in environment names.
- The file name is the workflow name with `.yml`, so a run in the Actions list maps to its file at a glance.
- The dotted path names the project the workflow serves, in Pascal case as in the assembly names; it may point to a
  test project (`Platform.Cli.UnitTests`, `Platform.UI.Admin.AutomationTests`), to all the tests of an area
  (`Crumble.AllTests`) or to a folder outside `src/`
  (`Docs.42for.net` for `docs/42for.net`).
- The optional `-<suffix>` after a dash is a custom description or purpose of the workflow, in lower case
  (`-release`, `-conformance`, `-deploy`). Use it when the path alone does not say what the workflow does, or when a
  project has more than one workflow.

### Current workflows

| File | Serves |
|---|---|
| `Docs.42for.net.yml` | the docs site `docs/42for.net` |
| `Docs.2s.42for.net.yml` | the home page of the 2S Platform, `docs/2s.42for.net` |
| `Crumble.AllTests.yml` | the tests of Crumble |
| `Monorepo-triggers.yml` | the whole repository: the builds that the commits ask for, planned by `mrepo` ([triggers](../Monorepo/triggers.md)) |
| `Platform.UI.Admin.yml` | the admin UI |
| `Platform.UI.Admin.AutomationTests.yml` | the admin UI automation tests |
| `Platform.UI.Admin.AutomationTests-checks.yml` | the checks of the admin UI automation tests that need no target, the tests of the automation libraries, and the masking of the automation workflows' results |
| `Platform.UI.Admin.Recordings.yml` | the recordings of the admin UI automation tests, published to their cases |
| `Platform.UI.Admin.Recordings-check.yml` | the warning about the recordings that a pull request makes old |
| `Platform.Cli-release.yml` | the release of `sform` without .NET: the standalone builds and the npm package |
| `Platform.Cli.UnitTests.yml` | the CLI unit tests, the tests of the CLI Toolkit and the automation self checks |
| `Platform.Cli.AutomationTests.yml` | the CLI automation tests |
| `Platform.Cli.Recordings.yml` | the terminal recordings of the CLI automation tests, published to their cases |
| `Platform.Journeys.AutomationTests.yml` | the journeys across the admin UI, `sform` and the API |
| `Platform.Journeys.AutomationTests-checks.yml` | the checks of the journeys that need no target |
| `Platform.Deployment.yml` | the Azure deployment templates |
| `Platform.Exhibition.yml` | the exhibition playground: its checks, its container images and its deployment |
| `Platform.Storyteller-conformance.yml` | the Storyteller conformance suite |
| `Platform.Storyteller.Api.Functions.yml` | the Storyteller API: its deployment to production (tests, a package per commit, the check and the rollback) |
| `Platform.Storyteller.Api.Functions.UnitTests.yml` | the unit tests of the Storyteller API, in Release and in Debug |
| `Platform.Storyteller.CosmosDb.yml` | the Cosmos DB suites of the Storyteller backend |
| `Platform.Storyteller-backend.yml` | the other suites of the Storyteller backend: Backend.Core, the identity providers, Key Vault and Blob storage |
| `Platform.Storyteller.Mcp.yml` | the MCP server: its tests, its container image and its deployment |
| `Platform.Storyteller.Sdk-release.yml` | the release of the Storyteller SDKs |
| `Platform.GitHubAction-release.yml` | the release of the GitHub Action |

## Environments

| Format | Examples |
|---|---|
| `<environment>.42.<dotted-path>` | `prod.42.Platform`, `prod.42.Platform.Exhibition`, `dev.42.Platform.Storyteller.Api.Functions`, `mock.42.Platform.UI.Admin.AutomationTests` |

- `<environment>` is the stage in lower case: `dev`, `test`, `stage`, `prod`, or `mock` for runs against a mock build
  served in the job, which deploy nothing but still hold secrets (e.g. the Testiny key of the recordings).
- The dotted path is the workspace or project whose deployment or secrets the environment holds. An environment shared
  by a whole area uses the area's path (`prod.42.Platform`); one that only a single project needs uses the project's
  path (`prod.42.Platform.Exhibition`: the exhibition playground has a deployment identity of its own, so
  `Platform.Exhibition.yml` deploys through an environment of its own and never through the platform's).
- The stage comes first, so the environments of one stage sort together in the repository settings.

### Current environments

| Environment | Used by | Holds |
|---|---|---|
| `prod.42.Platform` | `Platform.UI.Admin`, `Platform.Storyteller.Mcp`, `Platform.Storyteller.Api.Functions` (deploy) | the deployment identity and its approval; the API key of the API's smoke machine (`STORYTELLER_SMOKE_API_KEY`) |
| `prod.42.Platform.Exhibition` | `Platform.Exhibition` (deploy) | the playground's own deployment identity and its approval, the addresses of its services and the Static Web App's token; created by the [exhibition's runbook](../Platform/Deployment/runbook-exhibition.md) (step 9), not before |
| `prod.42.Docs.2s.42for.net` / `stage.42.Docs.2s.42for.net` | `Docs.2s.42for.net` | the Static Web App's token, production and the PR previews |
| `prod.42.Platform.Cli` | `Platform.Cli-release` (job `publish-npm`) | the secret `NPM_TOKEN`, which may publish in the scope `@42for.net`; created before the first release ([its steps](../../src/Platform/Cli/standalone/README.md#release)), not before |
| `prod.42.Platform.Storyteller.Sdk` | `Platform.Storyteller.Sdk-release` (publish jobs) | the variable `NUGET_USER` (nuget.org trusted publishing, no key), the secret `NPM_TOKEN` |
| `prod.42.Platform.UI.Admin.AutomationTests` | `Platform.UI.Admin.AutomationTests` against a deployed target | the target's variables, the pool's passwords, BrowserStack and Testiny keys |
| `mock.42.Platform.UI.Admin.AutomationTests` | `Platform.UI.Admin.Recordings`; `Platform.UI.Admin.AutomationTests` with `use_mock_ui` and `report_testiny` | a Testiny key that may write, its project and test plan ids, the Claude key of the QA reviews |
| `test.42.Platform.UI.Admin.Recordings` | `Platform.UI.Admin.Recordings-check` (open to every branch) | a Testiny key that may only read |
| `prod.42.Platform.Cli.AutomationTests` | `Platform.Cli.AutomationTests`, and `Platform.Cli.Recordings` through it | the API target's variables, the CLI pool's passwords, the `apikey` machine, the Testiny and Claude keys |
| `prod.42.Platform.Journeys.AutomationTests` | `Platform.Journeys.AutomationTests` against a deployed target | the variables `UITESTS_TARGET_BASE_URL` and `UITESTS_TARGET_API_URL` (optionally `UITESTS_TARGET_ORGANIZATION`, `UITESTS_TARGET_PROJECT`, `UITESTS_TARGET_VIEW` and `UITESTS_TARGET_EMAIL_DOMAIN`), and the passwords of the admin UI suite's pool, `UITESTS_USER_0_PASSWORD` to `UITESTS_USER_7_PASSWORD` in the order of the pool, and required reviewers (a run's `target_url` and `api_url` choose where the passwords go); created by the owner once a deployed target exists ([automation-tests.md](../Platform/Journeys.AutomationTests/automation-tests.md)) |
| `test.42.Platform.Journeys.AutomationTests` | `Platform.Journeys.AutomationTests` with `local_platform` (the platform started in the job) | the same eight passwords, and nothing else |

Every environment but `test.42.Platform.UI.Admin.Recordings` and `stage.42.Docs.2s.42for.net` is restricted to `main`.

## Applying the convention

The workflows follow this convention (see [workflows.md](workflows.md)); the environments are renamed when they are
touched. A rename should keep in mind that:

- renaming a workflow file starts a new run history in the Actions list, and every `uses: ./.github/workflows/<file>`
  of a calling workflow and every status badge must follow the new name;
- renaming an environment means recreating it with its secrets, variables, protection rules and deployment branch
  policy, and updating every `environment:` that refers to it (and any federated credential whose subject names it,
  e.g. `repo:<owner>/<repo>:environment:prod.42.Platform`).
