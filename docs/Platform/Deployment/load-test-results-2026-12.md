# Load Test Results, December 2026

How far the production API of the 2S Platform goes and what its traffic costs, measured once with Azure Load Testing while the free credit paid for it ([424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit)). The plan is [Load Testing of the Production API](specs/2026-11-10%20Load%20Testing%20of%20the%20Production%20API.md); the scripts and how to run them are in [`src/Platform/Deployment/load-tests`](../../../src/Platform/Deployment/load-tests/README.md).

> [!NOTE]
> **Set A is done** (6 December 2026): the four profiles ran in production. Sets B and D (the step profile with bigger or more instances), S5 (cold start) and the cost from Cost Management are still open; their tables keep `—` until they ran.

## Setup

| | |
| --- | --- |
| Date and window (UTC) | 2026-12-06, 01:50–08:38 (night in Europe; the admin UI and the MCP server quiet) |
| Azure Load Testing | `prod-2s-api-lt`, Sweden Central (the same region as the API) |
| Engines | 1 per test, Locust 2.x (`LocalRunner`), at most 1 request a second per user |
| API | `prod-2s-api-fa`, Flex Consumption, .NET 10 isolated, Sweden Central; redeployed from `main` before the runs (the earlier build couldn't reach Key Vault with its user-assigned identity: [424-395](https://linear.app/424fun/issue/424-395/deploy-apifunctions-to-production-from-github-build-on-main-approve)) |
| Data | Cosmos DB `prod-2s-42fornet-cdb`, database `42.Platform.2S` with shared autoscale throughput up to 1000 RU/s (free tier); the test organization `loadtest` / `perf` / `main`: 520 annotations, 50 configurations, 75 key/value pairs (50 Standard secrets) |
| Callers | API-key machines `loadtest-reader` (with `SecretsRead`, the project delivering secrets without mTLS, so S2 decrypts) and `loadtest-writer` |
| Step shape | honoured by Azure Load Testing: **yes** (the report's users went 10 → 25 → 50 → 100) |

## Set A: production as it runs during the credit period

512 MB instances, 1 always-ready instance, at most 10 instances.

### The runs

| Profile | Run | Window (UTC) | Load | Requests | Throughput | Errors | p50 / p95 / p99 (ms) | Max (ms) | Criteria |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Baseline | [`baseline-a-20261206-0150`](https://portal.azure.com/#blade/Microsoft_Azure_CloudNativeTesting/TestRunReport.ReactView//resourceId/%2fsubscriptions%2f1b947c30-7654-46e9-ab7b-cc0dc14707ee%2fresourcegroups%2fprod-2s-eusec-rg%2fproviders%2fmicrosoft.loadtestservice%2floadtests%2fprod-2s-api-lt/testId/2s-api-baseline/testRunId/baseline-a-20261206-0150) | 01:50–02:00 | 5 users, S1 + S2 + S3 | 2,997 | 5.0 rps | 0 % | 73 / 370 / 570 | 4,400 | passed |
| Soak | [`soak-a-20261206-0211`](https://portal.azure.com/#blade/Microsoft_Azure_CloudNativeTesting/TestRunReport.ReactView//resourceId/%2fsubscriptions%2f1b947c30-7654-46e9-ab7b-cc0dc14707ee%2fresourcegroups%2fprod-2s-eusec-rg%2fproviders%2fmicrosoft.loadtestservice%2floadtests%2fprod-2s-api-lt/testId/2s-api-soak/testRunId/soak-a-20261206-0211) | 02:12–03:12 | 10 users, S2 + S3 | 35,976 | 10.0 rps | 0 % | 24 / 300 / 490 | 4,660 | passed |
| Step | [`step-a-20261206-0741`](https://portal.azure.com/#blade/Microsoft_Azure_CloudNativeTesting/TestRunReport.ReactView//resourceId/%2fsubscriptions%2f1b947c30-7654-46e9-ab7b-cc0dc14707ee%2fresourcegroups%2fprod-2s-eusec-rg%2fproviders%2fmicrosoft.loadtestservice%2floadtests%2fprod-2s-api-lt/testId/2s-api-step/testRunId/step-a-20261206-0741) | 07:42–08:02 | 10 → 25 → 50 → 100 rps, S2 + S3 + S4 | 50,115 | 41.7 rps (target 46.3) | 0.18 % | 177 / 1,753 / 3,028 | 7,760 | **failed** (latency) |
| Spike | [`spike-a-20261206-0833`](https://portal.azure.com/#blade/Microsoft_Azure_CloudNativeTesting/TestRunReport.ReactView//resourceId/%2fsubscriptions%2f1b947c30-7654-46e9-ab7b-cc0dc14707ee%2fresourcegroups%2fprod-2s-eusec-rg%2fproviders%2fmicrosoft.loadtestservice%2floadtests%2fprod-2s-api-lt/testId/2s-api-spike/testRunId/spike-a-20261206-0833) | 08:33–08:37 | 0 → 100 rps in 30 s, held 3 min, S2 only | 19,562 | 90.1 rps | 0.01 % | 101 / 350 / 642 | 5,270 | passed |

A first baseline run (`baseline-a-20261206-0140`) never started: Azure Load Testing prepends lines to the Locust script, so its `from __future__` import was no longer first (`InvalidLocustfile`). Fixed in the script before the runs above.

### Per request (p50 / p95 / p99 in ms)

| Request | Baseline (5 rps) | Soak (10 rps) | Step (whole run) | Spike (90 rps, S2 only) |
| --- | --- | --- | --- | --- |
| `S1_auth_configuration` | 8 / 73 / 144 | — | — | — |
| `S2_configuration_resolved` | 74 / 186 / 370 | 72 / 178 / 299 | 159 / 1,639 / 2,886 | 101 / 350 / 642 |
| `S3_annotation_get` | 74 / 121 / 220 | 14 / 101 / 189 | 100 / 1,243 / 2,221 | — |
| `S3_annotation_list` | 380 / 580 / 870 | 297 / 510 / 790 | 672 / 2,884 / 4,345 | — |
| `S3_descendants` | 174 / 277 / 320 | 88 / 209 / 310 | 212 / 1,887 / 3,230 | — |
| `S4_annotation_put` | — | — | 186 / 1,667 / 2,940 | — |

### Server side

From Azure Monitor over each run's window. "Cosmos DB operations" are the requests the API made to Cosmos DB; "RU per request" divides the consumed request units by the client requests.

| Profile (stage) | Client rps | Cosmos DB operations per request | RU per request | Consumed RU/s (average) | Normalized RU (max) | Cosmos DB 429s | Flex instances (max) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Baseline | 5 | 4.2 | 9.1 | 45 | 61 % | 0 | 1 |
| Soak | 10 | 6.0 | 11.3 | 113 | 100 % | 0 | 2 (first minutes), then 1 |
| Step 10 | ≈ 10 | 6.5 (whole step run) | 12.0 (whole step run) | 101 | 71 % | 0 | 1 |
| Step 25 | ≈ 25 | | | 283 | 100 % | 15 | 1 |
| Step 50 | ≈ 50 | | | 568 | 100 % | 1,433 | 1 |
| Step 100 | ≈ 90 reached | | | 1,050 | 100 % | 54,731 | 1–2 |
| Spike (S2 only) | 90 | 5.0 | 5.8 | ≈ 520 | 100 % | 750 | 1 |

The step stages are the 5-minute buckets from 07:42; the instance counts are the Function App's *Automatic Scaling Instance Count*.

### What the runs show

1. **Cosmos DB is the limit, not Flex.** One 512 MB instance served every profile; a second one appeared only briefly. Cosmos DB's normalized RU consumption was at 100 % from 25 rps of the step mix. It began to throttle at 25 rps (15 × `429`), throttled clearly at 50 rps (1,433) and heavily at 100 rps (54,731, while the average consumption reached the 1000 RU/s of the free tier).
2. **Throttling shows as latency, not errors.** The Cosmos DB client of the API retries `429`s, so the callers saw p95 rise to about 2 s and p99 to 3 s at the top stage, with only 0.18 % errors. The 5 % auto-stop and the script's throttle guard (client-side `429`/`503`) therefore never fired, as expected for this kind of limit.
3. **Throttling starts well below the 1000 RU/s average.** At 50 rps the API consumed about 570 RU/s on average and was throttled already. The normalized consumption (the busiest partition range in its busiest second) was at 100 % from 25 rps, and even during the 10-rps soak without throttling. The shared database's throughput is split across its partition ranges and containers, and the traffic is bursty, so a hot range runs out before the average does. Which range is hot (the `core` container's `access` partition, read by every request's access check, is the first suspect) is to be checked with the per-partition-range metric, and is the first thing to optimize.
4. **The resolved configuration read (S2) is cheap; the list is expensive.** S2 alone held 90 rps with p95 350 ms at about 5.8 RU a request (the spike), even with Standard secrets decrypted. The mix with annotation lists and descendants costs about 11–12 RU a request; `S3_annotation_list` (the first page of 520 annotations) was the slowest request in every run (p50 300–670 ms).
5. **Good enough for set A: 25 requests a second** of the S2 + S3 + S4 mix (p95 about 420 ms in that stage, no sustained throttling). 50 rps is borderline (p95 about 590 ms, 1,433 throttled operations); 100 rps is beyond the free tier (p95 about 2 s). A configuration-read workload (S2 only) goes to about 90 rps.
6. **Steady load is stable.** The soak held 10 rps for an hour with 0 errors and a flat p95 (about 300 ms over all requests).

## Sets B and D: the step profile

| Set | Memory (MB) | Maximum instances | Throughput | p50 / p95 / p99 (ms) | Errors | Cosmos DB 429s | Flex instances (max) | Report |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| B | 2048 | 10 | — | — | — | — | — | — |
| D | 512 | 20 | — | — | — | — | — | — |

Set A shows that one 512 MB instance was never the bottleneck, so B and D are expected to reach the same Cosmos DB ceiling; they are the check of that expectation.

## S5: cold start

| Set | Cycle 1 cold / warm (ms) | 2 | 3 | 4 | 5 | Median cold |
| --- | --- | --- | --- | --- | --- | --- |
| A (always-ready 1) | — | — | — | — | — | — |
| C (always-ready 0) | — | — | — | — | — | — |

## Limits found

"Good enough" at a stage: p95 under 500 ms for S2 and S3 and under 1 s for S4, under 1 % errors, no sustained `429`.

| Set | Highest good-enough stage | What limited it |
| --- | --- | --- |
| A | 25 rps of the mixed load; about 90 rps of configuration reads alone | Cosmos DB throughput (1000 RU/s shared, a hot partition range from 25 rps), not Flex |
| B | — | — |
| D | — | — |

## Cost

From Cost Management, the day after the runs, by resource.

| | Value |
| --- | --- |
| Flex Consumption (executions, GB-seconds, always-ready) | — |
| Cosmos DB | — (free tier: no charge expected while under 1000 RU/s) |
| Log Analytics / Application Insights | — |
| Azure Load Testing (virtual user hours) | — (about 33 virtual user hours for set A) |
| **Cost per million requests, S2** (cost of the window ÷ requests × 1,000,000) | — |
| **Cost per million requests, S3** | — |
| Monthly baseline of one always-ready instance (512 MB) | — |
| Whole experiment | — (stop rule: 30 USD) |

## Conclusions

- Production in its free-tier sizing serves about **25 requests a second** of mixed traffic, or about **90 configuration reads a second**, with p95 under 500 ms. Beyond that, latency grows to seconds; requests still succeed.
- The limit is **Cosmos DB throughput**, and it is hit as a hot partition range before the average reaches 1000 RU/s. More or bigger Flex instances are not expected to move it (sets B and D will confirm).
- The levers, in order: find the hot range and cut the per-request reads behind it (caching the access and machine lookups); make the annotation list cheaper; then, when traffic needs it, raise the Cosmos DB throughput above the free tier.
