# Trigger registry and grain state

## Overview

This review covers [the plan](../2026-12-24%20Get%20the%20trigger%20registry%20and%20grain%20state%20working.md) for issue 424-191, steps 1 and 2 of milestone 3 in [planning.md](../../planning.md). `AddCrumble()` now registers `IActionRegistry`, and it returns the time, message and volume triggers that crumbs declare. The three trigger grains activate, register their reminder and keep their state in the default grain storage of the silo. The Playground's silos have reminders in Redis. The code follows the plan, with one addition to the registry (section 1).

**No trigger runs in an application yet.** Nothing in a silo starts the trigger grains. That is the work of 424-194 (time), 424-195 (message) and 424-196 (volume), which this change unblocks. Section 6 has the defects that they need to know about.

## What Was Done

### 1. The registry

As planned, with one addition.

- `ActionRegistryOptions.RegisterAction` looks both levels up with `TryGetValue`, so the first trigger of a kind no longer throws.
- `AddCrumble()` registers `ActionRegistry` as `IActionRegistry` with `TryAddSingleton`, and calls `AddOptions()`.
- **More than planned: a trigger is registered once.** The code review showed that a second `AddCrumbs()` of the same library doubled its triggers, so each occurrence would run twice. For the crumbs themselves a second call changes nothing. `RegisterAction` now skips a trigger that is already there. Two equal attributes on one crumb still count as two, because each has its own delegate.

### 2. The state of the trigger grains

As planned. `TimeActionsSchedulerGrain` has `[PersistentState("scheduling")]`, `MessageActionPoolingGrain` and `VolumeActionPoolingGrain` have `[PersistentState("pooling")]`. The state records did not change.

### 3. The key of the polling grains

As planned. Both grains have the constant `KeyPrefix`, which their startup grains use too, and read the key from `GrainId.Key`. Another key gives, for example, `The grain key must be 'MessagePooling:' followed by the key of a queue, but is 'orders'.`

### 4. The registration of the scheduler's reminder

As planned: `StartScheduling` returns the task of the registration.

### 5. The Playground

As planned: `.WithReminders(redis)` in `Aspire.Host`, and the package `Microsoft.Orleans.Reminders.Redis` in `Orleans.Silo`.

Checked by hand under Aspire, in a copy with the time trigger added, a reminder every minute instead of every 10, and a crumb for every minute:

| Step | Result |
|---|---|
| Three silos start, and the scheduler with one of them | The reminder is in Redis under `…/reminders` |
| First tick, 60 seconds after the start | `Timed` runs. Its state is in Redis under `…/state/timeactionsscheduler/default/scheduling` |
| The silo that ran the scheduler is killed | The next tick comes on time on another silo, finds the time of the last one, and `Timed` runs for the next minute only |
| `GET /dev` | 200, also with the killed silo |

The plan wanted a restart of the silos. Killing the one that runs the scheduler checks the same, because the silo that takes over has only what is in Redis.

### 6. Out of scope

Unchanged from the plan. The two defects from the probe of the plan and two found later are now in `planning.md`:

- **`AddTimeActions()` never starts the scheduler** (424-194). It registers its startup task in the service container, and Orleans runs only those of the silo builder.
- **The first tick comes one whole period late** (all three): 10 minutes for time and volumes, 15 minutes for messages.
- **A queue that stays empty is no longer polled** (424-195). The interval grows with each empty poll. Once it is at its maximum, the next reminder that finds no message removes itself. Now that the interval is kept, the first empty poll after a restart can be enough.
- **The timer of a queue does not come back** (424-195). When it reaches the maximum interval it is disposed but not forgotten, so until the grain activates again only the reminder polls the queue. The code review found this one.

`planning.md` also has a new open decision. The scheduler runs every occurrence since the tick it remembers, so after a day without a silo a crumb of every 5 minutes runs 288 times in a row.

### 7. Tests

As planned, in the existing test projects.

| Suite | Before | Now |
|---|---|---|
| `SourceGenerator.Orleans/test` | 217 | 217 |
| `Runtime.Orleans/test` | 23 | 28 |
| `Runtime.Orleans/testint` | 42 | 58 |

- `TriggeredCrumbs` has crumbs with triggers of each kind. `TriggerRegistryTests` reads them from the registry with the values of their attributes and runs each one.
- `TriggerGrainTests` runs on `TriggerClusterFixture`: reminders in memory, `StateStore` as the default grain storage, and mocks of the Azure clients that find nothing. `StateStore` uses the serializer of the grain storage, as the Redis storage does, and remembers what each grain has read and written.
- The fixture registers two triggers for `QueueMessage` by hand. The message grain looks for this type, while declared triggers have `MessageModel` (424-195), so without them the grain would stop before it writes its state.
- Each fix was undone in a copy, and tests failed each time:

| Undone | Failed tests |
|---|---|
| `TryGetValue` in `RegisterAction` | 17 |
| The registration of `IActionRegistry` | 18 |
| `[PersistentState]` of the scheduler | 2 |
| `[PersistentState]` of the message grain, of the volume grain | 6 each |
| The key from `GrainId.Key`, in the message grain, in the volume grain | 6 each |
| The returned task of the reminder | 1 |
| The check for a trigger that is already there | 1 |

### 8. Documentation

As planned. `architecture.md` has the new sections "The trigger registry" and "What a silo with triggers needs", and `planning.md` lists what works, what does not, and steps 1 and 2 of milestone 3 as done.

## Code review

Three agents reviewed the change: the runtime code, the tests, and the Playground with the documents. For each of them another one tried to refute the findings with a probe of its own. Six findings came out of it, all of low severity. All six held and are fixed:

- A second `AddCrumbs()` doubled the triggers (section 1).
- `TriggerRegistryTests` ran only the first of two triggers on a crumb, and passed when the second one did nothing.
- The test of the queues had only one queue, and passed when only the first one was started.
- `architecture.md` said that a trigger can be added at run time. It now says to register it before the silo starts and the same on each silo, because each silo has its own registry and a trigger grain reads only the one of the silo it runs on.
- `architecture.md` said that without reminders a grain cannot register its reminder. It does not even activate.
- `planning.md` said that the grains work once something starts them. The message grains do not find the declared triggers yet.

The review of the tests also ran the cluster tests in 25 shuffled orders, on one and two processors, under load, in four cultures and on Linux (WSL), without a failure. The review of the Playground checked that the web client gets no reminder setting from Aspire, so it does not need the package.

## Not checked

- The message and volume grains against Azure Storage or Azurite. The tests use mocks, because the required check has no Docker.
- The state and the reminders of the message and volume grains in Redis. The Playground was checked with the time trigger only.
