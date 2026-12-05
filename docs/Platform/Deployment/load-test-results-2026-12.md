# Load Test Results, December 2026

How far the production API of the 2S Platform goes and what its traffic costs, measured once with Azure Load Testing while the free credit paid for it ([424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit)). The plan is [Load Testing of the Production API](specs/2026-11-10%20Load%20Testing%20of%20the%20Production%20API.md); the scripts and how to run them are in [`src/Platform/Deployment/load-tests`](../../../src/Platform/Deployment/load-tests/README.md).

> [!NOTE]
> **Not run yet.** The tables are the template the runs fill: replace each `—` with the number from the report, and link the report.

## Setup

| | |
| --- | --- |
| Date and window (UTC) | — |
| Azure Load Testing | `prod-2s-api-lt`, region — (Sweden Central, or North Europe: then the engines add a few ms) |
| Engines | 1 per test, Locust (`LocalRunner`), 1 request a second per user |
| API | `prod-2s-api-fa`, Flex Consumption, .NET 10 isolated, Sweden Central |
| Data | Cosmos DB `prod-2s-42fornet-cdb`, 1000 RU/s shared (free tier), the test organization `loadtest` / `perf` / `main`: 520 annotations, 50 configurations, 75 key/value pairs (50 Standard secrets) |
| Callers | API-key machines `loadtest-reader` (with `SecretsRead`, the project delivering secrets without mTLS) and `loadtest-writer` |
| Step shape | honoured by Azure Load Testing: — (yes / no, the stages ran as separate runs) |

## Results per set and profile

Set A is production during the credit period: 512 MB, always-ready 1, at most 10 instances. B: 2048 MB. C: always-ready 0 (S5 only). D: at most 20 instances.

| Set | Profile (stage) | Requests a second | p50 / p95 / p99 (ms) | Errors | Flex instances (max) | RU/s (max normalized) | Cosmos DB 429s | Report |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A | baseline | — | — | — | — | — | — | — |
| A | step 10 | — | — | — | — | — | — | — |
| A | step 25 | — | — | — | — | — | — | — |
| A | step 50 | — | — | — | — | — | — | — |
| A | step 100 | — | — | — | — | — | — | — |
| A | spike | — | — | — | — | — | — | — |
| A | soak | — | — | — | — | — | — | — |
| B | step 10 … 100 | — | — | — | — | — | — | — |
| D | step 10 … 100 | — | — | — | — | — | — | — |

Per scenario, at the highest stage that is good enough:

| Set | `S1_auth_configuration` p95 | `S2_configuration_resolved` p95 | `S3_annotation_get` p95 | `S3_annotation_list` p95 | `S3_descendants` p95 | `S4_annotation_put` p95 |
| --- | --- | --- | --- | --- | --- | --- |
| A | — | — | — | — | — | — |
| B | — | — | — | — | — | — |
| D | — | — | — | — | — | — |

## S5: cold start

| Set | Cycle 1 cold / warm (ms) | 2 | 3 | 4 | 5 | Median cold |
| --- | --- | --- | --- | --- | --- | --- |
| A (always-ready 1) | — | — | — | — | — | — |
| C (always-ready 0) | — | — | — | — | — | — |

## Limits found

"Good enough" at a stage: p95 under 500 ms for S2 and S3 and under 1 s for S4, under 1 % errors, no sustained `429`.

| Set | Highest good-enough stage | What limited it (latency, Flex instances, Cosmos DB RU, errors) |
| --- | --- | --- |
| A | — | — |
| B | — | — |
| D | — | — |

## Cost

From Cost Management, the day of the runs, by resource.

| | Value |
| --- | --- |
| Flex Consumption (executions, GB-seconds, always-ready) | — |
| Cosmos DB | — |
| Log Analytics / Application Insights | — |
| Azure Load Testing (virtual user hours) | — |
| **Cost per million requests, S2** (cost of the window ÷ requests × 1,000,000) | — |
| **Cost per million requests, S3** | — |
| Monthly baseline of one always-ready instance (512 MB) | — |
| Whole experiment | — (stop rule: 30 USD) |

## Conclusions

- —
