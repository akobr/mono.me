# CodeRabbit and Grok Reviews of Deleting Organizations, Projects and Views (424-390)

Date: 2026-12-27

## Overview

Pull request #256 implements [2026-12-06 Delete an Organization, a Project or a View with a Restore Window and a Background Purge](../2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md). CodeRabbit left five comments on the rebased branch, and Grok a review of an older commit (`51f71de`) with five important points and nine nits. Each was checked against the code before anything changed. Four of CodeRabbit's comments were real, and two of Grok's points and two of its nits. They are fixed here, two of them with a deviation from the spec. The others are not, for the reasons in section 8.

## What Was Done

### 1. Items are told by their project, not by the partition's prefix alone

Only a legacy project has a dot in its name (new names have none since 2026-10-10). The filter of `DottedSiblings` compared partitions only, and a partition can fit two projects: `web.kv.default` holds the key/value pairs of `web` and has the prefix of a project `web.kv`.

- The purge of `web` therefore left pairs or responsibilities behind next to a project `web.kv` or `web.rst`, as CodeRabbit wrote. The other direction was worse: the purge of `web.kv` removed the pairs of the living `web`.
- The condition is now `c.ProjectName = @ownerProject OR (NOT IS_DEFINED(c.ProjectName) AND NOT STARTSWITH(c.PartitionKey, @siblingN) …)`. Every item names its project but those of `{project}.meta`, `.access` and `.federation`, which are still told by their partition. The purge, the preview, the lookup of a view and the discovery of views share it.
- The two queries of one whole partition follow: the shared certificates and issuers of a project take only items without a `ProjectName`, and the pairs of a view only those with the project's.

### 2. A machine whose project was purged meanwhile is not stored

`CreateMachineAccessAsync` checked the project before it called the identity provider. A provider call longer than the settling time (2 minutes) next to a "Delete now" could end after the purge: the machine was written into a purged project, or into a new one of the same name, and its credential stayed at the provider.

- The state is read again right before the batch, and compared with the first one (`DeletionState.IsSameProjectAs`: the point exists, with the same `Instance` and `CreatedAt`). Otherwise the create fails with `ProjectDeleted` or a `NotFoundException`, and the existing compensation removes the registration.
- Before the batch and not after it: a project deleted after the check is purged at least 2 minutes later, when the document is there.
- A compensation that fails is logged as an error with the id of the credential. It was silent before.

### 3. A legacy view named "views" keeps its data routes

`views` became a reserved name with this feature. The `{view}` of 31 routes refused it, although only a few of them can meet a route of the view lifecycle.

- The last segment of the configuration, template, export and import routes refuses `deletion`, `deletion-preview`, `restore` and `purge` instead (`Constraints.NotViewLifecycle`); no annotation key, type or transfer id is one of these words.
- `{view}` refuses `views` only for the read of one key/value pair and the bulk restore and purge of pairs, where such a word is a valid last segment. For a legacy view `views` these three stay unserved.
- The OpenAPI document does not change.

### 4. `LastError` holds the platform's words only

The Owners of a target read `Progress.LastError`, and it held the text of any exception. A refusal of the vault names the subscription, the vault and the object id of the API's identity.

- An exception of the platform (`StorytellerException`) keeps its message. Everything else becomes the stage and the HTTP status, such as "Deleting the encryption keys failed (HTTP 403).". The exception stays in the log, and the runbook says how to find it.
- **Deviation from the spec**, which kept the type and the message of every exception.

### 5. The lowest budget is 50 RU/s

At 1 RU/s, the wait after one batch (about 1,000 RU) outlasted the slice and the lease, so every run was taken over as crashed. No data was lost, because the loser stops at its first save, but such a purge never ended.

- `Deletion:MaxRequestUnitsPerSecond` takes 50 to 10000, in the API, DbCreator and Bicep. **Deviation from the spec**, which allowed 1.
- The stage `Accounts` renews the lease and checks the slice between two accounts, not only between two pages.

### 6. The delete of an organization evicts the states of its projects

The docs promise that the instance that served a change forgets its copy at once. It removed the copy of the organization only, so a machine of one of its projects was served up to 60 seconds longer. The restore had the same gap. Both now remove the states of every project of the deletion.

### 7. The docs of the deployment

- "Restorable for 14 days" was wrong after "Delete now": the texts now say until the purge starts.
- Before a rollback, a `Failed` job has to finish too, not only a `Purging` one: it has removed part of its target already.
- The Kusto query of the runbook missed every message logged with an exception, the failures among them: these are in the table `exceptions`.
- The costs name the share of the free grant that the minute timer takes: about 43,000 executions and 22,000 GB-s a month with 512 MB instances.

### 8. Not changed

- **`sform … --purge-now` and a deletion of the same name** (CodeRabbit). When the purge was already asked for, there is no prompt, so only milliseconds lie between the read and the request, and the request is a no-op. Skipping it would skip the server's checks: a Reader may read the receipt, and would be told that the purge starts. The window that matters is an open prompt, which the proposed change does not cover. An optional deletion id on the purge routes would; that is a change of the API and both SDKs.
- **A second read per request for users** (Grok 2). It is decision D4: users see a deletion at once, and a cache of a few seconds would break that. The tests pin it.
- **The organization filter of the purge's queries** (Grok 4). `/Organization` is the first level of the partition key: Cosmos DB refuses a document whose value differs from its key, `OrganizationKeys.Key` refuses an empty one, and `OrganizationQueryGuard` fails a query without the filter.
- **The key names with an instance** (Grok 5). `KeyValueScope` has no default for the instance, so a caller that misses it does not compile, and an envelope is opened with the key id stored in it. The change of the SDK is in its README.
- **The nits:**
  - `DeletionHttp` takes the registered `IDeletionProtection` since `f321da725`.
  - `confirm` is the key in lower case, as the spec and the OpenAPI document say; `sform` and the admin UI send it so.
  - `CanRestore` promises the restore window only; that the API still accepts a restore until the purge claims the job is decision D17.
  - The delete of a machine takes no cancellation token, but each call of a provider ends after 100 seconds, the cursor is saved before each delete, and a run that resumes counts a machine once.
  - `Location` is built from the request's address, as in the other routes. No proxy is in front of the API, and no client reads the header.
  - An item without a `PartitionKey` cannot exist in the container, so none is dropped.
  - The batch of one operation answers `404` and `412` as a status with its charge and ETag, instead of as an exception.

### 9. Tests

- Cosmos DB: the purge of each of `web`, `web.kv` and `web.rst` next to the others, of the views `staging` and `meta` next to them, and the preview, the lookup and the discovery in both directions; a machine whose project is deleted, purged or created again while its provider answers; the eviction for an organization; a refusal of the vault in `LastError`; the slice that ends among the accounts.
- Unit: `LastError` per stage, the range of the budget, the dispatch of the routes of a view named `views`.
