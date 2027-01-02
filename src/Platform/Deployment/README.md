# Azure Environment of the 2S Platform (Bicep)

Steps 1–15 of the [cookbook](../../../docs/Platform/Deployment/cookbook-azure-production.md) as Bicep templates and small PowerShell scripts: the production environment in Sweden Central, as cheap as the free tiers allow. The names, settings and decisions are those of the [spec](../../../docs/Platform/Deployment/specs/2026-11-09%20Azure%20Production%20Environment%20of%20the%202S%20Platform.md) and the [decisions](../../../docs/Platform/Deployment/decisions.md); why the templates look the way they do is in [Bicep Templates for the Production Environment](../../../docs/Platform/Deployment/specs/2026-11-09%20Bicep%20Templates%20for%20the%20Production%20Environment.md).

Steps 16–17 (the code, DbCreator, the checks) stay in the cookbook. The MCP server on Container Apps (cookbook, step 17a) is off by default (`mcpEnabled`) and has its own [runbook](../../../docs/Platform/Deployment/runbook-mcp-server.md). The exhibition playground is a third entry point, `exhibition.bicep`, with a resource group of its own: [The exhibition playground](#the-exhibition-playground) below, and its [runbook](../../../docs/Platform/Deployment/runbook-exhibition.md).

## What is where

| File | Cookbook step | What |
| --- | --- | --- |
| `scripts/Initialize-Subscription.ps1` | 1 | providers (with `Microsoft.Security` for `trial.bicep`), Flex Consumption in the region, the Cosmos DB free tier still free |
| `main.bicep` | 2–9, 11 (roles), 17a (the MCP server's budget) | subscription scope: the resource group, the budget, with `mcpEnabled` the MCP server's budget `prod-2s-mcp-budget` (the subscription's Container Apps cost), and every resource, through `modules/` |
| `modules/identity.bicep` | 3 | the user-assigned managed identity `prod-2s-api-mi` |
| `modules/monitoring.bicep` | 4 | Log Analytics `prod-2s-log` (0.15 GB a day, 30 days), Application Insights `prod-2s-api-appi` (what the API sends there: [telemetry](../../../docs/Platform/Storyteller/telemetry.md)) |
| `modules/cosmos.bicep` | 5 | `prod-2s-42fornet-cdb`: free tier, one region, session, continuous 7-day backup, delete lock, **no database** |
| `modules/storage.bicep` | 6 | `prod2s42fornetsa`: LRS, **shared keys off**, containers `deployments` and `configuration-transfers`, the identity's roles |
| `modules/keyvault.bicep` | 7 | `prod-2s-42fornet-kv`: Premium, RBAC, **purge protection**, delete lock, the secret `cosmos-connection`, the identity's roles |
| `modules/functions.bicep` | 8 | `prod-2s-api-asp` and `prod-2s-api-fa`: Flex Consumption, .NET 10 isolated, 512 MB, at most 10 instances, the app settings |
| `modules/staticwebapp.bicep` | 9 | `prod-2s-app-swa`: Free, `eastus2` (metadata only; West Europe, the only European one, refuses new tenants) |
| `modules/access.bicep` | 6, 7, 11.2, 17a | the owner's roles, and the deployment identity's roles once it exists (with the MCP server also Container Apps Contributor on its Container App only) |
| `domains.bicep`, `modules/hostname-binding.bicep` | 10 | `api.2s.42for.net` with a managed certificate, `app.2s.42for.net` |
| `modules/mcp.bicep` | 17a | with `mcpEnabled`: the Container Apps environment `prod-2s-cae` (the Consumption profile only, logs into `prod-2s-log` through a diagnostic setting) and the MCP server `prod-2s-mcp-ca` (0.25 vCPU, 0.5 GiB, `mcpMinReplicas`–3 replicas, with a minimum of 0 scaled to zero `mcpCooldownSeconds` after the last request, its settings, no secret); with `mcpCustomDomain` also `mcp.2s.42for.net` with the environment's free managed certificate (a Container App has no binding of its own, so the template that writes the app binds its domain) |
| `modules/mcp-existing.bicep` | 17a | the MCP server as it runs: a later run keeps the image that `Platform.Storyteller.Mcp.yml` deployed and the bound certificate |
| `modules/identity.bicep` (second call) | 17a | with `mcpEnabled`: the MCP server's own identity `prod-2s-mcp-mi`, with no Azure role |
| `scripts/New-ByokApplication.ps1` | 11.1 | the Entra app `2S Platform Customer Keys` and its federation with the identity |
| `scripts/New-DeploymentApplication.ps1` | 11.2 | the Entra app `2S Platform Deployment` and its federation with GitHub |
| `scripts/New-TokenExchangeApplication.ps1` | 17a | the Entra app `2S Platform Token Exchange` (`api://<app id>`, no credential): the audience of the MCP server's actor tokens; with `-McpIdentityName` only that identity gets tokens for it |
| — (outputs of `main.bicep`) | 12 | the DNS records |
| — (by hand, cookbook) | 13, 14 | WorkOS production, Sentry (the projects `2s-admin-ui` and `2s-api`), PostHog |
| `scripts/Set-GitHubEnvironment.ps1` | 15 | the GitHub environment `prod.42.Platform`, its variables, its secret, and with `-SmokeKey`/`-SmokeApiKey` the smoke check of the API's deployment |
| `scripts/ApiDeployment.psm1`, `scripts/Test-ApiDeployment.ps1` | 16.1 | the check of a deployment of the API (the provider, the commit of `GET v1/health/build`, a smoke read of a Standard secret), the lookup of a commit's package, the rollback decision and the summary of `Platform.Storyteller.Api.Functions.yml`; `Test-ApiDeployment.ps1` also after a deployment by hand; Pester tests in `scripts/test` |
| `trial.bicep`, `modules/trial.bicep` | — | the paid services tried during the credit period ([424-245](https://linear.app/424fun/issue/424-245/try-paid-monitoring-and-security-services-during-the-azure-credit)), deployed only as the deployment stack `prod-2s-trial`: the availability test `prod-2s-api-availability`, the Defender for Cloud plans Key Vault, Storage, App Service and Cosmos DB, the diagnostic settings `trial-log-analytics` of the vault, Cosmos DB and the storage account's blobs and queues, and the action group `prod-2s-owner-ag` with 7 metric alert rules; a switch per service and the master switch `enabled` ([runbook](../../../docs/Platform/Deployment/runbook-azure-production.md#the-paid-services-424-245)) |
| `naming.bicep` | — | the naming convention, imported by the entry points; the exhibition playground has its own names (`exhibitionResourceNames`, the product `2sx`) and tags |
| `parameters/prod.bicepparam`, `parameters/prod.domains.bicepparam`, `parameters/prod.trial.bicepparam` | — | production |
| `load-tests/` | — | the one-off load test of the API during the credit period ([424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit)): Locust scripts, Azure Load Testing configurations, the test data of the organization `loadtest`, and the scripts of the resource `prod-2s-api-lt` (created by hand, not by `main.bicep`), the machines and their vault secrets, the sizing sets and the cleanup ([its README](load-tests/README.md)) |
| `exhibition.bicep`, `parameters/prod.exhibition.bicepparam` | — ([its runbook](../../../docs/Platform/Deployment/runbook-exhibition.md)) | the exhibition playground at subscription scope: the resource group `prod-2sx-eusec-rg` with its budget, workspace, Container Apps environment, five identities, five Container Apps and the Static Web App of the SPA ([below](#the-exhibition-playground)) |
| `modules/log-workspace.bicep`, `modules/container-environment.bicep`, `modules/container-app.bicep`, `modules/staticwebapp-domain.bicep`, `modules/budget.bicep` | — | the generic modules of `exhibition.bicep`: a workspace with a daily cap, an environment on the Consumption profile with its diagnostic setting, one Container App (and the deployment identity's role on it), the custom domain of a Static Web App, a budget of a resource group |
| `scripts/New-MachineFederationApplication.ps1` | — | the Entra app `2S Platform Machine Federation` (`api://<app id>`, no credential): the audience of machines that sign in with an Azure managed identity |
| `scripts/Set-ExhibitionGitHubEnvironment.ps1` | — | the GitHub environment `prod.42.Platform.Exhibition`, its variables and its one secret |

## Before you start

- **Owner** of the subscription and **Application Administrator** of its tenant (the first runs create role assignments, locks and Entra applications).
- Azure CLI 2.71 or newer with Bicep (`az bicep install`, `az bicep upgrade`), PowerShell 7.4 or newer (a failing `az` or `gh` call stops the scripts), for step 15 the GitHub CLI signed in as an admin of the repository, and, only to store the WorkOS API key from the shell instead of the portal, the Az PowerShell modules `Az.Accounts` and `Az.KeyVault` (`Install-Module Az.Accounts, Az.KeyVault -Scope CurrentUser`).
- Run everything from this folder: `cd src/Platform/Deployment`.
- Read **Never do** in the cookbook (step 0). The templates create two things that can't be undone: the Cosmos DB free tier and the vault's purge protection.

### Parameters

`prod.bicepparam` holds every value of the environment as a literal, including those that exist only after a later step. **Commit each of them as soon as it is known** (none is a secret): `main.bicep` owns the whole set of the API's app settings, so a run from a checkout where one is still empty removes its setting (an empty client id leaves its setting out, as an empty BYOK client id would be taken as one).

| Parameter | What | Known after |
| --- | --- | --- |
| `byokClientId` | `KeyValues__Protection__Byok__ClientId` | step 11.1 |
| `deploymentPrincipalId` | the deployment identity's roles | step 11.2 |
| `authKitClientId` | `Auth__AuthKit__ClientId` | step 13 |
| `sentryDsn` | `Sentry__Dsn`, the DSN of the Sentry project `2s-api` (the API reports its errors there; [error reporting](../../../docs/Platform/Storyteller/error-reporting.md)) | step 14 |
| `authKitApiKeyEnabled` | `Auth__AuthKit__ApiKey` as a Key Vault reference | `true` once the secret `authkit-api-key` is in the vault |
| `authKitAudiences` | `Auth__AuthKit__Audiences__<n>`, the audiences of the 2S WorkOS applications: user tokens must carry one of them, and `authKitAudience` (`Auth__AuthKit__Audience`, kept for a rollback) no longer counts ([424-239](https://linear.app/424fun/issue/424-239/accept-only-the-2s-authkit-applications-audiences-in-the-api)) | the release that enables Multiple Applications in WorkOS production: production's values of the kind the staging check finds, e.g. production's client id, never a staging one ([runbook](../../../docs/Platform/Deployment/runbook-azure-production.md#enabling-multiple-applications-in-workos)); empty until then |
| `authKitDomain`, `authKitCustomDomain` | the AuthKit domain; `false` until the custom domain `auth.42for.net` exists (the admin UI keeps its session in `localStorage`; [424-247](https://linear.app/424fun/issue/424-247/add-the-custom-authkit-domain-auth42fornet-before-the-first-customer)) | the environment's `….authkit.app` domain: step 13 |
| `budgetStartDate` | the budget's first month, never moved afterwards | the month of the first run |
| `exhibitionOrganization`, `exhibitionProject`, `exhibitionOwner` | `Exhibition__Organization`, `Exhibition__Project` and `Exhibition__Owner`: the exhibition, the demo project that the admin UI offers to a new user, and the id of the account that owns it ([access](../../../docs/Platform/Storyteller/access.md#exhibition)). All three or none, or with `ownConfigurationEnabled` the organization and the owner alone (the pins, while the platform names the project); any other part of them fails the deployment | the seed of the exhibition ([runbook](../../../docs/Platform/Deployment/runbook-azure-production.md#turning-the-exhibition-on)); `prod.bicepparam` sets `fourth-wall`, `toons-and-tyrants` and the operator's account |
| `ownConfigurationEnabled`, `ownConfigurationAppId`, `ownConfigurationMachineId`, `ownConfigurationKey`, `ownConfigurationRefreshInterval` | the API's [own configuration](../../../docs/Platform/Storyteller/own-configuration.md#in-a-deployment): with `ownConfigurationEnabled` (`false` by default) seven settings, `OwnConfiguration__Enabled`, `STORYTELLER_ENDPOINT` (`https://<apiHostName>/api`), `STORYTELLER_KEY` (`ownConfigurationKey`, by default `@42dotnet.main.default.exe.42.storyteller.system`), `STORYTELLER_CLIENT_ID` (the machine), `STORYTELLER_MANAGED_IDENTITY_RESOURCE` (`api://<ownConfigurationAppId>`, the application id of "2S Platform Machine Federation"), `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` (the API's identity) and `STORYTELLER_REFRESH_INTERVAL` (`150s` by default); both ids must be GUIDs, or the deployment fails | the assignment of `prod-2s-api-mi` and the machine ([runbook](../../../docs/Platform/Deployment/runbook-azure-production.md#the-apis-own-configuration)); `prod.bicepparam` turns it on, with the application id and the machine `0aabf65f-39db-469a-b1a2-1a67a706c70c` (424-449) |
| `legalCustomerLicenseVersion`, `legalCustomerLicenseUrl`, `legalDataProcessingVersion`, `legalDataProcessingUrl` | `Legal__CustomerLicenseVersion`, `Legal__CustomerLicenseUrl`, `Legal__DataProcessingVersion` and `Legal__DataProcessingUrl`: the current versions of the Customer License Agreement and the Data Processing Agreement and where they are published, which a new account accepts and an existing one is asked once ([access](../../../docs/Platform/Storyteller/access.md#agreements)). All four or none: a part of them fails the deployment before anything is written (the API would not start with it), and without them the template leaves the settings out and the API asks for no agreements. `legalCustomerLicenseEffectiveFrom` and `legalDataProcessingEffectiveFrom` (optional, `yyyy-MM-dd`) add `Legal__…EffectiveFrom`, and `legalPrivacyPolicyUrl` (optional, an absolute `https` URL) adds `Legal__PrivacyPolicyUrl`, the privacy policy the clients link for a private person, who accepts no DPA; all three only with the four: one of them alone fails the deployment too | `prod.bicepparam` sets `0.1`, the two documents and the privacy policy on 42for.software; a new version of a document after it is published ([runbook](../../../docs/Platform/Deployment/runbook-azure-production.md#publishing-a-new-version-of-an-agreement)) |
| `disabledCredentialKinds`, `disabledSecretLevels` | `MachineAuth__DisabledCredentialKinds__<n>` and `KeyValues__DisabledProtections__<n>`: the machine kinds and the secret levels (`Hsm`, `Byok`, `Hyok`; the build refuses any other) that the deployment doesn't offer ([424-458](https://linear.app/424fun/issue/424-458)). They are the hard limit: what is off here stays off whatever the platform's configuration says, and nothing is deleted, so it works again once it is on. The API's own configuration turns more off, without a restart ([runbook](../../../docs/Platform/Deployment/runbook-azure-production.md#turning-a-machine-kind-or-a-secret-level-off)). The admin UI lists what is off as disabled, or [leaves it out](../../../docs/Platform/Deployment/runbook-azure-production.md#what-the-admin-ui-leaves-out), which is a value in the platform and no parameter. Emptying `disabledCredentialKinds` has a condition ([Later runs](#later-runs)) | `prod.bicepparam` turns the two certificate kinds and `ClientCredentials` off, and no secret level: production has what all three need |
| `plansEnabled`, `plansIntroducedAt`, `plansGraceDays` | `Plans__Enabled`, `Plans__IntroducedAt` and `Plans__GraceDays`: the plan of an organization decides which features it can use, from `plansIntroducedAt` on (UTC, `2027-02-01T00:00:00Z`; any other form or none fails the deployment, as the API would not start). The existing machines of a kind that a plan doesn't include work for `plansGraceDays` more (`60`; 0 to 3650). With `plansEnabled = false` (the default) the template leaves all three out, and every organization has every feature of the deployment | the definitions and the first plans in the platform ([runbook](../../../docs/Platform/Deployment/runbook-azure-production.md#turning-the-plans-on)); `prod.bicepparam` keeps them off until then |
| `stepUpEnabled` | `Auth__StepUp__Enabled`: `''` (the default, the setting left out: on under AuthKit), `'true'` or `'false'`, the escape hatch when a client cannot satisfy the [step-up](../../../docs/Platform/Storyteller/authentication.md#recent-sign-in-step-up) | optional, any time |
| `mcpEnabled`, `mcpHostName`, `mcpExchangeAppId`, `mcpInitialImage`, `mcpAppExists`, `mcpCustomDomain` | the MCP server (cookbook, step 17a): `mcpEnabled` creates its identity, environment and app, and turns the API's user token exchange on with the server as the actor `mcp` (`Auth__TokenExchange__*`); `false` (the default) leaves all of it out and keeps the exchange off. The server's `Mcp__AdminUiUrl` is `https://<appHostName>`, the address of the admin UI. `mcpHostName` gives the resource URL `https://<host>/mcp`, `mcpExchangeAppId` the actor's audience `api://<id>`, `mcpInitialImage` the image of the run that creates the app; `mcpAppExists = true` once it exists, so later runs keep the image the workflow deployed and the bound certificate; `mcpCustomDomain = true` once the DNS records exist binds `mcpHostName` with a managed certificate. A missing value fails the deployment before anything is written. `mcpScope` (`openid`), `mcpMinReplicas` (0, scale to zero; production keeps 1 replica always on, about 4–6 USD a month) and `mcpMaxReplicas` (3) have defaults | the [MCP runbook](../../../docs/Platform/Deployment/runbook-mcp-server.md): phase 2 (`mcpExchangeAppId`), phase 3 (`mcpInitialImage`), phase 4 (`mcpEnabled`), phase 6 (`mcpAppExists`, `mcpCustomDomain`) |
| `mcpAllowedClientIds`, `mcpTrustedClientIds`, `mcpUntrustedClientRestrictions`, `mcpDeniedClientIds` | the MCP clients, written only with `mcpEnabled` and only while a list has entries ([424-302](https://linear.app/424fun/issue/424-302/arch-production-turns-on-the-mcp-token-exchange-with-no-client-allow)): `Auth__TokenExchange__Actors__0__AllowedClientIds__<n>`, the hard gate (with entries, every other client is refused; empty, any client, which dynamic registration needs); `…__TrustedClientIds__<n>`, the clients that act with the actor's own policy, compared exactly; `…__UntrustedClientRestrictions__<n>`, what every other client gets, by default `ReadOnly` and `NoSecretReveal` (it reads, changes nothing and reveals no secret); the third value the build accepts, `ReadOnlyWithoutConsent` in place of `ReadOnly`, lets a person allow one client to write in one project ([write consents](../../../docs/Platform/Storyteller/access.md#write-consents)), and fails the deployment together with `authKitCustomDomain = true`; `Auth__TokenExchange__DeniedClientIds__<n>`, refused for every actor, compared ignoring case. A blank id fails the deployment before anything is written | the [MCP runbook](../../../docs/Platform/Deployment/runbook-mcp-server.md): "Trust a client" once a sign-in of the client has been recorded, "Let people allow an app to write" for `ReadOnlyWithoutConsent`, "Cut off one client" and "Cut off every unlisted client" when needed; `prod.bicepparam` sets `[]`, the claude.ai connector (`https://claude.ai/oauth/mcp-oauth-client-metadata`), `['ReadOnly', 'NoSecretReveal']` and `[]` |
| `runtimeEnvironment` | `AZURE_FUNCTIONS_ENVIRONMENT` (the API's host environment) and `DOTNET_ENVIRONMENT`: `Production` (the default). Never `Development`, where the API accepts plain HTTP and local-only settings; a Debug build refuses to start on the Function App whatever the value | — |
| `mcpBudgetStartDate`, `mcpBudgetAmount`, `mcpCooldownSeconds` | the MCP server's cost ([runbook, phase 11](../../../docs/Platform/Deployment/runbook-mcp-server.md#11-the-cost-of-the-mcp-server)): `mcpBudgetStartDate` is the first month of its budget `prod-2s-mcp-budget` (`yyyy-MM-01`, the month of the run that creates it or a later one, never moved while the budget exists), which a run with `mcpEnabled` requires; `mcpBudgetAmount` (1, for scale to zero; production 12, above the always-on replica's 4–6 USD) is that budget's monthly amount, the subscription's Container Apps cost; `mcpCooldownSeconds` (300, the platform's default; 60 to 1800) is how long the last replica stays up after the last request, only with `mcpMinReplicas = 0`: lower means less warm time per request, scanners' too, and more cold starts of 10 to 30 seconds | `mcpBudgetStartDate`: the run that creates the budget; the other two only when phase 11 of the MCP runbook says so |
| `stepUpMaxAgeSeconds` | `Auth__StepUp__MaxAge` in seconds: `null` (the default, 10 minutes) or `60` to `86400` (24 hours), the range the API accepts at start; the build and the deployment refuse any other number, and the template writes it as the `TimeSpan` the API reads (`900` → `00:15:00`, `86400` → `1.00:00:00`) | optional, any time |
| `additionalCorsOrigins` | further CORS origins of the API, after the admin UI's (`siteConfig.cors.allowedOrigins`): each a whole origin. `prod.bicepparam` sets `https://exhibition.2s.42for.net`, the SPA of the exhibition playground, which signs visitors in and joins them to the exhibition from its own origin. `[]` (the default) leaves the admin UI as the only origin | the [exhibition runbook](../../../docs/Platform/Deployment/runbook-exhibition.md), step 8 |
| `deletionRetentionDays` | `Deletion__RetentionDays`: how many days a deleted organization, project or view stays restorable before its purge ([deletion](../../../docs/Platform/Storyteller/access.md#deletion)); `null` (the default, 14 days) or `0` to `365`, the range the API accepts at start. A new value applies to later deletions only | optional, any time |
| `deletionMaxRequestUnitsPerSecond` | `Deletion__MaxRequestUnitsPerSecond`: the Cosmos DB request units per second the purge of deleted targets may spend, for the whole deployment; `null` (the default, 200 of the free tier's 1000) or `50` to `10000` | optional, any time |

Only the owner's personal values come from environment variables, so the repository doesn't hold them:

| Variable | Parameter |
| --- | --- |
| `PLATFORM_OWNER_EMAIL` | `ownerEmail`: the budget's alerts (required) |
| `PLATFORM_OWNER_OBJECT_ID` | `ownerObjectId`: Key Vault Administrator, Storage Blob Data Contributor (required): `az ad signed-in-user show --query id -o tsv` |

## First run

The complete first deployment, with every `what-if` and what it must show, the manual steps in between and the deployment of the code, is the [runbook](../../../docs/Platform/Deployment/runbook-azure-production.md). The sections below are the short version.

PowerShell; the `az` commands are the same in bash.

### 1. The subscription (step 1)

Upgrade the free account to pay-as-you-go and rename it to `prod-42fornet-sub` in the portal (cookbook, step 1.1–1.2). Then:

```powershell
az login
./scripts/Initialize-Subscription.ps1 -Subscription prod-42fornet-sub
```

It stops if Flex Consumption isn't offered in Sweden Central, or if another Cosmos DB account of the subscription already has the free tier.

### 2. The resources (steps 2–9)

```powershell
$env:PLATFORM_OWNER_EMAIL = '<owner email>'
$env:PLATFORM_OWNER_OBJECT_ID = az ad signed-in-user show --query id -o tsv

az deployment sub what-if --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam
az deployment sub create --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam
```

The Function App may log `403` errors from storage or the vault for a few minutes after its first start: new role assignments take a while to reach the data planes. If they don't stop, restart it (`az functionapp restart -g prod-2s-eusec-rg -n prod-2s-api-fa`).

Then run the hierarchical partition key probe against the account (cookbook, **step 5a**), before anything else touches the database. The probe's database (1000 RU/s) must be gone (it deletes it) before DbCreator creates `42.Platform.2S`, or the account leaves the free tier. The account-wide limit (`cosmosTotalThroughputLimit`, `capacity.totalThroughputLimit`) is `-1` (none) until DbCreator has created its containers: a capped account refuses to create a container without explicit throughput, and the containers share the database's throughput. Set it to `1000` right after DbCreator (runbook, phase 11.2); a later new container needs it lifted for that run.

The cookbook's steps 5a and 16 are bash, run from the **repository root** (their paths, such as `src/Platform/Storyteller/...`, are relative to it), with the variable block of the cookbook's step 0 pasted first: `RG`, `COSMOS`, `KV`, `FUNC`, `SWA` and the host names hold the same names as `naming.bicep`. On Windows use Git Bash, or translate each `X=…` to `$X = …` in PowerShell. Come back to this folder (`cd src/Platform/Deployment`) for the next step.

### 3. The Entra applications (step 11)

```powershell
./scripts/New-ByokApplication.ps1              # prints the application id: byokClientId
$deployment = ./scripts/New-DeploymentApplication.ps1
$deployment.PrincipalId                        # deploymentPrincipalId
```

Put both ids into `parameters/prod.bicepparam`, commit them, and run `main.bicep` again (the `create` command of step 2). The run adds `KeyValues__Protection__Byok__ClientId` and the deployment identity's roles, scoped to what it deploys: Website Contributor on the Function App, Key Vault Secrets User on the secret `cosmos-connection` only, and Storage Blob Data Contributor on the container `deployments` only. It gets nothing on the resource group, so it can't list the Cosmos DB keys or read other secrets directly. It is still trusted with every secret of the API: Website Contributor on the Function App lets it deploy code, and that code runs as the app's managed identity, which reads every secret of the vault. Start the publisher verification of `2S Platform Customer Keys` before the first BYOK customer.

### 4. DNS and the custom domains (steps 12 and 10)

```powershell
az deployment sub show --name prod-2s-main --query properties.outputs.dnsRecords.value -o table
```

Create those records in the zone `42for.net` (TTL 300 s until everything works): `api.2s` CNAME, `asuid.api.2s` TXT, `app.2s` CNAME. The `auth` records come from WorkOS (step 13). When they resolve:

```powershell
az deployment group create --name prod-2s-domains --resource-group prod-2s-eusec-rg `
  --template-file domains.bicep --parameters parameters/prod.domains.bicepparam
```

It binds `api.2s.42for.net` to the Function App, issues its free managed certificate (site-scoped, as Flex Consumption has it) and binds it with SNI, and adds `app.2s.42for.net` to the Static Web App. If ARM refuses the managed certificate of the Function App, add the domain in the portal as the cookbook says (**Function App → Custom domains → Add custom domain**, App Service Managed Certificate). The first run binds the host name without TLS before the certificate exists: if issuing the certificate or the SNI binding fails, `api.2s.42for.net` stays without TLS until you fix the cause and run `domains.bicep` again, or bind the certificate in the portal. Later runs keep an existing SNI binding as it is.

### 5. WorkOS, Sentry and PostHog (steps 13 and 14)

By hand, as in the cookbook. Then put the WorkOS client id into `authKitClientId` and the DSN of the Sentry project `2s-api` into `sentryDsn` of `parameters/prod.bicepparam`, commit them, and run `main.bicep` again (what-if: `+ Auth__AuthKit__ClientId`, `+ Sentry__Dsn`). The admin UI's DSN goes to the GitHub environment instead (step 15).

For invitation emails, put the WorkOS management key into the vault, set `authKitApiKeyEnabled = true` in the parameters file, commit it, and run `main.bicep` again:

Store the key so that the key never goes on a command line (it would stay in the shell history and the process list). Either in the portal: **prod-2s-42fornet-kv → Objects → Secrets → Generate/Import**, name `authkit-api-key`, paste the `sk_…` value (you are Key Vault Administrator); or with Az PowerShell, which prompts for it:

```powershell
Connect-AzAccount -Subscription prod-42fornet-sub   # once, if Az PowerShell isn't signed in
Set-AzKeyVaultSecret -VaultName prod-2s-42fornet-kv -Name authkit-api-key `
  -SecretValue (Read-Host -AsSecureString -Prompt 'WorkOS API key (sk_…)') | Out-Null
```

### 6. The GitHub environment (step 15)

```powershell
gh auth login
./scripts/Set-GitHubEnvironment.ps1 -DeploymentClientId $deployment.ClientId -BaseAccountId '<user_01…>' `
  -SentryDsn '<dsn>' -PostHogProjectToken '<phc_…>'
```

It creates `production` (required reviewer you, deployment branch `main`), sets the variables of the cookbook's step 15 from the outputs of `prod-2s-main`, and pipes the Static Web App's deployment token into the secret `AZURE_STATIC_WEB_APPS_API_TOKEN` without printing it.

Continue with the cookbook's step 16 once its blockers are merged. The API's workflow also needs the smoke check's entries (`-SmokeKey`, `-SmokeApiKey`; [runbook, phase 11.1](../../../docs/Platform/Deployment/runbook-azure-production.md#before-the-first-run-the-smoke-check)).

## Later runs

Run `what-if`, then `create`, from an up-to-date checkout with the two owner variables. Every run is idempotent: names, role assignments (`guid(scope, principal, role)`), locks and the budget's start date are stable, and the `cosmos-connection` secret is written from the account's current key.

- **The app settings belong to the template.** A setting added by hand in the portal is removed by the next run; add it to `modules/functions.bicep`, and its value to the parameters file.
- **The credit period (until 7 December 2026)** raised three settings of `prod.bicepparam` to use the free credit and to see what the platform costs: `budgetAmount = 50` (5 after), `functionAlwaysReadyInstances = 1` (one always-ready instance of the HTTP functions, no cold starts, billed all the time; 0 after) and `logDailyCapGb = '1'` (`'0.15'` after). On 7 December they went back, to be deployed with a run of `main.bicep` (runbook, "The credit period"). The load test of the period switches `functionInstanceMemoryMB`, `functionAlwaysReadyInstances` and `functionMaximumInstanceCount` for its runs with inline overrides of a `main.bicep` run, never in the portal, and sets them back ([load-tests](load-tests/README.md#sizing-sets)).
- **The paid services of the credit period** are `trial.bicep`'s, deployed as the stack `prod-2s-trial` with `az stack sub create … --action-on-unmanage deleteResources --deny-settings-mode none`, never with `az deployment sub create`, which would leave a switched-off service in place. `enabled = false` in `parameters/prod.trial.bicepparam` and the same command switch them all off: the stack deletes the web test, the alerts, the action group and the storage logs, the Defender plans go to `Free`, and the diagnostic settings of the vault and the Cosmos DB account, which their delete locks protect, get their category disabled (runbook, "The paid services (424-245)"). After the credit period only `defenderEnabled` stayed on, for its free trial until 4 January 2027; since then every switch is off. Defender CSPM (`CloudPosture`), switched on in the portal, isn't the stack's: it goes off by hand (runbook).
- **The step-up of users** (secrets, roles and machine credentials need a sign-in of the last 10 minutes; on by default under AuthKit): `stepUpMaxAgeSeconds` changes the window and `stepUpEnabled = 'false'` turns it off, both in `prod.bicepparam`, never in the portal (the next run would remove them). The what-if shows the change of `Auth__StepUp__…` in `prod-2s-api-fa/appsettings`: `+` when the setting is new, `~` when an override changes, `-` when an override goes back to `''` or `null`; changing the app settings restarts the Function App. Deploy the admin UI with the API that brings the step-up, or before it: an older admin UI cannot satisfy it ([rollout](../../../docs/Platform/Storyteller/authentication.md#rollout-of-the-step-up)).
- **A new version of an agreement** (`legalCustomerLicenseVersion`, `legalDataProcessingVersion`, and their URLs and dates): publish the document first, then change the parameters in `prod.bicepparam`. The what-if shows `~ Legal__…` in `prod-2s-api-fa/appsettings`; changing the app settings restarts the Function App, and every account is asked to accept at its next sign-in in the admin UI. An older API build ignores the settings ([runbook](../../../docs/Platform/Deployment/runbook-azure-production.md#publishing-a-new-version-of-an-agreement)).
- **The deletion of organizations, projects and views** (a restore window of 14 days, then a purge of at most 200 RU/s): `deletionRetentionDays` and `deletionMaxRequestUnitsPerSecond` in `prod.bicepparam`, never in the portal. The what-if shows `Deletion__…` in `prod-2s-api-fa/appsettings`; changing the app settings restarts the Function App. Operating the purge (failed jobs, the release of a name, the keys) is in the runbook's [Operating the purge](../../../docs/Platform/Deployment/runbook-azure-production.md#operating-the-purge).
- **The managed identity is never re-created**: its principal id is the subject of the BYOK federation.
- **Rotating the Cosmos DB keys** (cookbook, step 7): switch `cosmosConnectionKey` to the other key, run `main.bicep`, restart the Function App (the app setting references the secret without a version, which the app refreshes only about once a day), then regenerate the key no longer in use.
- **The MCP server's image belongs to its workflow.** `Platform.Storyteller.Mcp.yml` changes it on every merge of the server; with `mcpAppExists = true` a run of `main.bicep` reads the running image and the bound certificate first and writes them back (`modules/mcp-existing.bicep`, the pattern of the Azure Developer CLI). Its settings and its custom domain belong to the template, like the API's settings: change them in `modules/mcp.bicep` or the parameters, never in the portal (the next run would undo it). Don't run `main.bicep` while the workflow's `deploy` job runs or waits for approval: the template could write the earlier image back.
- **Cutting off one MCP client** with a stable id (a Client ID Metadata Document URL): add the id the API recorded to `mcpDeniedClientIds` in `prod.bicepparam`, never in the portal. The what-if shows `+ Auth__TokenExchange__DeniedClientIds__<n>`; changing the app settings restarts the Function App, and the API then refuses the client's exchanges and its live tokens. In an emergency, set the app setting by hand first and commit the same entry before the next run, which would remove it otherwise. It doesn't stop a dynamically registered client, which registers again under a new id (runbook, "Cut off one client").
- **Cutting off every unlisted MCP client**, the switch for dynamically registered ones: set `mcpAllowedClientIds` to the trusted list (`mcpTrustedClientIds`). The what-if shows `+ Auth__TokenExchange__Actors__0__AllowedClientIds__<n>`; after the restart the API refuses the exchange of every other client, and the tokens they already have run out within 10 minutes plus the 30-second clock skew (runbook, "Cut off every unlisted client"). This needs at least one trusted client: an empty `mcpAllowedClientIds` writes no setting and accepts every client, so with no trusted client turn the exchange off instead (`mcpEnabled = false`).
- **Letting people allow an app to write** ([424-335](https://linear.app/424fun/issue/424-335/let-a-person-allow-an-ai-app-to-write-in-a-project-through-the-mcp)): `'ReadOnlyWithoutConsent'` in place of `'ReadOnly'` in `mcpUntrustedClientRestrictions`, only after the checks of the runbook's "Let people allow an app to write". The what-if shows `~ Auth__TokenExchange__Actors__0__UntrustedClientRestrictions__0`; changing the app settings restarts the Function App. `'ReadOnly'` turns it off again. An API build from before 424-335 doesn't start with the value, so put `'ReadOnly'` back and run `main.bicep` before a rollback to one.
- `domains.bicep` is not part of a normal run. A rerun reads the site's current binding first and keeps an existing SNI binding as it is, then puts the certificate again (an existing managed certificate is kept, not reissued) and binds its current thumbprint, so TLS stays on.
- **What the deployment offers** (`disabledCredentialKinds`, `disabledSecretLevels`) changes only with a run of `main.bicep`, which restarts the Function App. The what-if shows `+` or `-` of `MachineAuth__DisabledCredentialKinds__<n>` or `KeyValues__DisabledProtections__<n>`. In a hurry, turn a level off in the section `Availability` of the API's own configuration instead: it takes effect within a few minutes and restarts nothing ([runbook](../../../docs/Platform/Deployment/runbook-azure-production.md#turning-a-machine-kind-or-a-secret-level-off)).
- **The plans of the organizations** (`plansEnabled`, `plansIntroducedAt`): the definitions and the first plans come first, or every organization is on the free plan of its type from the date on ([runbook](../../../docs/Platform/Deployment/runbook-azure-production.md#turning-the-plans-on)). The 60 days of the existing machines start at `plansIntroducedAt`, so never move it while the plans are on and the day has passed. After a pause, set a new day.
- **Don't empty `disabledCredentialKinds`** while the authority's kind is `Cosmos` (`MachineAuth__Authority__Kind`) or `MachineAuth__IsCertificateHeaderFromClientAllowed` is `false`: with a certificate kind on, the API doesn't start then ([the machine certificate authority](../../../docs/Platform/Storyteller/authentication.md#the-machine-certificate-authority)). [424-461](https://linear.app/424fun/issue/424-461/enable-mtls-and-machine-certificates-in-production) changes the three together.

## The exhibition playground

The front door of the [exhibition](../../../docs/Platform/Storyteller/access.md#exhibition) and the applications of Fourth Wall Software that run on it ([spec](../../../docs/Platform/Exhibition/specs/2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md), section 7): a Static Web App with the SPA at `exhibition.2s.42for.net`, and five Container Apps that scale to zero between visits. The Director plays the scenarios; `cad`, `crm`, `hr` and `social` are the applications.

It is a third entry point, `exhibition.bicep` with `parameters/prod.exhibition.bicepparam`, deployed as `prod-2sx-main`. Everything is in its own resource group, so it is deployed and removed as one unit, and it never runs `main.bicep`. The platform gives it two things: one CORS origin (`additionalCorsOrigins` of `main.bicep`) and five machines of the exhibition's project, made by hand. The first deployment in order, with every `what-if`, is the [runbook](../../../docs/Platform/Deployment/runbook-exhibition.md); this section is the short version. The services themselves, their settings and their answers are in [The Exhibition Playground](../../../docs/Platform/Exhibition/exhibition.md).

### What it creates

| Resource | Name | What |
| --- | --- | --- |
| Resource group | `prod-2sx-eusec-rg` | Sweden Central; the product code `2sx` is the 2S exhibition, and the tag `product` is `2s-exhibition` |
| Budget | `prod-2sx-budget` | `modules/budget.bicep`: every cost of the group, 10 a month, emails at 50 % and 100 % of the actual cost and at 100 % of the forecast. It lives in the group and goes with it |
| Log Analytics workspace | `prod-2sx-log` | `modules/log-workspace.bicep`: 0.05 GB a day, 30 days. The free 5 GB a month is shared with `prod-2s-log` |
| Container Apps environment | `prod-2sx-cae` | `modules/container-environment.bicep`: the Consumption profile only, console and system logs into `prod-2sx-log` |
| Identities | `prod-2sx-director-mi`, `prod-2sx-cad-mi`, `prod-2sx-crm-mi`, `prod-2sx-hr-mi`, `prod-2sx-social-mi` | `modules/identity.bicep`, one per service, with no Azure role: its object id is the subject of the service's machine |
| Container Apps | `prod-2sx-director-ca`, `prod-2sx-cad-ca`, `prod-2sx-crm-ca`, `prod-2sx-hr-ca`, `prod-2sx-social-ca` | `modules/container-app.bicep`: 0.25 vCPU, 0.5 GiB, 0 to 1 replica, a cool-down of 300 seconds, a public ingress on 8080 with TCP probes, the default host name, no secret |
| Static Web App | `prod-2sx-app-swa` | `modules/staticwebapp.bicep`: Free; with `bindCustomDomain` also `exhibition.2s.42for.net` (`modules/staticwebapp-domain.bicep`) |
| Role assignments | — | with `exhibitionDeploymentPrincipalId`: Container Apps Contributor on each of the five apps, and nothing else |

**The settings of a service** are environment variables, and the template owns them:

| Setting | Services | Value |
| --- | --- | --- |
| `STORYTELLER_ENDPOINT` | all | `https://api.2s.42for.net/api` |
| `STORYTELLER_KEY` | the applications | `@fourth-wall.toons-and-tyrants.stage.rst.<solution>`: the organization, project and view of every read (`stageOrganization`, `stageProject`, `stageView`) |
| `STORYTELLER_CLIENT_ID`, `STORYTELLER_MANAGED_IDENTITY_RESOURCE`, `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` | all | the service's machine id, `api://<storytellerAudienceAppId>` and its identity's client id. Written together, and only when the machine id and `storytellerAudienceAppId` are both set: a half-set credential stops a service at its start. Without them a service starts without the platform |
| `Exhibition__Cors__AllowedOrigins__0`, `__1` | all | `https://exhibition.2s.42for.net`, and the Static Web App's default host name: the applications and the scenarios answer the SPA there before the custom domain is bound. The sign-in and the join still need the custom domain, which is the only origin that WorkOS and the API know |
| `Exhibition__Director__Url` | the applications | the Director's default host name, as a URL |
| `Director__Stage__Organization`, `__Project`, `__View` | the Director | the stage it writes; the template refuses the view `default` |
| `Director__Visitors__Issuer`, `__Audiences__<n>`, `__ClientId` | the Director | how it validates a visitor's token, computed from the AuthKit parameters as `modules/functions.bicep` computes the API's: the issuer of the custom AuthKit domain or of the WorkOS API, and `authKitAudiences`, or the single `authKitAudience` while that list is empty. The Director builds the address of the key set from the client id, and its visitor mode stays the default, `Token` ([the Director's settings](../../../docs/Platform/Exhibition/exhibition.md#settings-of-the-director)) |

`ASPNETCORE_ENVIRONMENT` is not set: a .NET container is `Production` without it.

### Its parameters

`prod.exhibition.bicepparam` holds every value as a literal, like `prod.bicepparam`. Commit each id as soon as it is known. Only `ownerEmail` comes from `PLATFORM_OWNER_EMAIL`.

| Parameter | What | Known after (runbook step) |
| --- | --- | --- |
| `storytellerAudienceAppId` | the application id of `2S Platform Machine Federation`: the services ask their identities for tokens for `api://<id>`. Anything but a GUID fails the deployment | 2 |
| `directorInitialImage`, `cadInitialImage`, `crmInitialImage`, `hrInitialImage`, `socialInitialImage` | the images of the run that creates the apps, `ghcr.io/akobr/2s-exhibition-<service>:<commit>`. All five are required while `appsExist` is `false`, and ignored afterwards | 3 |
| `exhibitionDeploymentPrincipalId` | the object id of the service principal of `2S Exhibition Deployment`: its role on the five apps | 4 |
| `exhibitionBudgetStartDate`, `exhibitionBudgetAmount` | the first month of `prod-2sx-budget` (`yyyy-MM-01`, never moved while the budget exists) and its monthly amount (10) | 5, the month of the first run |
| `directorMachineId`, `cadMachineId`, `crmMachineId`, `hrMachineId`, `socialMachineId` | the ids of the five machines of `fourth-wall.toons-and-tyrants` | 6 |
| `appsExist` | `true` once the apps exist: later runs keep the images that the workflow deployed (`modules/mcp-existing.bicep`, one call per app) | 7 |
| `bindCustomDomain` | binds `exhibitionHostName` to the Static Web App; `true` only once its CNAME resolves. `false` binds nothing, and leaves a bound domain as it is: the domain is a child resource, which a run does not delete | 8 |
| `directorMinReplicas` | `0` (the default): the Director scales to zero like the applications. `1` keeps it up, about 6 USD a month at the idle rate. Never more: the stage is a lock in its memory | optional, any time |
| `additionalApplicationSettings` | further environment variables of the four applications, name to value: the runbook's levers, such as the read intervals `Exhibition__Refresh__*`, which are `TimeSpan` texts (`'00:01:00'`; [the two read speeds](../../../docs/Platform/Exhibition/exhibition.md#the-two-read-speeds)). The template's own settings win over an entry of the same name | optional, any time |
| `logDailyCapGb` | the daily cap of `prod-2sx-log` (`'0.05'`) | optional, any time |
| `authKitDomain`, `authKitCustomDomain`, `authKitClientId`, `authKitAudience`, `authKitAudiences` | the names and meanings of `main.bicep`, and **the values of `prod.bicepparam`**: the Director validates a visitor's token as the API does. Change both files in one pull request, and run both templates. `authKitAudience` has no default here (`main.bicep` derives it from the trust domain), so the file sets `https://2s.42for.net` | with the platform's |
| `stageOrganization`, `stageProject`, `stageView` | `fourth-wall`, `toons-and-tyrants` and `stage`: the view that the applications read and the Director writes | — |

### The two runs

```powershell
$env:PLATFORM_OWNER_EMAIL = '<owner email>'

az deployment sub what-if --name prod-2sx-main --location swedencentral `
  --template-file exhibition.bicep --parameters parameters/prod.exhibition.bicepparam
az deployment sub create --name prod-2sx-main --location swedencentral `
  --template-file exhibition.bicep --parameters parameters/prod.exhibition.bicepparam
```

1. **The first run** creates everything: `appsExist = false`, the five initial images, the budget's first month, and no machine ids. The services start without the platform: the applications answer `503` `PlatformUnavailable` for their tenants, and the Director serves its catalog and plays nothing. The outputs give the object ids of the five identities, which are the subjects of the machines.
2. **The second run**, once the five machines exist: their ids, and `appsExist = true`. Each service gets its three credential variables and a new revision.

A later run adds the custom domain (`bindCustomDomain`), once the CNAME of the output `dnsRecords` resolves.

### The scripts

```powershell
$federation = ./scripts/New-MachineFederationApplication.ps1   # before the first run
$federation.ClientId                                           # storytellerAudienceAppId
$deployment = ./scripts/New-DeploymentApplication.ps1 -DisplayName '2S Exhibition Deployment' `
  -GitHubEnvironment 'prod.42.Platform.Exhibition'
$deployment.PrincipalId                                        # exhibitionDeploymentPrincipalId
./scripts/Set-ExhibitionGitHubEnvironment.ps1 -DeploymentClientId $deployment.ClientId   # after the second run
```

- **`New-MachineFederationApplication.ps1`** finds or creates `2S Platform Machine Federation` with the App ID URI `api://<app id>`, no secret and no redirect URI. Its tokens are v1, so a project's trusted issuer is `https://sts.windows.net/<tenant id>/` (with the trailing slash, and a maximum lifetime of 86,700 seconds, which covers the token's `exp - iat`: [step 6 of the runbook](../../../docs/Platform/Deployment/runbook-exhibition.md#6-the-machine-policy-the-trusted-issuer-and-five-machines-s73-s10)), and a machine's rule has the audience `api://<app id>` and the identity's object id as its subject ([authentication](../../../docs/Platform/Storyteller/authentication.md#azure-managed-identity)). With `-IdentityName`, once the identities exist, only they get tokens for it.
- **`New-DeploymentApplication.ps1`** is the platform's script with another display name and environment. Its last two lines name the platform's parameter file and script: here the object id goes into `exhibitionDeploymentPrincipalId`. The platform's deployment identity gets no credential for the new environment.
- **`Set-ExhibitionGitHubEnvironment.ps1`** creates `prod.42.Platform.Exhibition` (a required reviewer, the branch `main` only) and sets, from the outputs of `prod-2sx-main`: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_RESOURCE_GROUP`; `AZURE_DIRECTOR_APP_NAME`, `AZURE_CAD_APP_NAME`, `AZURE_CRM_APP_NAME`, `AZURE_HR_APP_NAME`, `AZURE_SOCIAL_APP_NAME`; the SPA's `API_BASE_URL`, `ADMIN_URL`, `DIRECTOR_URL`, `APP_CAD_URL`, `APP_CRM_URL`, `APP_HR_URL`, `APP_SOCIAL_URL`, `AUTH_API_HOSTNAME` (empty and not written without a custom AuthKit domain), `AUTH_LOCAL_STORAGE_SESSION` and `ENVIRONMENT_NAME`; and the secret `AZURE_STATIC_WEB_APPS_API_TOKEN`, piped from the Static Web App without being printed.

### Later runs of `exhibition.bicep`

- **The images belong to the workflow.** `Platform.Exhibition.yml` changes them; with `appsExist = true` a run reads each running image first and writes it back. Don't run the template while a deployment of the workflow runs or waits for approval: it could write an earlier image back.
- **The settings belong to the template.** A variable set by hand on a Container App is removed by the next run. For a lever that should stay, use `additionalApplicationSettings`.
- **A re-created identity** has a new object id: its machine needs a new rule with it, and the application needs `New-MachineFederationApplication.ps1 -IdentityName` again once it requires an assignment.
- **Removing the playground** is the runbook's last section: delete the resource group, then the five machines, the trusted issuer, the two Entra applications, the DNS record, the GitHub environment, and `additionalCorsOrigins`.

## Checks

```powershell
az bicep build --file main.bicep --stdout > $null
az bicep build --file domains.bicep --stdout > $null
az bicep build --file trial.bicep --stdout > $null
az bicep build --file exhibition.bicep --stdout > $null
az bicep build-params --file parameters/prod.bicepparam --stdout > $null   # needs the two owner variables
az bicep build-params --file parameters/prod.trial.bicepparam --stdout > $null
az bicep build-params --file parameters/prod.exhibition.bicepparam --stdout > $null   # needs PLATFORM_OWNER_EMAIL

az cosmosdb show -g prod-2s-eusec-rg -n prod-2s-42fornet-cdb --query "{freeTier:enableFreeTier, backup:backupPolicy.type}" -o table
az keyvault show -n prod-2s-42fornet-kv --query "{purge:properties.enablePurgeProtection, rbac:properties.enableRbacAuthorization, sku:properties.sku.name}" -o table
az storage account show -n prod2s42fornetsa --query allowSharedKeyAccess
az lock list -g prod-2s-eusec-rg -o table
az functionapp config appsettings list -g prod-2s-eusec-rg -n prod-2s-api-fa --query "[].name" -o tsv
```

The rest of the checks are in the cookbook (steps 5, 7, 8.4 and 17).

The MCP server, once it runs:

```powershell
az containerapp show -g prod-2s-eusec-rg -n prod-2s-mcp-ca --query "{image:properties.template.containers[0].image, fqdn:properties.configuration.ingress.fqdn, domains:properties.configuration.ingress.customDomains[].{name:name, binding:bindingType}}" -o json
curl.exe -s -o NUL -w "%{http_code}`n" -X POST https://mcp.2s.42for.net/mcp   # 401
```

The exhibition playground, once it runs (the first call after a pause waits 10 to 30 seconds for a replica):

```powershell
$services = az deployment sub show --name prod-2sx-main --query properties.outputs.services.value -o json | ConvertFrom-Json
az containerapp list -g prod-2sx-eusec-rg --query "[].{name:name, image:properties.template.containers[0].image, min:properties.template.scale.minReplicas, max:properties.template.scale.maxReplicas}" -o table
curl.exe -s "$($services.crm.url)/"                # the application's name, Solution and version, without a read of the platform
curl.exe -s "$($services.director.url)/api/stage"  # "state": "Free"
```

## Not here yet

- A workflow for the infrastructure (spec, section 10). The deployment identity can deploy code, and does: the API with `Platform.Storyteller.Api.Functions.yml` ([runbook, phase 11.1](../../../docs/Platform/Deployment/runbook-azure-production.md#111-the-api)), the MCP server with `Platform.Storyteller.Mcp.yml`. Running `main.bicep` from a pipeline needs more: the resource group and the budget at subscription scope, the locks and the role assignments.
- A `parameters/dev.bicepparam` for the development subscription (spec, section 11): another file with `environment = 'dev'`, its own domains and trust domain, and WorkOS staging.
