# Deploy the Storyteller API from GitHub

Linear: [424-395](https://linear.app/424fun/issue/424-395/deploy-apifunctions-to-production-from-github-build-on-main-approve). The production environment is described in [Azure Production Environment of the 2S Platform](2026-11-09%20Azure%20Production%20Environment%20of%20the%202S%20Platform.md) (section 10 planned a `platform-deploy.yml`), and the closest precedent is [Deploy the MCP Server to Azure Container Apps](2026-11-17%20Deploy%20the%20MCP%20Server%20to%20Azure%20Container%20Apps.md).

## Problem

The Storyteller API (`src/Platform/Storyteller/Api.Functions`) reaches production only when someone runs phase 11.1 of the [runbook](../runbook-azure-production.md#111-the-api) by hand: `dotnet publish -c Release`, zip the output, `az functionapp deployment source config-zip` to `prod-2s-api-fa`. Nothing records which commit runs in production, and fixes merged to `main` don't reach it until someone remembers.

That is how the load test of [424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit) ran into an old build: writing a Standard secret failed with `ManagedIdentityCredential … Unable to load the proper Managed Identity`, although the fix (`4fb6fdad0`, 23 November: the user-assigned identity `prod-2s-api-mi` through `AZURE_CLIENT_ID`) had been on `main` for two weeks.

The MCP server and the admin UI already deploy from GitHub. The API needs the same: build on `main`, wait for an approval, deploy, check that the new build runs and works, and put the previous build back when it doesn't.

## Current State

**The manual deployment** (runbook phase 11.1, cookbook step 16.1): one PowerShell block that publishes `-c Release` to `.publish/api`, zips it with `ZipFile.CreateFromDirectory` and runs `az functionapp deployment source config-zip -g prod-2s-eusec-rg -n prod-2s-api-fa --src .publish/api.zip`. The check is `curl https://api.2s.42for.net/api/v1/auth/configuration` answering `200` with `"Provider":"AuthKit"`.

**The Function App** (`src/Platform/Deployment/modules/functions.bicep`): Flex Consumption (`FC1`, Linux), runtime `dotnet-isolated` `10.0`, the deployment storage is the blob container `deployments` of `prod2s42fornetsa`, read and written by the app's identity `prod-2s-api-mi` (`functionAppConfig.deployment.storage.authentication`). Basic publishing credentials (`scm`, `ftp`) are off, so a deployment must use an Entra token. The template owns every app setting; nothing in it names a build or a commit. The custom domain `api.2s.42for.net` (`domains.bicep`) makes the API base `https://api.2s.42for.net/api`.

**The deployment identity** (`2S Platform Deployment`, `scripts/New-DeploymentApplication.ps1`): federated with `repo:akobr/mono.me:environment:prod.42.Platform`, so only a job in the environment `prod.42.Platform` signs in as it. Its roles (`modules/access.bicep:91-129`): Website Contributor on `prod-2s-api-fa`, Key Vault Secrets User on the secret `cosmos-connection`, Storage Blob Data Contributor on the container `deployments`, Container Apps Contributor on `prod-2s-mcp-ca`. Nothing on the resource group or the plan.

**The GitHub environment `prod.42.Platform`** (`scripts/Set-GitHubEnvironment.ps1`): required reviewer, branch `main` only; variables `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_RESOURCE_GROUP`, `AZURE_FUNCTIONAPP_NAME` (set, unused so far), `AZURE_KEYVAULT_NAME`, `AZURE_MCP_APP_NAME`, `STORYTELLER_BASE_ACCOUNT_ID`, `VITE_API_BASE_URL` (the output `apiBaseUrl` of `main.bicep`, `https://api.2s.42for.net/api`) and the other `VITE_*`; one secret, `AZURE_STATIC_WEB_APPS_API_TOKEN`.

**The precedent** (`.github/workflows/Platform.Storyteller.Mcp.yml`): tests, an image built once per commit (a per-commit concurrency group, the existing image reused), a `deploy` job in `prod.42.Platform` with `concurrency: platform-storyteller-mcp-deploy` (no cancel), OIDC through `azure/login@v2`, the serving version recorded before the update, a bounded check, and a rollback step `if: failure()` that puts the previous version back and leaves the job red.

**The unit tests** (`.github/workflows/Platform.Storyteller.Api.Functions.UnitTests.yml`): Release and Debug, a `workflow_call` trigger without inputs ("A future deployment of the API can gate on it."), the concurrency group `storyteller-api-functions-${{ github.workflow }}-${{ github.ref }}`, artifacts `storyteller-api-functions-<configuration>`. Its checkout always takes `github.sha`.

**The API**:

- No health endpoint and no record of the build. Every anonymous endpoint is an `HttpTrigger(AuthorizationLevel.Anonymous)` that calls no `EnsureUser`/`Check*Access*` guard and has no `[OpenApiSecurity]` (e.g. `V1/AuthConfigurationHttp.cs:28-37`); the middlewares pass a request without credentials (`Security/BearerAuthenticationMiddleware.cs:50-54`, `Security/MachineAuthenticationMiddleware.cs:66-71`).
- `test/TenantIsolation/TenantRoutes.cs` must list every HTTP function (`TenantRoutesTests.Table_HoldsEveryHttpFunctionOfTheApi_Once`); anonymous ones are `Other(…, TenantGate.Anonymous)`. An operation in the OpenAPI document without security must be in `OpenApiExportTests.AnonymousOperations`.
- Nerdbank.GitVersioning already compiles the commit into the assembly: `ThisAssembly.GitCommitId` (40 hex characters) and the informational version `0.10.<height>-alpha+<10 hex>`. The Sentry release is `42.Platform.Storyteller.Api.Functions@<informational version>` (`ErrorReporting/ErrorReportingEntryPoint.cs:195-201`), so Sentry already groups errors by build; Sentry is on only with a valid `Sentry:Dsn` (`IsErrorReportingEnabled`).
- The publish output is flat (`host.json`, `functions.metadata`, `worker.config.json`, `.azurefunctions/`, the dll), so a file written into it lands in `AppContext.BaseDirectory` at run time. The API does not register `IFileSystem`.
- The resolved read `GET v1/{organization}/{project}/{view}/configuration/{key}/resolved` (`V1/ConfigurationHttp.cs:155-213`) needs `Configuration.Read`; a secret binds only for a machine with `Secrets.Read` and, in production (no mTLS: certificates are disabled), only in a project whose key/value policy has `RequireMtlsForSecretDelivery = false`. A withheld secret answers `200` with `X-2S-Secrets-Withheld: mtls-required` and keeps the expression; an unresolved top-level binding keeps its expression without an error; a vault or key failure answers `503 KeyEncryptionUnavailable`.

### Facts this spec relies on

- **`config-zip` is the documented command for Flex Consumption** ([Flex how-to](https://learn.microsoft.com/en-us/azure/azure-functions/flex-consumption-how-to#deploy-your-code-project)). On a Flex app the Azure CLI (`appservice/custom.py`, `enable_zip_deploy_functionapp`) detects Flex from the site's `properties.sku`, POSTs the zip to `https://<scm host>/api/publish?RemoteBuild=false` (One Deploy) with an Entra token (no basic credentials), polls `/api/deployments/latest` until it succeeds or fails, then waits 60 s for the trigger sync and calls `/admin/host/status` with the master key: the command is synchronous and fails when the deployment fails or the host is unhealthy afterwards. `RemoteBuild` defaults to false for `dotnet-isolated`.
- **Website Contributor on the site is enough**: it includes `Microsoft.Web/sites/*` (publish, `host/listkeys`, `config/list`). Before deploying, the CLI reads the App Service plan up to five times with 10 s pauses and swallows the error; the identity has no role on the plan, so every deployment waits about 50 s there, and still succeeds. The runtime check reads `/providers/Microsoft.Web/locations/{location}/functionAppStacks`, a tenant-level read.
- **The deployer needs no storage role**: the platform writes the package into the deployment container with the app's identity ("Push deployment tools first send the source package to the app's deployment endpoint; they don't upload directly to the deployment container"). The deployment identity's Storage Blob Data Contributor on `deployments` stays as it is (it is not used by this workflow); removing it is not part of this change. Each deployment overwrites the package: the container keeps no history, so the rollback keeps its own copies (GitHub artifacts).
- **The package** must be the `dotnet publish` output without a parent folder, with the hidden folder `.azurefunctions/` (`cd out && zip -r ../app.zip .`, never `zip -r app.zip *`). Framework-dependent; the runtime comes from `functionAppConfig.runtime`.
- **Artifacts**: `upload-artifact@v4` artifacts are immutable and a name exists once per run. `GET /repos/{owner}/{repo}/actions/artifacts?name=<name>` lists them across runs with `expired`, `created_at` and `workflow_run { id, head_branch, head_sha, repository_id, head_repository_id }`; `GET /repos/{owner}/{repo}/actions/runs/{id}` adds the run's `path` and `event`. `download-artifact@v4` takes `run-id` and `github-token` (with `actions: read`) for an artifact of another run. Retention is set per artifact (`retention-days`).
- **Reusable workflows**: the calling job takes only `uses`, `with`, `secrets`, `needs`, `if`, `permissions`, `concurrency`, `strategy`; its `github` context is the caller's, and its permissions can only be lowered by the called workflow.
- **Concurrency**: a group has at most one running and one pending run; a new pending run cancels the older pending one.
- **Runners**: `ubuntu-latest` has PowerShell 7.6, Pester 5.9 and shellcheck; actionlint 1.7.12 runs shellcheck on `bash` steps (not `pwsh`) when it is on the path.

## Proposed Changes

### 1. The API: `GET v1/health/build`

An anonymous endpoint that tells which build runs, so a deployment can check it and anyone can see which commit production serves.

**Route and definitions** (`src/Definitions.cs`): `Definitions.Routes.Health.V1.Build = "v1/health/build"`, `Definitions.RouteIds.Health.GetBuild = nameof(GetBuild)`, a new tag `Definitions.Tags.Health = "Health"`. Three literal segments: no other route of `GET` takes it (the tenant routes have at least four segments).

**The function** (`src/V1/HealthHttp.cs`, public class, public instance method):

```csharp
[Function(nameof(GetBuild))]
[OpenApiOperation(Definitions.RouteIds.Health.GetBuild, Definitions.Tags.Health, Description = "Anonymous. The build of the running API: …")]
[OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(BuildInfo), Description = "…")]
[OpenApiResponseWithoutBody(HttpStatusCode.NotFound, Description = "The build is not known.")]
public IActionResult GetBuild(
    [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Health.V1.Build)]
    HttpRequestData request)
```

- No `[OpenApiSecurity]`, no guard: it reads nothing of a tenant.
- `request.MarkNoStore()` on every answer (`Cache-Control: no-store`): a cached answer would hide a deployment.
- `200` with the `BuildInfo` of `IBuildInfoProvider.Get()`, or `404` (no body) when it is `null`.

**The answer** (`src/Health/BuildInfo.cs`), PascalCase like every model of the API, `null` properties left out:

```json
{ "Commit": "63ed4d860cd2d5f7644c906d9430b6c285055498", "BuiltAt": "2026-12-06T10:00:00+00:00", "Release": "42.Platform.Storyteller.Api.Functions@0.10.63-alpha+63ed4d860c" }
```

- `Commit`: the full commit (40 lower-case hex characters).
- `BuiltAt`: when the package was built (from `build.json`); absent without it.
- `Release`: the Sentry release of the build, only while error reporting is on (`IConfiguration.IsErrorReportingEnabled()`, value `ErrorReportingEntryPoint.GetRelease()`), so the deployment's summary can link the release. It carries the same commit and the version, nothing more.

**Where it comes from** (`src/Health/BuildInfoProvider.cs`, `IBuildInfoProvider`, a singleton that reads once and keeps the result for the life of the process):

1. The commit compiled into the assembly, `ThisAssembly.GitCommitId`: it is what the code really is, in every build (local runs and Aspire too).
2. `build.json` next to the assembly (`Path.Combine(AppContext.BaseDirectory, "build.json")`, read through `IFileSystem`), written by the workflow into the package (section 2). Only `Commit` and `BuiltAt` are read. Its `BuiltAt` is used when its `Commit` equals the assembly's commit. When the assembly has no commit, its `Commit` is used. A file that is not valid JSON, has no valid `Commit`, or names another commit than the assembly is ignored with one warning in the log (never its content).
3. No commit from either: `null`, so the endpoint answers `404`.

This deviates from the issue's "from `build.json`, or from assembly metadata": the assembly's commit wins over the file, so the endpoint cannot claim a commit that was not compiled; the file only adds the time. A local run answers its commit instead of `404`.

**Registration**: `src/Health/HealthEntryPoint.cs`, `services.AddBuildInfo()` (`TryAddSingleton<IFileSystem, FileSystem>`, `AddSingleton<IBuildInfoProvider, BuildInfoProvider>`), called from `Program.cs`. `TestableIO.System.IO.Abstractions.Wrappers` is added to the API's project, `TestableIO.System.IO.Abstractions.TestingHelpers` to its tests (versions already in `Directory.Packages.props`).

**Tests** (`Api.Functions/test`):

- `Health/BuildInfoProviderTests.cs` (`MockFileSystem`): `build.json` of the assembly's commit gives `Commit` and `BuiltAt`; no file gives the assembly's commit without `BuiltAt`; a file of another commit, a malformed file and a file without a valid commit are ignored with a warning; no assembly commit and a valid file gives the file's commit; neither gives `null`; the file is read once.
- `Health/HealthHttpTests.cs`: `200` with the body, `404` without a build, `Cache-Control: no-store` on both, `Release` only with a valid `Sentry:Dsn`, the trigger is `AuthorizationLevel.Anonymous` without `[OpenApiSecurity]`, and the call needs no user or machine.
- `TenantIsolation/TenantRoutes.cs`: `Other(nameof(HealthHttp.GetBuild), TenantGate.Anonymous)`.
- `OpenApiExportTests.cs`: `Definitions.RouteIds.Health.GetBuild` in `AnonymousOperations`, and a document test that `/v1/health/build` has no `security` and no `403`.

**Docs**: `docs/Platform/Storyteller/error-reporting.md` gets a section "The running build" (the route, the answer, the sources, `404`, no cache), next to the release format it already documents; `authentication.md` lists `GetBuild` among the anonymous operations.

**Sentry release** (the issue's optional item): no change. The release already ends with the commit (`…+63ed4d860c`), so errors group by deployment.

### 2. The package and `build.json`

The `build` job publishes `dotnet publish src/Platform/Storyteller/Api.Functions/src -c Release -o "$RUNNER_TEMP/api"` (**Release only**: a Debug build is `DEV_AUTH`, which the csproj refuses to publish and the startup guard refuses to run on the Function App), checks that `host.json`, `functions.metadata`, `worker.config.json` and `.azurefunctions/` are there, and writes `build.json`:

```json
{ "Commit": "<40 hex>", "BuiltAt": "2026-12-06T10:00:00Z", "Repository": "akobr/mono.me", "RunId": "123", "RunAttempt": "1" }
```

The zip is `api-<commit>.zip`, made with `cd "$RUNNER_TEMP/api" && zip -r -q -X "$RUNNER_TEMP/api-<commit>.zip" .` (dotfiles included). It is uploaded as the artifact `storyteller-api-functions-package-<commit>` with `retention-days: 30` and `compression-level: 0` (it is a zip already).

### 3. The workflow `Platform.Storyteller.Api.Functions.yml`

Named by [the naming convention](../../github/naming-convention.md) (`name: Platform.Storyteller.Api.Functions`, the dotted path of the project; the unit tests keep their `.UnitTests` workflow).

**Triggers**

- `push` to `main` that touches the API or a project it builds on. The API's projects are every folder of `src/Platform/Storyteller` except `Api.Web`, `DbCreator`, `Mcp`, `Playground`, `Sdk.NSwag`, `scripts`, `sdk.typescript` and `conformance` (of which only `project-settings.json` is embedded, by `Abstractions.Annotations`), plus `src/Libraries/Platform/Storyteller/ConfigurationFormats` and `src/Libraries/Utils/Async` (the transitive project references of `Api.Functions/src`). So the paths are the list of `Platform.Storyteller.Api.Functions.UnitTests.yml` with those exclusions, without the tests (`*/test/**`, `*/testint/**`), the Markdown files and the version files (as in the MCP workflow: a version bump or a test alone would ask for a production deployment of the same code), plus the workflow file itself:

  ```yaml
  paths:
    - 'src/Platform/Storyteller/**'
    - '!src/Platform/Storyteller/Api.Web/**'
    - '!src/Platform/Storyteller/DbCreator/**'
    - '!src/Platform/Storyteller/Mcp/**'
    - '!src/Platform/Storyteller/Playground/**'
    - '!src/Platform/Storyteller/Sdk.NSwag/**'
    - '!src/Platform/Storyteller/scripts/**'
    - '!src/Platform/Storyteller/sdk.typescript/**'
    - '!src/Platform/Storyteller/conformance/**'
    - 'src/Platform/Storyteller/conformance/project-settings.json'
    - '!src/Platform/Storyteller/*/test/**'
    - '!src/Platform/Storyteller/*/testint/**'
    - '!src/Platform/Storyteller/**/*.md'
    - 'src/Libraries/Platform/Storyteller/ConfigurationFormats/src/**'
    - 'src/Libraries/Utils/Async/src/**'
    - 'src/.stylecop/**'
    - '.packages/**'
    - 'Directory.Build.props'
    - 'Directory.Packages.props'
    - 'global.json'
    - 'nuget.config'
    - 'stylecop.json'
    - '.github/workflows/Platform.Storyteller.Api.Functions.yml'
  ```

- `workflow_dispatch` with one input, `ref` (a full or short commit of `main`; empty for the head of `main`): a redeployment, or a rollback to an earlier commit. Only a run from `main` does anything (the `prepare` job's `if`, and the environment's branch policy).
- No `pull_request` trigger: a pull request is tested by the unit tests workflow and never deploys.

**Permissions**: `contents: read` at the top; each job lists what it needs (`actions: read` to find and download packages of other runs, `id-token: write` in `deploy` only).

**Jobs**

```
prepare ──► test (UnitTests.yml, ref) ──► build ──► deploy (prod.42.Platform)
   └───────────── package found: test and build skipped ─────┘
```

1. **`prepare`** (*Commit and package*), `if: github.ref == 'refs/heads/main'`. Full history checkout. The commit is `inputs.ref` or `github.sha`: the input must match `^[0-9a-fA-F]{7,40}$`, resolve with `git rev-parse --verify` to a commit, and be an ancestor of (or equal to) `github.sha` (`git merge-base --is-ancestor`), else the run stops with an error. The input reaches the shell only through `env`. Then `Find-ApiPackage` (section 4) looks for the commit's package; outputs `commit` and `package-run-id` (empty when there is none).
2. **`test`**, `if: needs.prepare.outputs.package-run-id == ''`: `uses: ./.github/workflows/Platform.Storyteller.Api.Functions.UnitTests.yml` with `ref: <commit>` (section 8), `permissions: contents: read`. A package exists only for a commit whose tests passed, so a redeployment or rollback skips them.
3. **`build`** (*Package*), `needs: [prepare, test]`, same `if`. `concurrency: platform-storyteller-api-functions-build-<commit>` (no cancel): two runs of one commit build one after the other, and the second finds the first's package (`Find-ApiPackage` again, first step) and stops there, so **a commit is built once**. Otherwise: checkout of the commit (full history: Nerdbank.GitVersioning), the vendored packages' `sha256sum -c SHA256SUMS`, the SDK of `global.json`, publish, `build.json`, zip, upload (section 2). Output `package-run-id`: the run that holds the package.
4. **`deploy`** (*Deploy to the Function App*), `needs: [prepare, build]`, runs when `prepare` succeeded and `build` succeeded or was skipped because a package exists (`!cancelled()`); `environment: prod.42.Platform` (required reviewer, `main`); `concurrency: { group: platform-api-deploy, cancel-in-progress: false }` (**one deployment at a time**; a newer waiting one replaces an older waiting one, as with the MCP server: approve the newest); `timeout-minutes: 45`; `permissions: contents: read, actions: read, id-token: write`. Steps:
   1. Check the environment: `AZURE_RESOURCE_GROUP`, `AZURE_FUNCTIONAPP_NAME`, `VITE_API_BASE_URL` (the output `apiBaseUrl`), `STORYTELLER_SMOKE_KEY` and the secret `STORYTELLER_SMOKE_API_KEY` must be set (section 7), else it stops **before** deploying, with an `::error::` that names `Set-GitHubEnvironment.ps1` and the runbook.
   2. Checkout of `src/Platform/Deployment/scripts` at `github.sha` (sparse): the scripts of the workflow's commit, also when it deploys an older commit.
   3. **Record the running build**: `Get-ApiBuild` on `<base>/v1/health/build` (a few attempts, it may be cold). Its `Commit` is the previous commit; empty when the running build predates the endpoint or doesn't answer (then no automatic rollback is possible, and the summary says so).
   4. Download the package (`download-artifact@v4`, `run-id`, `github-token`), and check it: `api-<commit>.zip` holds `host.json` at its root, `.azurefunctions/`, and a `build.json` whose `Commit` is the commit.
   5. `azure/login@v2` with `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` (OIDC, no secret).
   6. **Deploy**: `az functionapp deployment source config-zip -g "$RESOURCE_GROUP" -n "$APP_NAME" --src api-<commit>.zip --build-remote false --timeout 900`. Only the package changes: the workflow never runs `main.bicep` and never changes app settings, sizing or identities.
   7. **Check**: `Test-ApiDeployment.ps1` (section 5) with the commit; its result goes to `$RUNNER_TEMP/check.json`.
   8. **Rollback** (section 6), only when the deployment or the check failed.
   9. **Summary** (`if: always()`, section 6).

The jobs that run `bash` start with `set -euo pipefail`; every `${{ }}` value reaches a script through `env`, never inside its text. `DOTNET_NOLOGO`, `DOTNET_CLI_TELEMETRY_OPTOUT` as in the other workflows.

### 4. The scripts: `ApiDeployment.psm1`

A module in `src/Platform/Deployment/scripts/` with the logic of the check, the package lookup, the rollback decision and the summary, in the style of the other scripts (`#Requires -Version 7.4`, strict mode, `$ErrorActionPreference = 'Stop'`, comment-based help). HTTP goes through `Invoke-WebRequest -SkipHttpErrorCheck` with a timeout per request; the base URLs are parameters, so the tests point them at a local fake.

- **`Get-ApiBuild -BaseUrl [-Attempts 3] [-RequestTimeoutSeconds 30]`**: `GET <base>/v1/health/build`; the parsed `{ Commit, BuiltAt, Release }` on `200`, `$null` on `404` or when no attempt answered.
- **`Find-ApiPackage -Repository -Commit -Token [-ApiUrl https://api.github.com] [-WorkflowPath .github/workflows/Platform.Storyteller.Api.Functions.yml]`**: `GET /repos/{repo}/actions/artifacts?name=storyteller-api-functions-package-<commit>&per_page=100`, then keeps an artifact only when it is not `expired`, its `workflow_run.head_branch` is `main`, `head_repository_id` equals `repository_id` (no fork), and its run (`GET /repos/{repo}/actions/runs/{id}`) has the workflow's `path` and the event `push` or `workflow_dispatch`. The newest by `created_at` wins. Returns `{ Name, ArtifactId, RunId, CreatedAt, ExpiresAt }` or `$null`. A package uploaded by a pull request, another branch, a fork or another workflow under the same name is never deployed.
- **`Test-ApiDeployment`** (section 5) and **`Get-ApiRollbackPlan`** (section 6).
- **`Format-ApiDeploymentSummary`**: the Markdown of the job summary (section 6).

Scripts that wrap them for the workflow and for people:

- **`Test-ApiDeployment.ps1`**: the check, also after a deployment by hand (`./scripts/Test-ApiDeployment.ps1 -ExpectedCommit (git rev-parse HEAD)`); parameters as section 5, the API key from `-SmokeApiKey` (a `SecureString`) or the variable `STORYTELLER_SMOKE_API_KEY`; `-ResultPath` writes the result as JSON (never the secret value); it throws (exit code 1) when the check fails.
- The other functions are called by the workflow's `pwsh` steps through `Import-Module`.

**Tests**: `src/Platform/Deployment/scripts/test/ApiDeployment.Tests.ps1` (Pester 5) against a fake HTTP endpoint: a `System.Net.HttpListener` on `http://localhost:<free port>/` in a thread job, answering from a synchronized table of routes (status, body, headers, delay; a sequence of answers per route) and recording each request. The cases:

- the check passes; it fails on a wrong commit, on a `500` of the configuration, on a timeout (a delayed answer), on the provider being another, on a smoke read whose secret is withheld (`X-2S-Secrets-Withheld`), unresolved (still an `@` expression), missing, or refused (`401`); a `503` then `200` of the smoke read passes; the anonymous calls send no `Authorization`, the smoke read sends `ApiKey <key>`; the API key never appears in the result;
- `Get-ApiBuild`: `200`, `404`, no answer;
- `Find-ApiPackage`: found; the newest of several; expired, another branch, a fork, another workflow, a pull request: not found;
- `Get-ApiRollbackPlan`: no previous commit, the same commit, a previous package available, none available;
- `Format-ApiDeploymentSummary`: the commits and results, the Sentry link with an organization, the release name without.

### 5. The check (`Test-ApiDeployment`)

Parameters: `-BaseUrl` (`https://api.2s.42for.net/api`), `-ExpectedCommit`, `-ExpectedProvider` (`AuthKit`), `-SmokeKey` (the full key `@{organization}.{project}.{view}.{annotation key}`; the `@` is optional), `-SmokeProperty` (the dotted path of the bound secret in the configuration's content, `secret` by default), `-SmokeApiKey`, `-TimeoutSeconds` (300), `-SmokeTimeoutSeconds` (60), `-RetryIntervalSeconds` (10), `-RequestTimeoutSeconds` (30).

Three checks in order; a check after a failed one is reported as not run:

1. **Availability**: `GET <base>/v1/auth/configuration` until it answers `200` with `Provider` = `-ExpectedProvider`, for up to `-TimeoutSeconds` (a cold start, the restart after the deployment). Timeouts, connection errors and `5xx` are retried; the last answer is reported.
2. **Build**: `GET <base>/v1/health/build` until `Commit` equals `-ExpectedCommit`, within the same deadline (an instance of the old build may still answer for a moment). A wrong commit at the deadline fails: "production runs `<x>`, not `<y>`". A `404` fails too: the build predates the endpoint.
3. **Smoke read**: `GET <base>/v1/{organization}/{project}/{view}/configuration/{annotation key}/resolved` with `Authorization: ApiKey <key>`. It passes on `200` without `X-2S-Secrets-Withheld` whose `Content` holds, at `-SmokeProperty`, a non-empty string that doesn't start with `@` (the binding was resolved). It fails at once on `X-2S-Secrets-Withheld` (the policy of the smoke project), a missing property, an unresolved expression, `401`, `403` or `404` (with the `ErrorCode` of the body when there is one), and after `-SmokeTimeoutSeconds` on timeouts and `5xx` (e.g. `503 KeyEncryptionUnavailable`: the API cannot reach its key in the vault, the failure of 424-244). The value is never written anywhere.

The result: `{ Passed, ExpectedCommit, RunningCommit, BuiltAt, Release, StartedAt, FinishedAt, Checks: [ { Name, Passed (true, false or null when not run), Detail } ] }`.

### 6. The rollback and the summary

**When**: a step after the deployment started failed (`failure()` and the deploy step ran), i.e. the deployment itself or the check.

**`Get-ApiRollbackPlan -PreviousCommit -Commit -Repository -Token [-ApiUrl] [-WorkflowPath]`** decides, and returns `{ Action, Commit, PackageRunId, Reason }`:

- no previous commit (the build before had no `v1/health/build`, or it didn't answer): `None`, "No previous build is known; roll back by hand (runbook, Rolling back the API)".
- the previous commit is the commit (a redeployment of what ran): `None`, nothing to put back.
- `Find-ApiPackage` finds the previous commit's package: `Redeploy`.
- none (older than 30 days, or never built by the workflow): `Unavailable`, with the instruction: run the workflow by hand with that commit as `ref` (`gh workflow run Platform.Storyteller.Api.Functions.yml --ref main -f ref=<previous>`), which tests and builds it again.

On `Redeploy` the job downloads that package, checks it like the first one, deploys it with the same `config-zip`, and runs the same check with the previous commit (result `$RUNNER_TEMP/rollback-check.json`). **The job stays failed in every case**: the summary says whether the previous build serves again.

**The job summary** (`Format-ApiDeploymentSummary`, `if: always()`): the commit (linked to GitHub), the previous commit, the time, the package's run, each check of the deployment and of the rollback with its result and detail, the rollback's decision, and the build's Sentry release: a link `https://<organization>.sentry.io/releases/<release, URL-encoded>/` when the variable `SENTRY_ORGANIZATION` is set and the API reports a release, the release name alone otherwise.

### 7. The smoke project, its machine and the GitHub environment

The smoke read needs, in production, a project that exists only for it (its policy must deliver secrets to API-key machines, which applies to every machine of the project):

- a project (e.g. `ops.deploy-check`, created in the admin UI as an Owner) with `sform story kv policy set --require-mtls false`;
- a Standard pair (e.g. `deploy.check`, any random value);
- a configuration (e.g. of `rst.api`) `{ "secret": "@secret(deploy.check)" }`: `@secret` declines a public pair, so a pair turned public fails too;
- a machine of kind `ApiKey` with `-r --scope secrets-read` (`Annotation.Read`, `Configuration.Read`, `Secrets.Read`), nothing else.

The runbook gives the commands (by hand, as an Administrator with a recent sign-in). The GitHub environment `prod.42.Platform` gets:

| Name | Kind | Value |
|---|---|---|
| `STORYTELLER_SMOKE_KEY` | variable | the full key, e.g. `@ops.deploy-check.default.rst.api` |
| `STORYTELLER_SMOKE_PROPERTY` | variable, optional | the property of the secret, `secret` when empty |
| `STORYTELLER_SMOKE_API_KEY` | secret | the machine's API key |
| `SENTRY_ORGANIZATION` | variable, optional | the Sentry organization's slug, for the release link |

`Set-GitHubEnvironment.ps1` gets the optional parameters `-SmokeKey`, `-SmokeProperty`, `-SmokeApiKey` (`SecureString`, written to `gh secret set` through standard input like the existing secret) and `-SentryOrganization`; empty ones leave the environment as it is. Or by hand: `gh variable set … --env prod.42.Platform`, `gh secret set STORYTELLER_SMOKE_API_KEY --env prod.42.Platform` (prompted).

This is the only new secret. A `Federated` machine (GitHub OIDC, no secret) would avoid it, but adds the GitHub key discovery and the Storyteller signing key as failure modes of the check, which would roll back a good build; it can replace the key later.

### 8. `Platform.Storyteller.Api.Functions.UnitTests.yml`

- `workflow_call` gets an optional input `ref` (`type: string`, default `''`); the checkout takes `ref: ${{ inputs.ref || github.sha }}`, so the deployment tests the commit it deploys.
- The concurrency group becomes `storyteller-api-functions-${{ github.workflow }}-${{ github.event_name == 'pull_request' && github.ref || github.run_id }}`: pull requests still replace their older runs; runs on `main` (and calls from the deployment, whose `github` context is the caller's) no longer queue behind each other, where a third quick merge would have cancelled the second one's pending tests.

### 9. CI of the scripts and the workflow (`Platform.Deployment.yml`)

- **Pester**: a step after PSScriptAnalyzer runs `scripts/test` with Pester 5 (the runner's; installed pinned when missing), `Run.Exit = $true`, `Output.Verbosity = 'Detailed'`. PSScriptAnalyzer already analyzes `scripts/` recursively.
- **actionlint**: a job running `rhysd/actionlint` 1.7.12 (the Docker image pinned by its digest; it brings shellcheck) on the workflows this change touches: `Platform.Storyteller.Api.Functions.yml`, `Platform.Storyteller.Api.Functions.UnitTests.yml`, `Platform.Deployment.yml` (all of `.github/workflows` if they pass as they are).
- The triggers add those workflow files.

### 10. Documentation

- **Runbook, phase 11.1**: the workflow is the way to deploy the API: before its first run the smoke project, machine and environment entries (section 7); the first run by hand on `main` with its approval; what the check and rollback do; the manual block stays as the fallback when GitHub is down, followed by `Test-ApiDeployment.ps1`.
- **Runbook, new section "Rolling back the API"**: the automatic rollback; a rollback by hand with `workflow_dispatch` and `ref` (a package of the last 30 days is reused, an older commit is tested and built again); the caveats (a build before 424-302 needs the MCP exchange off first; app settings belong to `main.bicep` and are not rolled back); the manual fallback.
- **`src/Platform/Deployment/README.md`**: the API off "Not here yet"; the new scripts in "What is where".
- **`docs/github/workflows.md`**: a row; **`docs/github/naming-convention.md`**: the workflow and `prod.42.Platform`'s users and contents.
- **`CLAUDE.md`**: the CI/CD list (the workflow, the UnitTests input, Pester and actionlint in `Platform.Deployment.yml`) and the Deployment row (the scripts).
- **Storyteller docs**: section 1.
- **The cookbook's step 16.1** and the runbook's "Later": the API deploys from its workflow.

### 11. Security review

- **Who can deploy**: only a job of `prod.42.Platform` gets the deployment identity (its federated subject), only from `main` (the environment's branch policy and the `prepare` job), only after the required reviewer approves. The workflow has no `pull_request` trigger. `id-token: write` is granted to `deploy` only.
- **What is deployed**: a package built by this workflow on `main` from a commit of `main`. The `ref` input is a hex commit that must be an ancestor of `main`'s head; `Find-ApiPackage` accepts only artifacts of this workflow's own runs on `main` of this repository (not a pull request, another branch, a fork or another workflow uploading the same name); artifacts are immutable; the deployment checks that the package's `build.json` names the commit. The deployment then checks that production reports the commit.
- **Script injection**: inputs, outputs and variables reach scripts through `env`.
- **The new secret**: a read-only machine (`Annotation.Read`, `Configuration.Read`, `Secrets.Read`) of a project that holds nothing but the smoke pair. Given only to the check steps (as `env` of those steps). The check never prints or stores the secret value, only whether it resolved.
- **The anonymous endpoint**: the commit, the build time and the release; the repository is public. No tenant data, no cache.
- **Rights**: none added. The deployment identity's Website Contributor already lets it deploy code that runs as the app's identity (README, "The Entra applications").

### 12. Out of scope

- Deployment slots (Flex Consumption has none) and blue-green deployment.
- Deploying the infrastructure (`main.bicep`) from GitHub: it needs more rights.
- A development environment.
- Removing the deployment identity's Storage Blob Data Contributor on `deployments`, or giving it Reader on the plan (which would save the CLI's 50 s).
- A `Federated` smoke machine (section 7).

### 13. Acceptance criteria

- A push to `main` that touches the API runs the tests, builds a Release zip once per commit, waits for the approval of `prod.42.Platform`, deploys it to `prod-2s-api-fa`, and passes the check. Pushes to other branches and pull requests never deploy.
- `GET v1/health/build` answers the deployed commit. The check fails when the running commit differs or the smoke read with a Standard secret fails.
- A failed check rolls back to the previous commit's artifact and fails the run, with both results in the summary.
- `workflow_dispatch` with a `ref` of `main` redeploys any earlier commit whose artifact still exists (and tests and builds one whose artifact expired).
- Only one deployment runs at a time. The workflow never runs `main.bicep` or changes app settings.
- Sign-in is through OIDC only, with no new secret except the smoke machine's API key in the environment.
- The API tests, the Pester tests, PSScriptAnalyzer and actionlint pass.
- The docs of section 10 are updated, and a review is written under `docs/Platform/Deployment/specs/reviews/`.
- After the merge: a first run by hand, with the check and one deliberate rollback, recorded in a follow-up of the review.

### 14. Phases and commits

1. This spec.
2. The API endpoint, its tests and the Storyteller docs.
3. The PowerShell module, `Test-ApiDeployment.ps1`, the Pester tests and `Set-GitHubEnvironment.ps1`.
4. The workflow, the UnitTests input and concurrency, Pester and actionlint in `Platform.Deployment.yml`.
5. The runbook, README, workflow lists and `CLAUDE.md`.
6. The review.
