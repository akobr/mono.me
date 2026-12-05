# Review: Paid Monitoring and Security Services for the Credit Period

## Overview

This review covers the implementation of the spec [Paid Monitoring and Security Services for the Credit Period](../2026-12-05%20Paid%20Monitoring%20and%20Security%20Services%20for%20the%20Credit%20Period.md) ([424-245](https://linear.app/424fun/issue/424-245/try-paid-monitoring-and-security-services-during-the-azure-credit)). The four paid services that the issue planned to set up by hand are now one template, `src/Platform/Deployment/trial.bicep`, deployed as the deployment stack `prod-2s-trial`: an availability test of the API, the Defender for Cloud plans Key Vault, Storage, App Service and Cosmos DB, diagnostic logs of the vault, Cosmos DB and storage, and metric alerts with an action group. One command turns them on. The same command with `enabled = false` turns them off: the stack deletes what the template no longer declares, and the template switches in place what can't be deleted. The runbook says how to run it, what to look at, what it costs and how to end it. Nothing was deployed: the subscription isn't reachable from this machine's Azure CLI, and the operator runs the stack.

## What Was Done

### 1. A separate entry point, deployed as a deployment stack

- `src/Platform/Deployment/trial.bicep` (subscription scope) imports `resourceNames` and `resourceTags` from `naming.bicep`, sets the Defender plans itself, and deploys the rest through `modules/trial.bicep` into `prod-2s-eusec-rg`. It finds the platform's resources as `existing` and writes none of them; it touches no lock.
- Its header and `parameters/prod.trial.bicepparam` give the only way to run it: `az stack sub create --name prod-2s-trial --location swedencentral --template-file trial.bicep --parameters parameters/prod.trial.bicepparam --action-on-unmanage deleteResources --deny-settings-mode none --yes`.
- The output `services` says which services are on after a run.
- `scripts/Initialize-Subscription.ps1` registers `Microsoft.Security` as well, for the pricings. The runbook gives the one-off `az provider register` for a subscription that was prepared before.

### 2. Parameters

As planned: the master switch `enabled` (default `false`), one switch per service (default `true`): `availabilityTestEnabled`, `defenderEnabled`, `keyVaultAuditLogsEnabled`, `cosmosRequestLogsEnabled`, `storageLogsEnabled`, `alertsEnabled`; `apiHostName`; `availabilityTestLocations` (1 to 16 entries); `ownerEmail`. Also `location` (`swedencentral`, the web test's region), next to the naming parameters of `main.bicep`.

`parameters/prod.trial.bicepparam` sets `enabled = true` and every switch explicitly. `ownerEmail` is `readEnvironmentVariable('PLATFORM_OWNER_EMAIL', '')`: the run that turns everything off needs no variable. With the alerts on, an empty email stops the run before anything is written (`fail()`). `functionAppName` was planned as a module parameter but went with the change in section 6.

### 3. Item 1: the availability test

`Microsoft.Insights/webtests@2022-06-15` `prod-2s-api-availability`, `kind: 'standard'`, as specified: `GET https://api.2s.42for.net/api/v1/auth/configuration`, `200`, `SSLCheck` with `SSLCertRemainingLifetimeCheck: 7`, every 300 s, timeout 30 s, retries on, no redirects, from West Europe, North Europe and East US. Tags: the environment's, `trial: credit-period` and the `hidden-link` to `prod-2s-api-appi`. The runbook gives the query over `AppAvailabilityResults` (availability, p50, p95 and the maximum per location), and the note that the test itself keeps the API warm.

### 4. Item 2: Defender for Cloud

`Microsoft.Security/pricings@2026-07-01` (the linter refused 2024-01-01 as too old) for `KeyVaults`, `StorageAccounts` (`DefenderForStorageV2`, `OnUploadMalwareScanning` and `SensitiveDataDiscovery` off), `AppServices` and `CosmosDbs`, one at a time (`@batchSize(1)`). They are always declared: `Standard` when on, `{ pricingTier: 'Free' }` when off. No sub plan is set for Key Vault, so Azure uses its default (the per-vault plan, the `Per node` meter in the price list).

### 5. Item 3: diagnostic logs

As planned, all named `trial-log-analytics`, into `prod-2s-log`, logs only:

- the vault, `AuditEvent` (`AzureDiagnostics`), and the Cosmos DB account, `DataPlaneRequests` (`Dedicated`, `CDBDataPlaneRequests`): always declared, with `enabled` following the switch, because the `do-not-delete` locks of both also block deleting their diagnostic settings;
- the storage account's `blobServices/default` and `queueServices/default`, `StorageRead`, `StorageWrite` and `StorageDelete`: declared only when on, so the stack deletes them.

`Microsoft.Insights/diagnosticSettings@2021-05-01-preview` with `#disable-next-line use-recent-api-versions`, as in `modules/mcp.bicep`.

Deviation: the spec says a kept log can be added to `main.bicep` before the trial's is turned off. A resource accepts only one setting that sends a category to the same workspace, so the runbook says the opposite order: switch the trial's off first, then run `main.bicep` with its own.

Open risk: that ARM accepts a diagnostic setting with no enabled category is inferred from the documented `Set-AzDiagnosticSetting -Enabled $false`, which disables every category of a setting, not tested. If it refuses, the off run fails on those two settings; the runbook has the fallback (turn the rest off with only those two switches on, delete the two settings with the locks lifted, release the stack with `detachAll`, set the plans to Free by hand if needed, restore the locks with a run of `main.bicep`).

### 6. Item 4: alerts

The action group `prod-2s-owner-ag` (`Global`, short name `2s-owner`, email to `ownerEmail` with the common alert schema, `@2023-01-01`) and 7 rules (`Microsoft.Insights/metricAlerts@2026-01-01`; the linter refused 2018-03-01), every 5 minutes over 15, `autoMitigate`:

| Rule | Metric | Fires when | Severity |
| --- | --- | --- | --- |
| `prod-2s-api-availability-alert` | `WebtestLocationAvailabilityCriteria` on the test and the component, every minute over 5 | 2 locations fail (fewer when fewer locations are configured) | 1 |
| `prod-2s-api-5xx-alert` | Application Insights `requests/count`, `request/resultCode` in `500`, `502`, `503`, `504` | > 0 | 2 |
| `prod-2s-api-failures-alert` | Application Insights `requests/failed` | > 5 | 3 |
| `prod-2s-cdb-throttling-alert` | `TotalRequests`, `StatusCode` `429` | > 0 | 2 |
| `prod-2s-kv-throttling-alert` | `ServiceApiResult`, `StatusCode` `429` | > 0 | 2 |
| `prod-2s-kv-errors-alert` | `ServiceApiResult`, `StatusCodeClass` `5xx` | > 0 | 2 |
| `prod-2s-kv-denied-alert` | `ServiceApiResult`, `StatusCode` `403` (401 left out: it is the challenge every client's first request gets) | > 0 | 2 |

Deviation: the spec put the 5xx rule on the Function App's `Http5xx`. Microsoft lists `Http5xx` for "WebApps and FunctionApps" but not among the metrics of a Flex Consumption app, and a rule on a metric the app doesn't have fails the whole run. The rule reads Application Insights' `requests/count` by result code instead, which every component has. It doesn't see a 5xx of the platform's front end before the worker; the availability test covers that. The four result codes are four time series, so the rules watch about 10 series together: 0 to about 0.20 USD a month instead of the planned 0.

### 7. Cost attribution

As planned: the tag `trial: credit-period` on the web test, the action group and the rules, and in the runbook the Cost Management view (filter `product=2s-platform`, group by **Meter**) and the `Usage` query that splits the log volume by table.

### 8. Checks and docs

- `.github/workflows/Platform.Deployment.yml` builds `trial.bicep` and `parameters/prod.trial.bicepparam` with the others. Locally `az bicep build` of the three entry points and `build-params` of the trial's file (with and without `PLATFORM_OWNER_EMAIL`) pass with no warning (Bicep 0.49.2).
- `docs/Platform/Deployment/runbook-azure-production.md`, "The credit period": the new subsection "The paid services (424-245)": the services with their list prices, the switches, turning them on (what-if of the template, then the stack; what the what-if must show), where to look (queries for the availability, the vault, Cosmos DB, storage and the log volume; Defender; alerts; cost), turning them off and checking it, the fallback, keeping a service, and releasing the stack with `detachAll` (never `deleteResources`: ARM can't delete a pricing). The 7 December paragraph points to it instead of the by-hand removal.
- `src/Platform/Deployment/README.md`: the new files in "What is where", a bullet in "Later runs", the builds in "Checks". `cookbook-azure-production.md` (step 4) and `modules/monitoring.bicep` point to the trial for the availability test. `CLAUDE.md`: `trial.bicep` in the Deployment row, "the three entry points" in the CI line.
- The Enjoy reminders of 6 and 7 December now switch the trial off with `enabled = false` instead of listing the services to remove by hand.

Not done, and left to the operator: running the stack, the week of data the issue's first acceptance criterion asks for (the credit ends two days after this change), and the per-service notes and keep-or-switch-back decisions, which come from the data.
