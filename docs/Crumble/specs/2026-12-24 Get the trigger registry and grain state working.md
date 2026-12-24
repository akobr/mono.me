# Get the trigger registry and grain state working

Issue [424-191](https://linear.app/424fun/issue/424-191/get-the-trigger-registry-and-grain-state-working), road map 1.0: "polish solution for Orleans". It is steps 1 and 2 of milestone 3 in [planning.md](../planning.md), and blocks the three issues that make each trigger work: 424-194 (time), 424-195 (message) and 424-196 (volume).

## Problem

A crumb can declare a time, message or volume trigger, but no trigger grain can even be created:

- Nothing registers `IActionRegistry`, which all five trigger grains ask for.
- The registry throws on the first trigger that is added to it.
- The three grains that keep state do not say that it is persistent state, so Orleans cannot create them.
- The message and the volume grain read their key from the wrong text, and refuse every key.
- The Playground has no storage for reminders, which every trigger needs.

## Current State

From the code at `3e91e2510`, and from a probe that called the unchanged grains on a real silo in one process (Orleans 10.4.2, with memory storage and reminders).

| What | Where | What the probe showed |
|---|---|---|
| `Actions[actionType] ??= new()` reads a missing key, and so does the line for the input type | `src/Crumble/Runtime.Core/src/Actions/ActionRegistryOptions.cs:11-12` | `KeyNotFoundException` on the first call |
| `AddCrumble()` has no `IActionRegistry` | `src/Crumble/Runtime.Orleans/src/EntryPoint.cs` | All three grains: `Unable to resolve service for type 'IActionRegistry'` |
| `IPersistentState<T>` without `[PersistentState]` | `TimeActionsSchedulerGrain.cs:14`, `MessageActionPoolingGrain.cs:37`, `VolumeActionPoolingGrain.cs:38` | With a registry added by hand, all three: `Unable to resolve service for type 'IPersistentState'` |
| The key is cut out of `GrainId.ToString()` at a fixed position | `MessageActionPoolingGrain.cs:52-59`, `VolumeActionPoolingGrain.cs:53-60` | The text is `messageactionpooling/MessagePooling:orders`, with the type in front, so the check for `:` always fails |
| `StartScheduling` drops the task of `RegisterOrUpdateReminder` | `TimeActionsSchedulerGrain.cs:24-28` | A reminder that cannot be registered looks like a success |

What is right already:

- The generated `AddCrumbs()` fills `ActionRegistryOptions` with every trigger: `TimeActionAttribute` with `DateTime`, `MessageActionAttribute` with `MessageModel`, `VolumeActionAttribute` with `string`.
- The state records need no change. They have no constructor without parameters, and Orleans then creates an empty object with every value `null` or `0` (`DefaultActivator`), which is what the grains expect.
- The Playground has grain storage on Redis under the name `Default`, which Orleans uses for state that names no storage.

The probe also found two defects that are not in the issue or in `planning.md`. Both decide when a trigger fires, so they belong to the issues of the triggers (section 6):

- **`AddTimeActions()` starts nothing.** It registers an `IStartupTask` in the service container. Orleans runs only the ones added with `ISiloBuilder.AddStartupTask`.
- **The first tick comes one whole period late.** Orleans takes a reminder with the due time zero as one whose first tick has just passed. With a period of one minute, the first tick came after 60 seconds. For the scheduler that is 10 minutes, and for the message grain 15.

## Proposed Changes

### 1. The registry

- `ActionRegistryOptions.RegisterAction` looks both levels up with `TryGetValue` and adds what is missing. Nothing else about the registry changes: triggers stay in the order they were added, and a pair of types that has none gives an empty list.
- `AddCrumble()` registers it with `TryAddSingleton<IActionRegistry, ActionRegistry>()`, so an application can put its own first, as with the other services.
- `AddCrumble()` also calls `AddOptions()`. The registry reads `IOptions<ActionRegistryOptions>`, and in an application without triggers nothing else may have added the options.

### 2. The state of the trigger grains

Each of the three parameters gets the attribute, with the default storage of the silo:

| Grain | Attribute |
|---|---|
| `TimeActionsSchedulerGrain` | `[PersistentState("scheduling")]` |
| `MessageActionPoolingGrain` | `[PersistentState("pooling")]` |
| `VolumeActionPoolingGrain` | `[PersistentState("pooling")]` |

The name is part of the storage key, next to the grain id, which already has the type of the grain. No state was ever stored, so there is nothing to migrate.

A silo with a trigger therefore needs a default grain storage and a reminder service. Without them Orleans refuses to create the grain and says which one is missing.

### 3. The key of the polling grains

The format of the key stays: `MessagePooling:{queue}` and `VolumePooling:{volume}`. The grain reads it from `GrainId.Key`, checks the prefix and takes the rest. The prefix becomes a constant of the grain that the startup grain uses too, so the two cannot differ.

A key with another prefix, or with nothing after it, throws an `ArgumentException` that shows the key and the format it needs.

### 4. The registration of the scheduler's reminder

`StartScheduling` returns the task of `RegisterOrUpdateReminder`, as the other two grains do. A failure then reaches the caller.

### 5. The Playground

- `Aspire.Host`: `.WithReminders(redis)` on the Orleans resource, next to clustering and grain storage.
- `Orleans.Silo`: a reference to `Microsoft.Orleans.Reminders.Redis`, whose version is already in `Directory.Packages.props`. The package registers itself for the setting that Aspire passes, and uses the Redis client the silo already has. `Program.cs` does not change.

The Playground still does not reference the trigger projects. Each trigger is added with its own issue.

### 6. Out of scope

- When a trigger fires, and what it does then: the two defects found by the probe, and everything listed under "Triggers" in `planning.md` that this plan does not name. The new ones are added there.
- The lookup of message triggers as `QueueMessage`, while they are registered as `MessageModel` (424-195). The registry returns them under `MessageModel`, and the message grain still finds no receiver.
- The reflection that Orleans uses for `[PersistentState]`, once for each grain class. 424-440 has it on its list.

### 7. Tests

In the existing test projects, which the required check `Crumble.AllTests` runs without Docker.

**Unit, `Runtime.Orleans/test`:**

- The registry: the first trigger, a second one with the same types, another input for the same kind of trigger, and types that nobody registered.
- `AddCrumble()`: the registry can be injected and is empty without triggers, and one of the application stays.

**Cluster, `Runtime.Orleans/testint`**, which gets references to the three trigger projects:

- The registry of an application with `AddCrumble().AddCrumbs()` has the triggers of the fixture's crumbs, of all three kinds, with the values of their attributes. Each one runs its crumb with its input.
- `StartScheduling` and `StartPooling` on a grain of each kind leave its reminder in the reminder table.
- The startup grains start one grain for each declared queue and volume.
- A key in another format is refused.
- Each of the three grains keeps its state: a tick writes it, the grain is deactivated, and the new activation reads what was written. The storage is a small one in memory that serializes the state as the Redis storage does and remembers what was read. The clients of Azure Storage are mocks that find nothing, because the required check has no Docker.

A tick is sent to the grain directly, as Orleans does it (`IRemindable.ReceiveReminder`), because the shortest period of a real reminder is one minute.

**By hand:** the Playground under Aspire, with a trigger project added for the time of the check: the silos start, the reminder and the state are in Redis, and they are still there after a restart of the silos.

### 8. Documentation

`architecture.md` (dependency injection, triggers, the storage of the Playground) and `planning.md` (what works, what does not, milestone 3).

## Alternatives considered

- **A storage name of its own for the triggers**, such as `[PersistentState("scheduling", "Crumble")]`. Every application would have to configure it, for no gain today.
- **A constructor without parameters on each state record** (the CodeRabbit plan). Orleans creates the empty state without it, in memory and in the Redis storage.
- **`UseRedisReminderService` in the silo with a parsed connection string** (the CodeRabbit plan). It works, but is a second way to configure Redis next to the one Aspire uses for clustering and grain storage, and opens a second connection.
- **No prefix in the key.** The grain type already tells the grains apart. It would change the identity of the grains in an issue that does not need it.
- **Waiting in the test for the first real tick** (the CodeRabbit plan). It would come after 10 minutes.
- **Three new test projects**, one for each trigger. They would need three more steps in the required check, for tests that share one cluster. The issues of the triggers can add them when they need Azurite.

The CodeRabbit plan attached to the issue was read as a second opinion. Taken from it: the key of the polling grains, which the issue does not mention, returning the task of the reminder registration, `AddOptions()`, and a test storage that remembers what was read.
