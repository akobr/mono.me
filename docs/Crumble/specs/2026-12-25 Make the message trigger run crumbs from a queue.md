# Make the message trigger run crumbs from a queue

Issue [424-195](https://linear.app/424fun/issue/424-195/make-the-message-trigger-run-crumbs-from-a-queue), road map 1.0: "polish solution for Orleans". It is step 4 of milestone 3 in [planning.md](../planning.md). Steps 1 and 2, the registry and the state of the trigger grains, are done in 424-191.

## Problem

A message in an Azure Storage queue should start the crumbs that are registered for the queue. A message whose crumb fails should come again, and end in the poison queue when it keeps failing. Nothing of this happens today: nothing starts the polling, the polling grain finds no crumbs, and its rules for deleting a message lose failures.

The issue left one question open, and its answer is the main rule of this plan:

> When several crumbs listen to one queue, must all succeed before the message is deleted? What is retried when only some fail? **Yes, all should succeed, when only one fails retry that one.**

## Current State

The code at `e7634ec03`, in `src/Crumble/Actions.Message.AzureStorageQueue.Orleans/src`. "Run" was seen in a test or in the probes of 424-191, "Read" comes from the code.

| What | Where | Evidence |
|---|---|---|
| Nothing starts the polling, and there is no `AddMessageActions()` | whole project | Read |
| Triggers are registered with the input `MessageModel` and looked up as `QueueMessage`, so no crumb is ever found | `MessageActionPoolingGrain.cs:110`, `MessageActionPoolingStartupGrain.cs:15`, `CrumbAssemblyEmitter.WriteAction` | Read |
| The grain drops the tasks of the crumbs, and joins those of one message with `Task.WhenAny`, so a failure is lost | `MessageActionPoolingGrain.cs:201-207` | Read |
| Each crumb deletes the message on its own, so the first one that succeeds takes the message away from one that fails | `MessageActionPoolingGrain.cs:225` | Read |
| `StartPooling` only registers a reminder. Its first tick comes after a whole period of 15 minutes | `MessageActionPoolingGrain.cs:78-87` | Run |
| An empty queue and a queue without crumbs give the same result, so the polling of a queue that stays empty ends | `MessageActionPoolingGrain.cs:112-160` | Run |
| At the longest interval the timer is disposed but not forgotten, and never comes back | `MessageActionPoolingGrain.cs:162-184` | Run |
| `crumble.actions` has the id of the message as a tag, so each message is a time series of its own | `MessageActionPoolingGrain.cs:227-243` | Read |

What is right already and stays: the generated delegate gives a crumb the text or the `MessageModel`, and the names `messages` for the default queue and `{queue}-poison` for the poison queue.

### One polling grain for a queue does not hold

The first draft of this plan repaired the design of the code: one grain for each queue in the cluster, a timer that polls, and a reminder that brings the grain back. Three reviews of the draft, with probes on Orleans 10.4.2, found faults that come from the design itself:

- **The grain gets stuck on a silo without the crumb.** During a rolling deployment, the reminder of a new queue activates the grain again and again on the same old silo, because Orleans prefers the silo that sends the call. 5 of 12 new queues were never polled.
- **A silo that starts depends on the others.** Starting the polling is a call to a grain that can be on a silo that is just stopping, or has no reminders yet. The new silo waits for it, or does not start.
- **The last silo cannot settle its messages when it stops.** A silo deactivates its grains after it has left the cluster. A crumb that the polling grain then calls has no silo to run on, and which crumbs are done cannot be saved.
- **Only one silo works.** Crumbs that are not synchronised run on the silo that calls them. 48 messages of half a second took 12.4 seconds with one grain, and 4.1 with a poller on each of three silos.

An Azure queue does not need one reader. It hides a message that somebody has received from everybody else.

## Proposed Changes

### 1. Each silo polls the queues of its crumbs

The polling grain, the startup grain, their interfaces and the state `MessagePoolingState` are removed. Three internal classes take their place:

- `MessageActionsBootstrap` starts and stops with the silo. It takes the crumbs with a `[MessageAction]` from the registry **of its own silo**, as `MessageActionAttribute` with `MessageModel`, and starts one polling for each queue.
- `MessageQueuePolling` polls one queue.
- `MessageProcessor` runs the crumbs for one message and settles it (section 3).

So there is no reminder, no grain to place, and no silo that has to know what the others do. When a silo crashes, the others already poll.

**Start and stop.** The bootstrap is an `ILifecycleParticipant<ISiloLifecycle>` in the stage after `Active`. That is the last one to start and the first one to stop. A silo that stops receives no more messages, and waits for the crumbs that run, as long as its shutdown allows. It is still a full member of the cluster then, so it can also save which crumbs are left. Messages that are not settled in time come again.

### 2. `AddMessageActions()`

A new `EntryPoint.cs`:

```csharp
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddMessageActions(settings => settings.MaxDequeueCount = 3);
```

It extends `IServiceCollection`, as `AddCrumble()` and `AddTimeActions()` do. The settings are optional, and calling it twice changes nothing.

A silo does not start when something is wrong **in this silo**: no `QueueServiceClient`, no default grain storage, settings that are not valid, or a queue key that cannot be the name of a queue. It starts when a queue or the storage cannot be reached, and the polling goes on until it can.

**The name of a queue** has 3 to 63 characters: lower-case letters, digits and single hyphens between them. The key may have 56, because the poison queue adds `-poison`. The error names the crumb and the key.

`MessagePoolingSettings` keeps its names and gets a validator:

| Setting | Default | Valid |
|---|---|---|
| `PoolingMinInterval` | 100 ms | more than zero |
| `PoolingMaxInterval` | 1 minute (was 15) | at least `PoolingMinInterval` |
| `BatchSize` | the number of processors, at most 32 (was 32) | 1 to 32, the limit of Azure |
| `VisibilityTimeout` | 15 minutes | 1 second to 7 days, the limits of Azure |
| `MaxDequeueCount` | 5 | at least 1 |

- **Why another `PoolingMaxInterval`:** it is the longest time that a message waits after its queue was quiet. 15 minutes would look like a trigger that does not work, and would add up with the time until a failed message comes again. One poll in a minute costs nearly nothing.
- **Why another `BatchSize`:** the messages of one poll run at the same time. A crumb has one activation for each processor of a silo, so more messages wait for their turn, and one that waits longer than the response timeout counts as failed. With 32 messages, 8 processors and a crumb of 10 seconds, the last 8 would fail without ever running.
- **`VisibilityTimeout` must be longer than `SiloMessagingOptions.ResponseTimeout`**, 30 seconds by default, which is the time that Orleans gives a crumb. Otherwise another silo receives a message whose crumbs still run. This is a warning in the log and not an error, because Orleans raises the response timeout to 30 minutes while a debugger is attached.

**The pause between two polls** on a silo: none after a full batch, because more messages are probably waiting, `PoolingMinInterval` after other messages, and after an empty poll twice the last pause, up to `PoolingMaxInterval`. An empty queue is polled forever. A queue that does not exist is taken as an empty one, with one warning, and works as soon as somebody creates it. Any other failure of a poll is an error in the log, and the pause grows as after an empty poll.

### 3. One message

The messages of a poll are handled at the same time, each on its own. A failure of one does not touch the others.

```mermaid
flowchart TD
    M["Message received"] --> Again{"First delivery?"}
    Again -- "yes: all crumbs of the queue" --> Left
    Again -- "no" --> Read["Read which crumbs are left"]
    Read --> Left{"Crumbs left?"}
    Left -- "none" --> Delete
    Left -- "some, and more deliveries than MaxDequeueCount" --> Poison
    Left -- "some" --> Run["Run them all, wait for all"]
    Run --> Ok{"All succeeded?"}
    Ok -- "yes" --> Delete["Delete the message"]
    Ok -- "no, last delivery" --> Poison["Send it to the poison queue, then delete it"]
    Ok -- "no" --> Save["Save which crumbs are left"]
    Save --> Wait["It comes again after VisibilityTimeout"]
```

- **Only crumbs that failed run again.** Which crumbs are left for a message is saved when some failed. The next delivery runs only those.
- **What is left is saved, not what is done.** The next delivery can be on a silo with another version of the code. When a crumb is left that this silo does not have, the message waits for a silo that has it, and goes to the poison queue after the last delivery. Saved the other way, that silo would find all of its own crumbs done, and delete a message whose other crumb never succeeded.
- **The last delivery** is the one with the number `MaxDequeueCount`, or one after which the message expires before it is visible again. When a crumb fails in it, the message goes to the poison queue at once. A message that comes with a higher number, because the silo crashed in the last delivery, goes there without a run.
- **The poison queue** gets the original body, and the message never expires there. It is sent before the original is deleted, so a crash between the two leaves it in both queues, but never in none. The queue is created only when the message cannot be sent because there is none: the right to create queues is another one than the right to send.
- **A message that cannot be deleted** comes again. It is saved that no crumb is left for it, so it is only deleted then.
- **When it cannot be read which crumbs are left**, none runs in this delivery. A crumb that has succeeded must not run again because the storage has a bad moment. After the last delivery the message goes to the poison queue all the same. Otherwise it would come again until it expires, and then nobody would have it.
- `QueueMessage` stays inside the trigger. The crumb gets a `MessageModel` with the id and the text.

This is delivery **at least once**. A crumb runs again when a silo crashes between the end of the crumb and the deletion of its message, when it cannot be saved which crumbs are left, and when a crumb takes longer than the response timeout (section 5).

### 4. Where the crumbs that are left are saved

A new internal grain `MessageProgressGrain`, one for each message with a failure, with the key `{queue}:{message id}`. It keeps the keys of the crumbs in the default grain storage, under the name `progress`, and deactivates itself after each call.

- It is used only by a message that is not settled in its first delivery. A message whose crumbs all succeed never touches the storage.
- It is cleared when the message is deleted or moved. A small record stays behind when somebody else deletes the message.

### 5. Limits, which the documentation names

- **A crumb that runs longer than the response timeout of Orleans counts as failed**, although it goes on. It then runs again, and can end in the poison queue. An application with such crumbs sets a longer `SiloMessagingOptions.ResponseTimeout`, and a `VisibilityTimeout` above it. The time that a call waits for a busy crumb counts too. This matters for a synchronised crumb, which gets the messages of all silos, and for a crumb with several queues: a smaller `BatchSize` helps.
- **The next poll of a silo waits for the slowest crumb of the last one.** The other silos go on.
- **The crumbs of a message are those of the silo that receives it.** While a deployment adds a crumb to a queue, the old silos still settle messages without it.
- **A client with Base64 must handle messages that are not.** The client of Azure throws the whole poll away when one message cannot be decoded, and all of its messages lose a delivery. `QueueClientOptions.MessageDecodingFailed` takes such a message out, and only the application can set it. The error in the log says so.
- **`MaxDequeueCount` counts deliveries, not runs.** An outage of the grain storage uses up deliveries of the messages that are half done.

### 6. Telemetry

- `crumble.actions` counts each run of a crumb by a message once, with the tags `outcome`, `actionType` and `queueKey`. The tag `messageId` goes away. It stays on the span, which also gets `crumbKey` and the status of a failure.
- The outcome is the one of the crumb. Until now a message that could not be deleted made a failure of it. A crumb that is done does not run again now, so its run was a success.
- In the log, a failed run that comes again is a warning, and a message that goes to the poison queue or cannot be settled is an error. Each names the message, the queue and the number of the delivery.

### 7. The Playground

- `Aspire.Host`: Azurite with the queues `messages` and `failing-messages`, from `Aspire.Hosting.Azure.Storage`. The silos and `development` get the queue service and wait for it.
- `Orleans.Silo`: the client of the queues from `Aspire.Azure.Storage.Queues` (new in `Directory.Packages.props`), and `AddMessageActions()` with short times, so that the way to the poison queue takes about a minute.
- `Examples`: the two crumbs for the default queue exist. New ones for `failing-messages`: one that succeeds and one that always fails, which shows that only the second runs again.
- `Development`: `POST /dev/messages` and `POST /dev/messages/failing` send a message.

### 8. Tests

**Unit, without Docker** (`Actions.Message.AzureStorageQueue.Orleans/test`): each branch of the flow above, the pauses between polls, a poll that fails, the settings, the queue names, and what starts and stops with the silo. The queues are a test double in the memory.

**Cluster, without Docker** (`Runtime.Orleans/testint`): each silo polls the declared queues from its start, and the crumbs that are left for a message survive a new activation. The fixture no longer registers triggers by hand.

**Integration on Azurite** (new project `Actions.Message.AzureStorageQueue.Orleans/testint`, two silos): messages as text and as a model run their crumbs and are deleted, a message stays until its last crumb has ended, only the crumb that failed runs again, a message that keeps failing is in the poison queue with its body after exactly `MaxDequeueCount` runs, a message for a queue that was quiet before, an empty message, and a queue that is created later. "Deleted" is checked with the number of messages in the queue, which counts hidden ones too. And with one silo: it stops while a crumb runs, waits for it, and a new silo runs only the crumb that is left.

**CI:** the new project runs in a job of its own in `Crumble.AllTests`, next to the one of the journal, so that the required check still needs no Docker.

**By hand:** the Playground under Aspire, with both queues, and what happens to the messages of a silo that is killed.

### 9. Documentation

`architecture.md` (triggers, what a silo needs, observability, the Playground), `planning.md`, `docs/github/workflows.md`, `CLAUDE.md`, and the message section of the public `events.md`: a valid queue name, and what happens to a message. The names `[MessageEvent]` and `[MessageAction]` are the work of 424-199.

### 10. Out of scope

- Renewing the visibility of a message while its crumbs run. The response timeout of Orleans ends a run before that.
- Settings for a single queue, and receiving more messages while a slow one runs.
- A diagnostic of the generator for a queue key that cannot be a name. The silo reports it when it starts.
- The time trigger (424-194, on a branch of its own that is open now) and the volume trigger (424-196). Both still need one grain for the cluster: nothing hides an occurrence or a file from the other silos.

## Alternatives considered

- **One polling grain for each queue**, as the code has it and the CodeRabbit plan repairs it. See "One polling grain for a queue does not hold". It can be repaired further, with a placement on the calling silo, calls that every silo repeats, and an end of the polling before the silo leaves the cluster. That is more code than the poller, and still only one silo works. What it does better: a queue is polled once and not by each silo, and `BatchSize` is a limit for the whole cluster.
- **Run all crumbs again when one fails** (the CodeRabbit plan). It needs no storage, but the issue decides otherwise: retry the one that failed.
- **Progress in the message**, with `UpdateMessage`. It needs no storage and disappears with the message, but it wraps the body, which other readers of the queue then see, and it does not fit a message at the size limit.
- **A new message for each crumb that failed.** It would need another queue or a wrapped body, and gives the message another id.
- **Creating the queues when a silo starts.** The identity of the application may only have the right to read and delete messages, and a wrong name would create a queue that nobody fills.
- **A fallback `QueueServiceClient` from the connection string `crumble-queues`** (the CodeRabbit plan). Aspire and applications have their own way to register it, and a second one hides a missing registration.
- **One message at a time after a poll that could not be decoded.** The message that breaks the poll comes again after each `VisibilityTimeout`, so the queue would stay slow for up to 7 days. Setting the handler of the client is the real cure.
- **The integration tests in the job of the required check** (the CodeRabbit plan). That job stays without Docker on purpose.

The CodeRabbit plan attached to the issue was read as a second opinion. Taken from it: the isolation of the messages in a batch, checking a deletion by the count of the queue, a queue that goes quiet before its message as a test, and the validation of the settings.
