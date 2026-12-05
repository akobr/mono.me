# Review: Load Test Package for the Production API

## Overview

This review covers the implementation of the spec [Load Test Package for the Production API](../2026-12-05%20Load%20Test%20Package%20for%20the%20Production%20API.md), the files that run the experiment planned in [Load Testing of the Production API](../2026-11-10%20Load%20Testing%20of%20the%20Production%20API.md) ([424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit)). `src/Platform/Deployment/load-tests/` now holds the Locust scenarios S1–S5, the four Azure Load Testing configurations, the generated data set of the test organization `loadtest`, and PowerShell scripts that create the load testing resource, import the data, create the machines and put their keys into the vault, switch the sizing sets, start the runs and clean up. The Python scripts were dry-run locally against a stub of the API (every scenario, the step shape, the throttle guard and S5); nothing was run against production or Azure: the runs, the results and the cleanup (items 8–10 of the issue) are the operator's, before 7 December.

## What Was Done

### 1. Folder

As planned, plus `.gitignore` (`.staging/`, `.state/`, `results/`, `.venv/`, `__pycache__/`). The PowerShell scripts sit in `load-tests/scripts/` with a shared module `LoadTest.Common.psm1`: the production names, the sizing sets A–D, the resource ids, `Assert-LoadTestProject` (refuses any project but `loadtest.perf`), `Select-LoadTestSubscription` and `ConvertTo-PlainText` (strips sform's colours).

### 2. The data set

`generate_data.py` writes `data/` from arithmetic on the indices only: 520 annotations (25 services, 20 write targets, 25 tenants, 50 contexts, 100 usages, 200 executions, 50 units, 50 units of execution), 50 configurations and 75 key/value pairs (25 Public hosts, 50 Standard secrets with `not-a-secret-…` values), in the export's file format (two spaces, LF, final new line). `--check` compares the files with what it would write (CRLF read as LF, so a Windows checkout passes). Units carry `UnitType` and `UnitDefinition` (`message` for `api`, a CRON `time` for `worker`).

Deviation: the configurations are smaller than the spec's estimate, about 2.1 KB per service and 0.7 KB per production execution (the spec said 2.5 and 1 KB), still "a few KB" with their inheritance. `keys.json` uses PascalCase members (`ResolvedKeys`, `AnnotationKeys`, `DescendantKeys`, `WriteKeys`), like the other documents of the platform.

### 3. `locustfile.py`

As specified: four `HttpUser` classes with `constant_throughput(RPS_PER_USER)`, the scenarios not named in `SCENARIOS` made `abstract`, weights from `SCENARIOS`, the request names of the failure criteria, `X-Load-Test` and `User-Agent: 2s-load-test/<run id>` on every request, `Authorization: ApiKey …` from the secret variables, only a `200` counted as success, and a start that refuses missing keys. `PUT` sends the members the runtime type requires (`AnnotationKey`, `Name`, `AnnotationType`, `ProjectName`, `ViewName`) with `Values` `{ run, counter, at }`.

Found in the dry run: Locust collects every `User` class from the module's globals, so the loop variable that marks the classes abstract made `MixedWriteUser` appear twice and Locust refused to start; the loop variable is deleted after the loop.

The throttle guard ended up as "429 or 503 in 90 % of the seconds of the last `THROTTLE_STOP_SECONDS`" instead of every second, so a run at a low rate whose every request is throttled still trips it; it quits the runner from its own greenlet (`gevent.spawn`), not from the user's, and sets the exit code 3. The class is public (`ThrottleGuard`) with an injectable clock.

The step shape exists only with `LOAD_PROFILE=step`; Locust then warns that `LOCUST_USERS`, `LOCUST_SPAWN_RATE` and `LOCUST_RUN_TIME` are ignored, which is expected (the YAML keeps them for Azure Load Testing).

### 4. `coldstart.py`

As specified; the CSV goes to `results/<run id>.csv` with the run id `coldstart-<label>-<yyyyMMdd-HHmm>` (the spec named it `coldstart-<run id>.csv`), and the console lines are written by the same CSV writer, so the `Date` header's comma is quoted. A request that fails records the exception's type as its status.

### 5. Test configurations

As specified, with only the secrets each profile needs (the writer's key only in `step.yaml`). The YAML files parse (checked with PyYAML); the per-request criteria use Azure's documented `- <request name>: p95(response_time_ms) > 500` form. `autoStop` keeps Azure's default (90 % in 60 s) except `step` (5 %). The app component metric names are those of the Azure Monitor reference; the README says how to list the valid ones if a region rejects one.

### 6. Setup scripts

- `New-LoadTestResource.ps1`: region check against the provider's locations, `az load create` with a system-assigned identity and the tags, then Monitoring Reader on the three app components and Key Vault Secrets User on each of the two secrets (scope `<vault>/secrets/<name>`), each only when not assigned already; secrets that don't exist yet are reported, and a second run assigns them. The secret list is read with `az keyvault secret list`, which carries no values.
- `Initialize-LoadTestData.ps1`: the project check through `sform project settings`, both imports, the policy (`--require-mtls false` unless `-WithholdSecrets`), and the machines through `sform account machine create -k ApiKey -r --scope secrets-read` and `-w`. The output is captured, stripped of colours and parsed for `"Id"` and `"AccessKey"`; the key becomes a `SecureString` character by character (no `ConvertTo-SecureString -AsPlainText`, which PSScriptAnalyzer counts as an error) and goes to `Set-AzKeyVaultSecret` with the tags `purpose` and `machine`. `-RecreateMachines` deletes the recorded machines first; `-SkipImport` skips step 2.
- `Set-LoadTestSizing.ps1`: as specified, `ConfirmImpact = 'High'`, the owner variables required, the what-if printed, then the create and the sizing read back from the site.
- `Invoke-LoadTest.ps1`: the parameter is `-LoadProfile`, not `-Profile` (`$PROFILE` is an automatic variable). It also stops when the Function App's sizing differs from `-Set` (`-SkipSizingCheck` overrides), so no report is labelled with the wrong set. The stage fallback passes `LOAD_PROFILE=none` instead of an empty value. It prints the status and stop commands and the start time for the Application Insights window.
- `Remove-LoadTestResources.ps1`: as specified, and it also sets the test project's policy back to `--require-mtls true`; the role assignments are removed before the resource, so none is left orphaned.
- `prod.bicepparam` writes out `functionInstanceMemoryMB = 512` and `functionMaximumInstanceCount = 10` (`az bicep build-params` gives 512, 10 and always-ready 1, as before).
- All scripts pass PSScriptAnalyzer at Warning and Error (without `PSAvoidUsingWriteHost`, as CI) and parse without errors; the module's guard, resource ids and the key parsing were checked locally on a sample of sform's output with the line-number gutter and colours. None was run against Azure.

### 7. Running

The README (`load-tests/README.md`) has the setup order (organization in the admin UI, data and machines, resource), the local dry run, the run table with virtual user hours (about 63 in all; the spike is 5.4, not the spec's 5.8, counting its 30-second ramp), what to look at in the first minute, when to stop, the sizing sets, the fallback for an ignored shape, S5, finding a run, the results and the cleanup. The local dry run against a stub API (outside the repository) gave 8 users ≈ 8.4 requests a second with 0 failures across all six request names, the step shape ramping 2 → 4 users and stopping, the throttle guard stopping a run of only `429`s with exit code 3, the refusal of a missing writer key, and both S5 scenarios.

### 8. Finding the runs

As specified: by the run's time window, with the KQL in the README; the headers mark the traffic but are not logged by the Functions host.

### 9. Documents and CI

- `docs/Platform/Deployment/load-test-results-2026-12.md`: the template, marked as not run yet.
- `src/Platform/Deployment/README.md` (a row for `load-tests/`, and the credit period bullet), the runbook's "The credit period" (the cleanup script and the results), `docs/github/workflows.md` and the Deployment row of `CLAUDE.md`.
- `.github/workflows/Platform.Deployment.yml`: PSScriptAnalyzer over `scripts` and `load-tests/scripts`, and a step that compiles the three Python scripts and runs `generate_data.py --check` with the runner's Python (no Locust needed).
- The deviation of the spec stays: no route deletes an organization, so the cleanup leaves `loadtest` with its annotations and configurations, and the project's Standard key in the vault; a route to delete an organization is a follow-up.

### Not verified

- Whether Azure Load Testing honours Locust's `LoadTestShape` (undocumented; the README's first-minute check and the `-Stage` fallback cover it), and whether every listed server metric exists for a Flex Consumption app in Sweden Central.
- The `az load` commands, the role assignments, the inline overrides of `main.bicep` and the sform commands against production: they follow the CLIs' documentation and the repository's code, and run for the first time in the operator's session.
