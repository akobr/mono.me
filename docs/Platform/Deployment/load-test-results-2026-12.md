# Load Test Results, December 2026

How far the production API of the 2S Platform goes and what its traffic costs, measured once with Azure Load Testing while the free credit paid for it ([424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit)). The plan is [Load Testing of the Production API](specs/2026-11-10%20Load%20Testing%20of%20the%20Production%20API.md); the scripts and how to run them are in [`src/Platform/Deployment/load-tests`](../../../src/Platform/Deployment/load-tests/README.md).

> [!NOTE]
> **Done** (6–7 December 2026): the four profiles of set A, the step profile with bigger (B) and more (D) instances, and two sets outside the plan with Cosmos DB raised to 10,000 RU/s: E (512 MB) and F (2048 MB). S5 (cold start) ran on the evening of 7 December with sets A, C and G, and Cost Management had not posted every charge of the runs yet when this was written (see [Cost](#cost)). The final conclusions and the recommendation are at the end.

## Setup

| | |
| --- | --- |
| Date and window (UTC) | 2026-12-06 01:50 – 2026-12-07 15:20 (set A at night in Europe; the admin UI and the MCP server quiet) |
| Azure Load Testing | `prod-2s-api-lt`, Sweden Central (the same region as the API) |
| Engines | 1 per test for sets A–D, 2 for set E, 8 for set F; Locust 2.x, at most 1 request a second per user (2 in set F) |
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
3. **Throttling starts well below the 1000 RU/s average.** At 50 rps the API consumed about 570 RU/s on average and was throttled already; the normalized consumption (the busiest partition range in its busiest second) was at 100 % from 25 rps, and even during the 10-rps soak without throttling. The traffic is bursty and all of it lands on one physical partition, whose share is the database's maximum. Sets E and F settled the cause: with a maximum of 10,000 RU/s the same partition was at 23–46 % at 25–100 rps. It is the size of the free tier, not a hot partition.
4. **The resolved configuration read (S2) is cheap; the list is expensive.** S2 alone held 90 rps with p95 350 ms at about 5.8 RU a request (the spike), even with Standard secrets decrypted. The mix with annotation lists and descendants costs about 11–12 RU a request; `S3_annotation_list` (the first page of 520 annotations) was the slowest request in every run (p50 300–670 ms).
5. **Good enough for set A: 25 requests a second** of the S2 + S3 + S4 mix (p95 about 420 ms in that stage, no sustained throttling). 50 rps is borderline (p95 about 590 ms, 1,433 throttled operations); 100 rps is beyond the free tier (p95 about 2 s). A configuration-read workload (S2 only) goes to about 90 rps.
6. **Steady load is stable.** The soak held 10 rps for an hour with 0 errors and a flat p95 (about 300 ms over all requests).

## Sets B and D: the step profile

The same step profile as set A (10 → 25 → 50 → 100 rps of S2 + S3 + S4, 5 minutes each, one engine), with the database unchanged at 1000 RU/s.

| Set | Sizing | Run | Window (UTC) | Requests | Throughput | Errors | p50 / p95 / p99 (ms) | Max (ms) |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A | 512 MB, at most 10 | [`step-a-20261206-0741`](https://portal.azure.com/#blade/Microsoft_Azure_CloudNativeTesting/TestRunReport.ReactView//resourceId/%2fsubscriptions%2f1b947c30-7654-46e9-ab7b-cc0dc14707ee%2fresourcegroups%2fprod-2s-eusec-rg%2fproviders%2fmicrosoft.loadtestservice%2floadtests%2fprod-2s-api-lt/testId/2s-api-step/testRunId/step-a-20261206-0741) | 07:42–08:02 | 50,115 | 41.7 rps | 0.18 % | 177 / 1,753 / 3,028 | 7,760 |
| B | **2048 MB**, at most 10 | [`step-b-20261206-0915`](https://portal.azure.com/#blade/Microsoft_Azure_CloudNativeTesting/TestRunReport.ReactView//resourceId/%2fsubscriptions%2f1b947c30-7654-46e9-ab7b-cc0dc14707ee%2fresourcegroups%2fprod-2s-eusec-rg%2fproviders%2fmicrosoft.loadtestservice%2floadtests%2fprod-2s-api-lt/testId/2s-api-step/testRunId/step-b-20261206-0915) | 09:16–09:36 | 49,788 | 41.2 rps | 0.69 % | **47** / 1,836 / 3,170 | 8,820 |
| D | 512 MB, at most **20** | [`step-d-20261206-1120`](https://portal.azure.com/#blade/Microsoft_Azure_CloudNativeTesting/TestRunReport.ReactView//resourceId/%2fsubscriptions%2f1b947c30-7654-46e9-ab7b-cc0dc14707ee%2fresourcegroups%2fprod-2s-eusec-rg%2fproviders%2fmicrosoft.loadtestservice%2floadtests%2fprod-2s-api-lt/testId/2s-api-step/testRunId/step-d-20261206-1120) | 11:20–11:40 | 47,916 | 39.8 rps | 0.87 % | 163 / 2,135 / 3,823 | 15,180 |

All three failed the latency criteria over the whole run (as expected: the 100-rps stage is beyond the database) and passed the 1 % error criterion.

### Per stage

Cosmos DB and Flex from Azure Monitor in 5-minute windows aligned to each run's stages; the client p95 from the reports' 5-minute buckets, which are aligned to the clock, so a stage's p95 is the bucket that covers most of it (approximate).

| Stage | p95 A / B / D (ms) | Cosmos DB 429s A / B / D | Consumed RU/s A / B / D | Normalized RU (max) A / B / D | Flex instances (max) A / B / D |
| --- | --- | --- | --- | --- | --- |
| 10 rps | 530 / **210** / 485 | 0 / 0 / 0 | 101 / 102 / 87 | 71 / 69 / 74 % | 1 / 2 / 2 |
| 25 rps | 417 / **147** / 478 | 15 / **0** / 55 | 283 / 271 / 267 | 100 / 100 / 100 % | 1 / 1 / 1 |
| 50 rps | 590 / **193** / 548 | 1,433 / **0** / 1,060 | 568 / 543 / 532 | 100 / 100 / 100 % | 1 / 1 / 1 |
| 100 rps | ≈ 2,000–2,400 / 2,339–2,391 / 2,740–2,819 | 54,731 / 88,601 / 73,345 | 1,050 / 1,038 / 978 | 100 / 100 / 100 % | 1 / 1 / 1 |

Per request over the whole run (p50 / p95 in ms):

| Request | A (512 MB) | B (2048 MB) | D (512 MB, 20) |
| --- | --- | --- | --- |
| `S2_configuration_resolved` | 159 / 1,639 | **37** / 1,823 | 143 / 2,066 |
| `S3_annotation_get` | 100 / 1,243 | **23** / 1,192 | 92 / 1,355 |
| `S3_annotation_list` | 672 / 2,884 | **231** / 3,034 | 677 / 3,654 |
| `S3_descendants` | 212 / 1,887 | **67** / 2,038 | 228 / 2,422 |
| `S4_annotation_put` | 186 / 1,667 | **57** / 1,890 | 196 / 2,178 |

The Function App's average memory working set was 570–670 MB in all three runs, also on the 512 MB instances.

### What B and D show

1. **Bigger instances are much faster below the database's limit.** With 2048 MB the median of every request fell to a quarter or a third (S2 159 → 37 ms, the list 672 → 231 ms), and the p95 of the 10-, 25- and 50-rps stages stayed around 150–210 ms instead of 420–590 ms. The 512 MB instance is CPU-bound (Flex gives a bigger instance more CPU) and runs above its memory (a working set of about 600 MB), while the work per request on Cosmos DB is the same: the RU per stage are equal in A and B.
2. **Faster instances also throttle less, up to a point.** B had no Cosmos DB `429` at 25 and 50 rps, where A and D had 15–55 and 1,060–1,433: shorter requests hold the database's burst capacity for less time. At 100 rps all three hit the same 1000 RU/s ceiling, and B, sending its requests faster, met even more throttling (88,601) and slightly more errors (0.69 % against 0.18 %).
3. **More instances change nothing.** D never scaled out: one instance (two for a moment at the start) served every stage, as in A, and its results equal A's within the noise of the runs (slightly worse p99 and maximum). Flex adds instances on concurrency, which the database's slowness never raised that far; the maximum of 10 was not the limit.
4. **The ceiling is the database in all three.** Consumed throughput at 100 rps was about 1,000 RU/s in every set, with normalized consumption at 100 % from 25 rps. Only more Cosmos DB throughput, or fewer RU per request, moves it (sets E and F measured the first).

## Sets E and F: Cosmos DB at 10,000 RU/s

Outside the plan of 10 November (README, "Set E" and "Set F"): the database's autoscale maximum and the account's limit raised from 1000 to 10,000 RU/s, the highest maximum from which the database can still return to the free tier (its `minimumThroughput` stayed 1000, and production is back at set A with 1000 RU/s). The two sets differ in the instance size only.

| Set | Sizing | Profile | Run | Window (UTC) | Requests | Throughput | Errors | p50 / p95 / p99 (ms) | Max (ms) | Virtual user hours |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| E | 512 MB, at most 20 | `step-high`: 25 → 400 rps, 2 engines | [`step-high-e-20261207-1454`](https://portal.azure.com/#blade/Microsoft_Azure_CloudNativeTesting/TestRunReport.ReactView//resourceId/%2fsubscriptions%2f1b947c30-7654-46e9-ab7b-cc0dc14707ee%2fresourcegroups%2fprod-2s-eusec-rg%2fproviders%2fmicrosoft.loadtestservice%2floadtests%2fprod-2s-api-lt/testId/2s-api-step-high/testRunId/step-high-e-20261207-1454) | 2026-12-07 14:55–15:20 | 206,180 | 137.1 rps | 1 request | 298 / 1,787 / 2,480 | 14,610 | 64.9 |
| F | **2048 MB**, at most 40 | `step-highest`: 25 → 1600 rps, 8 engines | [`step-highest-f-20261207-1342`](https://portal.azure.com/#blade/Microsoft_Azure_CloudNativeTesting/TestRunReport.ReactView//resourceId/%2fsubscriptions%2f1b947c30-7654-46e9-ab7b-cc0dc14707ee%2fresourcegroups%2fprod-2s-eusec-rg%2fproviders%2fmicrosoft.loadtestservice%2floadtests%2fprod-2s-api-lt/testId/2s-api-step-highest/testRunId/step-highest-f-20261207-1342) | 2026-12-07 13:45–14:20 | 731,372 | 347.0 rps | 0.04 % | 81 / 1,551 / 2,753 | — | 131.3 |

Both failed the latency criteria over the whole run (E from its first stages, F in its overload stage) and passed the error criterion.

**Earlier runs of set F.** The first two runs of `step-highest` (`step-highest-f-20261206-1710` and `step-highest-f-20261207-0757`, 47 virtual user hours each) sent **only an eighth of each stage**: the profile divided its users by the 8 engines, and Azure Load Testing spreads them over the engines itself, so they were divided twice (fixed in [#257](https://github.com/akobr/mono.me/pull/257)). Both reached about 200 rps with 0 errors and p95 160 and 128 ms, which the full run below repeats. A run at 14:31 was cancelled right after its start.

### Per stage

Cosmos DB and Flex from Azure Monitor in 5-minute windows from each run's start; the client p95 from the reports' 5-minute buckets (aligned to the clock, so approximate); the instances are the distinct `cloud_RoleInstance` values of the requests in Application Insights per 5 minutes (a lower bound: see observation 6). "Sent" is the requests a second the run actually sent.

Set E (512 MB):

| Stage | Sent | p95 (ms) | Consumed RU/s | Normalized RU (max) | Cosmos DB 429s | Executions on on-demand instances |
| --- | --- | --- | --- | --- | --- | --- |
| 25 rps | 23 | 500 | 249 | 23 % | 0 | 48 % |
| 50 rps | 49 | 519 | 584 | 30 % | 0 | 79 % |
| 100 rps | 97 | 670 | 1,128 | 46 % | 0 | 77 % |
| 200 rps | 192 | 874 | 2,184 | 61 % | 0 | 80 % |
| 400 rps | **312** | **2,079–2,169** | 3,576 | 74 % | **0** | 85 % |

Set F (2048 MB):

| Stage | Sent | p95 (ms) | Consumed RU/s | Normalized RU (max) | Cosmos DB 429s | Instances seen |
| --- | --- | --- | --- | --- | --- | --- |
| 25 rps | 21 | 130 | 187 | 9 % | 0 | 1 |
| 50 rps | 48 | 111 | 519 | 23 % | 0 | 5 |
| 100 rps | 95 | 129 | 1,058 | 25 % | 0 | 4 |
| 200 rps | 190 | 208 | 2,075 | 40 % | 0 | 6 |
| 400 rps | 379 | 195 | 4,116 | 91 % | 0 | 15 |
| 800 rps | **749** | **399** | 7,984 | 100 % | **0** | at least 15 |
| 1600 rps | **873** | 2,232–2,311 | 10,948 | 100 % | **502,673** | (telemetry capped) |

### Per request (p50 / p95 / p99 in ms, whole run)

| Request | E (512 MB) | F (2048 MB) |
| --- | --- | --- |
| `S2_configuration_resolved` | 282 / 1,600 / 1,987 | 78 / 1,530 / 2,545 |
| `S3_annotation_get` | 198 / 1,490 / 1,880 | 46 / 1,020 / 1,814 |
| `S3_annotation_list` | 1,081 / 2,628 / 3,090 | 374 / 2,686 / 3,960 |
| `S3_descendants` | 402 / 1,782 / 2,160 | 119 / 1,794 / 2,854 |
| `S4_annotation_put` | 300 / 1,631 / 2,020 | 96 / 1,836 / 3,540 (0.71 % errors, the most of any request, almost all in the overload stage) |

F's p95 and p99 over the whole run are dominated by its overload stage; per stage they stayed under 400 ms up to 800 rps.

### p95 at the same load in every set (ms)

| Load | A: 512 MB, 1000 RU/s | B: 2048 MB, 1000 RU/s | E: 512 MB, 10,000 RU/s | F: 2048 MB, 10,000 RU/s |
| --- | --- | --- | --- | --- |
| 25 rps | 417 | 147 | 500 | 130 |
| 50 rps | 590 | 193 | 519 | 111 |
| 100 rps | ≈ 2,000–2,400 | ≈ 2,340–2,390 | 670 | 129 |
| 200 rps | — | — | 874 | 208 |
| 400 rps | — | — | ≈ 2,100 (312 rps reached) | 195 |
| 800 rps | — | — | — | 399 |
| 1600 rps | — | — | — | ≈ 2,250 (873 rps reached) |

### What E and F show

1. **With the database out of the way, the 512 MB instance is the limit.** Set E stalled at about 310 rps with p95 over 2 s while Cosmos DB was at 74 % with no throttling. Its latency was high from the first stage (p95 500 ms at 25 rps), so most of set A's latency at low load was the instance, not the database.
2. **Scaling out doesn't compensate for small instances.** In set E, 48–85 % of the executions ran on on-demand instances, so Flex did add instances, and the latency still climbed. More 512 MB instances serve more requests, but each request stays 3–4 times slower than on 2048 MB.
3. **2048 MB instances with 10,000 RU/s serve 800 rps with p95 400 ms and no throttling**, scaling out to at least 15 instances from 400 rps (the maximum of 40 was never needed). Beyond that Cosmos DB is the limit again: at the 1600-rps stage the run reached 873 rps, the database consumed slightly more than its maximum (10,948 RU/s, its burst capacity) and throttled 502,673 operations, and p95 rose to about 2.3 s. Errors stayed at 0.04 %, mostly failed writes.
4. **A request of this mix costs 10–11.5 RU in every set** (F: 10.9 at 190 and 380 rps, 10.7 at 750 rps; E: 11.5 at 312 rps). So a database delivers about its RU/s ÷ 11 requests a second at best: about 90 rps at 1000 RU/s (in practice 25–50, as bursts fill the partition first) and about 870 rps at 10,000 RU/s, as measured.
5. **The instance size doesn't change the execution cost per request.** Both sets used 0.054 GB-seconds of Flex execution time per request (E: 11,000 GB-s for 206,180 requests; F: 39,326 GB-s for 731,372 requests): the 2048 MB instance is four times bigger and finishes each request about four times sooner. Only the always-ready instance, billed by its size all the time, costs more.
6. **Telemetry is capped and expensive at load.** The Log Analytics workspace reached its daily cap (1 GB during the credit period) at about 14:12 on 7 December, in the middle of the F run (`OverQuota` until 10:00 the next day): Application Insights holds nothing of the rest of F and of all of E. The workspace took about 0.95–1.33 GB a day during the tests, about **5 KB of logs per API request** (traces 45 %, the Cosmos DB data-plane logs of the paid-services trial 25 %, requests 17 %, dependencies 8 %), unsampled (correction of 27 December: the traces and the dependencies were sampled above 5 items a second and process; the requests were not). [424-400](https://linear.app/424fun/issue/424-400/cut-the-apis-telemetry-from-about-66-kb-to-under-1-kb-per-request-log) has cut the volume since: [telemetry](../Storyteller/telemetry.md#the-volume). The Function App's *Automatic Scaling Instance Count* showed 1 throughout every run: on Flex Consumption it doesn't count the on-demand instances; the execution metrics and `cloud_RoleInstance` do.

## S5: cold start

`coldstart.py` on 7 December, against 512 MB instances (A, C) and 2048 MB instances (G): 5 cycles a set, each a resolved configuration read (`S2`, with Standard secrets) after 20 minutes without a request of the script, then a warm read right after it. "Client" is the time measured on the caller's machine (from home, over the internet, a new TLS connection after the wait); "server" is the request's duration in Application Insights. The instance and its start come from Application Insights (`cloud_RoleInstance`, the host's "Host started" trace).

| Set | Cycle | Cold, client (ms) | Cold, server (ms) | Warm, client (ms) | Instance of the cold request |
| --- | --- | --- | --- | --- | --- |
| A (always-ready 1), 18:55–20:15 UTC | 1 | 5,141 | 4,679 | 304 | the always-ready instance, its first request of this kind since the sizing change |
| | 2 | 1,586 | 1,209 | 182 | the same, warm |
| | 3 | 765 | 397 | 199 | the same |
| | 4 | 770 | 373 | 109 | the same |
| | 5 | 759 | 357 | 300 | the same |
| C (always-ready 0), 20:48–22:08 UTC | 1 | 4,779 | 2,585 | 61 | **new**, host started 2 s after the request was sent |
| | 2 | 4,987 | 2,799 | 87 | **new** |
| | 3 | 3,358 | 2,852 | 301 | started 2 minutes earlier by another caller (not a cold start of the instance) |
| | 4 | 4,976 | 2,769 | 63 | **new** |
| | 5 | 5,255 | 3,001 | 61 | **new** |
| G (2048 MB, always-ready 0), 22:50–00:10 UTC | 1 | 5,140 | 2,916 | 60 | **new**, host started 0.9 s after the request reached the app |
| | 2 | 5,044 | 2,835 | 60 | **new** |
| | 3 | 5,186 | 2,892 | 64 | **new** |
| | 4 | 4,911 | 2,599 | 67 | **new** |
| | 5 | 5,160 | 2,689 | 69 | **new** |

| Set | Median cold, client | Median warm, client |
| --- | --- | --- |
| A (always-ready 1), cycles 2–5 | **0.77 s** | 191 ms |
| C (always-ready 0), the four new instances | **5.0 s** | 62 ms |
| G (2048 MB, always-ready 0), five new instances | **5.1 s** | 64 ms |

### What S5 shows

1. **Without an always-ready instance, the first request after a few idle minutes takes about 5 seconds** at 512 MB (4.8–5.3 s, four cold starts, each proven by a new instance whose host started with the request). About 2 s pass before the request reaches the app (the platform allocates an instance and starts the worker); the host itself starts in about 0.2 s; the first request on the fresh instance then takes 2.6–3.0 s (.NET compiling the code, the first Cosmos DB and Key Vault connections, empty caches).
2. **With one always-ready instance, the same request takes about 0.8 s**: all ten requests of set A went to the always-ready instance, no instance started for them. About 0.4 s of it is the API (caches expired during the wait), about 0.4 s a new connection from the caller. Only the first request after the sizing change took 5.1 s, the warm-up of the code paths on a fresh instance, once after every deployment or restart.
3. **Flex releases idle instances within minutes.** Requests of the token exchange (`PostUserToken`, the MCP server's or `sform`'s), which arrived during set C, often got a new instance only 3–5 minutes after the previous one; one of them warmed the instance of cycle 3 two minutes before its request, which is why cycle 3 is left out. Twenty idle minutes are far more than a cold start needs.
4. **The timer functions don't warm the API.** `KeyValueProtectionTimer` (:15) and `PurgeViewTransfers` (:17) started instances of their own every hour and never the one that answered requests.
5. **Warm requests were faster on the fresh instances** (33–61 ms server time in set C) than on the long-lived always-ready one (87–281 ms in set A), which had served the load tests before; not investigated.
6. **2048 MB instances don't shorten the cold start** (set G): 4.9–5.2 s at the client and 2.6–2.9 s on the server, the same as 512 MB. All five cold requests got a brand-new instance (a `cloud_RoleInstance` seen for the first time, its host started with the request), and no other caller touched those instances before them: the token exchanges and timers in between ran on instances of their own. The first request's time is therefore not bound by the instance's CPU but by start-up work (connections to Cosmos DB and Key Vault, token acquisition, JIT). Warm requests were a bit faster on 2048 MB (31–44 ms server time against 33–61 ms in set C).

## Limits found

"Good enough" at a stage: p95 under 500 ms for S2 and S3 and under 1 s for S4, under 1 % errors, no sustained `429`.

| Set | Highest good-enough stage | What limited it |
| --- | --- | --- |
| A | 25 rps of the mixed load; about 90 rps of configuration reads alone | Cosmos DB throughput: the 1000 RU/s of the free tier, full in bursts from 25 rps |
| B | **50 rps** of the mixed load (p95 about 190 ms, no `429`) | Cosmos DB throughput at 100 rps; faster requests delay the throttling |
| D | 25 rps, as A | Cosmos DB throughput; Flex never added instances |
| E | none strictly (p95 500 ms at 25 rps); under 1 s up to 200 rps | the 512 MB instances: stalled at about 310 rps with the database at 74 % |
| F | **800 rps** (p95 about 400 ms, no `429`) | Cosmos DB at 10,000 RU/s: about 870 rps |

## Cost

**Posted by Cost Management** for 1–7 December (SEK, the billing currency), when this was written. The charges post with a delay of up to a day: the virtual user hours of the last runs (E and the full F), Cosmos DB's hours above 1000 RU/s and the Flex executions of 7 December were not all in yet.

| Resource | Meter | SEK |
| --- | --- | --- |
| `prod-2s-api-lt` | virtual user hours above the included ones | 290.97 |
| `prod-2s-api-fa` | always-ready baseline | 15.66 |
| `prod-2s-api-appi` | availability test (the paid-services trial, 424-245) | 11.41 |
| `prod-2s-api-fa` | always-ready execution time; on-demand and always-ready executions | 4.32 |
| `prod2s42fornetsa`, `prod-2s-42fornet-kv` | storage and vault operations | 2.05 |
| **Total posted** | | **324.4** |

**Azure Load Testing in all:** 354 virtual user hours (A: 32.9; B and D: 31.1; E: 64.9; F: 225.6 in three runs). At the list price of 0.15 USD per virtual user hour above the 50 included, plus the resource's 10 USD a month: about **56 USD** (about 590 SEK). Everything was paid by the free credit.

**Unit prices** (Azure retail prices, Sweden Central, USD):

| Meter | Price |
| --- | --- |
| Flex on-demand execution time | 0.000026 per GB-second; the first 100,000 GB-seconds a month free |
| Flex on-demand executions | 0.40 per million; the first 250,000 a month free |
| Flex always-ready baseline | 0.000004 per GB-second, all the time: **5.18 a month for one 512 MB instance, 20.74 for one 2048 MB** |
| Flex always-ready execution time | 0.000016 per GB-second |
| Cosmos DB throughput | 0.008 per 100 RU/s and hour (autoscale 1.5 times that: 0.012); the free tier covers 1000 RU/s |
| Log Analytics ingestion | 2.99 per GB; the first 5 GB a month free |
| Azure Load Testing | 0.15 per virtual user hour; 10 a month per resource |

**Cost per million requests of the mixed load**, from the measured use (0.054 GB-seconds of Flex execution, 10–11.5 RU and about 5 KB of logs per request), above the free grants:

| Part | Per million requests |
| --- | --- |
| Flex execution time (54,000 GB-seconds), either instance size | 1.40 USD |
| Flex executions | 0.40 USD |
| Cosmos DB, autoscale fully used (11 million RU) | about 0.37 USD; 0.75–1.20 USD at a realistic 30–50 % use of the provisioned maximum; 0 within the free 1000 RU/s |
| Logs (about 5 GB) | about **15 USD** |
| **Total** | **about 2.50–3 USD without logs; about 18 USD with today's logging** |

The free monthly Flex grant (100,000 GB-seconds) covers about 1.8 million requests a month.

## Conclusions

1. **Production in its free-tier sizing (set A: 512 MB, 1000 RU/s) serves about 25 requests a second** of mixed traffic, or about 90 configuration reads a second, with p95 under 500 ms; at 100 rps the p95 is 2–3 s. Requests keep succeeding under overload: in every run the errors stayed under 1 %.
2. **Two limits, one after the other.** At 1000 RU/s the database limits first: a request costs 10–11.5 RU, and the bursts fill the free tier's one partition from 25 rps. Once the database has room (10,000 RU/s), the instance size limits: 512 MB instances stall at about 310 rps, 2048 MB instances serve 800 rps with p95 400 ms and stop at the database again, at about 870 rps.
3. **2048 MB instances are 3–4 times faster at every load and cost the same per request.** Their execution time per request is the same 0.054 GB-seconds as 512 MB, because they finish four times sooner. Only an always-ready instance costs more: 20.74 instead of 5.18 USD a month.
4. **More instances don't make up for small ones.** Flex scales out (to at least 15 instances in set F, most executions on on-demand instances in set E), but more 512 MB instances stay slow, and with 1000 RU/s more instances of any size add nothing (set D).
5. **Logs are the largest cost per request** (about 15 of 18 USD per million requests) and hit the daily cap at load: about 5 KB per request, although the traces and the dependencies were sampled (point 6 of [What E and F show](#what-e-and-f-show)). The cap of 0.15 GB a day after the credit period keeps only about 30,000 requests a day. Since 424-400 it is about 75,000 in bursts like these, with about 1.7 KB per request, and 35,000 to 50,000 spread over the day ([telemetry](../Storyteller/telemetry.md#the-volume)).
6. **A cold start costs about 5 s without an always-ready instance**, at 512 MB and at 2048 MB alike, against about 0.8 s with one (S5). Flex releases idle instances within minutes, so with always-ready 0 nearly every first request after a quiet spell is cold.
7. **The headroom is large for what it costs.** 10,000 RU/s and 2048 MB carry about 800 rps; autoscale bills only the hours above 1000 RU/s, so a sporadic peak costs cents.

## Recommendation

1. **Switch the API to 2048 MB instances** (`functionInstanceMemoryMB = 2048`) when the credit period ends and the always-ready instance goes back to 0. Per request it costs the same and answers 3–4 times faster; with no always-ready instance there is no fixed cost to it. The bigger instance doesn't shorten the cold start (about 5 s at both sizes, S5); if 5 s is too long for the first caller after a quiet spell, keep one always-ready instance (20.74 USD a month at 2048 MB, or 5.18 USD at 512 MB), the only measured way to avoid it. Keep `functionMaximumInstanceCount` at 10 as a cap on the cost, and raise it only for traffic above about 200 rps: set F used 6 instances at 200 rps and at least 15 from 400 rps.
2. **Keep Cosmos DB at the free tier's 1000 RU/s** until real traffic needs more than about 25 rps sustained. Then raise the autoscale maximum, never above 10,000 RU/s without accepting a higher floor (a tenth of the highest maximum ever set): 10,000 RU/s carries about 870 rps and bills only the hours above 1000 RU/s.
3. **Cut the logs before real traffic arrives:** adaptive sampling in Application Insights, fewer traces per request, and switching off the Cosmos DB data-plane logs of the paid-services trial (424-245) with the rest of that trial. Without it the daily cap drops most telemetry at load, and the logs cost more than the API. Done in 424-400, without sampling the requests.
4. **Make each request cheaper on Cosmos DB.** The Cosmos DB data-plane logs of a 15-minute window of set B (25,122 requests) show what a request of the mix costs: 3.35 point reads (1 RU each, 30 % of the RU), 1.09 queries (6 RU on average, 57 % of the RU), each preceded by a query-plan request to the gateway (no RU, but a round trip), and a few writes. The `core` container, with the accounts and access points, took only 141 reads in those 15 minutes: the access checks are cached already. The queries and the annotation list (the slowest request in every run) are where to start; the per-endpoint charges need measuring first.
5. **Monitor Flex by its execution metrics** (`OnDemandFunctionExecutionCount`, `OnDemandFunctionExecutionUnits`) or by `cloud_RoleInstance` in Application Insights: its *Automatic Scaling Instance Count* shows only the always-ready instance.
6. **Deploy the API from GitHub** ([424-395](https://linear.app/424fun/issue/424-395/deploy-apifunctions-to-production-from-github-build-on-main-approve)): production ran a two-week-old build when the tests started, which broke the Standard secrets until it was redeployed by hand.
