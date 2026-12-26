# Make the volume trigger run crumbs for new entities

Issue [424-196](https://linear.app/424fun/issue/424-196/make-the-volume-trigger-run-crumbs-for-new-entities), road map 1.0: "polish solution for Orleans". It is step 5 of milestone 3 in [planning.md](../planning.md), and the last of the three triggers that block 424-201 (host-neutral abstractions).

## Problem

A crumb with `[VolumeAction]` never runs in an application, because nothing starts the polling. Once it is started by hand, it has more defects:

- Each poll starts the crumbs for **every** matching blob again, because nothing records what was handled.
- A trigger without a `PathFilter` fails with a `NullReferenceException`.
- Each poll lists the whole container once per trigger, in a single call to the grain, and keeps a task for each blob in memory.

## Decisions from the issue

| Question | Answer |
|---|---|
| How are entities tracked? | It is specific to each implementation. For blobs, by monitoring the storage: "Storage Logs & Polling" |
| Does a changed entity start the crumbs? | "By default only a new one, this can be controlled by `IsSingleAndSynchronized`" |
| What happens when a crumb fails? | "It should work same as `TimeAction`": it is important to start the crumb, and the crumb itself handles its failures, for example through a queue |

This plan reads them as follows. All three points need a look from the owner:

1. **Polling only, without the logs.** The logs of a storage account are "best effort", can come up to an hour late, are off by default, and Azurite has none. Polling has to find everything without them, and with an interval of ten minutes they would not make it faster. Azure Functions has both, and switches the logs on in the account of its user.
2. **A crumb with `[Crumb(IsSingleAndSynchronized = true)]` also starts for a changed entity.** Every other crumb starts only for a new one.
3. **The trigger only starts its crumbs.** It does not wait for them, does not learn of their failures and does not run them again. A start is not durable in Crumble: a crumb that waits for its turn is lost when its silo crashes, or when the last silo stops. For the trigger its blob is done by then. The limits below say how much that can be.

## Current State

From the code at `9038203f9` and the sources of Orleans 10.4.2.

| What | Where in `src/Crumble/` |
|---|---|
| Nothing calls the startup grain, and there is no `AddVolumeActions()` | `Actions.Volume.AzureStorageBlobs.Orleans/src/VolumeActionPoolingStartupGrain.cs` |
| Each start of a silo would register the reminder again and so move its next tick. With a due time of zero the first tick comes one whole period later | `VolumeActionPoolingGrain.cs:80` |
| `NormalizeFilter` gets `null` when the trigger has no filter | `VolumeActionPoolingGrain.cs:130` |
| Each poll lists the volume once for each trigger, from the beginning, and starts the crumbs of all blobs that match | `VolumeActionPoolingGrain.cs:127` |
| The tasks of the crumbs are forgotten: a failure is never seen | `VolumeActionPoolingGrain.cs:148` |
| The result of the matcher depends on the current directory of the process and on the operating system. With `/` as the current directory, as in many containers, a name such as `..` throws | `VolumeActionPoolingGrain.cs:143` |
| `crumble.actions` has the path of the blob as a tag, so each blob is a time series of its own | `VolumeActionPoolingGrain.cs:187` |
| A volume without a crumb on the silo of the grain loses its reminder at once. During a rolling update that can be a silo that does not know the volume **yet** | `VolumeActionPoolingGrain.cs:96` |
| The delegate of the trigger calls the crumb and waits for it, with the response timeout of Orleans | `SourceGenerator.Orleans/src/Emit/CrumbAssemblyEmitter.cs:213` |

### What Azure tells about a blob

Checked with the documentation, with recordings of the real service in the repository of the Azure SDK, with anonymous listings of public containers, and with Azurite 3.35.0.

| Event | `Creation-Time` | `Last-Modified` |
|---|---|---|
| A new blob, in one piece or in blocks | the commit | the commit |
| The content is overwritten | kept | now |
| Metadata or properties are set | kept | now |
| Tier, tags or lease | kept | kept |
| Deleted and created again | now | now |
| **Overwritten, in an account with blob versioning** | **now** | now |
| Renamed in an account with a hierarchical namespace, or undeleted | kept | kept |

- A listing is strongly consistent: it has every blob that was committed before it. It comes in the order of the names, at most 5,000 in a page, with a token for the next page. The token is a position between the names, and no expiry is documented.
- Times are whole seconds. The clocks of the servers behind one account differ by up to a second.
- Azurite differs in two ways. An upload in one piece over an existing blob gives it a new `Creation-Time`, and a blob in blocks gets the time of its first block, although it is listed only after the commit.

## Proposed Changes

### 1. What a sweep starts

A **sweep** is one pass over the volume. It has a time span, and spans follow each other without a gap:

```text
span of a sweep = [ end of the last sweep , time of the storage at the start of this one − settling time )
```

| Crumb | It starts for a blob when |
|---|---|
| Default | its `Creation-Time` is in the span |
| `IsSingleAndSynchronized` | its `Last-Modified` is in the span. For a new blob it is never before the `Creation-Time`, so this finds new and changed ones |

Because the end of the span is fixed when the sweep starts, it does not matter how long the sweep takes and where in the names a new blob appears. One that the sweep has already passed is in the span of the next one. So each new blob is in exactly one span, and **no record per blob is needed**: the state of a volume is as small for ten million blobs as for ten.

- **The time of the storage** is the `Date` header of the first page. The clock of the silo does not count, except at the first start.
- **The settling time** is a setting, `VolumePoolingSettings.SettlingTime`, 30 seconds by default. A blob that is younger waits for the next sweep. It covers the differences between the clocks of the storage and the time that a listing takes on the server, which gives up after 30 seconds. On Azurite it also covers an upload in blocks that is quicker than that.
- **The first start** remembers the current time, rounded down to the second as the times of the storage are. Blobs that were there before are not new and start nothing. A state that got lost counts as a first start, with a warning.
- **An outage** of the cluster only makes the next span longer. What was created in the meantime starts then. This differs from the time trigger on purpose: an occurrence can be too late, a file cannot.
- **An end that is not after the start** happens when the settling time is longer than the interval, or was just raised. The tick then starts nothing and leaves the state as it is, so the end of the last sweep never moves back. When it is even after the time of the storage, the clock of the silo was wrong at the first start. That is a warning, and the end of the last sweep becomes the end of this span.
- A crumb whose triggers match a blob twice starts once.
- A blob that stands for a folder (metadata `hdi_isfolder`, which accounts with a hierarchical namespace list next to the files) is skipped.

### 2. The polling grain

One grain for each volume in the cluster, `VolumePooling:{volume key}`, with a reminder every `PoolingInterval` (10 minutes by default, 1 minute at least). It works page by page:

1. **The reminder** starts a grain timer and returns. When a sweep is still running, it does nothing.
2. **The timer** handles one page: list it, start the crumbs, store the position. Then it calls itself again until the volume ends. Other calls to the grain get their turn between two pages.
3. **The position** is in the grain state: the end of the last sweep, and for a sweep that runs the end of its span, the prefixes that are left (section 3) and the token of the next page. After a restart of the silo the next tick goes on from there.

```csharp
internal sealed record VolumeActionPoolingState(DateTimeOffset? SweptUntil, VolumeSweep? Sweep = null);

internal sealed record VolumeSweep(DateTimeOffset Until, string[] Prefixes, string? ContinuationToken);
```

The old state is not read. No application can have one, because nothing started the grain.

Why a timer and not a loop in the reminder: a sweep over a million blobs has 200 pages and takes minutes. A tick that runs longer than the response timeout is logged as failed, and all calls to the grain would wait for its end. A task that nobody waits for would lose the grain under it, because Orleans takes it for idle.

**A start twice is better than a start that is lost.** So the position is stored after the crumbs of the page have started, and only a stored position lets the sweep go on: when a write fails, the timer stops, and the next tick writes the same position before it lists the next page. At most one page can then start twice, however long the storage of the grain is away.

| What happens | Result |
|---|---|
| A silo stops while it lists a page | The listing is cancelled. The next tick lists the page again, on another silo or after the restart. Nothing starts twice |
| A silo stops while it starts the crumbs of a page, which takes about 0.2 seconds for 5,000 | The page is given up without a position. Its crumbs that have started start again |
| The silo of the grain crashes | The crumbs of at most one page start a second time |
| The storage of the grain fails, and the silo ends before it works again | The same |

In each of these cases, starts that still wait for their turn on that silo are another matter, see the limits.

The page learns of the stop from `IHostApplicationLifetime.ApplicationStopping`. It looks at it before each start, and when a start fails: the last silo of a cluster can still write a position when it can no longer start crumbs. Without the token a storage that hangs would take the whole shutdown from all other grains of the silo. For the same reason a listing is limited to one minute, because the client of Azure would try a server that hangs for ten.

What can go wrong with a page:

| Problem | What happens |
|---|---|
| The container does not exist, the storage cannot be reached or does not answer | A warning. The next tick tries the same page again. The start of the span stays, so nothing is missed |
| The storage refuses the token (status 400) | A warning. The next tick begins the sweep again, from the same start of the span. Crumbs of pages that were done start again |
| A crumb cannot be started | An error with the path and the key of the crumb, an error on the span, a failure in the metric. The others go on, and nothing tries it again. The same as in the time trigger |
| Another activation has written the state | The grain is deactivated, as Orleans does it for an `InconsistentStateException`, and the next tick goes on from what is stored |

### 3. Listing less

The literal beginning of a filter, such as `invoices/2026/` in `invoices/2026/**/*.pdf`, is given to Azure as a prefix. All triggers of a volume share one sweep: it lists each prefix one after the other, without those that another one already covers. A trigger without a filter makes that the whole volume.

A sweep finishes with the prefixes it began with, also when an update of the application changes them in between. New ones count from the next sweep on. So an update takes nothing from the crumbs that were there before, and a crumb that is new or got a wider filter is complete from the next sweep on.

### 4. The path filter

- **No filter,** an empty one or one of spaces means **every entity**. The matcher is not asked.
- Everything else goes to the `Matcher` of `Microsoft.Extensions.FileSystemGlobbing` as before: `*` is any text without a `/`, `**` any number of folders, and upper and lower case differ. A `/` at the beginning is ignored, and one at the end means everything below.
- The matcher gets each name below a fixed root, `/volume/{name}`. The result no longer depends on the current directory, and no name that a blob can have makes it throw. On Windows it ignores a dot or a space at the end of a name, and never matches a folder or file `NUL`. All other names that were tried give the same result on Windows and Linux.
- A filter with an empty part, `.` or `..` can match nothing sensible. It stops the start of the silo, with a message that names the crumb. So does a volume key that cannot be the name of a container.

### 5. `AddVolumeActions()`

```csharp
builder.Services.AddCrumble().AddCrumbs().AddVolumeActions(settings => settings.PoolingInterval = TimeSpan.FromMinutes(1));
```

- An extension of `IServiceCollection` like the other two. It registers a bootstrap in the lifecycle of the silo. Calling it twice changes nothing.
- The silo needs a `BlobServiceClient` in its services, a default grain storage and a reminder service. Without one of them it does not start. The trigger does not create containers. The key of a volume is the name of its container, and without a key it is `default`.
- The bootstrap checks the volume keys and the filters, and then starts the grain of each volume. `IsPooling` answers while a page runs too, so a silo that joins does not wait for a slow storage.
- The reminder is registered only when there is none, with a first tick after one interval. A changed interval takes effect at the next tick, as in the time trigger.
- A setting that Orleans or the trigger cannot use stops the start: an interval below `ReminderOptions.MinimumReminderPeriod`, or a negative settling time.
- `VolumeActionPoolingStartupGrain` and its interface go. The grain, its interface and its state become internal.

**A silo that does not know the volume** can get the grain too: one of the old version during a rolling update, or one that references the package without `AddVolumeActions()`. A tick there logs a warning and does nothing, and the grain activates without a `BlobServiceClient`, so that a new silo can start next to it. **The reminder and the state stay.** Today's code removes the reminder in this case, and then nothing polls the volume until another silo starts. The price is one warning per interval for a volume that no crumb uses any more. When its crumb comes back, the sweep goes on from the last one, as after an outage.

### 6. Start, do not wait

- The generator writes `IFlowClient.StartCrumbAsync(key, input)` into the delegate of `[VolumeAction]`, as for `[TimeAction]`. Now only a message trigger calls its crumb and waits.
- The trigger has to know whether a crumb is synchronised. `ActionModel` gets `bool IsSingleAndSynchronized { get; init; }`, and the generator sets it for each trigger of such a crumb.

### 7. Telemetry

- The span `crumble.action` has the kind `Producer`, by the rule of 424-478: a trigger that only starts its crumb is a producer. Its tags are `actionType`, `volumeKey`, `blobPath` and `crumbKey`. A start that fails sets the status `Error`.
- The metric `crumble.actions` keeps `outcome`, `actionType` and `volumeKey`. The path goes.
- **One log entry at the end of each sweep:** the volume, the end of its span, and how many blobs were listed, how many of them were new or changed, and how many crumbs started. It shows a sweep that falls behind and a filter that matches nothing. The level is `Information` when a blob was new or changed, else `Debug`.

### 8. The Playground

- Aspire adds the blobs of the storage that is there, and a container `default`. The silos and `Development` get a reference to them.
- The silo calls `AddVolumeActions()` with an interval of one minute and a settling time of five seconds. The crumb `Filed` exists already.
- `Development` gets `POST /dev/files/{path}`, which uploads the body as a blob.
- `Aspire.Azure.Storage.Blobs` 13.6.4 is new in `Directory.Packages.props`.

### 9. Tests

**Unit, `Actions.Volume.AzureStorageBlobs.Orleans/test`,** with a volume in memory that lists as Azure does and has a clock of its own, and ticks and pages that the test runs:

- The span: a blob on each side of its two ends, one that appears before the position of a running sweep, one that was there before the first start, one from an outage. Each starts once over several sweeps, also with a clock of the silo that is wrong by an hour.
- A settling time that is longer than the interval or was raised, and a first start in the future of the storage.
- New and changed, for a default and a synchronised crumb.
- The state after each page, a new grain that goes on from it, a write that fails for several ticks, an empty page with a token.
- A refused token, a missing container, the `AggregateException` of a storage that cannot be reached, and a listing that hangs: the next tick lists the page again.
- A stop during a listing that hangs, between two starts, and with a start that fails.
- Prefixes that an update makes wider and narrower in the middle of a sweep.
- Filters: none, each form of a wildcard, overlapping triggers, wrong ones.
- The span and its kind, the metric without a path, a start that fails, the log entry of a sweep.
- Settings, names, a second start, a changed interval, a silo without the volume and one without the client.

**Generator:** a volume trigger starts its crumb, and a synchronised crumb is marked.

**Cluster, `Runtime.Orleans/testint`:** what is there for the grain (activation, reminder, state through the serializer of the storage), adapted.

**Integration with Azurite, new project `Actions.Volume.AzureStorageBlobs.Orleans/testint`,** two silos set up as an application does it, with an interval of a second, a settling time of two and pages of ten blobs (an internal setting, 5,000 otherwise):

- A new blob starts its crumbs once, also when all silos are stopped and started again. One that is uploaded in between starts too, and one from before the first start does not.
- More blobs than a page holds, uploaded while no silo runs: each starts its crumb once.
- A changed blob starts only the synchronised crumb. Changed means new metadata here, because of the two differences of Azurite named above.
- A container that is created after the silos.
- The only silo stops in the middle of a sweep, and the next one goes on: each blob starts its crumb once. The client of the test holds the second page back until the stop has begun, so that this does not depend on timing.

The project runs in a new job `volumes` of `Crumble.AllTests.yml`, next to `queues`.

**By hand:** the Playground under Aspire with three silos. A new file starts its crumb once, and it goes on after the silo of the grain is killed and after all silos were stopped.

### 10. Documentation

- `docs/Crumble`: `architecture.md`, `planning.md`, `concept.md`.
- `docs/42for.net/crumble`: `overview.md`, `introduction.md` and `events.md`. The example there has the volume key `MyVolume`, which cannot be a container and would stop the silo. It gets a valid one, and the page says what a key can be and what it is without one.
- `docs/github/workflows.md` and `CLAUDE.md`.

## Limits, which the documentation names

- **Starts wait in the memory of one silo,** the one of the grain, until the crumb has its turn. More silos do not make them faster: 10,000 blobs of 100 ms each take 10,000 × 100 ms divided by the processors of that silo, some 45 seconds with 24. A crash loses the ones that still wait, and so does an orderly stop of the last silo. A crumb that only sends a message to a queue keeps this window short, and the message trigger then spreads the work over all silos and tries it again. An application that sets `MaxEnqueuedRequestsHardLimit` of Orleans loses the starts above it.
- **An account with blob versioning** gives an overwritten blob a new `Creation-Time`. There a changed blob counts as new and starts every crumb. A file that is overwritten through the Data Lake API probably does the same.
- **A blob that is moved into the volume with its old times** is not found: a rename in an account with a hierarchical namespace, or an undelete.
- **A blob that is created empty and filled later** starts a default crumb while it can still be empty: an append blob, an asynchronous copy, an upload over SFTP or the Data Lake API, or `OpenWriteAsync` of the SDK. A synchronised crumb starts when it is complete.
- **A blob that keeps changing** starts a synchronised crumb when it comes to rest, and several changes between two sweeps start it once. A crumb that changes its own blob starts itself again.
- **Azurite** takes a blob that is overwritten in one piece as new, and an upload in blocks that takes longer than the settling time is not found.
- **A crumb starts at the latest** one interval and one settling time after the blob was created, and later when a sweep takes longer than an interval. A sweep over a million blobs has 200 calls to the storage.
- **The grain knows only the crumbs of the silo it runs on,** as the scheduler of the time trigger does. So all silos that reference the package call `AddVolumeActions()`, and `AddCrumbs()` for the same libraries.

## Out of scope

- Volumes in other storages, and the contract between triggers and hosts (424-201).
- The kinds of the other spans (424-478).
- Starts that survive a crash, and a limit for those that wait. Both belong to every start of Crumble, not to this trigger, and [planning.md](../planning.md) has the first one as an open decision.
- `IVolumeClientFactory` and the volume client.
- The logs and the change feed of Azure. The package of the change feed has never had a stable version, and it does not work with a hierarchical namespace.

## Alternatives considered

- **A receipt for each blob** (Azure Functions, and the markers of the CodeRabbit plan). It would tell a changed blob from a new one in every account, and start fewer crumbs twice after a crash. The price is a permanent record for each blob and crumb, several calls to the storage for each, and nobody can say when a record may go. The million blobs of a volume would need a million of them before the first new one starts. Azure Functions needs them because it also reads the logs and runs failed work again. This trigger does neither.
- **A span on `Last-Modified` alone.** It is the only time that Azurite sets as expected. It cannot tell a changed blob from a new one, which is the default that the issue asks for.
- **Starting the crumbs for all blobs that exist at the first start** (the CodeRabbit plan, Azure Functions). An application that adds a trigger to a volume of some years would start a crumb for each file in it. Users of Azure Functions have asked since 2017 how to switch that off.
- **Three attempts for a crumb that fails** (the CodeRabbit plan). The issue decides otherwise, and the trigger would have to wait for its crumbs.
- **Four pages of 256 blobs for each tick** (the CodeRabbit plan). A million blobs would take a week at the default interval.
- **Asking for the versions of each new blob,** to tell a changed one in an account with versioning. One more call for each new blob, and a blob that was deleted and created again also has older versions. It can be added later without a change of the state.
- **Storing the position before the crumbs start.** After a crash the blobs of a page would be lost instead of started twice. The issue says that the start is what matters.
- **Finishing the page that runs before the silo stops,** as the message trigger does. That was the first draft. Tried with one silo and a page of 5,000 blobs, 4,736 of them never ran: they waited in a silo that was going down, and the position said that they were done. Giving the page up ran all of them, and 144 of them twice.
- **Removing the reminder and the state of a volume** that has no crumb for a day. Also in the first draft. A new version that runs next to the old one over a weekend would lose its volume, and the silos that know it would not notice.
- **A regular expression made from the filter,** instead of the matcher. Faster and independent of the operating system, but a second definition of what a glob means. The fixed root removes most of the reason for it.
- **A listing for each trigger,** as now. Two triggers without a common prefix cost the same, and all others more.

The CodeRabbit plan attached to the issue was read as a second opinion. Taken from it: no filter means every blob, one start for a crumb with overlapping filters, a listing in bounded pages with a stored position, a new beginning after a refused token, a missing container as a warning, no path in the metric, and the integration project with a volume of more than one page.
