# Scalability

<!--@include: ./parts/early-access.md-->

How much traffic can the 2S Platform take? We measured it, on the hosted platform itself, with **1.38 million requests** in December 2026. The short answer: **800 requests a second with a p95 of about 400 ms and no throttling**, errors under 1 % in every run, also while overloaded, and an architecture in which both halves, the API and the database, grow with the load.

## The numbers

<div class="tip custom-block" style="padding-top: 8px">

- **800 requests a second**, sustained for 5 minutes, p95 about 400 ms, without a single throttled database operation: 2048 MB API instances and Cosmos DB at 10,000 RU/s.
- **Configuration reads in 18 ms** (median), **p95 under 90 ms**, at up to 200 requests a second on 2048 MB instances, with secrets decrypted on every read.
- **p95 of 147–193 ms for all requests** at 25–50 requests a second, on the smallest database there is: the free tier of Cosmos DB, 1000 RU/s, with 2048 MB instances.
- **Errors under 1 % in every run.** 0.04 % in the run that pushed the database past its limit, where it throttled half a million of its operations: the platform slows down instead of failing.
- **An hour at a steady 10 requests a second without a single error**, on production's everyday sizing.

</div>

Measured on 6 and 7 December 2026, in 10 test runs. These are measurements, not promises: the hosted platform is in early access and has no SLA yet.

## How we tested

- **The real thing.** The hosted platform in Azure's Sweden Central region: the API on Azure Functions (Flex Consumption) and Cosmos DB, the same deployment everyone signs in to. The load came from [Azure Load Testing](https://learn.microsoft.com/azure/load-testing/overview-what-is-azure-load-testing), in the same region, with [Locust](https://locust.io) scripts.
- **Realistic traffic.** Machines authenticated with API keys, as applications and pipelines are, sent a mix of:
  - resolved configuration reads, with key/value bindings and Standard secrets decrypted on each read (a third of the requests);
  - single annotation reads, lists of annotations and reads of an annotation's descendants;
  - writes of annotations (3 %).
- **Realistic data.** A test organization with 520 annotations in a full hierarchy, 50 configurations of a few KB with inheritance, and 75 key/value pairs, 50 of them secrets.
- **Worst case for the platform.** Every request was a full read. The [libraries](/platform/documentation/) revalidate with an `ETag`, so an unchanged configuration costs a `304` and no evaluation; real clients are lighter than the test.
- **Profiles.** A baseline, an hour-long soak, a spike from 0 to 100 requests a second in 30 seconds, and step profiles that doubled the load every 5 minutes, up to 1600 requests a second, on several sizes of the API and the database.

## Results

### Everyday sizing: the free tier

Production's everyday setup is deliberately small: 512 MB API instances and the free tier of Cosmos DB, 1000 RU/s.

| Load | p95, 512 MB instances | p95, 2048 MB instances |
| --- | --- | --- |
| 10 requests a second, for an hour | 300 ms, without a single error | — |
| 25 requests a second | 417 ms | **147 ms** |
| 50 requests a second | 590 ms | **193 ms** |
| 90 configuration reads a second, reached from 0 in 30 seconds | 350 ms, 0.01 % errors | — |

So the free tier alone serves **25–50 requests a second** of mixed traffic, or about **90 configuration reads a second**. That's millions of requests a day for applications that read their configuration at start and when it changes.

### Scaled up: 10,000 RU/s and 2048 MB instances

With the database raised to 10,000 RU/s and the API on 2048 MB instances, the load doubled every 5 minutes:

| Load sent | p95 | Database throttling | Errors |
| --- | --- | --- | --- |
| 50 requests a second | 111 ms | none | 0 % |
| 100 requests a second | 129 ms | none | 0 % |
| 200 requests a second | 208 ms | none | 0 % |
| 400 requests a second | 195 ms | none | 0 % |
| **800 requests a second** | **399 ms** | **none** | **1 request in 224,620** |
| 1600 requests a second (overload) | about 2.3 s, at 873 served a second | 500,000 operations throttled | 0.04 % |

The API added instances by itself as the load grew, to at least 15 at 400 requests a second. Above about 870 requests a second the database reached its 10,000 RU/s; even then, the platform kept answering. Requests waited longer, but 99.96 % of them succeeded.

## Why it scales

The platform has two parts that carry load, and both scale out on demand.

```mermaid
flowchart LR
  clients([Applications, pipelines, people]) --> api
  subgraph api [API: Azure Functions, Flex Consumption]
    i1[instance] ~~~ i2[instance] ~~~ i3[instance …]
  end
  api --> db
  subgraph db [Cosmos DB]
    p1[(partition)] ~~~ p2[(partition)] ~~~ p3[(partition …)]
  end
```

- **The API is stateless.** Every instance can answer every request, so Azure adds instances as concurrent requests grow and removes them when traffic falls. A Flex Consumption app can run up to 1,000 instances.
- **The database is partitioned by organization.** Every organization's data lives under its own key, and within it under the subtree of each responsibility and subject. Cosmos DB spreads those partitions over as many physical partitions as the throughput needs, so organizations don't compete for one disk.
- **The cost of a request is known.** A request of the test mix costs **10–11 request units** of Cosmos DB. That single number turns the database's throughput into the platform's capacity:

| Cosmos DB throughput | Requests a second of the test mix |
| --- | --- |
| 1,000 RU/s (free tier) | 25–90, measured |
| 10,000 RU/s | 800 with p95 under 400 ms, measured; about 870 at most |
| 100,000 RU/s | about 9,000, projected |
| 1,000,000 RU/s | about 90,000, projected |

::: info Projections
The last two rows are not measured. They follow from the cost of a request measured in every run (10–11 RU), and from the fact that both the API and Cosmos DB scale out horizontally. One limit stays per partition: a single logical partition of Cosmos DB, here the data under one responsibility or one subject of one project, takes up to 10,000 RU/s. That bounds one subtree, not an organization or the platform.
:::

- **Throughput follows traffic.** Cosmos DB's autoscale charges for the throughput an hour actually needed, and the API bills for the time it runs. A quiet platform costs almost nothing; a busy hour costs what it uses.
- **Overload degrades gently.** When the database throttles, the API retries instead of failing the request. Callers see a slower answer, not an error, and the [libraries](/platform/documentation/) keep the last configuration they had if a refresh fails.

## What's next

The test also showed where to make each request cheaper and faster:
- larger API instances: 3–4 times faster at the same cost per request;
- fewer database reads per request;
- a cheaper list of annotations, the slowest request in every run.

They are planned next.
