# Load Test Package for the Production API

Linear: [424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit). The plan of the experiment is [Load Testing of the Production API](2026-11-10%20Load%20Testing%20of%20the%20Production%20API.md); this spec is how the files that run it are built.

## Problem

The plan of 10 November says what to measure and when (before the credit ends on 7 December 2026), but nothing in the repository can run it: no Locust script, no Azure Load Testing configuration, no test data, no script that creates the load testing resource, the machines and their vault secrets, and no cleanup. Two days are left, so everything must be ready to run in one go, with every step that touches production written down and every secret kept out of the repository and out of command lines.

## Current State

- `src/Platform/Deployment/` holds the Bicep templates and PowerShell scripts of production (`README.md`, `scripts/*.ps1`); `.github/workflows/Platform.Deployment.yml` builds the templates and runs PSScriptAnalyzer on `scripts/` only.
- `main.bicep` has `functionInstanceMemoryMB` (512), `functionMaximumInstanceCount` (10) and `functionAlwaysReadyInstances` (0); `parameters/prod.bicepparam` sets only `functionAlwaysReadyInstances = 1` (credit period).
- **API** (`src/Platform/Storyteller/Api.Functions/src/Definitions.cs`), base `https://api.2s.42for.net/api`:
  - `GET v1/auth/configuration`, anonymous;
  - `GET v1/{org}/{project}/{view}/configuration/{key}/resolved` (`ConfigurationHttp.GetConfigurationResolved`): `Configuration.Read`; resolves bindings, and secrets only for a machine with `Secrets.Read` whose project has `RequireMtlsForSecretDelivery = false` (the default policy withholds them from API-key machines and answers `X-2S-Secrets-Withheld: mtls-required`);
  - `GET …/annotations/{key}`, `GET …/annotations` (first page, `continuationToken`), `GET …/annotations/{key}/{usages|contexts|executions|units|units-of-execution|all}` (`AnnotationsHttp`; `all` is valid for responsibilities and subjects): `Annotation.Read`;
  - `PUT …/annotations/{key}` (`AnnotationsHttp.SetAnnotation`): `Annotation.Write`; the body is deserialized into the runtime type, so `AnnotationKey`, `Name`, `AnnotationType`, `ProjectName` and `ViewName` must be present (the route overrides the key, project and view).
  - Machines send `Authorization: ApiKey <key>` (`MachineAuthenticationMiddleware.ApiKeyPrefix`).
  - A Cosmos DB `429` that outlasts the SDK's retries reaches the client as a `500`; the Flex front end answers `429` when no instance is free. So client-side `429`s mean Flex, and Cosmos DB throttling is read from the account's metrics.
- **sform** (`src/Platform/Cli`): `account machine create -p <org>.<project> -k ApiKey -r|-w [--scope secrets-read]` prints the machine (with `AccessKey`) as JSON; `account machine delete <id>`; `story import <folder> -p … -v …` (folder format of [export-import.md](../../Storyteller/export-import.md#folder-format), unknown files ignored); `story kv import <file> -y` (`2s.key-values.v1`); `story kv policy set --require-mtls false`; `story kv purge --prefix '' -y`. A project (and its organization) is created only interactively (`account points create`) or in the admin UI; **no route deletes a project or an organization**. Views are implicit: the first write creates `main`.
- Key/value keys allow letters, digits and `_` only (`service_01.db.password`); annotation names may contain `-`.
- No Python in the repository; Locust 2.x is a pip package.

## Proposed Changes

### 1. Folder

```
src/Platform/Deployment/load-tests/
├── README.md                      # setup, local dry run, Azure runs, S5, sizing sets, results, cleanup
├── requirements.txt               # locust (pinned), for local runs only
├── .gitignore                     # .staging/, .state/, results/, .venv/
├── locustfile.py                  # S1–S4, the step shape, the run header, the throttle guard
├── coldstart.py                   # S5
├── generate_data.py               # writes data/ (deterministic); --check compares it with the committed files
├── config/
│   ├── baseline.yaml
│   ├── step.yaml
│   ├── spike.yaml
│   └── soak.yaml
├── data/
│   ├── keys.json                  # the key catalogue the scripts read
│   ├── key-values.json            # 2s.key-values.v1, dummy values
│   ├── annotations/*.json         # 520 files
│   └── configurations/*.conf.json # 50 files
└── scripts/
    ├── LoadTest.Common.psm1       # names, constants, guards shared by the scripts
    ├── New-LoadTestResource.ps1
    ├── Initialize-LoadTestData.ps1
    ├── Set-LoadTestSizing.ps1
    ├── Invoke-LoadTest.ps1
    └── Remove-LoadTestResources.ps1
```

### 2. The data set (`generate_data.py`)

Deterministic (no random numbers, only arithmetic on the indices), so the committed files and `--check` always agree. Names are generic; nothing comes from a customer.

| Type | Keys | Count |
| --- | --- | --- |
| Responsibility | `rst.service-01` … `rst.service-25` | 25 |
| Responsibility (S4 writes) | `rst.write-01` … `rst.write-20` | 20 |
| Subject | `sbt.tenant-01` … `sbt.tenant-25` | 25 |
| Context | `cnt.tenant-NN.production`, `cnt.tenant-NN.staging` | 50 |
| Usage | each tenant uses 4 services: `(n - 1 + 6k) mod 25 + 1`, k = 0…3 | 100 |
| Execution | each usage in both contexts | 200 |
| Unit | `unt.service-NN.api`, `unt.service-NN.worker` | 50 |
| Unit of execution | the first usage of each tenant, production, both units | 50 |

520 annotations, each with a `Title`, a few `Labels` and `Values` of about 200 bytes.

**Configurations (50):** one per `rst.service-NN` (about 2.5 KB: logging, HTTP client, retries, feature flags, endpoints, a cache, queues, and `db.host` `@service_NN.db.host`, `db.password` `@service_NN.db.password`), and one per production execution of each tenant's first usage (`exe.tenant-NN.service-MM.production`, about 1 KB of overrides with `apiToken` `@tenant_NN.api.token`).

**Key/values (75):** `service_NN.db.host` (Public), `service_NN.db.password` (Standard), `tenant_NN.api.token` (Standard), values `not-a-secret-…`: they exist only in the test organization, which the test deletes or empties.

**`keys.json`:** the organization, project and view (`loadtest`, `perf`, `main`) and the lists the scripts draw from: `resolvedKeys` (the 50 keys with configurations plus the 25 staging executions of the same usages, which inherit only), `annotationKeys` (every key except the write targets), `listDescendantKeys` (`rst.service-NN`, `sbt.tenant-NN`), `writeKeys` (`rst.write-NN`).

### 3. `locustfile.py`

- **Settings from the environment** (Azure Load Testing passes YAML `env` and `secrets` as variables): `LOCUST_HOST`, `LOADTEST_READER_KEY`, `LOADTEST_WRITER_KEY`, `SCENARIOS` (`S1,S2,S3,S4`, each optionally `:weight`), `RPS_PER_USER` (1), `LOAD_PROFILE` (`step` turns the shape on), `STEP_STAGES` (`10,25,50,100`), `STEP_SECONDS` (300), `ENGINE_INSTANCES` (1), `THROTTLE_STOP_SECONDS` (60), `LOAD_TEST_RUN_ID`, `TARGET_ORGANIZATION`/`PROJECT`/`VIEW` (default from `keys.json`), `KEYS_FILE` (default: `keys.json` next to the script, else `data/keys.json`).
- **User classes** `DiscoveryUser` (S1), `ConfigurationReadUser` (S2), `AnnotationReadUser` (S3), `MixedWriteUser` (S4), all `HttpUser` with `wait_time = constant_throughput(RPS_PER_USER)`: a user sends at most one request a second, so **users = requests a second** while latency stays under a second (above it the rate drops, which the report shows). After the module is loaded, every class not named in `SCENARIOS` gets `abstract = True`, so Locust runs only the chosen ones; their weights come from `SCENARIOS`.
- **Requests**, each with a stable `name` for the report and the failure criteria: `S1_auth_configuration`, `S2_configuration_resolved`, `S3_annotation_get` (70 %), `S3_annotation_list` (20 %), `S3_descendants` (10 %), and in S4 the same reads at 63/18/9 % plus `S4_annotation_put` (10 %). Keys are drawn at random from `keys.json`. A `PUT` sends the full body of a write target with `Values` `{ "run": <run id>, "counter": <n>, "at": <UTC time> }`.
- **Headers:** `X-Load-Test: <run id>` on every request, `Authorization: ApiKey <key>` except S1, and a `User-Agent` naming the load test. The run id is `LOAD_TEST_RUN_ID` or `local-<UTC time>`.
- **Correctness:** a `200` counts as success, anything else as failure (`catch_response`), so `401`/`403` from a wrong key fail the run at once instead of looking fast. At start, the script refuses to run without the keys a chosen scenario needs, and prints the run id, host, scenarios and target.
- **Step shape:** only when `LOAD_PROFILE=step`, a `LoadTestShape` subclass is defined: each stage of `STEP_STAGES` runs `STEP_SECONDS`, users = stage ÷ `RPS_PER_USER` ÷ `ENGINE_INSTANCES` (each engine runs Locust's `LocalRunner` with the whole shape), spawn rate 10 a second, then the test stops. Without `LOAD_PROFILE` no shape exists and `LOCUST_USERS`, `LOCUST_SPAWN_RATE` and `LOCUST_RUN_TIME` apply. Azure Load Testing does not document shapes for Locust, so the README checks the users chart in the first minute and falls back to four fixed runs (section 7).
- **Throttle guard:** a listener counts `429` and `503` answers per second; when every second of the last `THROTTLE_STOP_SECONDS` had one, it logs why and calls `runner.quit()`. Together with `autoStop` (section 5) this is the plan's "stop early above 5 % errors or a minute of 429s".

### 4. `coldstart.py` (S5)

Plain `requests` (installed with Locust): `--cycles 5 --idle-minutes 20 --scenario s2|s1`, reading the reader key from `LOADTEST_READER_KEY`. Each cycle waits the idle time, then sends one timed request (cold), one right after (warm) and records status, total time, time to the first byte and the response's `Date`, as CSV lines in `results/coldstart-<run id>.csv` and on the console. A first wait before the first cycle is part of the cycle. It sends `X-Load-Test` too.

### 5. Test configurations (`config/*.yaml`)

`version: v0.1`, `testType: Locust`, `testPlan: locustfile.py`, `configurationFiles: [keys.json]`, `engineInstances: 1`, the secrets `LOADTEST_READER_KEY` and `LOADTEST_WRITER_KEY` as Key Vault references (`https://prod-2s-42fornet-kv.vault.azure.net/secrets/loadtest-reader-key`, `…/loadtest-writer-key`) with `referenceIdentities: [{ kind: KeyVault, type: SystemAssigned }, { kind: Metrics, type: SystemAssigned }]`, and `appComponents` with metrics:

| Component | Metrics |
| --- | --- |
| `prod-2s-api-fa` (`microsoft.web/sites`) | `InstanceCount` (Average), `OnDemandFunctionExecutionCount`, `OnDemandFunctionExecutionUnits`, `AlwaysReadyFunctionExecutionCount`, `AlwaysReadyFunctionExecutionUnits` (Total), `Http5xx` (Total) |
| `prod-2s-42fornet-cdb` (`microsoft.documentdb/databaseaccounts`) | `TotalRequestUnits` (Total), `NormalizedRUConsumption` (Maximum), `TotalRequests` (Count) |
| `prod-2s-api-appi` (`microsoft.insights/components`) | `requests/duration` (Average), `requests/count`, `requests/failed`, `dependencies/duration` (Average), `dependencies/failed` |

| File | `env` | Criteria |
| --- | --- | --- |
| `baseline.yaml` | `SCENARIOS=S1,S2,S3`, `LOCUST_USERS=5`, `LOCUST_SPAWN_RATE=5`, `LOCUST_RUN_TIME=600` | `percentage(error) > 1`; `p95(response_time_ms) > 500` for `S2_configuration_resolved` and `S3_annotation_get` |
| `step.yaml` | `SCENARIOS=S2,S3,S4`, `LOAD_PROFILE=step`, `STEP_STAGES=10,25,50,100`, `STEP_SECONDS=300`, `LOCUST_USERS=100`, `LOCUST_SPAWN_RATE=10`, `LOCUST_RUN_TIME=1200` | as baseline plus `p95 > 1000` for `S4_annotation_put`; `autoStop: { errorPercentage: 5, timeWindow: 60 }` |
| `spike.yaml` | `SCENARIOS=S2`, `LOCUST_USERS=100`, `LOCUST_SPAWN_RATE=3.4` (100 in 30 s), `LOCUST_RUN_TIME=210` | `percentage(error) > 1`, `p95 > 500` for S2 |
| `soak.yaml` | `SCENARIOS=S2,S3`, `LOCUST_USERS=10`, `LOCUST_SPAWN_RATE=10`, `LOCUST_RUN_TIME=3600` | as baseline |

The criteria mark a run passed or failed against the plan's "good enough"; they never stop it (only `autoStop` and the guard do). The committed files hold `${SUBSCRIPTION_ID}` in the resource ids and bare file names, because `Invoke-LoadTest.ps1` stages them (section 7); they are not meant for `az load test create` directly.

### 6. Setup scripts

All PowerShell 7.4, `Set-StrictMode`, `$ErrorActionPreference = 'Stop'`, every `az` call checked (`$LASTEXITCODE`), `SupportsShouldProcess` on everything that writes, and the fixed names in `LoadTest.Common.psm1` (`prod-2s-eusec-rg`, `prod-2s-api-lt`, `prod-2s-42fornet-kv`, `prod-2s-api-fa`, `prod-2s-42fornet-cdb`, `prod-2s-api-appi`, `loadtest.perf`, view `main`, the two secret names). A guard refuses any other project key, so the scripts can never write outside the test organization.

1. **`New-LoadTestResource.ps1`** (`-Location`, default `swedencentral`): installs or upgrades the `load` extension; reads the locations of `Microsoft.LoadTestService/loadTests` and stops with the list when the location is not among them (then rerun with `-Location northeurope`); `az load create` with a system-assigned identity and the tags `product=2s-platform`, `environment=prod`, `managedBy=manual`, `purpose=load-test`; then role assignments for the identity: **Key Vault Secrets User on the two secrets only** (scope `<vault id>/secrets/<name>`, created by step 2, so the script assigns them when the secrets exist and says to rerun otherwise), and **Monitoring Reader on the three app components only**, which server-side metrics need (an addition to the plan, read-only, removed with the rest).
2. **`Initialize-LoadTestData.ps1`**: checks that `sform` is signed in and that `loadtest.perf` exists (else says how to create it: admin UI, organization `loadtest`, project `perf`); imports `data/` (`sform story import data -p loadtest.perf -v main`), the key/values (`sform story kv import data/key-values.json -y`) and, unless `-WithholdSecrets`, sets `--require-mtls false` on the test project so that S2 resolves the Standard secrets like a machine that is allowed to (the more expensive path: key unwrap, decryption, audit and usage meters); creates `loadtest-reader` (`-r --scope secrets-read`) and `loadtest-writer` (`-w`), API-key machines, and writes each key into the vault with `Set-AzKeyVaultSecret` from a `SecureString` built in memory from sform's output: the key never reaches the screen, a file or a command line. The machine ids (not secret) go to `.state/machines.json` for the cleanup.
3. **`Set-LoadTestSizing.ps1 -Set A|B|C|D`**: runs `main.bicep` with `parameters/prod.bicepparam` and inline overrides of the three Flex parameters of the plan's table (A: 512/1/10, B: 2048/1/10, C: 512/0/10, D: 512/1/20), `what-if` first and `create` after a confirmation, with the owner variables required. `-Set A` is also the way back. `prod.bicepparam` gets `functionInstanceMemoryMB = 512` and `functionMaximumInstanceCount = 10` written out (the defaults, so its what-if is empty), so the sizing that production runs is visible in one place.
4. **`Invoke-LoadTest.ps1 -Profile baseline|step|spike|soak -Set A|B|C|D`**: copies the YAML, `locustfile.py` and `data/keys.json` into `.staging/<profile>/`, replaces `${SUBSCRIPTION_ID}` with the signed-in subscription, creates or updates the test `2s-api-<profile>` (`az load test create|update --load-test-config-file`), and starts a run `<profile>-<set>-<yyyyMMdd-HHmm>` with `--env LOAD_TEST_RUN_ID=<run id>`; `-Stage <n>` (fallback) runs stage n of the step profile alone (`LOAD_PROFILE=` empty, `LOCUST_USERS` of the stage, `LOCUST_RUN_TIME=300`). It prints the run id and its start time in UTC, the window to search in Application Insights (section 8).
5. **`Remove-LoadTestResources.ps1`**: deletes the two machines (ids from `.state/machines.json`, or `-MachineId`), soft-deletes and purges every key/value of `loadtest.perf/main` (an empty `2s.key-values.v1` imported with `--mode replace`, then `kv purge --prefix '' -y`), deletes the two vault secrets (soft delete; purge protection keeps them until the retention ends, harmless as the machines are gone), removes the identity's role assignments and deletes `prod-2s-api-lt`. It prints what is left by design: the organization `loadtest` with its annotations and configurations, because no route deletes an organization (section 9), and the Standard key of the project in the vault (`sform story kv policy` shows its id).

### 7. Running

- **Local dry run:** `python -m venv .venv`, `pip install -r requirements.txt`, the two keys in the environment (read from the vault with `Get-AzKeyVaultSecret -AsPlainText` into variables, never typed), `locust -f locustfile.py --headless -u 2 -r 2 -t 60s --host https://api.2s.42for.net/api` with `SCENARIOS=S1,S2,S3,S4`, then the same with `LOAD_PROFILE=step STEP_SECONDS=10 STEP_STAGES=1,2` for the shape.
- **Order in Azure** (configuration A): baseline, step, spike, soak; then B and D (step only); then S5 with A (always-ready 1) and C (0); back to A. With 1 rps per user the virtual user hours are about 1.7 (baseline, the 10-user minimum of an engine), 15.4 (step), 5.8 (spike) and 10 (soak): about 33 VUH for A and 64 VUH in total.
- **Fallback** when the step shape is ignored: `-Stage 1` … `-Stage 4`, one run each.

### 8. Finding the runs

Every request carries `X-Load-Test: <run id>` and the `User-Agent` `2s-load-test/<run id>`, as the plan asks, but the Functions host doesn't write request headers into Application Insights by default, and the plan adds no code to the API. So the run's time window is the filter: the runs happen at night, when the admin UI and the MCP server are quiet, and the README gives the KQL by window (`requests | where timestamp between (start .. end) | summarize …`, the same for `dependencies`). The headers still mark the traffic for anyone who reads raw logs or adds header logging later. The Sentry uptime monitor and any availability test keep the API warm, so the README pauses them for S5.

### 9. Documents and CI

- `docs/Platform/Deployment/load-test-results-2026-12.md`: the results template (per configuration and profile: rps, p50/p95/p99, errors, Flex instances, RU and 429s, report link; the "good enough" step per configuration; the cost per million requests from Cost Management and the always-ready baseline), filled after the runs.
- `src/Platform/Deployment/README.md`: a row for `load-tests/`; `docs/Platform/Deployment/runbook-azure-production.md`, "The credit period": the link to the load tests and their cleanup.
- `.github/workflows/Platform.Deployment.yml`: PSScriptAnalyzer also on `load-tests/scripts`, and a Python step: `py_compile` of the three scripts and `generate_data.py --check`. `docs/github/workflows.md` and the Deployment row of `CLAUDE.md` follow.
- **Deviation from the plan:** the plan's cleanup deletes the `loadtest` organization, but the API has no route for that. The cleanup removes everything with a credential or a cost (machines, secrets, key/values, the resource, the roles) and leaves the organization with its annotations and configurations, a test organization as decision 10 allows; deleting organizations is a follow-up.
