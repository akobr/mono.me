# Make the time trigger run crumbs on schedule

Issue [424-194](https://linear.app/424fun/issue/424-194/make-the-time-trigger-run-crumbs-on-schedule), road map 1.0: "polish solution for Orleans". It is step 3 of milestone 3 in [planning.md](../planning.md), and one of the three triggers that block 424-201 (host-neutral abstractions).

## Problem

A crumb with `[TimeAction]` never runs in an application, because nothing starts the scheduler. Once it is started by hand, it has more defects:

- It waits for every crumb it runs, so a slow one holds up the rest.
- Its times are wrong in every time zone with daylight saving, and what a crumb gets as UTC is not UTC.
- After an outage it runs everything that was missed, one after another.

## Decisions from the issue

| Question | Answer |
|---|---|
| How close to its due time must a crumb start? | It is fine to run in the 10-minute tick of the reminder |
| Are occurrences that were missed while the cluster was down run later? | No, they are skipped |

Together they give one rule: **an occurrence runs at the first tick after its due time. When there was no tick because the cluster was down, it does not run.**

The issue does not say what happens when a tick is lost while the cluster is up, because one silo crashed. This plan makes up for it at the next tick, see section 3.

## Current State

From the code at `e7634ec03`, the sources of Orleans 10.4.2 and Cronos 0.13.0, and the probe of 424-191.

| What | Where |
|---|---|
| `AddTimeActions()` registers an `IStartupTask` in the service container. Orleans runs only what its silo lifecycle has, which `ISiloBuilder.AddStartupTask` adds | `src/Crumble/Actions.Time.Orleans/src/EntryPoint.cs:9` |
| `StartScheduling` registers the reminder each time it is called. Every silo that starts would call it, and each call moves the next tick. With a due time of zero the first tick comes one whole period later, so a silo that restarts every few minutes stops the schedule | `TimeActionsSchedulerGrain.cs:26` |
| The tick waits for all crumbs: `await Task.WhenAll(tasks)`, a P1 `TODO` | `TimeActionsSchedulerGrain.cs:65` |
| Times are shifted by `BaseUtcOffset`, which has no daylight saving. The shifted time, marked as UTC, is what the crumb gets | `TimeActionsSchedulerGrain.cs:46` |
| Without a limit, the tick looks back to the last one it remembers | `TimeActionsSchedulerGrain.cs:31` |
| One failing crumb fails the tick, and its other occurrences do not run | `TimeActionsSchedulerGrain.cs:101` |

Not waiting is more than leaving out the `await`. The generated delegate of a trigger calls the crumb through its executor, which is an ordinary grain call with the response timeout of Orleans, 30 seconds by default:

- A crumb that takes longer ends for its caller with a `TimeoutException`, although it goes on. It would be counted and logged as a failure.
- A call that waits longer than that for its turn is dropped, so an occurrence would be lost.

`IFlowClient.StartCrumbAsync` (424-193) has neither problem. The call ends when a silo has the start, and the start waits as long as it must.

What Orleans does with a reminder:

- It ticks at `StartAt + n × period`, and `TickStatus` has both values. It never ticks before that time, by the clock of the silo that sends it.
- A tick that no silo could send is not sent later. A tick that could not be delivered, because the silo of the grain has just crashed or the state of the grain could not be read, is logged and not repeated.
- A silo that takes over a reminder can send the same tick again, when its clock is a little behind.
- It takes its time from a `TimeProvider` with the key `ReminderTimeProviderNames.Reminders`, so a test can bring its own clock.

What Cronos does with a time zone, when it gets the `TimeZoneInfo`:

- A time that daylight saving skips runs at the moment of the change.
- A time that comes twice runs once, the first time. An expression with an interval, such as `*/30 * * * *`, runs in both hours.
- It throws when the start of the time span is after its end.

## Proposed Changes

### 1. The scheduler starts with the silo

- `AddTimeActions()` stays an extension of `IServiceCollection`, next to `AddCrumble()` and `AddCrumbs()`. It registers `TimeActionsBootstrap` as an `ILifecycleParticipant<ISiloLifecycle>`, which is what `AddStartupTask` does too. Calling it twice changes nothing.
- `TimeActionsBootstrap` calls `StartScheduling` in the stage `Active`. When the call fails, the silo does not start, as with any startup task: a missing storage or reminder service should not go unnoticed.
- `StartScheduling` does two things, each only when it is needed:
  1. When no last tick is remembered, it remembers the current time. This is the first start ever, and what was due before it is not run. It comes first, so that a start that fails halfway leaves no reminder without a remembered time.
  2. When there is no reminder, it registers one. A silo that starts later does not move the ticks.
- The scheduler reads the clock of the reminders, `[FromKeyedServices(ReminderTimeProviderNames.Reminders)] TimeProvider`, because it compares its times with theirs.

### 2. When the ticks come

- The reminder ticks one second after each full interval of the UTC clock: 12:00:01, 12:10:01, 12:20:01. What is due at a full interval, such as every 10 minutes or at a full hour in most time zones, starts within seconds. Anything else starts at most one interval later. The second is there because the clocks of two silos differ a little, and a tick just before 12:10 would leave the crumbs of 12:10 to the next one.
- The interval is a setting, `TimeActionsSettings.SchedulingInterval`, with 10 minutes by default. The message and volume triggers have settings for their intervals too. The Playground uses one minute, the shortest one that Orleans takes by default. A shorter one stops the start of the silo, with a message that names the setting.
- A changed interval takes effect at the first tick after the change. The tick sees that the period of its reminder is not the setting, and registers the reminder again. This is the last thing it does, so a failure costs nothing and the next tick tries again.

### 3. What a tick runs

Each tick has a planned time: the last `FirstTickTime + n × Period` that is not after `CurrentTickTime`, in whole seconds. A tick runs what was due **after the last tick that ran, up to its own planned time**, and remembers its planned time. So it does not matter how late a tick comes, and no occurrence is in two ticks.

| The remembered tick is | What it means | The tick runs what was due |
|---|---|---|
| the one before this one, or later | The normal case, also after a change of the interval | since the remembered tick |
| older, and a silo that is active now was already active at the lost tick | The cluster was up, but a silo crashed at a bad moment | since the remembered tick, but at most in the last two intervals: one lost tick is made up for |
| older, and no active silo was active then | The cluster was down | in the last interval |
| this one, or a little later | The tick was sent twice | nothing, and the remembered time stays |
| more than an interval later | The clock was wrong and is right again | in the last interval |
| missing | The state is lost | in the last interval |

- What is skipped is logged as a warning with its time span.
- The scheduler asks `IManagementGrain.GetDetailedHosts` for the start times of the active silos, and only when a tick was lost. When this fails, it takes the cluster as down.
- The limit of two intervals is there for the long troubles of a cluster that is up, such as a grain storage that is away for a day. It is the same burst as after an outage.
- The last tick stays in the grain state. It is set before the crumbs start and written after it. So a write that fails does not stop the crumbs, and the same activation does not run them again. Only when the silo crashes too, or another silo has written the state, can the next tick start them a second time.

When the cluster is down only between two ticks, nothing is missed: what was due in between runs at the next tick, as it would have without the outage.

### 4. Time zones

`CronExpression.GetOccurrences(from, to, zone, fromInclusive: false, toInclusive: true)` replaces the shifting by hand. The crumb gets the due time in UTC, with `DateTimeKind.Utc`, whatever the time zone of the trigger is.

A trigger with an unknown time zone or a wrong expression is logged at each tick, now always with the key of its crumb, and does not affect the others.

### 5. Start, do not wait

The generator writes another delegate for `[TimeAction]`:

```csharp
Executor = (services, input) =>
{
    var flow = …GetRequiredService<global::_42.Crumble.IFlowClient>(services);
    return flow.StartCrumbAsync("Reports.Daily.1f2e3d4c", input);
}
```

- The scheduler awaits the delegate, which now takes milliseconds, for all triggers at the same time.
- A start that fails is logged with the crumb and its due time, and the others go on.
- The delegates of message and volume triggers do not change: a message is deleted only after its crumb has succeeded.
- The outcome of a time trigger in `crumble.actions` now says whether the crumb was started. How the crumb ends is in `crumble.crumbs`, the log and the journal.

The occurrences of one crumb that fall into one tick are started one after another, but the scheduler does not wait for the first to end. So a crumb of every minute starts ten times at a tick of 10 minutes, and these runs overlap. A crumb that must not overlap itself sets `IsSingleAndSynchronized`, as it has to for any other caller.

### 6. The Playground

- `Orleans.Silo` references `Actions.Time.Orleans` and calls `AddTimeActions()`, with an interval of one minute.
- `TimeBasedCrumbs` says "every 5 minutes" next to `5 * * * *`, which is once an hour. It becomes a crumb for every minute, which prints its due time and the current time.

### 7. Tests

**Unit, `Actions.Time.Orleans/test`,** with the tick of the reminder called directly:

- Daylight saving: `America/New_York` in March (02:30 does not exist) and in November (01:30 comes twice), and the same local hour in summer and winter for `Europe/Stockholm`. The time is UTC.
- Each row of the table in section 3, with occurrences on and between the full intervals. Ticks that follow each other run each occurrence once, also when they come late.
- A wrong expression, an unknown time zone and a start that fails do not affect other triggers.
- The first start, a second start, a start without a reminder, the time of the first tick, a changed interval and one that is too short.
- The counts of 424-190, adapted to starts.

**Generator, `SourceGenerator.Orleans/test`:** a time trigger starts its crumb, and the other two call theirs.

**Cluster, `Runtime.Orleans/testint`:** clusters of two silos that have only `AddCrumble().AddCrumbs().AddTimeActions()`, a reminder table and a grain storage that outlive the cluster, and a clock for the reminders that the test moves. After each tick the test waits until the reminder is armed again, which Orleans reports through `ReminderEvents`: a clock that moves earlier jumps over the next tick.

- A crumb runs from its schedule, in a time zone with daylight saving, once for each due time although both silos start the scheduler.
- While a slow crumb runs, another one of the same tick and of the next tick runs.
- A tick is lost while the cluster is up, and the next one makes up for it.
- The cluster is down for a day, and the new one runs what is due since the tick before its first one, and nothing older.

Tests that change: `TriggerRegistryTests` lists every time trigger of the project and reads the input of a crumb right after its delegate, so it needs the new crumbs and has to wait. `TriggerGrainTests` creates the scheduler by hand.

**By hand:** the Playground under Aspire with three silos. The crumb of every minute runs once a minute. It goes on after the silo of the scheduler is killed, and after all silos were stopped for some minutes it skips these, except for the last interval.

### 8. Documentation

- `docs/Crumble`: `architecture.md`, `planning.md`, and `concept.md`, whose setup lacks `AddTimeActions()`.
- `docs/42for.net/crumble`: `events.md`, whose example gets a CET time that it will never get, and `introduction.md` and `overview.md`, whose examples have a time trigger but no `AddTimeActions()`. They say when a crumb starts, and what happens to occurrences during an outage.

## Out of scope

- Exact start times. If they are ever needed, a tick can set a grain timer for each occurrence of the next interval.
- Whether a trigger is an "event" or an "action" (424-192), and the example with `DateTimeOffset` in `overview.md`, which has its own issue.
- The contract between triggers and hosts (424-201).

## Alternatives considered

- **A grain timer for each due time, within 5 seconds** (the CodeRabbit plan). It is what the issue would need without the answer that the tick is close enough. It adds a timer that has to be rebuilt after each change of the activation, for a precision nobody asked for.
- **No memory of the last tick** (the CodeRabbit plan). It fits the timer. With ticks, the remembered time keeps two of them from running the same occurrence, or none.
- **Looking back a fixed time from when the tick comes,** one interval and a minute for a late tick. This was the first draft. What is due at a full hour is one second before its tick, so it is always inside that minute: after an outage, exactly the hourly and daily crumbs would run although they were missed.
- **Always looking back two intervals.** It needs no start times, but after an outage it runs more of what the issue wants to be skipped.
- **Never making up for a lost tick.** The simplest one. A daily crumb would not run on a day when a silo crashes seconds before its tick, although two others are up.
- **Skipping everything that was due while no silo ran, to the second.** It would also lose what was due before the outage and was waiting for its tick.
- **Calling the executor without waiting for it** (the CodeRabbit plan). A crumb of more than 30 seconds would be a failure in the log and the metric.
- **Starting the crumb by its key in the scheduler,** without a change of the generator. The registry would have a delegate for time triggers that nothing calls, and a trigger registered by hand could not bring its own.
- **An extension of `ISiloBuilder`** for `AddStartupTask`. It works the same, but splits the setup of Crumble into two places.

The CodeRabbit plan attached to the issue was read as a second opinion. Taken from it: registering the reminder only when there is none, the strictly later first occurrence, the dates for the tests of daylight saving, and the crumb of every minute in the Playground.
