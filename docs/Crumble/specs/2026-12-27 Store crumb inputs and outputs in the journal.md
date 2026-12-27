# Store crumb inputs and outputs in the journal

Issue [424-198](https://linear.app/424fun/issue/424-198/store-crumb-inputs-and-outputs-in-the-journal), road map 1.0. It is steps 2 and 3 of milestone 4 in [planning.md](../planning.md).

## Problem

The public documentation promises a journal that keeps "all input and output models", so that a past run can be examined and replayed. The journal in Azure Tables does not do that:

- it saves the state and the duration of a run, and neither its input nor its output,
- it has columns for the trigger that started the run, but no trigger fills them,
- it needs a table that nothing creates: without it each crumb logs an error, and nothing is recorded, and
- the Playground does not use it, so nobody sees it work.

## Decisions of the owner

From the issue. This plan follows them.

| Question | Answer |
|---|---|
| Is there a size limit? | The full input and output is stored, for example as a blob. There is no limit by default, and the journal can offer a setting for one |
| What about sensitive data? | Everything is stored. The data are the responsibility of the development team |
| On by default, or for each crumb? | For all crumbs, when the full store mode is enabled |
| Is there a replay? | With the full input stored, a replay is only the offer to start the crumb again with the same input |

**The full store mode is a setting that is off by default.** The third answer speaks of a mode that somebody enables, and the second one makes the development team responsible for what is stored. So the team turns it on, and does not find the data of its customers in a second place after a call of `AddTableJournal()`. When it is on, it is on for all crumbs. This is the reading of this plan: `AddTableJournal()` alone records no input and no output, although the issue says "with the journal on". The pull request asks the owner to confirm it.

## Current State

From the code at `df7b49db5`.

| What | Where in `src/Crumble/` |
|---|---|
| The beginning is one new row of the table `Crumbs`. The end reads the row and writes it back with the state and the duration | `Journal.AzureStorageTables/src/TablesJournalClient.cs` |
| The partition is the day when the run started, the row is the id of the execution | `Journal.AzureStorageTables/src/CrumbRecordEntity.cs` |
| The type and the id of the trigger come from the properties `#Crumble.Exec.ActionType` and `#Crumble.Exec.ActionId` of the execution context. No code writes them. The id must be a GUID, and no trigger has one | `TablesJournalClient.cs:13` |
| `AddTableJournal()` has no settings, and nothing runs when the host starts | `Journal.AzureStorageTables/src/EntryPoint.cs` |
| The context of a run has its input and output as `object?`. The input is there from the beginning, the output once the crumb has succeeded | `Runtime.Core/src/Execution/ICrumbInnerExecutionContext.cs`, `SourceGenerator.Orleans/src/Emit/CrumbFileEmitter.cs` |
| A crumb waits for both records. `JournalGuard` gives each 5 seconds. After a record that is slower, or that fails after half a second or more, the journal gets no other one for 10 seconds, from any crumb of the silo | `Runtime.Core/src/Tracing/JournalGuard.cs` |
| The volume trigger puts its volume into a property of the context, which travels along the chain of crumbs. The other triggers put nothing there | `Actions.Volume.AzureStorageBlobs.Orleans/src/VolumeActionPoolingGrain.cs:339` |
| `ICrumbExecutionSetting.Verbosity` exists, and nothing reads it | `Runtime.Core/src/Execution/` |
| The integration tests create the table themselves | `Journal.AzureStorageTables/testint/AzuriteFixture.cs` |

Limits of the services that matter here: a property of a table row has at most 64 KiB, and a row 1 MiB. A message of Orleans has at most 100 MB, so an input or an output between silos is not larger.

## Proposed Changes

### 1. Which trigger started a run

`ActionKeys` in `Runtime.Core` has the names of the two properties, the types of the triggers, and `SetAction(type, id)` for the context, as `VolumeKeys` has it for the volume. Each trigger calls it before it starts its crumb. The id says which event of which source it was, so it is a text and no longer a GUID:

| Trigger | `ActionType` | `ActionId` | Example |
|---|---|---|---|
| Time | `time` | Key of the crumb with the trigger, and the occurrence that was due, in UTC | `Reports.Send/2026-12-27T10:15:00.0000000Z` |
| Message | `message` | Queue and id of the message | `orders/5f1c…` |
| Volume | `volume` | Volume and path of the blob | `documents/in/a.txt` |

- The type is the one that the span and the metric of the trigger already have as `actionType`.
- The properties travel along the chain, as the volume does. So a crumb that is called by another one has the trigger **that started the chain**. A run without a trigger has neither. This is also why the time has the key of its crumb: at a full hour many triggers are due.
- They do not stay in the trigger: each start sets them in an asynchronous flow of its own. The crumbs of one message and the messages of one batch run at the same time, and must not get the id of another.

### 2. Settings

```csharp
builder.Services.AddCrumble().AddCrumbs().AddTableJournal(static settings =>
{
    settings.IsFullStoreEnabled = true;
});
```

| `TableJournalSettings` | Default | Meaning |
|---|---|---|
| `IsFullStoreEnabled` | `false` | Stores the inputs and outputs of all crumbs |
| `MaxPayloadSize` | `null` | The largest input or output that is stored, in bytes of its JSON. Each is measured alone. `null` is no limit of the size. The time is limited, see section 4 |
| `SerializerOptions` | See section 3 | How an input and an output become JSON. The object is already configured. An application changes it and cannot replace it, because other options would drop data without a sign |

A `MaxPayloadSize` below 1 stops the host when it starts. So does the full store mode without a `BlobServiceClient` in the services, with a message that says what is missing.

### 3. Inputs and outputs are blobs

An input and an output is a blob of JSON in the private container `crumble-journal`, in the account of the application's `BlobServiceClient`:

```text
crumble-journal/2026-12-27/0193f8c2-…/input.json
crumble-journal/2026-12-27/0193f8c2-…/output.json
```

The name comes from the keys of the row, so each finds the other. The day groups the blobs for a person. A lifecycle rule of the storage deletes them by their age, with the container as its prefix.

**The row says what happened to each.** It gets `InputState`, `InputType` and `InputSize`, and the same three for the output:

| `CrumbPayloadState` | Meaning |
|---|---|
| `None` | There was none: the crumb has no input or output, the value was `null`, or the run has not completed |
| `NotEnabled` | There was one, and the full store mode was off |
| `Stored` | It is in its blob |
| `TooLarge` | It is larger than `MaxPayloadSize`. Nothing of it is stored, because a part of a JSON document can be neither read nor replayed. The size is in the row. The serializer writes into a stream that keeps no more than the limit and counts the rest |
| `NotSerializable` | It cannot become JSON. The log has the reason |
| `Failed` | The storage did not confirm it in time. The log has the reason. In rare cases the blob is there all the same |

The type is the name of the .NET type, for a person who reads the row.

**JSON with `System.Text.Json`.** It can be read by a person and by any tool, and it is what volumes use.

- The value is written as its own type, not as the type that the crumb declares, because the context does not know that one. So the input itself keeps the properties of a derived class, and somebody who reads it back asks for that class.
- The options start as `JsonSerializerDefaults.Web`. Three additions keep data that the serializer would drop or refuse:
  - Public fields. Without them a tuple is an empty object.
  - The numbers `NaN` and `Infinity`.
  - **A derived object inside the value**, such as an item of a list, is refused when its base has no `[JsonDerivedType]`. The serializer would write it without the members of the derived class. Orleans carries such values, so a crumb works with them, and nobody would notice that the journal has only a part. The state is then `NotSerializable`, and the log names both types.
- Any exception while the JSON is made is `NotSerializable`: the serializer throws several kinds, and a getter can throw every kind.
- An input becomes JSON without reflection (424-440) when the application puts the resolver of a `JsonSerializerContext` in place of the one that is there. It must then know the type of every input and output, also `DateTime`, `MessageModel` and the collections that callers use.
- What JSON does not show is not there: private members, and what an attribute such as `[JsonIgnore]` leaves out. This attribute is also how a team keeps a secret out of the journal.

**When it is taken.** The input becomes JSON before the middleware and the crumb run, because both can change it. The output becomes JSON when the run has completed. A run in the state `Failed` never has an output: not when a middleware failed after the crumb had one, and not when an earlier attempt of a middleware that runs the crumb again had one.

**The upload** has the content type `application/json` and no conditions. With the condition that the blob is new, the SDK fails when it repeats a request whose answer was lost. It sends blocks of 4 MB, 8 at a time, so a small payload is one request, and a large one does not depend on the speed of one connection.

### 4. A payload never costs the record of its run

A large input, or a blob storage that does not answer, must not take the state and the duration away, and must not hold each crumb.

- A payload that fails in any way is an entry in the log and a state in the row. The row is written all the same.
- Uploads have a `JournalGuard` of their own, inside the one of the whole record. It gives a payload half of the time, so the row has the other half: 2.5 seconds with the defaults. After a payload that is too slow, the next ones are not tried for the same `Pause`, and the rows are.
- **Payloads above 1 MB have a second one.** A row always has about the same size, so a slow one means a sick storage. A slow payload can just be large. It must not stop the small ones of all other crumbs of the silo.
- The JSON is made before the guard is asked. So a value that cannot become JSON never starts a pause, and the guard limits only the upload. Nothing limits the time of the serializer, which works on the turn of the crumb.
- When the guard gives a payload up, its upload is cancelled. The SDK would try for about ten minutes and keep the JSON in memory, and the blob could appear although the row says `Failed`.
- `JournalGuard.Timeout` stays the one place for the limits. An application with very large payloads makes it longer, up to infinite, and half of infinite is infinite. This also lengthens the wait for a table that hangs, so it should stay well below the response timeout of Orleans. `MaxPayloadSize` keeps out what is too large for the link.
- The time of the payload counts for the whole record. So a row that fails after a slow payload starts the pause of the rows too, also when it failed at once.

The payload is written first and its row after it, so a row with `Stored` had its blob when it was written. The two are written one after the other: a run with an input and an output waits for four requests.

### 5. The row

| Column | Change |
|---|---|
| `PartitionKey` | The day in the id of the run, was the day of its start |
| `ExecutionStartedUtc` | Date and time, was only the time |
| `ActionId` | A text, was a GUID |
| `ContextKey` | New. The crumb ran under it, and a replay needs it |
| `VolumeKey` | New. The volume that started the chain, or `null`. A path in the input is right only in it |
| `InputState`, `InputType`, `InputSize`, `OutputState`, `OutputType`, `OutputSize` | New, see section 3 |

- **The day of the id.** The id is a GUID of version 7, which has the time when it was made. With this day as the partition, a run is found by its id with one exact read. The day of the start can be another one: a start waits as long as it must behind other runs of a synchronised crumb. For an id of another version it is the day of the start.
- **The beginning stays an insert, and a `409` for it counts as saved.** The id belongs to one run, so the row can only be there from an earlier try of the SDK whose answer was lost. Today such a run stays `Executing` forever. An upsert is no way out: a late first try could overwrite the end.
- **The end changes only its own columns**, with one update that merges. Today it reads the whole row first and writes it back. It is no upsert, which would create half of a row when somebody has deleted it.
- The duration is taken before the output is stored. It still starts when the run starts, so it includes the record of the beginning, as the phase `total` of the metric does.
- All runs of a day are in one partition, as today. It takes about 2,000 writes a second, so one storage account records about 1,000 runs a second for all silos together. This is accepted for 1.0.
- No version of the journal has been published, and none could save a row before 424-190. So there are no old rows to read.

### 6. The table and the container are created on startup

`AddTableJournal()` registers a hosted service that creates the table, and with the full store mode the container, when they are missing.

- It is an `IHostedLifecycleService` and works in `StartingAsync`, before any other service of the host starts. So the table is there before a silo runs its first crumb, wherever `UseOrleans` is called.
- It needs nothing from Orleans, so the journal stays free of it.
- **A failure is a warning in the log, and the host starts** after 30 seconds at most. A journal must never keep crumbs from running, and the table can be there already: an identity without the right to create one is a normal setup.
- Then it tries again every 30 seconds, for 15 minutes. The usual failures of a first deployment last that long: a new role assignment can need 10 minutes, and the name of a deleted table is free after about one. A later success is in the log, and so is the end of the attempts.

### 7. Reading a run

`TablesJournalReader` reads what the journal has written:

```csharp
public Task<CrumbRecordEntity?> FindRunAsync(Guid executionId, CancellationToken cancellationToken = default);

public IAsyncEnumerable<CrumbRecordEntity> GetRunsAsync(DateOnly day, string? crumbKey = null, CancellationToken cancellationToken = default);

public Task<TInput?> ReadInputAsync<TInput>(CrumbRecordEntity run, CancellationToken cancellationToken = default);

public Task<TOutput?> ReadOutputAsync<TOutput>(CrumbRecordEntity run, CancellationToken cancellationToken = default);
```

- **Finding.** `StartCrumbAsync` returns the id of the run, and the log has it for a run that failed. Nobody has it for a run that a trigger started and that ended well, so there is also the list of a day. An id that is not version 7 is an `ArgumentException`.
- **`null` for an id** means that the run has not started yet, that its beginning was not recorded, or that the id is wrong.
- **An input or output that is not there is never a value.** For any other state than `Stored` and `None`, for a blob that was deleted since, and for the output of a run that has not completed, reading is an `InvalidOperationException` that says why. `None` is the default of the type.
- **Neither is one that is only half read.** JSON shows a property with a private setter but cannot set it, so such a model comes back empty without an error. The reader writes what it has read as JSON again, and throws when something of the stored document is missing or different. Additional members are fine: a model can have got new ones since the run. `ReadInputAsync<JsonElement>` gives any document as it is.
- `AddTableJournalReader()` registers the reader alone, for a host that only reads. It creates nothing and needs no `IsFullStoreEnabled`. It takes the `BlobServiceClient` when it reads a payload. `AddTableJournal()` calls it.

**A replay** is then a start with the same input under the same context key and volume. It stays code of the application, because only the application knows the type, and whether it is safe to run the crumb twice:

```csharp
var run = await journal.FindRunAsync(id) ?? throw …;
var input = await journal.ReadInputAsync<Order>(run);

if (run.VolumeKey is not null)
{
    OrleansCrumbExecutionContext.FromRequestContext().Properties[VolumeKeys.PropertyName] = run.VolumeKey;
}

var flow = new OrleansFlowClient(grains, crumbs, CrumbExecutionContextProvider.FromContextKey(run.ContextKey));
await flow.StartCrumbAsync(run.CrumbKey, input);
```

This is for code outside of a crumb. Other flags and properties of the context are not in the journal.

### 8. The Playground

- Aspire gets the tables of its storage emulator, with the package `Aspire.Azure.Data.Tables` for the client.
- The silos call `AddTableJournal()` with the full store mode, and `Development` calls `AddTableJournalReader()`.
- `GET /dev/runs` lists the runs of today, and `GET /dev/runs/{id}` shows one with its input and output.

### 9. Tests

| Project | What |
|---|---|
| `Journal.AzureStorageTables/test` (new, no Docker) | **Settings and start:** a wrong size or a missing client stops the host, a storage that fails or hangs does not, a `403` that later succeeds, a host with only the reader. **JSON:** tuples, `NaN`, derived items with and without `[JsonDerivedType]`, a getter that throws, sizes around the limit. **Guard:** the row is written when a payload is slow, fails or cannot become JSON. A small payload is stored after a large one that was too slow, and one that was given up is cancelled. An infinite timeout. **A lost answer** for the row and the blob |
| `Journal.AzureStorageTables/testint` (Azurite) | The table and the private container are created on startup, also when they exist. Input, output, state, duration, keys and trigger of a run, read back. A payload of several MB. The mode off, without a `BlobServiceClient`. The output of a failed and of a running run. A deleted blob. A run that starts days after its id was made. A model that JSON cannot fill. A silo with crumbs of the generator and the message trigger: a message, its crumb and the crumb that it calls. A replay under another context key and volume than `default` |
| `Actions.*.Orleans/test` | Each trigger sets its type and id, for crumbs that run at the same time too, and nothing stays in the trigger |

The fixture of the integration tests no longer creates the table. The new unit tests run in the job `tests` of `Crumble.AllTests`.

### 10. Documentation

- `docs/Crumble/architecture.md` gets a section for the journal: settings, rights, sensitive data, what is not stored or refused, what a replay does not bring back, the cost (each input and output is one billed write of a blob), how many runs fit, how to find a run in the table, and how to delete old ones.
- `concept.md`, `docs/42for.net/crumble/crumbs.md` (the setting next to the promise of inputs and outputs), `docs/github/workflows.md` and `CLAUDE.md`.
- `planning.md`: both steps are done. The verbosity setting and the open question about sensitive data go, by the decisions of the owner.

## Out of scope

- **A replay by the journal itself.** See section 7.
- **Deleting old runs.** The storage can do it for blobs. Nothing does it for rows of a table.
- **The text of a failure.** The log has it, under the id of the execution.
- **The state `Enqueued`.** It belongs to the decision about durable starts in [planning.md](../planning.md).
- **Packages.** 424-202 makes all packages packable together.

## Alternatives considered

| Alternative | Why not |
|---|---|
| Inputs and outputs in the row of the table | A property has at most 64 KiB, and the owner wants no limit |
| Small ones in the row and large ones in a blob | It saves a request for each small one, but then there are two places to look, to read, to delete and to protect |
| `Verbosity` turns the full store on for each crumb | The owner wants it for all crumbs. It would also need a place where a crumb sets it, and the generator creates the settings of a run |
| The binary format of Orleans | It keeps private members, but nobody can read it without the application, and the journal would depend on Orleans |
| The type that the crumb declares, given to the context by the generator | An input with an abstract base could be read as this base. But without attributes on the base, the members of the derived class would be lost |
| Create the table when the first record fails | It needs a second way through each write. The attempts after the start do the same |
| A setting for the time of a payload | A second limit that must fit to the one of the guard |
| The payload while the crumb runs | The crumb would start earlier, but a silo that crashes would lose the input of exactly the run that somebody wants to examine |

## Second opinion

The issue has a coding plan from CodeRabbit. Only its summary could be read: blobs for full inputs and outputs, the table as the index, storage created on startup, and reading back by the id of the run. This plan agrees with it in all four.
