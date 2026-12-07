# Load Test Results, December 2026

How far the production API of the 2S Platform goes and what its traffic costs, measured once with Azure Load Testing while the free credit paid for it ([424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit)). The plan is [Load Testing of the Production API](specs/2026-11-10%20Load%20Testing%20of%20the%20Production%20API.md); the scripts and how to run them are in [`src/Platform/Deployment/load-tests`](../../../src/Platform/Deployment/load-tests/README.md).

> [!NOTE]
> **Sets A, B and D are done** (6 December 2026): the four profiles of set A, and the step profile with bigger (B) and more (D) instances. S5 (cold start), the optional set E and the cost from Cost Management are still open; their tables keep `—` until they ran.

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
4. **The ceiling is the database in all three.** Consumed throughput at 100 rps was about 1,000 RU/s in every set, with normalized consumption at 100 % from 25 rps. Only more Cosmos DB throughput, or fewer RU per request, moves it (set E measures the first).

## Set F: a first run at an eighth of the load

Set F is 2048 MB instances, at most 40 of them, with Cosmos DB's autoscale maximum raised to 10,000 RU/s (not in the plan of 10 November; README, "Set F"). Its first run of the `step-highest` profile (25 → 1600 rps in seven 5-minute stages, 8 engines, 2 requests a second per user) sent **only an eighth of each stage**: the profile divided its users by the 8 engines (`ENGINE_INSTANCES=8`), and Azure Load Testing spreads them over the engines itself, so they were divided twice. It sent 118,654 requests of the 955,500 planned; the users peaked at 100 and the load at about 200 rps. Fixed in the profile afterwards ([#257](https://github.com/akobr/mono.me/pull/257)); the run is still a clean measurement of 2048 MB instances with an unthrottled database up to 200 rps.

| Run | Window (UTC) | Requests | Throughput | Errors | p50 / p95 (ms) | Virtual user hours | Criteria |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [`step-highest-f-20261206-1710`](https://portal.azure.com/#blade/Microsoft_Azure_CloudNativeTesting/TestRunReport.ReactView//resourceId/%2fsubscriptions%2f1b947c30-7654-46e9-ab7b-cc0dc14707ee%2fresourcegroups%2fprod-2s-eusec-rg%2fproviders%2fmicrosoft.loadtestservice%2floadtests%2fprod-2s-api-lt/testId/2s-api-step-highest/testRunId/step-highest-f-20261206-1710) | 2026-12-06 17:13–17:48 | 118,654 | 56.4 rps (35 min) | **0 %** | 19 / 160 | 47.2 | passed |

Per stage, in 5-minute windows aligned to the stages (the client p95 from the report's clock-aligned buckets, approximate):

| Stage (planned → sent) | p95 (ms) | Consumed RU/s | Normalized RU (max) | Cosmos DB 429s | Flex instances (max) |
| --- | --- | --- | --- | --- | --- |
| 25 → about 4 rps | 86 | 33 | 3 % | 0 | 1 |
| 50 → about 6 rps | 87 | 71 | 3 % | 0 | 2 |
| 100 → about 12 rps | 87 | 131 | 4 % | 0 | 1 |
| 200 → about 25 rps | 169 | 228 | 12 % | 0 | 1 |
| 400 → about 50 rps | 156 | 482 | 12 % | 0 | 1 |
| 800 → about 100 rps | 171 | 987 | 20 % | 0 | 1 |
| 1600 → about 200 rps | 125–200 | 1,992 | 54 % | 0 | 1 |

Per request over the whole run (p50 / p95 in ms): `S2_configuration_resolved` 19 / 89, `S3_annotation_get` 14 / 71, `S3_annotation_list` 113 / 310, `S3_descendants` 35 / 123, `S4_annotation_put` 29 / 104.

### What the run shows

1. **Without the database's brake, the API holds 200 rps easily.** p95 stayed between 87 and 200 ms at every stage, with no error and no throttling, on **one** 2048 MB instance: Flex never needed a second one (one for a moment at the second stage). Where sets A, B and D degraded to p95 of 2–3 s at 100 rps, set F answered 200 rps with p95 under 200 ms.
2. **The traffic costs about 10 RU a request**, the same as measured before: about 2,000 RU/s at 200 rps, 1,000 RU/s at 100 rps. So the 1000 RU/s of the free tier carry at most about 100 rps of this mix, and in practice less: the throttling of sets A, B and D began at about 570 RU/s.
3. **The early throttling of the free tier is its size, not a hot partition.** With a maximum of 10,000 RU/s the busiest partition range was at 12 % at 50 rps and 54 % at 200 rps; at 1000 RU/s the same range was at 100 % from 25 rps. One physical partition takes all the traffic, and the normalized consumption is its share of the maximum, so it scales with the maximum. Autoscale at 10,000 RU/s leaves headroom for about 500 rps of this mix (54 % at 200 rps) before the partition reaches 100 %.
4. **2048 MB is fast at every load measured.** The medians (S2 19 ms, a single annotation 14 ms) are lower still than set B's (37 and 23 ms), because no request waited for a throttled database. The annotation list remains the slowest request (p95 310 ms).
5. **The API's own limit is not reached yet.** One instance at 200 rps neither slowed down nor scaled out, so Flex's scale-out and the API's limit stay open for the corrected run, which goes up to 1600 rps.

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
| B | **50 rps** of the mixed load (p95 about 190 ms, no `429`) | Cosmos DB throughput at 100 rps; faster requests delay the throttling |
| D | 25 rps, as A | Cosmos DB throughput; Flex never added instances |
| F (first run, an eighth of the load) | at least 200 rps (the highest load sent; p95 under 200 ms, no error) | not reached: one 2048 MB instance and 54 % of 10,000 RU/s at 200 rps |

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

- Production in its free-tier sizing (set A) serves about **25 requests a second** of mixed traffic, or about **90 configuration reads a second**, with p95 under 500 ms. Beyond that, latency grows to seconds; requests still succeed.
- The ceiling is **Cosmos DB throughput** in every set: about 1,000 RU/s at 100 rps of the mix, with a hot partition range at 100 % from 25 rps. Neither bigger nor more Flex instances move it.
- **Instance size matters below the ceiling.** 2048 MB instances (set B) answer 3–4 times faster at low load and keep p95 under 200 ms up to 50 rps, which doubles the good-enough load to **50 rps**. The 512 MB instance is CPU- and memory-bound (a working set of about 600 MB).
- **More instances (set D) don't help** today: Flex never scaled out, because one instance never reached its concurrency limit while the database set the pace.
- The cost decides between A and B: a 2048 MB instance costs four times as much per second, both for the always-ready instance (billed all the time) and for executions, but it also finishes each request 3–4 times sooner, so the execution cost per request is roughly the same; the always-ready baseline is the difference. Cost Management fills the cost table, then a recommendation follows.
- The levers, in order: find the hot partition range and cut the per-request reads behind it (caching the access and machine lookups); make the annotation list cheaper; consider 2048 MB instances for latency (Flex offers 512, 2048 and 4096 MB); and raise the Cosmos DB throughput above the free tier when traffic needs it (set E measures what it takes).
- **With Cosmos DB unthrottled (set F), one 2048 MB instance served 200 rps with p95 under 200 ms and no error**, using about 2,000 RU/s (10 RU a request) and 54 % of a 10,000 RU/s maximum. The free tier's 1000 RU/s is therefore the whole explanation of the limits of sets A, B and D; the API itself has headroom well beyond them. The corrected run of set F measures where its own limit and Flex's scale-out start.
