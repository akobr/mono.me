# Report each crumb run once to the journal and telemetry

Issue [424-190](https://linear.app/424fun/issue/424-190/fix-how-crumb-runs-are-reported-to-the-journal-and-telemetry), road map 1.0: "polish solution for Orleans". It blocks 424-198 (inputs and outputs in the journal).

## Problem

What Crumble says about its runs cannot be trusted:

- The journal can record the end of a crumb before its beginning, and nobody learns when it fails to record anything.
- `crumble.crumbs` and `crumble.actions` count a run twice.
- Two grain call filters look as if they connected the traces of chained crumbs, and do not.

## Current State

From the code at `41b1165e8` and from probes against it (Orleans 10.4.2, Azure.Data.Tables 12.13.0, Azurite 3.35.0).

### Journal

- `src/Crumble/Runtime.Core/src/Tracing/DefaultCrumbTracer.cs:23,40` calls `EnrollBeginningOfCrumb` and `EnrollEndOfCrumb` and drops their tasks, because the methods of `ICrumbTracer` return `void`. The `catch` around them sees only what a journal throws before its first `await`.
- With a journal that needs 100 ms for the beginning and 10 ms for the end, the end was recorded first in every run. When the beginning failed asynchronously, the log had nothing.
- `src/Crumble/Runtime.Orleans/src/Execution/CrumbExecutor.cs:138` sets `context.Exception` only for a failure of the crumb itself. **When a middleware fails, the journal gets no exception and records the run as `Completed`**, although the caller gets the failure.
- **The table journal has never saved anything.** `CrumbRecordEntity.ToTableEntity()` writes `State` as an enum, and the Azure library refuses it on every write: `NotSupportedException: Enum values are only supported for custom model types implementing ITableEntity`. The dropped task hid it. 424-440 found this too and has the fix, one cast, on its list.
- The Azure library retries by default. A write took 14 seconds to fail while the connection was refused, and had not failed after 150 seconds against a server that accepts the connection and never answers. A caller of a crumb gives up after 30 seconds.

### Metrics

| Run | `crumble.crumbs` today |
|---|---|
| Succeeds | `outcome=success` and `component=engine` |
| The crumb fails | `outcome=failure` and `component=engine` |
| A middleware fails or stops the chain before the crumb | Nothing |
| The crumb class, the tracer or the middleware cannot be created | Nothing |

`crumble.actions` has the same extra count, `outcome=engine`, in `TimeActionsSchedulerGrain`, `MessageActionPoolingGrain` and `VolumeActionPoolingGrain`. `MessageActionPoolingGrain.ExecuteReceiver` also counts a success before it deletes the message, so a run whose message cannot be deleted counts as a success and as a failure.

### Traces

- `src/Crumble/Runtime.Orleans/src/Telemetry/TelemetryIncomingGrainCallFilter.cs` extracts a parent and drops it. `TelemetryOutgoingGrainCallFilter.cs` only fills what the first one drops. Both registrations in the Playground are comments.
- The Orleans `AddActivityPropagation()` does connect a chain, **but only when something listens to the activity source `Microsoft.Orleans.Application`**. Without a span of its own, its outgoing filter sends no parent:

| Sources with a listener | Traces of a client that calls a crumb that calls a crumb |
|---|---|
| `42.Crumble` and `Microsoft.Orleans.Application` | One, with each span under the call that caused it |
| `42.Crumble` | Seven: the client's, and one for each of the three spans of each crumb |

- `AddCrumbleTracing()` in `src/Crumble/OpenTelemetry` adds only `42.Crumble`. The Playground's silo adds the Orleans sources by hand, and its client `Development` does not, so the trace of `GET /dev` ends at the call.

## Proposed Changes

### 1. The journal is awaited, in order

`ICrumbTracer` gets two asynchronous methods in place of two synchronous ones. The other methods only write to the log and stay as they are:

```csharp
Task LogBeforeMiddlewaresAsync(ICrumbInnerExecutionContext context);   // was void LogBeforeMiddlewares
Task LogAfterMiddlewaresAsync(ICrumbInnerExecutionContext context);    // was void LogAfterMiddlewares
```

`CrumbExecutor` awaits the first one before the middleware and the second one after it, also when the run fails. So the crumb starts when its beginning is recorded, and its caller gets the answer when its end is.

`DefaultCrumbTracer`:

| Case | What happens |
|---|---|
| The journal fails, at once or later | Logged as an error with the exception, the part (beginning or end), the crumb key, the execution id and the context key. The crumb goes on, and its result or its own failure stays |
| The journal does not answer within `JournalTimeout` | The same, with a `TimeoutException` |
| The beginning was not recorded | The end is not sent to the journal |

- **`JournalTimeout`** is a new property, 5 seconds by default. Without a limit, storage that does not answer would hold every crumb until its caller times out, so a failure of the journal would fail the crumb after all. Five seconds leave room for two of the default retries of the Azure library, and a beginning and an end together stay well below the 30 seconds of a caller.
- **No end without a beginning.** After a timeout the beginning may still be on its way, and an end could overtake it. It also saves a second wait and a second error for the same cause. The price: when the beginning was saved but its answer was lost, the record stays in the state `Executing`. The log has the error with the id.
- The tracer remembers whether its beginning was recorded. It can, because an instance belongs to one execution: it comes from the scope of the execution, and the executor disposes it at the end.

The contract of `IJournalClient` does not change. Its comments get the order and what a failure does.

### 2. The journal gets every failure

`CrumbExecutor` puts a failure that leaves the middleware into `context.Exception`, unless the crumb's own failure is already there. So a run that fails in a middleware is recorded as failed.

It clears `context.Exception` when it starts the crumb. A middleware that runs a crumb again after a failure then ends with the result of the last try. A middleware that handles a failure and wants the run to count as a success sets `context.Exception` to `null`, which the contract already allows.

### 3. One count for each run

`crumble.crumbs` counts once for each run, at the place where the run ends, with the tag `outcome`:

- after the middleware, before the end is given to the journal, so that a failure of the journal does not change it. The outcome is `failure` when `context.Exception` is set, so the metric and the journal always agree;
- when the crumb class, the tracer or the middleware cannot be created: `failure`. Such a run is in the log and in the metric, but not in the journal, because it never got that far.

The count with `component=engine` goes away. The total is the sum over `outcome`.

`crumble.actions` loses `outcome=engine` in the three trigger grains. The message trigger counts a success only after the message is deleted, so one that cannot be deleted is one failure. It will be delivered again, and that is another run.

`crumble.crumb.duration` does not change, except that the phase `total` now contains the wait for the beginning in the journal, so a slow journal shows.

### 4. The call filters are removed

The decision of the issue: **remove them.** `AddActivityPropagation()` covers the need, with a listener on the Orleans source.

- `TelemetryIncomingGrainCallFilter` and `TelemetryOutgoingGrainCallFilter` are deleted, with the comments in the Playground that register them, and the reference of `Runtime.Core` to `OpenTelemetry.Api`, which nothing else there uses.
- `AddCrumbleTracing()` also adds the source `Microsoft.Orleans.Application`, because without it the trace breaks at each call.
- The Playground's `Development` uses `AddOrleansServiceDefaults()`, as the silo does.

### 5. The table journal saves its records

`CrumbRecordEntity.ToTableEntity()` writes `(int)State`. `FromTableEntity` already reads a number. Without this the journal would now log two errors for each crumb and still save nothing. It ticks off one item of 424-440.

### 6. Tests

| Where | What |
|---|---|
| `Runtime.Orleans/test` | The crumb starts only after the beginning is recorded, and the executor ends only after the end is. A failure of the beginning, of the end, thrown at once or later, and a journal that never answers: logged once with the id, and the result or the failure of the crumb stays. No end without a beginning. A failure of a middleware reaches the journal. The count of `crumble.crumbs` for a success, a failure of the crumb, of a middleware, of the journal and of the preparation, for a chain that stops before the crumb and for a crumb that a middleware runs twice |
| `Runtime.Orleans/testint` | On the cluster: a crumb whose journal fails answers its caller, and the failure is in the log. A chain is one trace with `AddCrumbleTracing()` and the real OpenTelemetry SDK |
| `Actions.Time.Orleans/test`, `Actions.Message.AzureStorageQueue.Orleans/test`, `Actions.Volume.AzureStorageBlobs.Orleans/test` (new) | One count for each run, for a success and a failure, through the reminder of the grain with its dependencies mocked. For messages also a message that cannot be deleted |
| `Journal.AzureStorageTables/testint` (new) | A beginning and an end, of a run that completes and of one that fails, saved in Azurite (Testcontainers) |

`Crumble.AllTests.yml` runs the new projects. The job `tests`, whose check is required on `main`, gets the three trigger projects and still needs no Docker. The journal's project runs in a job of its own.

The clients of the queue and the volume are mocked, because no trigger grain can be activated in a silo yet (424-191).

### 7. Documentation

`architecture.md` (observability, the sequence of an execution, dependency injection), `concept.md`, `planning.md`, `docs/42for.net/crumble/crumbs.md` (one sentence on the journal) and `docs/github/workflows.md`.

### 8. Out of scope

- The table of the journal is not created, and inputs and outputs are not stored: 424-198. Until then a missing table is an error in the log for each crumb.
- The triggers still cannot run in a silo: 424-191 and 424-194 to 424-196. In particular, the message trigger still deletes a message for each receiver.
- The metrics of the message and volume triggers have the message id and the blob path as tags, so each message is a time series of its own. Whether to drop them belongs to 424-195 and 424-196, and `planning.md` says so.
- A middleware chain that can wrap a crumb: 424-189.

## Alternatives considered

- **Let the crumb run while its beginning is being written, and wait for it only before the end.** Faster, and the order still holds. But a silo that crashes would leave no sign of what it was running, which is what a beginning is for, and a journal would read the context while the crumb changes it.
- **Write to the journal from a queue in the background.** No wait at all. A crash loses the last records, and a full queue needs a rule. It can be built behind `IJournalClient` when somebody needs it.
- **Attempt the end although the beginning failed.** It would complete a record whose answer was lost. It breaks "begin before end" after a timeout, and in an outage it doubles the wait and the errors.
- **No limit, and a hint to configure the storage client.** The default of the Azure library is what most applications would run with.
- **`Task<bool> LogBeforeMiddlewaresAsync`**, so that the executor skips the end (the CodeRabbit plan). The executor would have to know about the journal, and a tracer that does more at the end could not.
- **Repair the filters.** Orleans maintains the same code.

The CodeRabbit plan attached to the issue was read as a second opinion. Taken from it: skipping the end, the exception of a middleware, the outcome from `context.Exception`, the count of a message that cannot be deleted, and the test of a chain with Orleans propagation. Not taken: seams in the trigger grains for tests, because `ReceiveReminder` with mocked dependencies reaches the same code.
