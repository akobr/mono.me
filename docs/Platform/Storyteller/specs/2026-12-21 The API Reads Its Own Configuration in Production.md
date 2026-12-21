# The API Reads Its Own Configuration in Production

Linear: [424-449](https://linear.app/424fun/issue/424-449/the-api-reads-its-own-configuration-in-production-as-a-federated), phase 2 of [The Platform Uses Its Own Configuration](2026-12-01%20The%20Platform%20Uses%20Its%20Own%20Configuration.md) (424-368). Written against `main` at `662a2b9a4`, the merge of PR #235. No code is changed by this document.

## Problem

Phase 1 taught the API to read its own configuration, the execution `exe.42.storyteller.system` of `42dotnet.main`, through the .NET provider. It runs only locally:

1. **It is refused in production.** `AddOwnConfiguration` stops the start outside the environment `Development`, and since PR #235 also on a hosting platform (`WEBSITE_SITE_NAME` and the others). The reason was the exhibition: any writer of the configuration's chain could name any project whose only Owner they know as the exhibition, and every user may join it.
2. **There is no credential for production.** A Release API needs a machine. The phase 1 plan gave it an API key in the vault, a long-lived secret that must be stored, rotated and kept out of logs. The Function App already has a managed identity, and the SDK federates with it: a machine without any secret.
3. **The Bicep template sets none of it.** `functions.bicep` owns the whole set of app settings, so a setting added by hand is gone at the next run.
4. **Production's document is ready and unused.** The configuration and its annotation schema are stored (version 1 each, 2026-12-21), but `GET internal/v1/clients/configuration` answers `{}`, and the admin UI keeps its GitHub variables.

## Current State

- `Api.Functions/src/OwnConfiguration/OwnConfigurationEntryPoint.cs`: `AddOwnConfiguration(builder, environment, getVariable)` adds nothing without `OwnConfiguration__Enabled=true`; with it, it throws outside `Development` and when `DevelopmentAuthenticationGuard.FindHostingVariable` finds a hosting variable. Then it requires a credential in a Release build (`RequireCredential(visible)`) and adds `AddStoryteller` with `Startup = Deferred`, `Sections = [Exhibition, Clients]`, `Mode = Resolved` and the visible variables (no `STORYTELLER_CACHE_DIR`, no `STORYTELLER_OPTIONAL`).
- `Program.cs:72` calls it after the user secrets; the provider sits below the environment variables, so an app setting always wins over the platform, key by key.
- `Exhibitions/ExhibitionOptions.cs`: `IsValid` takes all three of `Organization`, `Project`, `Owner` or none. `ExhibitionEntryPoint` validates on start, so with the own configuration a document that fails is rolled back, and app settings that fail stop the start.
- `Sdk.NSwag/src/Credentials/StorytellerCredentialVariables.cs`: `STORYTELLER_CLIENT_ID` with `STORYTELLER_MANAGED_IDENTITY_RESOURCE` (and `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` for a user-assigned identity) is a `Federated` credential whose subject token comes from `IDENTITY_ENDPOINT`. The provider uses it unchanged (`configuration-provider.md#credentials`, `authentication.md#azure-managed-identity`).
- The API accepts a managed identity token since 424-419: `FederationValidation.MaxTokenLifetimeSeconds = 90000`, an issuer set to `86700`. Production's template disables only `Certificate` and `CertificateAndApiKey` (`main.bicep:157`), so `Federated` machines are on.
- `Deployment/modules/functions.bicep`: the app settings are one `union(...)`; `exhibitionSettings` writes the three `Exhibition__*` settings only when all three parameters are set. The API runs as the user-assigned identity `prod-2s-api-mi` (`identityId`, `identityClientId`), which is also the BYOK federated credential and must never be re-created.
- `Deployment/scripts/New-TokenExchangeApplication.ps1`: the pattern of a single-tenant Entra application that stands for one audience: no secret, the App ID URI `api://<appId>`, v1 tokens, and with `-McpIdentityName` an app role assignment that lets only one identity get a token (`appRoleAssignmentRequired`).
- The deployment workflow rolls back to the previous package when its check fails. The package goes back, the app settings stay.
- Production today: `Exhibition__Organization`, `__Project` and `__Owner` are app settings (`prod.bicepparam:86-88`); the admin UI takes `VITE_SENTRY_DSN` and `VITE_POSTHOG_*` from GitHub; `VITE_TELEMETRY_ORIGINS` is not set.

## Proposed Changes

### 1. Production is allowed, with the exhibition pinned

`OwnConfigurationEntryPoint.AddOwnConfiguration`:

- **Remove** the refusal outside `Development` and the refusal on a hosting platform. The explicit switch `OwnConfiguration__Enabled` stays the only way to turn it on, and a Release build still needs a credential.
- **The pins.** Outside `Development`, the section `Exhibition` is taken only while both `Exhibition__Organization` and `Exhibition__Owner` are set as variables (app settings, read through `getVariable`). Then the platform can choose only the project, and an app setting wins over it, so the exhibition stays a project of the operator's organization that the operator's account owns. Without both pins the section is left out of `Sections` (`[Clients]` only), and the start logs at Information that the exhibition does not come from the platform and why. It never fails the start: a missing pin means the platform does not choose the exhibition.
- In `Development` nothing changes: both sections, no pins needed.
- `Sections` becomes a method, `SectionsFor(IHostEnvironment, Func<string, string?>)`, with the constant list kept as the full set for tests and docs.
- The comments of the class, of `Sections` and of `Program.cs:69-72` say why: the pins replace "Development only".

### 2. The exhibition accepts its pins without a project

`ExhibitionOptions.IsValid` accepts a fourth state, **pinned and waiting**: `Organization` and `Owner` set and valid, `Project` empty. `IsConfigured` stays false then, so the exhibition is not offered (`404`) until the platform names the project. This is the state of every start, because the first read is deferred: without it `ValidateOnStart` would stop an API whose project comes from the platform. Every other partial combination still fails. The message of `ExhibitionEntryPoint` names the new case. `ExhibitionHttp` already reads `IOptionsMonitor` per invocation, so the project applies within a poll.

### 3. A federated credential, and nothing else in production

- `RequireCredential` is unchanged: any kind passes, the SDK's messages report a bad one.
- In a build that checks users (Release) and outside `Development`, an `ApiKey` credential logs a warning at start: production should federate. It is a warning, not a refusal, so an operator can still fall back to a key in an emergency through the app settings.
- Locally nothing changes: a Debug API reads as `System` without a credential, and the Aspire host's user secret `Parameters:storyteller-api-key` stays the optional machine.

### 4. The Entra application of the audience

New `Deployment/scripts/New-OwnConfigurationApplication.ps1`, made like `New-TokenExchangeApplication.ps1` (and sharing its helpers if they move into a module, not copied twice):

- Finds or creates the single-tenant application **"2S Platform Own Configuration"**: no secret, no certificate, no redirect URI, the App ID URI `api://<appId>`, v1 tokens (`requestedAccessTokenVersion` unset); stops if an existing one differs rather than change it.
- With `-ApiIdentityName prod-2s-api-mi`: gives that identity the application's default app role and sets `appRoleAssignmentRequired`, so no other identity of the tenant gets a token for the audience. The assignment comes first, so the API is never locked out.
- Prints the application id, which `ownConfigurationAppId` takes.
- A separate application from the MCP server's token exchange: each audience stands for one thing, and the rule of one cannot be satisfied with a token for the other.
- PSScriptAnalyzer and a Pester test of its argument checks, as for the other scripts (`Platform.Deployment.yml`).

### 5. The app settings in Bicep

`main.bicep`, new parameters, all off by default:

| Parameter | Default | Meaning |
| --- | --- | --- |
| `ownConfigurationEnabled` | `false` | Writes the settings below |
| `ownConfigurationAppId` | `''` | The application id of step 4; a GUID |
| `ownConfigurationMachineId` | `''` | The id of the federated machine in `42dotnet.main`; a GUID |
| `ownConfigurationKey` | `'@42dotnet.main.default.exe.42.storyteller.system'` | The configuration |
| `ownConfigurationRefreshInterval` | `'60s'` | One poll a minute per instance, half of the default |

With `ownConfigurationEnabled`, `main.bicep` fails the deployment unless both ids are GUIDs, and `functions.bicep` adds `ownConfigurationSettings` to the union:

```text
OwnConfiguration__Enabled=true
STORYTELLER_ENDPOINT=https://<apiHostName>/api
STORYTELLER_KEY=<ownConfigurationKey>
STORYTELLER_CLIENT_ID=<ownConfigurationMachineId>
STORYTELLER_MANAGED_IDENTITY_RESOURCE=api://<ownConfigurationAppId>
STORYTELLER_MANAGED_IDENTITY_CLIENT_ID=<identityClientId of prod-2s-api-mi>
STORYTELLER_REFRESH_INTERVAL=<ownConfigurationRefreshInterval>
```

None of them is a secret. **The exhibition's parameters:** with `ownConfigurationEnabled`, `exhibitionProject` may be empty while `exhibitionOrganization` and `exhibitionOwner` are set; `exhibitionSettings` then writes the two pins only. Without `ownConfigurationEnabled` the rule stays all three or none, and `main.bicep` fails on two of them (an older API would stop on them).

`parameters/prod.bicepparam` keeps `ownConfigurationEnabled = false` in this pull request, with a comment that points to the runbook.

### 6. The order of the rollout

The package of a rollback is older than the app settings, so the order matters:

1. **Merge the code with `ownConfigurationEnabled = false`.** Nothing changes in production. This is the build every later rollback lands on.
2. **Turn it on** (the operator, section 7) with `exhibitionProject` still set: the app settings hold all three, the platform's values are overridden, and only `Clients` changes what the API answers.
3. **Let the platform choose the project**: remove `exhibitionProject` from the parameters and deploy. Optional, and only after step 2 ran for a while.

A build from before 424-449 refuses `OwnConfiguration__Enabled=true` on a hosting platform, and refuses the two pins without a project. So **a rollback of the package behind step 1 needs `ownConfigurationEnabled = false` (and all three exhibition parameters) first**; the runbook's "Rolling back the API" says it.

### 7. The runbook

New section "The API's own configuration" in `docs/Platform/Deployment/runbook-azure-production.md`, the operator's steps, each with what to expect:

1. The prerequisites: a build of 424-449 deployed, the document and the schema of `exe.42.storyteller.system` stored and valid, members of `42dotnet.main` kept to the operators, no writing machine in it, an `sform` built from the repository (the published one caps `--max-lifetime` at 86400).
2. `New-OwnConfigurationApplication.ps1 -ApiIdentityName prod-2s-api-mi` as an Application Administrator.
3. In `42dotnet.main`: the trusted issuer of the tenant's v1 tokens (`https://sts.windows.net/<tenant>/`, `--max-lifetime 86700`), and the federated machine: `--scope configuration-read`, restricted to `exe.42.storyteller.system`, audience `api://<appId>`, subject the object id of `prod-2s-api-mi`. It needs a recent sign-in.
4. The two ids into `prod.bicepparam`, `ownConfigurationEnabled = true`, a pull request, `what-if` (only `prod-2s-api-fa/appsettings`: seven `+` settings), `create`.
5. The checks: the API's log shows "Applied version … of the configuration @42dotnet.main.default.exe.42.storyteller.system" after the restart; the endpoint of the clients answers `Sform` and `AdminUi`; the access audit names the machine; the exhibition is still offered.
6. The admin UI hands over: `VITE_TELEMETRY_ORIGINS` set to the Sentry and PostHog origins of the document, `VITE_SENTRY_DSN` and `VITE_POSTHOG_*` deleted, a redeployment, and the browser's network tab showing the platform's values.
7. Optionally, step 3 of section 6.
8. Turning it off: `ownConfigurationEnabled = false` and a deployment; the machine, the issuer and the application can stay.

`docs/Platform/Deployment/cookbook-azure-production.md` gets the new parameters; `own-configuration.md` replaces "Development only" with the pins and the federated machine, and its "In a deployment" with a pointer to the runbook; `access.md#exhibition` and `CLAUDE.md` follow.

### 8. Tests

- `OwnConfigurationTests`: production with both pins takes both sections; without one of them only `Clients`, with the Information line; a hosting variable no longer refuses; a Release build still requires a credential; an `ApiKey` in production logs the warning, a `Federated` one does not; the federated variables of section 5 pass `RequireCredential` and build a source (no request is made); the end-to-end host takes `Clients` and, pinned, only the project of the platform's `Exhibition`.
- `ExhibitionOptionsTests`: the pinned state is valid and not configured; the other partial states still fail.
- `DevelopmentAuthenticationGuardTests` unchanged: the guard of a Debug build stays.
- Bicep: `bicep build` and `build-params` in `Platform.Deployment.yml`, with a parameter file of the test that turns it on, and the failures of missing ids.
- Not covered by tests: the managed identity's token in Azure. The runbook's checks of step 5 are its test.

## Decisions

- **Federated, not an API key.** No secret to store, rotate or leak; the identity is already there; the SDK and the API support it since 424-419. The cost is one more call at the first read (the token exchange, which the API also answers itself) and a dependency on Entra, which only delays a read: a deferred source never stops the start.
- **Pins, not "Development only".** The risk of phase 1 was the choice of the exhibition. Pinned owner and organization leave a writer of the chain only the projects of the operator's organization that the operator owns.
- **Exhibition is left out without its pins, not refused.** A deployment that keeps the exhibition in the app settings, or has none, still reads `Clients` from the platform.
- **60 s polls.** Each instance reads its own URL; a `304` costs little, and a minute is quick enough for a change of telemetry or of the exhibition.

## Out of Scope

- More sections of the API (phase 1's "More sections"), the MCP server (phase 3), DbCreator (phase 4), the Scheduler and the Supervisor (phase 5).
- Filtering the API's self-reads out of Application Insights: measured after the rollout, decided then.
