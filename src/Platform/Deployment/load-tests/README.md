# Load test of the production API

Everything needed to measure, once, how far the production API of the 2S Platform goes and what its traffic costs, with Azure Load Testing and Locust, while the free credit pays for it (until **7 December 2026**). The plan is [Load Testing of the Production API](../../../../docs/Platform/Deployment/specs/2026-11-10%20Load%20Testing%20of%20the%20Production%20API.md), how these files are built is [Load Test Package for the Production API](../../../../docs/Platform/Deployment/specs/2026-12-05%20Load%20Test%20Package%20for%20the%20Production%20API.md), the issue is [424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit), and the numbers go into [load-test-results-2026-12.md](../../../../docs/Platform/Deployment/load-test-results-2026-12.md).

**Rules.** Production, so: only the test organization `loadtest` (decision 10), never a customer's; the runs outside the hours people use the admin UI (night); stop when the actual cost of the subscription passes **30 USD** (the 50 USD budget alerts on the way); everything cleaned up by 7 December. No key is ever written into this folder, a script argument or the shell history.

## What is here

| File | What |
| --- | --- |
| `locustfile.py` | The scenarios as Locust user classes: S1 discovery (anonymous), S2 resolved configuration reads, S3 annotation reads (70 % single, 20 % list, 10 % descendants), S4 = S3 plus 10 % `PUT` writes; the step shape, the `X-Load-Test` header, the throttle guard |
| `coldstart.py` | S5: one timed request after 20 minutes of no traffic, 5 times |
| `config/*.yaml` | The Azure Load Testing tests: `baseline`, `step`, `spike`, `soak` (engines, duration, secrets, failure criteria, app components) |
| `data/` | The data set of `loadtest` / `perf` / `main`: 520 annotations, 50 configurations (`sform story import`), 75 key/value pairs (`key-values.json`), and `keys.json`, the keys the scripts draw from |
| `generate_data.py` | Writes `data/`; `--check` compares it (CI) |
| `scripts/New-LoadTestResource.ps1` | The resource `prod-2s-api-lt` and the roles of its identity |
| `scripts/Initialize-LoadTestData.ps1` | The data, the policy of the test project, the machines `loadtest-reader` and `loadtest-writer`, their keys into the vault |
| `scripts/Set-LoadTestSizing.ps1` | The sizing sets A–D through `main.bicep` |
| `scripts/Invoke-LoadTest.ps1` | Creates or updates a test and starts a run |
| `scripts/Remove-LoadTestResources.ps1` | The cleanup |
| `requirements.txt` | Locust, for local runs |

## Before you start

- The production checks of the runbook (phase 11 and 12) are done, and `main` is up to date.
- Azure CLI 2.71 or newer (the scripts add its `load` extension), PowerShell 7.4, `Az.Accounts` and `Az.KeyVault` (`Install-Module Az.Accounts, Az.KeyVault -Scope CurrentUser`), signed in to `prod-42fornet-sub` in both (`az login`, `Connect-AzAccount -Subscription prod-42fornet-sub`) as the owner (Key Vault Administrator).
- `sform` signed in as the owner's production account (`sform login`); Python 3.12 or newer for the local dry run and S5.
- Run everything from `src/Platform/Deployment` (the paths below are relative to it).

## 1. The test organization

Once, in the admin UI (`https://app.2s.42for.net`): **create an organization** `loadtest` with the project `perf` (or `sform account points create`, which asks for both). The view `main` comes with the import.

## 2. Data, machines and secrets

```powershell
./load-tests/scripts/Initialize-LoadTestData.ps1
```

It checks that `sform` reaches `loadtest.perf`, imports `data/` into the view `main` and the key/value pairs (the Standard secrets need a sign-in of the last 10 minutes: `sform login` first), makes sure that the test project gives its secrets to API-key machines (`--secrets-for any`, the default of a new project, so S2 resolves the Standard secrets, the expensive path; `-WithholdSecrets` skips that), and creates the two API-key machines:

| Machine | Scopes | Vault secret |
| --- | --- | --- |
| reader | `AnnotationRead`, `ConfigurationRead`, `SecretsRead` | `loadtest-reader-key` |
| writer | `AnnotationRead`, `AnnotationWrite`, `ConfigurationRead`, `ConfigurationWrite` | `loadtest-writer-key` |

The keys go from sform's output straight into the vault as `SecureString`s; nothing is printed. The machine ids go to `load-tests/.state/machines.json` (git-ignored, not secret) for the cleanup. Running it again keeps the machines; `-RecreateMachines` replaces them.

## 3. The Azure Load Testing resource

```powershell
./load-tests/scripts/New-LoadTestResource.ps1                         # Sweden Central
./load-tests/scripts/New-LoadTestResource.ps1 -Location northeurope   # when it says Sweden Central isn't offered
```

It creates `prod-2s-api-lt` in `prod-2s-eusec-rg` by hand (not in `main.bicep`), with a system-assigned identity and the environment's tags, and gives the identity **Key Vault Secrets User on the two secrets only** and **Monitoring Reader on `prod-2s-api-fa`, `prod-2s-42fornet-cdb` and `prod-2s-api-appi` only** (for the server-side metrics). Run it after step 2, or run it again then: the secret roles need the secrets. Note the region (and that North Europe adds a few milliseconds) in the results, and check the [price of virtual user hours](https://azure.microsoft.com/pricing/details/load-testing/) (since March 2026 an engine is billed for at least 10 users and 10 minutes).

## Local dry run

First, from this machine, against the test organization, a minute each:

```powershell
cd load-tests
python -m venv .venv; ./.venv/Scripts/Activate.ps1       # source .venv/bin/activate elsewhere
pip install -r requirements.txt
$env:LOADTEST_READER_KEY = Get-AzKeyVaultSecret -VaultName prod-2s-42fornet-kv -Name loadtest-reader-key -AsPlainText
$env:LOADTEST_WRITER_KEY = Get-AzKeyVaultSecret -VaultName prod-2s-42fornet-kv -Name loadtest-writer-key -AsPlainText
$env:LOCUST_HOST = 'https://api.2s.42for.net/api'

$env:SCENARIOS = 'S1,S2,S3,S4'
locust -f locustfile.py --headless -u 4 -r 4 -t 60s --only-summary

# the step shape: two short stages
$env:SCENARIOS = 'S2,S3,S4'; $env:LOAD_PROFILE = 'step'; $env:STEP_STAGES = '2,4'; $env:STEP_SECONDS = '20'
locust -f locustfile.py --headless --only-summary
Remove-Item Env:LOAD_PROFILE, Env:STEP_STAGES, Env:STEP_SECONDS, Env:LOADTEST_READER_KEY, Env:LOADTEST_WRITER_KEY
```

Expect 0 failures and the rows `S1_auth_configuration`, `S2_configuration_resolved`, `S3_annotation_get`, `S3_annotation_list`, `S3_descendants` and `S4_annotation_put`. A `401` or `403` is a key or a scope; `403 AnnotationRestricted` or `AccessDenied` on S4 is the writer's scopes. The response header `X-2S-Secrets-Withheld` on S2 (`mtls-required` or `federation-required`) means that the project gives its secrets only to other machines, so the policy of step 2 is not set (the reads still pass, without the secrets).

Every setting of `locustfile.py` is an environment variable, listed at its top: `SCENARIOS` (with weights, `S2:2,S3:1`), `RPS_PER_USER` (each user sends at most that many requests a second, 1 by default, so users = requests a second while latency stays under a second), `LOAD_PROFILE=step` with `STEP_STAGES` and `STEP_SECONDS`, `THROTTLE_STOP_SECONDS`, `LOAD_TEST_RUN_ID`, `TARGET_ORGANIZATION`/`PROJECT`/`VIEW`.

## Runs in Azure Load Testing

```powershell
./load-tests/scripts/Invoke-LoadTest.ps1 -LoadProfile baseline -Set A
```

It stages `config/baseline.yaml` with `locustfile.py` and `data/keys.json` into `load-tests/.staging/baseline/`, puts the subscription id into the app components, creates or updates the test `2s-api-baseline`, checks that the Function App runs set A, and starts the run `baseline-a-<yyyyMMdd-HHmm>`, whose id every request sends as `X-Load-Test` and `User-Agent: 2s-load-test/<run id>`. The run goes on in Azure (`-Wait` waits); the script prints how to watch and stop it.

| # | Set | Profile | Length | Scenarios | Virtual user hours |
| --- | --- | --- | --- | --- | --- |
| 1 | A | `baseline` | 10 min | S1, S2, S3, 5 users | 1.7 (the 10-user minimum) |
| 2 | A | `step` | 4 × 5 min | S2, S3, S4 at 10 → 25 → 50 → 100 requests a second | 15.4 |
| 3 | A | `spike` | 3.5 min | S2, 0 → 100 requests a second in 30 s, held 3 min | 5.4 |
| 4 | A | `soak` | 60 min | S2, S3 at 10 requests a second | 10 |
| 5 | B | `step` | 20 min | as 2 | 15.4 |
| 6 | D | `step` | 20 min | as 2 | 15.4 |
| 7 | A, then C | S5 | 2 × 5 × 20 min | `coldstart.py` | 0 |
| 8 (optional, last) | E | `step-high` | 25 min | S2, S3, S4 at 25 → 400 requests a second, 2 engines | about 65 |
| 9 (optional, after E) | F | `step-highest` | 35 min | S2, S3, S4 at 25 → 1600 requests a second, 8 engines, 2 requests a user | about 145 |

About 63 virtual user hours in all. Between runs, give the API five quiet minutes, so the next report starts from the same state.

**In the first minute of each run** look at the report: the virtual users (10 in the first stage of `step`), no failures from `401`/`403` (keys) or `404` (data), and the server metrics appearing. **Stop a run** (`az load test-run stop … --test-run-id <run id> --yes`, as the script prints) when the Cosmos DB chart shows `429`s for a minute, or the cost passes 30 USD. Two stops are built in: `autoStop` of the step test at 5 % errors in a minute, and the script's throttle guard, which ends the run when `429` or `503` answers fill 90 % of the seconds of a minute (Flex has no free instance, or the API sheds load). Cosmos DB throttling that outlasts the SDK's retries reaches the client as `500`, so it counts as errors.

The failure criteria mark a run **failed** against the plan's "good enough" (p95 of `S2_configuration_resolved` and `S3_annotation_get` above 500 ms, of `S4_annotation_put` above 1 s, more than 1 % errors); that is a result, not a fault. For the step profile, read the per-stage numbers off the report's time charts (each stage is 5 minutes).

### Sizing sets

```powershell
$env:PLATFORM_OWNER_EMAIL = '<owner email>'
$env:PLATFORM_OWNER_OBJECT_ID = az ad signed-in-user show --query id -o tsv
./load-tests/scripts/Set-LoadTestSizing.ps1 -Set B
```

| Set | Memory (MB) | Always-ready | Maximum instances | Runs |
| --- | --- | --- | --- | --- |
| A, production | 512 | 1 | 10 | every profile, S5 |
| B | 2048 | 1 | 10 | step |
| C | 512 | 0 | 10 | S5 only |
| D | 512 | 1 | 20 | step |
| G | 2048 | 0 | 10 | S5 only: the cold start of 2048 MB instances (424-399) |

It runs `main.bicep` with `parameters/prod.bicepparam` and three inline overrides (what-if first, then a confirmation): the template stays the owner and nothing is changed in the portal. The what-if must show only `functionAppConfig.scaleAndConcurrency` of `prod-2s-api-fa`. Wait two minutes after a change of memory or maximum. **Set A is the way back** after the last run. Cosmos DB stays at 1000 RU/s throughout: the test shows where the free tier ends.

### When the step shape is ignored

Azure Load Testing runs Locust in `LocalRunner` mode on each engine, which honours a `LoadTestShape`, but it doesn't document shapes. If the first minute of a step run shows 100 users instead of 10, stop it and run the four stages one by one (fixed users, 5 minutes each, the same test and report names with `-stage<n>`):

```powershell
1..4 | ForEach-Object { ./load-tests/scripts/Invoke-LoadTest.ps1 -LoadProfile step -Set A -Stage $_ -Wait }
```

`-Wait` keeps them in order; stop the loop when a stage fails the criteria badly or throttles.

### Set E: Cosmos DB without its brake

Not in the original plan. Set A showed that Cosmos DB's 1000 RU/s (the free tier) is the limit and Flex never was: from 25 rps the database throttles, and the API's retries turn that into seconds of latency. Set E lifts the brake for one run to see how the API scales with instances, and what the traffic really consumes: the throughput a paid tier would need. **Run it last**, after A, B, D and S5, and only if the cost so far leaves room under the 30 USD stop rule.

| Set | Memory (MB) | Always-ready | Maximum instances | Cosmos DB (autoscale maximum) | Runs |
| --- | --- | --- | --- | --- | --- |
| E | 512 | 1 | 20 | **10,000 RU/s** | `step-high` |

```powershell
./load-tests/scripts/Set-LoadTestSizing.ps1 -Set E                    # the owner variables of "Sizing sets"
./load-tests/scripts/Invoke-LoadTest.ps1 -LoadProfile step-high -Set E -Wait
./load-tests/scripts/Set-LoadTestSizing.ps1 -Set A                    # right after: Cosmos DB back to 1000 RU/s
```

- **`step-high`**: 25 → 50 → 100 → 200 → 400 requests a second, 5 minutes each (25 minutes), the S2 + S3 + S4 mix, on **2 engines** (Azure Load Testing spreads the users over them). The same criteria and the 5 % auto-stop as `step`.
- **What `-Set E` changes:** the Flex sizing of D, and Cosmos DB's two limits: the account's limit (`cosmosTotalThroughputLimit`, an inline override of the same `main.bicep` run, so the template stays the owner) and the database `42.Platform.2S`'s autoscale maximum (`az cosmosdb sql database throughput update`). Raising, the account's limit goes first; going back (`-Set A`, or any other set), the database goes first, because the account refuses a limit below the database's maximum. The what-if shows the account's `capacity` besides the site.
- **Never above 10,000 RU/s.** Autoscale can later go down only to a tenth of the highest maximum ever set: 10,000 can return to 1,000, while 20,000 would keep the database at 2,000 RU/s or more for good, outside the free tier. Above 10,000 Cosmos DB may also split physical partitions. The scripts refuse any other maximum, print Cosmos DB's `minimumThroughput` before and after, and warn when it is above 1,000. Check it yourself too:

  ```powershell
  az cosmosdb sql database throughput show -g prod-2s-eusec-rg -a prod-2s-42fornet-cdb -n 42.Platform.2S --query "resource.{max:autoscaleSettings.maxThroughput, min:minimumThroughput}"
  ```

- **Cost:** autoscale bills the highest RU/s of each hour, the first 1000 free: up to about 9,000 billed RU/s for 1–2 hours, roughly 2–3 USD; plus the Flex executions of up to 400 rps and about 65 virtual user hours. `Invoke-LoadTest.ps1 -Set E` refuses to start unless the database runs at 10,000 RU/s, and every other set refuses unless it is back at 1,000.
- **What to record:** per stage the real RU/s (Cosmos DB **Total Request Units** per minute ÷ 60), the normalized consumption and the `429`s (a hot partition range still throttles: one partition range gets at most 10,000 RU/s, and its share of the database's), the Flex instances, p95, and the cost per million requests with paid throughput.
- **Afterwards:** `-Set A` right after the run, then the `minimumThroughput` check. `Remove-LoadTestResources.ps1` warns when the database is not back at 1,000 RU/s.

### Set F: bigger and more instances, Cosmos DB without its brake

Also outside the plan, and the most expensive run: **only after set E**, and only if its results and the spend so far leave room. Set B showed that 2048 MB instances are 3–4 times faster than 512 MB ones; set F looks for the point where the API itself, not the database, stops scaling: up to 1600 requests a second on up to 40 such instances, with Cosmos DB at its safe maximum of 10,000 RU/s.

| Set | Memory (MB) | Always-ready | Maximum instances | Cosmos DB (autoscale maximum) | Runs |
| --- | --- | --- | --- | --- | --- |
| F | 2048 | 1 | 40 | **10,000 RU/s** | `step-highest` |

```powershell
./load-tests/scripts/Set-LoadTestSizing.ps1 -Set F                    # from E: only the Flex sizing changes
./load-tests/scripts/Invoke-LoadTest.ps1 -LoadProfile step-highest -Set F -Wait
./load-tests/scripts/Set-LoadTestSizing.ps1 -Set A                    # right after: 512 MB, 10 instances, Cosmos DB 1000 RU/s
```

- **`step-highest`**: 25 → 50 → 100 → 200 → 400 → 800 → 1600 requests a second, 5 minutes each (35 minutes), the S2 + S3 + S4 mix, on **8 engines**, each user sending **2 requests a second** (`RPS_PER_USER=2`). A Locust engine runs in one process and keeps up with about 200–300 requests a second, so 1600 rps needs 8 engines (200 each); 2 requests a user halve the virtual users, and with them the bill. The shape counts all users and Azure Load Testing spreads them over the engines (`ENGINE_INSTANCES` stays 1: the first run with 8 sent only an eighth of each stage).
- **Where it should end:** at about 12 RU a request of this mix, 10,000 RU/s carry about 800 rps at best, less with a hot partition range. Expect Cosmos DB to throttle again at 800 rps, and 1600 rps to be an overload test: it shows whether the API degrades gracefully (latency, `429` or `503` from Flex) rather than new capacity. The throttle guard and the 5 % auto-stop end the run early if it fails hard, which also ends the cost.
- **Cost:** about 145 virtual user hours of Azure Load Testing (at least 10 billed users per engine), the largest part of the bill: check the current price per virtual user hour before. Cosmos DB at 10,000 RU/s for about an hour, 1–2 USD; Flex executions of up to 40 instances of 2048 MB for 35 minutes, a few USD. Check the spend so far against the 30 USD stop rule first.
- **What to record:** as for E, plus per stage the Flex instances (when Flex adds them, and whether 40 are reached), and the stage where p95 crosses 500 ms with Cosmos DB still under 100 %: that stage is the API's own limit.

## S5: cold start

What an idle API costs its first caller, with always-ready 1 (set A) and 0 (set C). Nothing else may call the API for 20 minutes before each request: run it at night, **pause the Sentry uptime monitor** of the API and any Application Insights availability test, and keep the admin UI and the MCP server unused. About 100 minutes a set:

```powershell
cd load-tests
$env:LOADTEST_READER_KEY = Get-AzKeyVaultSecret -VaultName prod-2s-42fornet-kv -Name loadtest-reader-key -AsPlainText
python coldstart.py --cycles 5 --idle-minutes 20 --label A          # set A
./scripts/Set-LoadTestSizing.ps1 -Set C                            # the owner variables of "Sizing sets"
python coldstart.py --cycles 5 --idle-minutes 20 --label C          # set C
./scripts/Set-LoadTestSizing.ps1 -Set G                            # optional: 2048 MB, always-ready 0
python coldstart.py --cycles 5 --idle-minutes 20 --label G          # set G
Remove-Item Env:LOADTEST_READER_KEY
```

Each cycle writes a `cold` and a `warm` line (status, total and first-byte milliseconds) to the console and to `load-tests/results/<run id>.csv` (git-ignored). `--scenario s1` measures the anonymous discovery instead. Then set A again, and resume the monitor.

## Finding a run

Every run's requests carry `X-Load-Test: <run id>`, but the Functions host doesn't log request headers, so in Application Insights (`prod-2s-api-appi`, **Logs**) filter by the run's window, which the script prints:

```kusto
let start = datetime(2026-12-05T22:00:00Z); let end = start + 25m;
requests
| where timestamp between (start .. end)
| summarize requests = sum(itemCount), p50 = percentilew(duration, itemCount, 50), p95 = percentilew(duration, itemCount, 95), failed = sumif(itemCount, success == false) by name, bin(timestamp, 5m)
```

```kusto
let start = datetime(2026-12-05T22:00:00Z); let end = start + 25m;
dependencies
| where timestamp between (start .. end)
| summarize calls = sum(itemCount), average = sum(duration * itemCount) / sum(itemCount), failed = sumif(itemCount, success == false) by type, target, bin(timestamp, 5m)
```

Dependencies are sampled under load, so a row stands for `itemCount` calls; the standard metrics `dependencies/count` and `dependencies/duration` are exact, the log-based ones of the same name are not ([telemetry](../../../../docs/Platform/Storyteller/telemetry.md)). A new instance shows as the first request with its `cloud_RoleInstance`: the host's "Host started" trace is no longer sent.

Cosmos DB `429`s: the account's **Metrics → Total Requests**, split by **Status Code**, over the window. Flex instances: the Function App's **Automatic Scaling Instance Count**. Cost: **Cost Management → Cost analysis**, the day of the runs, by resource (Function App executions and GB-seconds, Cosmos DB, Log Analytics, Load Testing), a day after the runs.

## Results

Write them into [load-test-results-2026-12.md](../../../../docs/Platform/Deployment/load-test-results-2026-12.md): per set and profile the requests a second, p50/p95/p99, errors, Flex instances, RU consumption and `429`s, with the link of each report (**Share** or **Download** in the portal before the cleanup deletes the resource); the highest step that is good enough per set; the cost per million requests (the cost of the window ÷ its requests × 1,000,000) and the monthly baseline of one always-ready instance.

## Cleanup (by 7 December)

```powershell
sform login                                                     # recent sign-in for the purge of secrets
./load-tests/scripts/Remove-LoadTestResources.ps1
./load-tests/scripts/Set-LoadTestSizing.ps1 -Set A              # when a run left another set
```

It deletes the two machines and every key/value pair of `loadtest.perf/main` (deleted and purged), soft-deletes the two vault secrets (purge protection keeps them until the retention ends), removes the identity's role assignments and deletes `prod-2s-api-lt` with its tests and reports. **Left on purpose:** the organization `loadtest` with its annotations and configurations (its Owner deletes it, with everything in it and the project's Standard key, once nobody needs it: `sform account points delete loadtest`), the project's Standard key in the vault, and the project's key/value policy, which has the default of every project and no machine or secret left to govern. On 7 December the runbook's [The credit period](../../../../docs/Platform/Deployment/runbook-azure-production.md#the-credit-period-until-7-december-2026) sets `functionAlwaysReadyInstances = 0` through a pull request, so production ends at 512 MB, always-ready 0 and at most 10 instances.

## The data set

| Type | Keys | Count |
| --- | --- | --- |
| Responsibility | `rst.service-01` … `rst.service-25` | 25 |
| Responsibility, S4 writes | `rst.write-01` … `rst.write-20` | 20 |
| Subject | `sbt.tenant-01` … `sbt.tenant-25` | 25 |
| Context | `cnt.tenant-NN.production`, `cnt.tenant-NN.staging` | 50 |
| Usage | each tenant uses 4 services, each service has 4 tenants | 100 |
| Execution | each usage in both contexts | 200 |
| Unit | `unt.service-NN.api`, `unt.service-NN.worker` | 50 |
| Unit of execution | each tenant's first usage, production, both units | 50 |

Configurations: one of about 2 KB per service (logging, HTTP client, retries, endpoints, a database with `@service_NN.db.host` and the Standard secret `@service_NN.db.password`, a cache, queues, feature flags, limits) and one of about 0.7 KB per tenant's first production execution (overrides and the Standard secret `@tenant_NN.api.token`). S2 reads the 50 keys with a configuration and the 25 staging executions of the same usages, which only inherit. Every value is generated and every secret is `not-a-secret-…`.

`python generate_data.py` writes `data/` again (deterministic: the same files every time); CI runs `python generate_data.py --check`, so a change of the generator comes with its data.

## Troubleshooting

- **The test isn't created: a metric is unknown.** Server metric names differ between regions and plans; list the valid ones (`az monitor metrics list-definitions --resource <resource id> --query "[].name.value" -o tsv`) and fix `config/*.yaml`.
- **The run fails at once on the secrets.** The role assignments of step 3 take a few minutes to reach Key Vault; or the secrets don't exist yet (step 2), or New-LoadTestResource.ps1 ran before them.
- **No server metrics in the report.** Monitoring Reader of step 3, a few minutes after the assignment.
- **S2 is fast but the configurations come back unresolved.** With the header `X-2S-Secrets-Withheld`, the test project gives its secrets only to other machines (step 2 without `-WithholdSecrets` sets that right); without it, the reader has no `SecretsRead`.
