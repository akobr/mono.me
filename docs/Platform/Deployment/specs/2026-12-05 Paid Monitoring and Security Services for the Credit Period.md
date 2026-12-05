# Paid Monitoring and Security Services for the Credit Period

Linear: [424-245](https://linear.app/424fun/issue/424-245/try-paid-monitoring-and-security-services-during-the-azure-credit). Related: [424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit) (the load tests), the runbook's section [The credit period](../runbook-azure-production.md#the-credit-period-until-7-december-2026).

## Problem

The free credit of the production subscription (`prod-42fornet-sub`) lasts until **7 December 2026**. While it lasts, we want to try four Azure services that cost money but could be worth keeping: an availability test of the API, Microsoft Defender for Cloud, diagnostic logs of the vault, Cosmos DB and storage, and Azure Monitor alerts. For each, we want to see what it shows and what it would cost a month, then keep it or switch it back.

The issue planned all four as changes by hand in the portal, and a by-hand list of what to undo. That is slow to set up and easy to get wrong when undoing: forgetting one Defender plan or one diagnostic setting keeps billing after the credit. The four should be in Bicep instead, and turned on and off by a parameter: run the template with the parameter on to start the trial, run it again with the parameter off to end it.

`main.bicep` is the wrong place for them. It is deployed in incremental mode, which never deletes what a later run no longer declares, and its runbook says to stop on any `Delete` in its what-if. A resource behind `if (enabled)` there would stay after `enabled = false`.

## Current State

- `src/Platform/Deployment/main.bicep`: the subscription-scope entry point of the environment, run as `az deployment sub create --name prod-2s-main`. `modules/monitoring.bicep` creates `prod-2s-log` (Log Analytics, `PerGB2018`, daily cap `logDailyCapGb`) and `prod-2s-api-appi` (workspace-based Application Insights). Its header says "No availability test (it is charged); Sentry's uptime monitor watches the API instead".
- `modules/keyvault.bicep` and `modules/cosmos.bicep` put a `CanNotDelete` lock named `do-not-delete` on the vault `prod-2s-42fornet-kv` and the Cosmos DB account `prod-2s-42fornet-cdb`. A delete lock also applies to every resource below the locked one, so it blocks deleting a diagnostic setting of the vault or the account. An update (PUT) is allowed.
- `modules/storage.bicep`: `prod2s42fornetsa`, no lock. The API's host uses its blobs; queues are not used by the API's code today.
- `modules/mcp.bicep`: the only diagnostic setting so far (`Microsoft.Insights/diagnosticSettings@2021-05-01-preview`, `logAnalyticsDestinationType: 'Dedicated'`, `#disable-next-line use-recent-api-versions`).
- `parameters/prod.bicepparam`: the credit-period values `budgetAmount = 50`, `functionAlwaysReadyInstances = 1`, `logDailyCapGb = '1'`.
- No Defender plan, availability test, alert rule (other than Application Insights' smart detection) or action group exists. The two Enjoy reminders of 6 and 7 December list them as "remove by hand".
- The API's endpoint for the test: `GET /api/v1/auth/configuration` (`Api.Functions/src/Definitions.cs:98`), anonymous, `200`.
- `.github/workflows/Platform.Deployment.yml` builds `main.bicep`, `domains.bicep` and both parameter files.

### Facts this spec relies on

Researched on 2026-12-05 from Microsoft Learn and the Azure Retail Prices API (`armRegionName eq 'swedencentral'`, pay-as-you-go, USD).

| # | Fact | Source |
| --- | --- | --- |
| F1 | A deployment stack deletes the resources that a later run of its template no longer declares, with `--action-on-unmanage deleteResources` (resource groups are only detached). `az stack sub create` needs `--name`, `--location`, `--action-on-unmanage` and `--deny-settings-mode`; Azure CLI 2.61 or newer. A subscription stack can deploy into a resource group. `--resources-without-delete-support detach` skips resources that ARM can't delete. | [deployment stacks](https://learn.microsoft.com/azure/azure-resource-manager/bicep/deployment-stacks), [az stack sub](https://learn.microsoft.com/cli/azure/stack/sub) |
| F2 | A delete lock on a resource blocks deleting its diagnostic settings. | [lock resources](https://learn.microsoft.com/azure/azure-resource-manager/management/lock-resources) |
| F3 | Diagnostic settings can have every category disabled (`Set-AzDiagnosticSetting -Enabled $false` "disables all available metrics and logs"); a disabled setting sends nothing. | [Set-AzDiagnosticSetting](https://learn.microsoft.com/powershell/module/az.monitor/set-azdiagnosticsetting) |
| F4 | Standard availability test: `kind: 'standard'`, `Request`, `ValidationRules` (`ExpectedHttpStatusCode`, `SSLCheck`, `SSLCertRemainingLifetimeCheck`), the tag `hidden-link:<component id>: 'Resource'`, `Frequency` 300 s by default, `Timeout` 30 s, a failure only after three failed tries with `RetryEnabled`. Locations: West Europe `emea-nl-ams-azr`, North Europe `emea-gb-db3-azr`, France Central `emea-fr-pra-edge`, UK South `emea-ru-msa-edge`, East US `us-va-ash-azr`. API `2022-06-15`. | [standard tests](https://learn.microsoft.com/azure/azure-monitor/app/availability) |
| F5 | Standard web test: **0.000645 USD per execution**. 3 locations every 5 minutes = 25,920 executions a month = **about 16.70 USD a month**. | Retail Prices API, `Standard Web Test Execution` |
| F6 | Metric alerts: **0.10 USD per monitored time series a month, the first 10 free**. "There is no charge for … alert rules when they are disabled." | Retail Prices API (`Alerts Metric Monitored`, tier from 10), [Azure Monitor pricing](https://azure.microsoft.com/pricing/details/monitor/) |
| F7 | Analytics logs: **2.99 USD per GB** after the first 5 GB a month per billing account. | Retail Prices API |
| F8 | Defender for Cloud, Sweden Central: Key Vault 0.00034 USD per vault-hour (**about 0.25 USD a month**); Storage 0.0134 USD per account-hour (**about 9.80 USD a month**) plus 0.1492 USD per million transactions over 73 million, malware scanning 0.15 USD per GB; App Service 0.02 USD per instance-hour (**about 14.60 USD a month per instance**); Cosmos DB 0.0012 USD per 100 RU/s-hour (**about 8.75 USD a month** at 1000 RU/s). Each has a trial meter at 0 USD: the first 30 days of a plan are free, except malware scanning, which is charged from the first day. | Retail Prices API (`Microsoft Defender for Cloud`), [Defender pricing](https://azure.microsoft.com/pricing/details/defender-for-cloud/) |
| F9 | `Microsoft.Security/pricings`: `pricingTier` `Free` or `Standard`, `subPlan`, `extensions` (`OnUploadMalwareScanning`, `SensitiveDataDiscovery`, `isEnabled` `'True'`/`'False'`). Storage's current plan is the sub plan `DefenderForStorageV2`. DELETE is not documented at subscription scope. | [pricings template](https://learn.microsoft.com/azure/templates/microsoft.security/pricings) |
| F10 | Defender for App Service requires "an App Service plan on any App Service tier"; Flex Consumption isn't named. It probably protects nothing in this subscription. | [Defender for App Service](https://learn.microsoft.com/azure/defender-for-cloud/defender-for-app-service-introduction) |
| F11 | Key Vault's `AuditEvent` goes to `AzureDiagnostics`. Cosmos DB's resource logs go to resource-specific tables with `logAnalyticsDestinationType: 'Dedicated'` (`CDBDataPlaneRequests`, with `RequestCharge`). Blob and queue logs are diagnostic settings of `blobServices/default` and `queueServices/default`, in `StorageBlobLogs` and `StorageQueueLogs`. | [Key Vault logging](https://learn.microsoft.com/azure/key-vault/general/logging), [Cosmos DB resource logs](https://learn.microsoft.com/azure/cosmos-db/monitor-resource-logs), [blob monitoring](https://learn.microsoft.com/azure/storage/blobs/monitor-blob-storage) |

## Proposed Changes

### 1. A separate entry point, deployed as a deployment stack

New `src/Platform/Deployment/trial.bicep` (subscription scope), deployed as the deployment stack **`prod-2s-trial`**, never as a plain deployment:

```powershell
az stack sub create --name prod-2s-trial --location swedencentral `
  --template-file trial.bicep --parameters parameters/prod.trial.bicepparam `
  --action-on-unmanage deleteResources --deny-settings-mode none --yes
```

The same command starts the trial, changes it and ends it: only the parameter file changes. Because the stack deletes what the template no longer declares (F1), a switched-off item's availability test, alert rules, action group and storage diagnostic settings are deleted, not left behind.

Two kinds of resources can't be deleted that way, so the template always declares them and switches them in place:

- the four **Defender plans** (subscription settings with no documented DELETE, F9): `Standard` when on, `Free` when off;
- the **diagnostic settings of the vault and the Cosmos DB account**, which the delete locks protect (F2): every category enabled when on, every category disabled when off (F3). The locks stay; nothing touches them.

`trial.bicep` imports `resourceNames` and `resourceTags` from `naming.bicep` and finds the existing resources by name. It changes none of them.

### 2. Parameters

| Parameter | Default | What |
| --- | --- | --- |
| `environment`, `product`, `company`, `regionCode` | as `main.bicep` | the names of the existing resources |
| `enabled` | `false` | the master switch: `false` turns every item off whatever the item switches say |
| `availabilityTestEnabled` | `true` | item 1 |
| `defenderEnabled` | `true` | item 2 |
| `keyVaultAuditLogsEnabled`, `cosmosRequestLogsEnabled`, `storageLogsEnabled` | `true` | item 3, one switch per resource, because the vault's audit log may be kept alone |
| `alertsEnabled` | `true` | item 4 |
| `apiHostName` | — | the host of the tested URL (`api.2s.42for.net`) |
| `availabilityTestLocations` | `emea-nl-ams-azr`, `emea-gb-db3-azr`, `us-va-ash-azr` | West Europe, North Europe, East US (two in Europe, as the issue asks, and one across the Atlantic) |
| `ownerEmail` | — | the alerts' recipient; required only while alerts are on |

`parameters/prod.trial.bicepparam` sets `enabled = true` and lists the six item switches as `true`, so each can be turned off alone. `ownerEmail = readEnvironmentVariable('PLATFORM_OWNER_EMAIL', '')`: the run that turns everything off needs no variable; with alerts on, an empty email `fail()`s before anything is written.

**Ending the trial**: `enabled = false`, commit, run the command of section 1. Keeping one item: leave `enabled = true` and set the other switches to `false`.

### 3. Item 1: the availability test

`modules/trial.bicep` (resource-group scope), when on:

- `Microsoft.Insights/webtests@2022-06-15` `prod-2s-api-availability`, `kind: 'standard'`, in the component's location, tags `resourceTags(environment)` plus `hidden-link:<prod-2s-api-appi id>: 'Resource'` and `trial: 'credit-period'`.
- `GET https://<apiHostName>/api/v1/auth/configuration`, `ExpectedHttpStatusCode: 200`, `SSLCheck: true`, `SSLCertRemainingLifetimeCheck: 7` (a warning a week before the managed certificate runs out), `Frequency: 300`, `Timeout: 30`, `RetryEnabled: true`, no redirects followed, the three locations.
- Cost (F5): about 16.70 USD a month, about 1.10 USD for two days; plus its results in `AppAvailabilityResults` (a few MB).
- Note: a request every 100 seconds on average keeps the API warm, so with `functionAlwaysReadyInstances = 0` the test hides most cold starts that users would see; its response times are those of a warm API.

### 4. Item 2: Defender for Cloud

In `trial.bicep` (subscription scope), always declared, `@batchSize(1)` (parallel writes of pricings can conflict):

| Plan (`Microsoft.Security/pricings`) | When on |
| --- | --- |
| `KeyVaults` | `Standard` (the default sub plan, per vault) |
| `StorageAccounts` | `Standard`, sub plan `DefenderForStorageV2`, `OnUploadMalwareScanning` and `SensitiveDataDiscovery` off: malware scanning is charged from the first day and isn't asked for; sensitive data discovery needs Defender CSPM |
| `AppServices` | `Standard` |
| `CosmosDbs` | `Standard` |

When off, each is `{ pricingTier: 'Free' }`. Cost after the 30-day trial (F8): about 0.25 + 9.80 + 8.75 USD a month, plus App Service at 14.60 USD per instance if it applies to Flex Consumption at all (F10: probably not; the plan page shows its resource count). The trial runs 30 days from the first enablement, so Defender alone could stay on, for free, until about 4 January 2027.

### 5. Item 3: diagnostic logs

| Resource | Setting | Logs | Table | Off |
| --- | --- | --- | --- | --- |
| `prod-2s-42fornet-kv` | `trial-log-analytics` | `AuditEvent` | `AzureDiagnostics` | always declared, category disabled (lock) |
| `prod-2s-42fornet-cdb` | `trial-log-analytics` | `DataPlaneRequests` | `CDBDataPlaneRequests` (`Dedicated`) | always declared, category disabled (lock) |
| `prod2s42fornetsa/blobServices/default` | `trial-log-analytics` | `StorageRead`, `StorageWrite`, `StorageDelete` | `StorageBlobLogs` | declared only when on: deleted by the stack |
| `prod2s42fornetsa/queueServices/default` | `trial-log-analytics` | the same | `StorageQueueLogs` | the same |

All to `prod-2s-log`; no metrics (Azure Monitor keeps platform metrics for free). The setting's name differs from a future permanent one (e.g. `log-analytics` in `main.bicep`), so a kept item can be added to `main.bicep` before the trial's is turned off. Cost (F7): the volume above 5 GB a month at 2.99 USD per GB; the daily cap stops ingestion at 1 GB a day now and 0.15 GB after the credit period. The `Usage` table splits the volume by table.

### 6. Item 4: alerts

An action group `prod-2s-owner-ag` (`Global`, short name `2s-owner`, one email receiver `ownerEmail` with the common alert schema) and metric alert rules (`Microsoft.Insights/metricAlerts`), all evaluated every 5 minutes over 15 minutes unless said otherwise, `autoMitigate: true`, tags as the web test:

| Rule | Scope | Metric | Fires when | Severity |
| --- | --- | --- | --- | --- |
| `prod-2s-api-availability-alert` | the web test and the component | `WebtestLocationAvailabilityCriteria` | 2 of the 3 locations fail (every minute over 5 minutes) | 1 |
| `prod-2s-api-5xx-alert` | `prod-2s-api-fa` | `Http5xx` (Total) | > 0 | 2 |
| `prod-2s-api-failures-alert` | `prod-2s-api-appi` | `requests/failed` (Count) | > 5 | 3 |
| `prod-2s-cdb-throttling-alert` | `prod-2s-42fornet-cdb` | `TotalRequests` (Count), `StatusCode` = `429` | > 0 | 2 |
| `prod-2s-kv-throttling-alert` | `prod-2s-42fornet-kv` | `ServiceApiResult` (Count), `StatusCode` = `429` | > 0 | 2 |
| `prod-2s-kv-errors-alert` | `prod-2s-42fornet-kv` | `ServiceApiResult` (Count), `StatusCodeClass` = `5xx` | > 0 | 2 |
| `prod-2s-kv-denied-alert` | `prod-2s-42fornet-kv` | `ServiceApiResult` (Count), `StatusCode` = `403` | > 0 | 2 |

Most fire on the first occurrence on purpose: the trial is to learn which ones are noise. The failed requests rule has a margin because Application Insights also counts client errors as failed requests. The availability rule exists only while the test exists. Cost (F6): 7 time series, inside the 10 free; 0 USD.

### 7. Cost attribution

Every taggable resource of the trial carries `trial: 'credit-period'` besides the environment's tags. Cost Management, filtered to `product=2s-platform`, groups by **Meter**: `Standard Web Test Execution`, `Alerts Metric Monitored`, the Defender meters (charged to the protected resources, which carry the tags), `Analytics Logs Data Ingestion`. The share of each log is from Log Analytics:

```kusto
Usage
| where TimeGenerated > ago(7d) and IsBillable
| where DataType in ("AzureDiagnostics", "CDBDataPlaneRequests", "StorageBlobLogs", "StorageQueueLogs", "AppAvailabilityResults")
| summarize GB = sum(Quantity) / 1024 by DataType
```

### 8. Checks

- `.github/workflows/Platform.Deployment.yml` builds `trial.bicep` and `parameters/prod.trial.bicepparam` too.
- `README.md` of the deployment: the new files in "What is where", a section on the trial.
- `docs/Platform/Deployment/runbook-azure-production.md`, "The credit period": how to start the trial (what-if of the template, then the stack), what each item shows and costs, where to look, how to end it, and the results table to fill in.
- `modules/monitoring.bicep`: its header points to the trial for the availability test.
- The Enjoy reminders of 6 and 7 December: the trial's switch-off replaces the by-hand removal of the availability test, the Defender plans, the diagnostic settings and the alerts.

Nothing is deployed by this change: the operator runs the stack.
