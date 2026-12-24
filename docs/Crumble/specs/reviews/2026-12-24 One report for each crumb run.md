# One report for each crumb run

## Overview

This review covers [the plan](../2026-12-24%20Report%20each%20crumb%20run%20once%20to%20the%20journal%20and%20telemetry.md) for issue 424-190, delivered in three phases on one branch: the journal, the counts, and the traces. A crumb now waits until the journal has its beginning, and its caller until the journal has its end. A failure of the journal is logged and does not fail the crumb. Each run of a crumb and of a trigger is counted once. The two telemetry call filters are gone, and crumbs that call each other are one trace. One thing was added to the plan: a journal that stops answering gets a pause, because the time limit alone was not enough (section 1). The seven test projects of Crumble have 351 tests, and all pass.

**To confirm by the owner:**

- The issue left open whether to fix or remove the call filters. The plan removes them, because Orleans has the same as `AddActivityPropagation()`.
- A crumb waits at most 5 seconds for a record of the journal. After a record that takes longer, or that fails after half a second or more, the journal of that silo gets no record for 10 seconds. So one record that is too slow costs the records of the next 10 seconds, also when the journal answers others. Both limits can be changed.
- When the beginning is not recorded, the end is not either. A record whose answer was lost stays in the state `Executing`.
- A run that fails in its preparation counts as a failed run, although it is not in the journal.

**Breaking changes:** `ICrumbTracer.LogBeforeMiddlewares` and `LogAfterMiddlewares` are now `LogBeforeMiddlewaresAsync` and `LogAfterMiddlewaresAsync` and return a task. `DefaultCrumbTracer` has another parameter, the `JournalGuard`. `TelemetryIncomingGrainCallFilter` and `TelemetryOutgoingGrainCallFilter` are removed. The metric `crumble.crumbs` has no series with `component=engine`, and `crumble.actions` none with `outcome=engine`. `Runtime.Core` does not bring `OpenTelemetry.Api` any more.

## What Was Done

### 1. The journal is awaited, in order

As planned, except for the limit of the wait.

- `ICrumbTracer` and `IJournalClient` in `src/Crumble/Runtime.Core/src/Tracing/` say in their comments what waits for them and what a failure does.
- `DefaultCrumbTracer` records both parts through one method, `TryRecordAsync`. It remembers whether the beginning was recorded.
- `CrumbExecutor` awaits both hooks.
- The plan put a limit of 5 seconds for each record into the tracer. The code review showed that these waits add up in chains, loops and queues of crumbs, until callers time out and Orleans drops the calls. So the limit is now in `JournalGuard`, one for each silo. After a record that is too slow the journal gets no other one for `Pause`, 10 seconds. Then one record tries it again, and only its answer ends the pause.
- A record that fails only after its time was up is logged as a warning, so the log has the cause and not only the timeout.

### 2. The journal gets every failure

As planned. `CrumbExecutor` sets `context.Exception` for a failure that only a middleware has, and clears it each time the crumb starts.

### 3. One count for each run

As planned.

- `CrumbExecutor.CountRun` is the only place that adds to `crumble.crumbs`. It is called at the end of the pipeline, before the journal, or when a step of the preparation fails.
- The three trigger grains lost the count with `outcome=engine`. `MessageActionPoolingGrain` counts a success after the message is deleted.

### 4. The call filters are removed

As planned. `AddCrumbleTracing()` adds the source `Microsoft.Orleans.Application`, by the constant of Orleans. The commented line about `IChainedCrumbsExecutor` in the Playground's silo went with the comment about the filter: `AddCrumbs()` registers it.

### 5. The table journal saves its records

As planned, with `(int)State`. Before, no beginning was ever saved: Azurite never got one, because the library refuses an enum. This was seen with the old code against Azurite.

### 6. Tests

As planned.

| Project | Tests |
|---|---|
| `Runtime.Orleans/test` | `JournalTests`, `JournalGuardTests` with a clock of their own, `CrumbCountTests`, and `CrumbExecutorTests`, which now uses the shared `CrumbRun` |
| `Runtime.Orleans/testint` | `TracingTests` with the OpenTelemetry SDK, a journal that a flag breaks (`BreakableJournal`), and one that never answers (`SilentJournalTests`) |
| `Actions.Time.Orleans/test`, `Actions.Message.AzureStorageQueue.Orleans/test`, `Actions.Volume.AzureStorageBlobs.Orleans/test` (new) | One count for each run, through the reminder of the grain |
| `Journal.AzureStorageTables/testint` (new) | The records in Azurite |

- `MetricRecorder` keeps only what is counted in the flow of its test, so tests can run at the same time although the counters are static. The trigger projects link the file.
- `Crumble.AllTests.yml` runs the trigger tests in the job `tests`, whose check is required, and the journal's in the new job `journal`, whose check is not.
- The code was broken on purpose in 30 ways, and at the end a test noticed each one. More than half of them are in the guard, such as no pause after a slow failure, or more than one record that tries the journal after a pause. The others are in the executor, the tracer, the triggers and the table journal, such as a beginning that is not awaited, an end without a beginning, a preparation that is not counted, a second count in the crumb, a count after the journal, and a state saved as an enum. The trace test fails without the Orleans source.
- The Playground ran under Aspire with three silos. `GET /dev` and both crumbs of its chain are one trace in the dashboard.

### 7. Documentation

As planned: `architecture.md`, `concept.md`, `planning.md`, `docs/42for.net/crumble/crumbs.md` and `docs/github/workflows.md`, and one line in `CLAUDE.md`. `planning.md` has a new row: the message id and the blob path are tags of a metric, so each message and each blob is a time series of its own.

### 8. Out of scope

Unchanged from the plan. With `AddTableJournal()` and no table named `Crumbs`, each crumb now logs an error, where it was silent before. Creating the table is 424-198.

## Code review

Agents reviewed the change in three rounds, and in each round others tried to refute every finding with a probe of their own. All findings held.

| Round | Looked at | Findings |
|---|---|---|
| 1 | The runtime, the tests, and the whole against the plan | The waits add up in chains, loops and queues (`JournalGuard`). The cause of a timeout was not logged. No test for a journal or tracer that fails only at the end. Three sentences in the documents and comments |
| 2 | The new guard, and the documents | A journal that fails slowly made no pause. A late cancellation was not logged. With a pause shorter than the timeout, several records tried the journal at once. Nothing tested that the guard is a singleton. Two sentences were wrong, and some tests would hang instead of fail |
| 3 | The guard again, measured on the test cluster | The answer to a record from before the pause ended it, so on a busy silo the waits added up again. The exact limits and a failure thrown at once were not tested. One sentence was wrong |

All of these are fixed. The defect of round 3 needs a journal that answers most records and hangs for some. With every 20th record hanging and 400 crumbs a second, the reviewers measured loops of 40 crumbs that took up to 31 seconds, and some callers timed out. With their version of the fix the longest took about 7 seconds. A run of the final code with a simpler load gave 9 seconds at most and no failed call, against 12 seconds without the fix. The price is that such a journal gets far fewer records.

CodeRabbit had two findings on the pull request:

- With a pause shorter than the timeout, a trial that is answered ended a pause that had started after it. Fixed: a trial ends only the pause it was let through for.
- A record that is saved after its time is up, but before the crumb goes on, is not treated as a timeout. This stays, with a comment in the code. The record is saved, so the end should be recorded too.

One finding is older than this change and stays: `DefaultCrumbTracerFactory` is a singleton and takes the journal from the root provider. So a journal registered as scoped is created only once, and with the validation of scopes it cannot be created at all.

## Not checked

- The triggers in a silo. They cannot be activated there yet (424-191), so their tests mock the clients of the queue and the volume.
- The journal on a real Azure Storage account. The tests use Azurite.
