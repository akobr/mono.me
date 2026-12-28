# Inputs and outputs in the journal

## Overview

This review covers [the plan](../2026-12-27%20Store%20crumb%20inputs%20and%20outputs%20in%20the%20journal.md) for issue 424-198, delivered in one phase. The journal in Azure Storage now records the event that started each run, and its complete input and output. It creates its table and container when the host starts, and `TablesJournalReader` reads a run back, so its crumb can be started again with the same input. All test projects of Crumble pass.

**Decided by the owner after the implementation:** the full store mode is on by default. The plan had it off, and asked for a confirmation. The reason for the change is that no application has a journal by default. A team adds it with `AddTableJournal()`, and this is its decision to store the data. See section 2.

## What Was Done

### 1. Which event started a run

`EventKeys` in `src/Crumble/Runtime.Core/src/Events/` has the types, the names of the two properties and `SetEvent`. The code that starts crumbs for time, message and volume events calls it before each start.

- **Deviation:** the method takes a source and an id, and not the id alone. It joins the two with a `/`, so the id looks the same for all types of events.
- **Deviation:** the plan calls this an *action* or a *trigger*. While the pull request was open, 424-192 made *event* the one name for it, so the branch was rebased onto that change. What the plan calls `ActionKeys`, `SetAction()`, `ActionType` and `ActionId` is `EventKeys`, `SetEvent()`, `EventType` and `EventId`, also in the table and in the properties of the context. `EventId` is a text, such as `orders/42`, and not the `Guid` that it was before.
- The path of a blob is in `EventId` also without the full store mode. The documentation says so.

### 2. Settings

As planned, in `TableJournalSettings` and its validator, with one change:

- **Deviation:** `IsFullStoreEnabled` is `true` by default, by the decision of the owner. So an application with `AddTableJournal()` alone also needs a `BlobServiceClient`, and without one its host does not start. The message says what is missing and how to store no inputs and outputs. The client must be one without a name, when the application registers it with `AddAzureClients()`.

### 3. Inputs and outputs are blobs

As planned, in `JournalPayloads`, `JournalJson`, `PayloadBuffer` and `JournalStorage`.

- **Deviation:** the check for derived objects is not in `SerializerOptions`. The journal adds it over the whole resolver when it writes. A modifier of the default resolver does not see the types of a `JsonSerializerContext`, so an application with one lost the check without a sign.
- **Addition:** a derived class counts as listed only with a name, as in `[JsonDerivedType(typeof(Circle), "circle")]`, and a fallback to the base class does not count. Otherwise the JSON does not say which class an item had.
- **Addition:** a `null` or a zero is always written, also when `DefaultIgnoreCondition` or `[JsonIgnore(Condition = …)]` leaves it out, and `DictionaryKeyPolicy` is not used. What was left out came back with the default of the model, without an error. What the application leaves out in another way, such as a password, stays out.

### 4. A payload never costs the record of its run

As planned.

- When a request fails and the SDK is still repeating it at the end of the time, the journal knows only the timeout. The SDK does not give the cause of the earlier tries with the cancellation. The documentation names the log of the SDK for it.

### 5. The row

As planned, in `CrumbRecordEntity` and `TablesJournalClient`.

### 6. The table and the container are created on startup

As planned, in `TableJournalBootstrap`.

- **Deviation:** the client, the reader and the bootstrap take the `IServiceProvider` and not a `BlobServiceClient?`. An application can have only a named client, as `AddAzureClients()` with `WithName()` registers it. The services then throw when somebody asks for the one without a name, and a host without the full store mode did not start.

### 7. Reading a run

As planned, in `TablesJournalReader`. Reading is a bit more generous than the plan, because two differences are no loss:

- a set that comes back in another order, as an immutable set of texts does in each process. A `Stack<T>` that is turned around is still refused, and so is an immutable set of a class without `Equals()`, whose order is random,
- a time with another offset that is the same moment. A local `DateTime` has the offset of the host that writes it.

A document that does not fit the type is an `InvalidOperationException` with the cause inside, also when a constructor or a property of the type throws. `ReadInputAsync<JsonElement?>` works too, and gives `null` for a run without an input.

### 8. The Playground

As planned. The silo needs no setting for the full store mode any more. The silo and the web client ran on the local machine with Azurite and a local Redis server: the runs of the time events and the message events were in `/dev/runs` and `/dev/runs/{id}`, with inputs and outputs.

### 9. Tests

| Project | Before | Now |
|---|---|---|
| `Journal.AzureStorageTables/test` | – | 64 |
| `Journal.AzureStorageTables/testint` (Azurite) | 4 | 17 |
| `Events.Time.Orleans/test` | 64 | 65 |
| `Events.Message.AzureStorageQueue.Orleans/test` | 74 | 75 |
| `Events.Volume.AzureStorageBlobs.Orleans/test` | 127 | 127, one of them now also checks the event |

The fixture of the integration tests no longer creates the table. `ClusterTests` runs a silo with message events and two crumbs, and starts a run again with the example of the documentation.

After the rebase onto 424-192, all 863 tests of Crumble passed on the local machine, 62 of them on Azurite in containers.

**The rules were broken one at a time, to see a test fail.** 29 such changes were made in the code of the journal, for example no merge at the end, no second guard, no cancelled upload, no check for lost parts. Two of them only made the tests hang, and two were not noticed. The tests were changed, and now each of the 29 fails a test within seconds.

### 10. Documentation

As planned. `architecture.md` has the new section "The journal".

## Code review

Three rounds, each with independent reviewers and others who tried to refute what they found.

| Round | Findings | Refuted |
|---|---|---|
| 1, the whole change | 26 | 1 |
| 2, the fixes of the first round and the documentation | 13 | 1. The test it was about is better now all the same |
| 3, the full store mode on by default | 3 | 0 |

What was wrong and is fixed, besides the documentation and missing tests:

| Finding | Before the fix |
|---|---|
| A `null`, a zero, the key of a dictionary or the class of an item was different after reading, see section 3 | No error. A run started again would have had another input |
| An application with only a named `BlobServiceClient` | Its host did not start, also without the full store mode |
| The host stops while the table is tried again | `StopAsync` could throw |
| Comparing what was read with what was stored | 13 to 22 seconds for a dictionary with 80,000 entries |
| A `JsonSerializerContext` in the settings | No check for derived objects |
| A set in another order, a local time from another time zone | Refused, although nothing was lost |
| A type that does not fit, or one whose constructor throws | An exception of another type, without the id of the run |
| The example that starts a crumb again | A second start in the same flow got the volume of the first one |
| A host that only reads, without a `BlobServiceClient` | The message advised a setting that does nothing there |
| Only the container cannot be created, for example without the right for blobs | The log said that nothing is recorded, and named only the table. The runs are recorded, without their inputs and outputs |

**Accepted, and documented:**

- A dictionary with local times as keys is refused on a host in another time zone.
- The path of a blob is in the row also without the full store mode.
- The log has only a timeout when the SDK was repeating a failed request.

### Review of PR #294 by CodeRabbit

Each finding was checked against the code first.

| Finding | Verdict |
|---|---|
| The zero of a struct with a constructor of its own was taken from this constructor, so a real zero was still left out | **Right, fixed**, with a test |
| A container that already exists can have public access, and the journal does not change that | **Right, documented** |
| A host with only the reader needs a `BlobServiceClient` to read inputs and outputs | **Right, documented.** Before, only the XML comment said it |
| A host with only the reader needs the same `SerializerOptions` as the journal | **Right, documented**, but only after the second check of this review. A converter that only the journal has can give another value without an error |
| A row in the old format stops the listing of its day | True, but there are none, see section 5 of the plan |
| An input with a property that never returns costs the record, although the text said that nothing does | **Right, documented.** The plan accepts it: nothing limits the time of the serializer |
| `crumbs.md` says that inputs and outputs are stored completely, but a few types cannot be | **Right, the text is changed** |
| The warnings at the start do not always mean nothing when the table and the container exist | **Right, documented.** Only for a missing right they mean nothing |
| Making a large JSON takes a part of the 5 seconds of the record, so the end of the run can be lost | Wrong. The serializer works before the journal waits for the first time, and `JournalGuard` starts to count only then. A test shows it now |
| A list that the setter of its own type sorts is read in the new order, without an error | True and accepted. Such a type can never hold the other order, so nobody could start the crumb with it. The documentation says so |

### Review of PR #294 by Grok

It was written for an earlier state of the pull request, with the full store mode off by default. Each finding was tested with the real classes over a faked storage. None led to a change.

| Finding | Verdict |
|---|---|
| The source of the cancellation is disposed while an upload can still run | Wrong. It is cancelled first, and a cancelled source gives no `ObjectDisposedException` to the SDK. 21 uploads that were given up, of up to 60 MB, had none |
| Making a large JSON uses up the 5 seconds of `JournalGuard` and pauses the journal of the host | Wrong. The time starts after the serializer. With a property that takes 7 seconds, both records and those of other crumbs were saved |
| `TableJournalBootstrap.Dispose()` can fail a try that is on its way | Wrong, for the same reason as the first one. 6,000 rounds at random moments had no error |
| Rows in the old format cannot be read | True, but there are none, see section 5 of the plan |
| A set of objects is refused when their JSON changes | True only for an `ImmutableHashSet<T>` whose class was changed since, or with local times read in another time zone, and only for some values. A difference in the offset of a `DateTimeOffset` is not one. The refusal is safe, and `JsonElement` reads the document |
| The duration does not use the `TimeProvider` | Wrong. The start of a run is from `DateTimeOffset.UtcNow` too, so another clock would make the duration wrong |
| `PayloadBuffer` does not count `WriteByte` | Wrong. A converter never gets the stream, and the serializer does not call it |
| `StopAsync` ignores its token, the reader checks its settings late, two rough edges of the Playground, boxing | True, and without an effect that matters |

### The coding plan of CodeRabbit

The plan was written with only its summary. The whole coding plan came into the issue as a file two minutes after the issue was read, and was noticed only after the implementation. It was then compared with the code. It agrees on blobs for the payloads, the table as the index, no size limit by default, the storage created on startup, a typed reader, and one event for a whole chain of crumbs. Nothing in it led to a change of the code. It differs in these points:

| Coding plan | Here |
|---|---|
| Full store mode off by default | On, decided by the owner |
| Payloads in the format of the Orleans serializer, which also keeps a state that JSON does not show | JSON, as in the plan: a person and any tool can read it. What JSON would lose is `NotSerializable` or refused by the reader, with the exceptions in the documentation |
| A new GUID for each event | The event itself: the queue and the id of the message, the volume and the path, or the crumb and the time |
| An output is stored also when a middleware fails after it | Not stored: the caller did not get it either |
| Rows without the new columns can be read | They cannot. No version of the journal has been published, so there are none, see section 5 of the plan |
| Startup waits 5 seconds, and a later write tries again | 30 seconds at most, then a try every 30 seconds for 15 minutes |
| A test with two hosts that create the storage at the same time | None. `CreateIfNotExistsAsync` of the SDK accepts a table or container that another host has just created |

## Not checked

- **The Playground under Aspire.** Docker Desktop did not answer when the Playground was tried. It builds, also after the rebase.
- **Azure itself.** The rights, the time until a new role works, the prices and the 2,000 writes a second are from the documentation of Azure.
