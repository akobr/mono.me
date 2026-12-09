# Review: Deploy the Storyteller API from GitHub

## Overview

This review covers the implementation of the spec [Deploy the Storyteller API from GitHub](../2026-12-06%20Deploy%20the%20Storyteller%20API%20from%20GitHub.md) ([424-395](https://linear.app/424fun/issue/424-395/deploy-apifunctions-to-production-from-github-build-on-main-approve)), in one phase. The API answers which build runs (`GET v1/health/build`); the workflow `Platform.Storyteller.Api.Functions.yml` tests a commit of `main`, builds its Release package once, waits for the approval of `prod.42.Platform`, deploys it to `prod-2s-api-fa` with One Deploy as the deployment identity, checks it with `Test-ApiDeployment.ps1`, and puts the build that ran before back when the deployment or the check fails. Nothing was run against production or GitHub's API: the workflow runs for the first time when this change is merged, and that first run, with one deliberate rollback, is still to be recorded.

## What Was Done

### 1. The API: `GET v1/health/build`

- `Definitions.cs`: `Routes.Health.V1.Build = "v1/health/build"`, `RouteIds.Health.GetBuild`, `Tags.Health`.
- `V1/HealthHttp.cs`: `GetBuild`, anonymous (`AuthorizationLevel.Anonymous`, no `[OpenApiSecurity]`, no guard), `request.MarkNoStore()` on every answer, `200` with `BuildInfo` or `404`. Besides the spec's `200` and `404` it documents the `500` of `ErrorResponse`, as 147 of the 150 operations do.
- `V1/Models/BuildInfo.cs` (`Commit`, `BuiltAt`, `Release`; `null` left out), `Health/IBuildInfoProvider.cs`, `Health/BuildInfoProvider.cs` (internal, a singleton), `Health/HealthEntryPoint.cs` (`AddBuildInfo()`: `TryAddSingleton<IFileSystem, FileSystem>`, the provider), called from `Program.cs` after `AddExhibition`.
- The sources as the spec says: the assembly's `ThisAssembly.GitCommitId` wins; `build.json` (through `IFileSystem`, at `AppContext.BaseDirectory`) adds `BuiltAt` when its `Commit` is the assembly's, or gives both when the assembly has none; an ignored file logs one Warning with a reason (`it is not valid JSON`, `it cannot be read`, `it has no valid Commit`, `it names another commit than the assembly`), never its content. `Release` only while `IsErrorReportingEnabled()`. Decisions made on the way: the file is read on the first request (not at start) and kept; commits are trimmed and lower-cased; a `BuiltAt` that is no ISO 8601 date is left out silently; an unreadable file (`IOException`, `UnauthorizedAccessException`) is ignored like a malformed one.
- The review found that a `Commit` with a lone surrogate escape (`"\uD800"`) passes `JsonDocument.Parse` but makes `GetString()` throw `InvalidOperationException`, which the `Lazy` would have cached as a `500` for the life of the process; it is now ignored as invalid JSON (commit `392243253`).
- Packages: `TestableIO.System.IO.Abstractions.Wrappers` in the API, `…TestingHelpers` in its tests (versions already central).
- Tests: `Health/BuildInfoProviderTests.cs` and `Health/HealthHttpTests.cs` (52 tests: the sources, the ignored files and their single warning that never quotes the file, one read, the release with and without a valid `Sentry:Dsn`, `200`/`404`, `no-store` on both, anonymous without credentials); `TenantRoutes.cs` (`Other(nameof(HealthHttp.GetBuild), TenantGate.Anonymous)`); `OpenApiExportTests.cs` (`GetBuild` in `AnonymousOperations`, and `Document_Health_PublishesTheBuildAnonymously`: the `Health` tag, no security, no `403`).
- Docs: `error-reporting.md`, new section "The running build"; `authentication.md`, `GetBuild` among the anonymous operations.
- The Sentry release (the issue's optional item) is unchanged: it already ends with the commit.
- The SDKs (`open.api.v*.json`, NSwag, TypeScript) were not regenerated; `GetBuild` appears in them at the next regeneration.

### 2. The package and `build.json`

As specified: `dotnet publish … -c Release -o "$RUNNER_TEMP/api"`, a check of `host.json`, `functions.metadata`, `worker.config.json` and `.azurefunctions/`, `build.json` (`Commit`, `BuiltAt`, `Repository`, `RunId`, `RunAttempt`) written with `jq`, the zip made from inside the folder with `.` (so `.azurefunctions/` is in it), uploaded as `storyteller-api-functions-package-<commit>` with `retention-days: 30` and `compression-level: 0`. A local `dotnet publish -c Release` confirmed the layout and that `functions.metadata` holds `GetBuild` with `authLevel` Anonymous.

### 3. The workflow `Platform.Storyteller.Api.Functions.yml`

- Triggers, permissions and jobs (`prepare`, `test`, `build`, `deploy`) as in the spec; the push paths are the transitive project references of `Api.Functions/src` (computed from the project files) without tests, Markdown and version files.
- `prepare` also refuses a commit whose tree has no `src/Platform/Storyteller/Api.Functions/src/V1/HealthHttp.cs` (from the review: such a build fails the check at `v1/health/build`, and the automatic rollback would then put back the build the owner wanted to leave). The runbook gives the manual way for those.
- The package lookups of `prepare` and `build` pass `-MinimumLifetime` of 2 days (from the review): a package that would expire while the deployment waits for approval is built again.
- `build` checks out the scripts of the run's commit into `.deploy` (sparse) and the deployed commit into `source`, so an older commit is built with the current scripts; the second lookup under the per-commit concurrency group makes a commit be built once.
- `deploy`: the check of the environment before anything is deployed, the sparse checkout of the scripts, `Get-ApiBuild` for the previous commit, `download-artifact@v4` with `run-id` and `github-token`, the package check (`host.json`, `.azurefunctions/`, `build.json`'s commit), `azure/login@v2`, `config-zip --build-remote false --timeout 900`, `Test-ApiDeployment.ps1`, then on a failure `Get-ApiRollbackPlan`, the previous package's download and check, its `config-zip`, its check, and the summary (`if: always()`).
- The variable of the base URL is the existing `VITE_API_BASE_URL` (the output `apiBaseUrl`), not a new one.

### 4. The scripts (`ApiDeployment.psm1`)

- `Get-ApiBuild`, `Find-ApiPackage`, `Test-ApiDeployment`, `Get-ApiRollbackPlan`, `Format-ApiDeploymentSummary`, exported alone; private helpers parse JSON with `System.Text.Json` into case-sensitive hashtables (`ConvertFrom-Json` would turn `BuiltAt` into a `DateTime`).
- Beyond the spec: `Get-ApiBuild -RetryIntervalSeconds`; `408` and `429` are retried like `5xx`; `Find-ApiPackage` follows up to 10 pages of 100 artifacts; `Get-ApiRollbackPlan` turns a failed lookup into `Unavailable` with the instruction instead of throwing.
- From the review:
  - `Find-ApiPackage` accepts a package only when its run's head commit is on `main` (`GET /repos/{repo}/compare/{head_sha}...main`: `ahead` or `identical`): a run on a **tag** named `main` has `head_branch` `main` too and could otherwise plant a package.
  - `Find-ApiPackage -MinimumLifetime` (above).
  - A status outside `System.Net.HttpStatusCode` (`499`, `520`) no longer throws in the formatting of an answer.
  - `Test-ApiDeployment -SkipBuildCheck`: for a check by hand of a build from before 424-395; the Build check is reported as skipped, `-ExpectedCommit` is then optional.
- `Test-ApiDeployment.ps1`: the check for the workflow and for people; `-SmokeKey`, `-SmokeProperty` and the API key fall back to `STORYTELLER_SMOKE_KEY`, `STORYTELLER_SMOKE_PROPERTY` and `STORYTELLER_SMOKE_API_KEY`; when the check can't run (a malformed key, an API key with whitespace) it still writes a failed result to `-ResultPath` (with the key masked) before it throws, so the summary doesn't claim the deployment failed before its check.
- `test/ApiDeployment.Tests.ps1`: 86 Pester tests against a fake HTTP endpoint (`HttpListener` on `http://localhost:<free port>/` in a thread job, a synchronized table of answers, recorded requests), every case of the spec plus the review's; about 14 s.
- A blank line after `#Requires` in `Test-ApiDeployment.ps1` and `Set-GitHubEnvironment.ps1`: without it PowerShell doesn't see the comment-based help. The other scripts of the folder have the same problem; they were left alone.

### 5. The check

As specified (availability with the provider, the build's commit within the same deadline, the smoke read with its own 60 s for transient failures; withheld, missing, unresolved, `401`, `403`, `404` fail at once; the secret's value is never written). Checks after a failed one have `Passed = $null`.

### 6. The rollback and the summary

As specified. The summary links the commits, the package's run, both checks and the decision, and the Sentry release (`https://<organization>.sentry.io/releases/<release>/`) when `SENTRY_ORGANIZATION` is set.

### 7. The smoke project, its machine and the GitHub environment

`Set-GitHubEnvironment.ps1` has `-SmokeKey`, `-SmokeProperty`, `-SmokeApiKey` (`SecureString`, written to `gh secret set` through standard input) and `-SentryOrganization`, checked before any `az` or `gh` call; empty ones leave the environment as it is. The runbook gives the `sform` commands for the project `42dotnet.deploy-check` (policy, Standard pair, annotation, configuration from a file, the machine restricted to `rst.storyteller-api` with `-a`).

Deviation, decided on 9 December: the project is `deploy-check` in the platform's own organization, `@42dotnet.deploy-check.default.rst.storyteller-api`, not the spec's example `ops.deploy-check`. It stays a project of its own, as its policy delivers secrets to every API-key machine of the project.

### 8. `Platform.Storyteller.Api.Functions.UnitTests.yml`

The `workflow_call` input `ref` (checkout `ref: ${{ inputs.ref }}`, the event's default when empty) and the concurrency group by `run_id` outside pull requests, as specified.

### 9. CI of the scripts and the workflow

`Platform.Deployment.yml` runs Pester 5 (the runner's, a pinned 5.7.1 otherwise) on `scripts/test` and a job `actionlint`. Deviation: actionlint is the release tarball of 1.7.12 checked against its SHA-256 from `actionlint_1.7.12_checksums.txt`, not the Docker image pinned by digest (Docker wasn't running here to read the digest, and the runner has shellcheck already). It lints the three workflows this change touches, not all of `.github/workflows`, whose bash steps were never linted.

### 10. Documentation

- Runbook: phase 11.1 rewritten (the workflow, the check, the smoke check before the first run, the order in a new environment, the recent sign-in, the first run started by the merge, a rollback drill, the manual block with `build.json` and the check); the phase table; the new section "Rolling back the API" (automatic, by hand with `ref`, the caveats, builds from before 424-395); "Later".
- Cookbook: the note before step 16 and 16.1.
- `src/Platform/Deployment/README.md`: "What is where" (the scripts), "Not here yet" (only the infrastructure's workflow), step 6.
- `docs/github/workflows.md`, `docs/github/naming-convention.md`, `CLAUDE.md` (the API, the Deployment row, the CI/CD list).

### 11. Review of the change

Four reviewers (workflow, PowerShell, API, docs), each finding checked by an adversarial verifier: 12 findings, 11 confirmed (one of them reported by two reviewers), all fixed in this branch.

| Finding | Severity | Fix |
|---|---|---|
| A rollback by hand to a commit from before 424-395 fails its check and is rolled back to the bad build | medium | `prepare` refuses such a commit; `-SkipBuildCheck`; runbook |
| A run on a tag named `main` passes the package lookup's branch filter | medium | the run's head commit must be on `main` (compare API) |
| The smoke check needs an API, a database and an admin UI, which a new environment doesn't have before its first deployment | medium | runbook and cookbook: the first deployment by hand, then the smoke check |
| A status outside `HttpStatusCode` throws while an answer is formatted | low | named only when defined |
| A package can expire while the deployment waits for approval | low | `-MinimumLifetime` of 2 days in `prepare` and `build` |
| A lone surrogate in `build.json` makes the endpoint answer `500` for the life of the process | low | ignored as invalid JSON |
| `sform login` doesn't refresh an existing session for a recent sign-in | low | runbook: sign out, `sform account logout`, `sform account` |
| The merge starts the first run; the runbook said to start one by hand | low | runbook |
| Cookbook step 16.1 didn't name the smoke entries | low | cookbook |
| The rollback's cases left out builds deployed by hand | low | runbook |

Refuted: a smoke key without its view would throw before a result is written (it doesn't: it is split into four parts and the read answers `404`, reported as such; and the wrapper now writes a result for any throw).

### 12. CodeRabbit's review of the pull request (9 December)

Twelve comments on [#252](https://github.com/akobr/mono.me/pull/252), each checked against the code: eleven fixed, one declined.

| Comment | Checked | Done |
|---|---|---|
| `-TimeoutSec` doesn't cover the body | reproduced: a body sent byte by byte held a 2 s timeout for 8 s | `Invoke-HttpGet` uses `HttpClient`, whose `Timeout` covers the whole answer |
| An older commit can be deployed over a newer one | real: the concurrency group orders by arrival | `Test-ApiCommitSuperseded` after the approval; only an explicit `ref` goes back |
| Malformed smoke settings are found after the deployment | real for a key with fewer than four parts and an API key with whitespace | `Test-ApiDeployment.ps1 -ValidateOnly` before the deployment |
| The smoke read passes for a literal | real: the resolved read doesn't tell | the configuration without `/resolved` must hold `@secret(<key>)` there; this needs no further scope |
| `Set-GitHubEnvironment.ps1` stores an API key with whitespace | real | refused before `az` or `gh` is called |
| The start message prints an API key given as `-SmokeKey` | real, on a console (GitHub masks its secrets) | masked |
| A package can expire during a long approval | real, but it stops before the deployment; the approval may wait as long as the artifact lives, so no margin closes it | the job says what to do |
| The Pester check accepts 5.0 to 5.4, the import doesn't | real, not on today's runners | the same range |
| The drill deletes a property that was set; the manual check takes the full commit only; the cookbook's package has no `build.json` | real | runbook, cookbook |
| The smoke read may come from an instance of the old build | **declined**: the app uses Flex Consumption's default update strategy, Recreate, which restarts all instances and is documented as "one version runs at a time", and `config-zip` waits a minute more | a note in `Test-ApiDeployment`: RollingUpdate would need the build in the smoke answer |

GitHub's concurrency groups can't order by commit; how they treat a run that waits for its approval is in section 13. Pester: 104 passed, twice, on Windows. The changed workflows are linted by the next run of `Platform.Deployment.yml`.

### 13. Grok's review of the pull request (9 December)

A second review, of the commit `16ca61ed2`, with three important points and some nits. Checked:

| Point | Checked | Done |
|---|---|---|
| A rollback can collide with a deployment that goes on after the CLI gave up | real: `_check_zip_deployment_status_flex` of the Azure CLI fails with "the deployment operation is still on-going" | `Wait-ApiDeploymentEnd` before the rollback (up to 10 minutes; it never blocks the rollback), the job's timeout 75 minutes. A late success is rolled back too, not checked as the review suggests: one path, and the run is red anyway |
| Does a run that waits for approval hold the concurrency group? | **yes, the workflow's comment and the runbook were wrong.** GitHub's docs don't say; the MCP server's workflow has the same setup and shows it: its run of 5 December *waits*, the one of 9 December is *pending* and can't be approved | comment and runbook: reject the older run, then approve the newest |
| Pin the actions by commit | valid: a tag can move | every action of the workflow, also in `build`, which makes the package. The repository has no Dependabot configuration, so updates are by hand |
| Pester's fallback version | valid, unused on today's runners | 5.9.2, the version of the local runs |
| `BuildInfo` next to the other wire models; `TryAddSingleton` for the provider | valid | `V1/Models/BuildInfo.cs`; `HealthEntryPoint` |
| The unit tests run twice on a merge | true, left: the push trigger of the unit tests covers more than the deployment's paths (the tests themselves), and a gate must not depend on another run | — |
| A test needs the git history | declined: without it the versioning fails the build, so the test never runs | — |
| `404` for an unknown commit | declined: on purpose, both mean "unknown" to the check | — |

Pester: 115 passed, twice. API unit tests: 4337 passed and 1 skipped in Release, 4338 passed in Debug. The commands of the new step read the status of the last deployment of `prod-2s-api-fa` (as the owner, read-only); the deployment identity runs them for the first time when a deployment fails.

### 14. CodeRabbit's second review (9 December)

Eighteen comments on the push of sections 12 and 13. Done: the smoke key is checked as the API parses it (a key without its view passed before) and the API key as an AccessKey, both by one function in the setup, before the deployment and in the check; the setup's error doesn't repeat the key; the base URL must be https; the summary says when nothing was deployed; a deployment status outside the known numbers can't throw; the tests don't read `STORYTELLER_SMOKE_PROPERTY` of the shell; five places in the docs. Declined:

- **No rollback unless the failed deployment has ended**: then a build that failed stays for certain. Tried, the rollback is refused at worst, and its check says what serves.
- **No automatic deployment while the running commit can't be read**: a merge that repairs a production that doesn't answer must get through; the reviewer sees the warning.
- **The exact package of the running build for a rollback**: a commit's second package is the same tested source, built again only when the first is about to expire.
- **No attempt after the shared deadline**: on purpose, every check makes at least one attempt, at most 30 s.
- **A result file for an `-ExpectedCommit` that is not a commit**: the parameter's own error says it, and the workflow only passes a resolved commit.

Pester: 122 passed, twice.

### Verification

- `dotnet test --project src/Platform/Storyteller/Api.Functions/test/Api.Functions.UnitTests.csproj -c Release`: 4337 tests, 4336 passed, 1 skipped (Debug only); `-c Debug`: 4337 passed. After the surrogate fix, the `Health` namespace: 52 passed.
- Pester 5.9.2 on Windows (pwsh 7.6.10): 86 passed, twice. PSScriptAnalyzer: no error; the three warnings are older (`EntraApplications.psm1`, `Set-GitHubEnvironment.ps1`'s two helper functions).
- `dotnet publish -c Release` of the API: the package's layout and `functions.metadata`.
- The pull request's CI ([#252](https://github.com/akobr/mono.me/pull/252)): `actionlint` 1.7.12 with shellcheck passes on the three workflows; Pester on `ubuntu-latest` passes 86 of 86 (11 s); the API unit tests pass in Release and Debug, and so do the Cosmos DB suites (vNext and classic).

### Not verified

- actionlint and shellcheck did not run locally (downloading and running the tool was not allowed in that session); they ran in the pull request's CI, above.
- **The workflow itself** and the Azure CLI's behaviour with the deployment identity (One Deploy with Website Contributor alone, the 50 s of the plan read, the post-deployment host check with the listed master key) are read from Microsoft's docs and the CLI's source, not run.
- **The first run after the merge**, with the check and one deliberate rollback (runbook, phase 11.1, "A rollback drill"), is still to be done and recorded. It needs the smoke project and the environment entries first.
