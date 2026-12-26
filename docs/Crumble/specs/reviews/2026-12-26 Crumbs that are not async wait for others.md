# Crumbs that are not async wait for others

## Overview

This review covers [the plan](../2026-12-26%20Let%20a%20crumb%20that%20is%20not%20async%20wait%20for%20other%20crumbs.md) for issue 424-491, delivered in one phase. A crumb that returns no task can now block until a call ends: a call of `IFlowClient`, of a generated executor, of a grain that is not a crumb, or of an `async` method. Before, it waited forever. The generated grain runs such a crumb with `Task.Run`, so it no longer holds the turn that Orleans needs. All test projects of Crumble pass.

**What to know before the merge:** the change concerns every crumb that returns no task, also those that wait for nothing. Section 2 lists what is different for them. Nothing in this repository depended on it.

## What Was Done

### 1. The generated grain runs such a crumb on the thread pool

As planned, in `WriteCall` of `src/Crumble/SourceGenerator.Orleans/src/Emit/CrumbFileEmitter.cs`. It is the only change of the code. A crumb that returns a task is generated as before.

- **Deviation: "a synchronised crumb still handles one call at a time" has a limit.** When a run takes longer than `SiloMessagingOptions.MaxRequestProcessingTime`, 2 hours by default, Orleans takes the grain as stuck and runs the next call on a new one. Before, a crumb that returned no task was safe from this by accident, because it held the turn on which Orleans checks the time. A crumb that returns a task always had this limit. It is documented, and `AddCrumble()` does not raise the option, because it also frees the key of a crumb that hangs.

### 2. What changes for a crumb that returns no task

The two points of the plan hold. The code review found three more, and all are documented:

- **It does not run on the thread of its middleware.** A `TransactionScope` without `TransactionScopeAsyncFlowOption.Enabled` around such a crumb worked before. Now most of these calls fail under load, and some run outside the transaction. Such a middleware already failed around a crumb that returns a task.
- **A middleware that blocks until the crumb ends waits forever.** This was already so for a crumb that returns a task.
- **`IGrainContextAccessor` gives the client of the silo** and not the grain of the crumb. Crumble does not use it.

A task that the crumb starts and does not wait for now runs at the same time as the crumb. So both must synchronise their changes of the flags and properties. In a probe with 400 changes on each side, every run lost some or failed.

### 3. What stays

As planned. These still wait forever, and the documentation names them:

- a crumb that returns a task and blocks,
- a constructor or `Dispose` that blocks. To create the crumb on the thread pool too was tried, and it works. It was not added, because it solves only a part and costs each such crumb a second switch of the thread,
- an output that is computed when it is read, such as `yield return` or a LINQ query, because Orleans reads it after the crumb has ended.

### 4. Tests

- `Runtime.Orleans/testint`: `BlockingCrumbTests` with `BlockingCrumbs` and `BlockingCall`. 13 kinds of calls, the context of a chain, the failure of the next crumb, and ten calls of a synchronised crumb that waits. Without the fix all four tests fail, and none of the 13 calls ends.
- `SourceGenerator.Orleans/test`: `Only_the_crumbs_that_return_no_task_run_on_the_thread_pool`, for all eleven shapes. It fails without the fix.

### 5. Documentation

- `architecture.md` has a new section "Waiting for a call", with a table of what works and the measured cost of blocking.
- `concept.md`, `planning.md`, `crumbs.md` and `events.md` are updated.
- PR #289 (424-197) was merged meanwhile. It said that `ToArrayAsync()` waits forever in a crumb that is not `async`, which this change makes wrong. The sentence is corrected, and so are the comments of `BlobVolumeClient` and the name of its test: its `ConfigureAwait(false)` is still needed, for a constructor and for a crumb that returns a task and blocks.

## Code review

Three independent checks compared the state before and after with their own probes, and three others tried to refute what they found.

| Checked | Result |
|---|---|
| Exceptions, metrics, spans, flags and properties, disposal of the scope, a middleware that runs the crumb twice | The same as before |
| An orderly stop of a silo while such a crumb runs, deactivation of its grain, a call that times out meanwhile | The same as before |
| 59 unusual crumbs in the generator, and 25 calls on a cluster | The same errors, warnings and results as before |
| Message and volume trigger on Azurite with a crumb that blocks for another one | Work now, hung before. The time trigger was checked through its registry only |
| Cost of `Task.Run` for a crumb that does nothing | Up to 10 % less throughput at full load in one benchmark, 19 to 50 % in another on a busy computer. About one microsecond for each call |
| Many crumbs that block at once | They work up to a limit, and beyond it the silo runs out of threads. Before, none of them worked |

No finding needed a change of the code.

### Review of PR #290 by Grok

Every finding was checked first, with test runs where it could be measured. One led to a change.

| Finding | Verdict |
|---|---|
| `crumbs.md` forbids `.Wait()` and `.Result` in a crumb that returns a `Task`, but not `.GetAwaiter().GetResult()`, which its example uses | **Right, fixed.** Whoever copies the example into a crumb that returns a task gets one that waits forever. The page names all three ways now, and `ValueTask` |
| The test with 13 blocking calls can fail on a build agent with 2 to 4 cores | Not confirmed. In eight runs at the same time, limited to one, two and four processors, the test took 0.06 to 0.33 seconds. Its limit is 15 seconds |
| Two tests share the static `BlockingCrumbs.AloneMeter` | True, but harmless. Both are in one class, and xUnit runs the tests of a class one after another |
| Each crumb that returns no task pays for `Task.Run` | Known and accepted, see the table above |
| A middleware that reads Orleans' `RequestContext` after `await next(context)` no longer sees what the crumb changed | Wrong. A probe gave the same result before and after the change: such a middleware never saw it, because `CrumbExecutor` runs the crumb in an `async` method, which gives its caller the old context back. The flags and properties of the execution context are visible in both versions |
| `architecture.md` names a `Dispose` that blocks, but not `DisposeAsync` | True, but not needed. A `DisposeAsync` can `await` |
| An `async void` crumb is not rejected | True, and older than this change. It belongs to an issue of its own |
