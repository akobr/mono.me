# Time trigger on schedule

## Overview

This review covers [the plan](../2026-12-25%20Make%20the%20time%20trigger%20run%20crumbs%20on%20schedule.md) for issue 424-194, step 3 of milestone 3 in [planning.md](../../planning.md). A crumb with `[TimeAction]` now runs in an application that calls `AddTimeActions()`: at the first tick after its due time, in its time zone with daylight saving, and without waiting for other crumbs. What was due while the cluster was down is skipped. The code follows the plan, with four additions that came out of the reviews (sections 1 and 3).

The volume trigger did not change, and nothing starts it yet (424-196). The message trigger got its own change at the same time (424-195). It was merged first, so this one was rebased onto it.

## What Was Done

### 1. The scheduler starts with the silo

As planned, with two additions.

- `AddTimeActions()` registers `TimeActionsBootstrap` as an `ILifecycleParticipant<ISiloLifecycle>`, and the check of the new `TimeActionsSettings`.
- `StartScheduling` remembers the current time when there is no last tick, and registers the reminder when there is none.
- **More than planned: silos that start for the first time together.** While silos join a cluster, Orleans can have two activations of a grain for a moment. Both found no last tick, and the one that wrote second got an `InconsistentStateException`, which stopped the start of its silo. The scheduler now reads the state of the other one and goes on.
- **More than planned: a silo joins while a tick is in progress.** The scheduler handles one call at a time, so `StartScheduling` waited for the end of a running tick. A tick that takes longer than the response timeout of Orleans, 30 seconds, stopped the start of the silo that joined. Now `TimeActionsBootstrap` first asks `IsScheduling`, which Orleans answers also during a tick, and starts the scheduler only when it does not tick yet.

### 2. When the ticks come

As planned. The reminder ticks one second after each full interval of the UTC clock. `TimeActionsSettings.SchedulingInterval` is 10 minutes by default, and a changed one is taken at the next tick.

### 3. What a tick runs

As planned, with the table of the plan in `GetStartOfTickAsync`, and two additions.

- **More than planned: a failed write is tried once more.** The plan says that only a crash of the silo, or another silo that writes the state, can start the crumbs of a tick twice. That was wrong. When the storage saved the tick but its answer was lost, the next write got a conflict, Orleans dropped the activation, and the tick after it started a whole interval again. Now the scheduler reads the state again, and writes once more when it is old.
- **More than planned: a silo counts as active one minute after its start.** Orleans keeps the time when the process of a silo started, not when it became active. After a crash of all silos there are some 20 seconds between them. A tick that was planned in this time counted as lost while the cluster was up, so the next one ran an interval that should be skipped.

### 4. Time zones

As planned. Cronos gets the `TimeZoneInfo`, and the crumb gets its due time in UTC.

### 5. Start, do not wait

As planned. The generated delegate of a time trigger calls `IFlowClient.StartCrumbAsync` with the key of the crumb. Those of message and volume triggers still call the executor.

### 6. The Playground

As planned. Checked by hand under Aspire with three silos, an interval of one minute and a crumb for every minute. All times are UTC:

| Step | Result |
|---|---|
| Three silos start | The crumbs of 00:04, 00:05 and 00:06 start once each, between 3 and 50 milliseconds after the tick, which is one second after the minute |
| The silo of the scheduler is killed at 00:06:58 | Orleans cannot deliver the tick of 00:07:01. At 00:08:01 another silo starts the crumbs of 00:07 and 00:08, and goes on with 00:09 |
| All silos are killed at 00:09:59 and started again at 00:13:30 | The first tick, at 00:14:01, starts the crumb of 00:14 only. A warning says that what was due after 00:09:01 and not after 00:13:01 is skipped. 00:15 and 00:16 start as usual |

After the fixes of the code review the Playground ran again for some minutes, without killing a silo: one run for each minute.

After the rebase onto the message trigger it ran for three minutes with both triggers: one run for each minute, and a message that always fails went to its poison queue after three deliveries.

### 7. Tests

| Suite | Before | Now |
|---|---|---|
| `Actions.Time.Orleans/test` | 2 | 64 |
| `Runtime.Orleans/testint` | 61 | 66 |
| `SourceGenerator.Orleans/test` | 217 | 220 |

- `TestScheduler` runs the grain with mocks around it, and the test sends the ticks. `SchedulerTickTests` has the table of the plan, `TimeZoneTests` the daylight saving of New York and Stockholm, `SchedulerStartTests` the start and the interval, `SchedulerTriggerTests` the triggers that are wrong or fail.
- `SchedulerCluster` runs two silos with nothing but `AddCrumble().AddCrumbs().AddTimeActions()`, and moves the clock of the reminders. Its reminders and states outlive the cluster. `ScheduleTests` has the cases of the plan, with New York on the day when daylight saving starts.
- The suites of the runtime (82), the message (74, and 7 on Azurite) and volume (2) triggers and the journal (4) pass without a change.
- The cluster suite passed twelve times in a row, three at a time, some of them with two processors or Danish settings.
- The code was broken on purpose in 37 ways, in copies. Tests failed for 36 of them. The other one sets the remembered time after the crumbs instead of before, which makes no difference, because a failed start never leaves its trigger.

### 8. Documentation

As planned: `architecture.md` has the new section "The time trigger", and `planning.md` and `concept.md` follow it. In the published documentation `events.md` says when a crumb starts and what is skipped. The example in `introduction.md` had no parameter, which the build refuses, so it has one now. `deployment.md` names the package too.

## Review of the plan

Four agents tried to break the plan before the code was written. The first draft looked back a fixed time from when a tick comes, one interval and a minute. They showed that this runs exactly the hourly and daily crumbs after an outage, loses occurrences when the interval gets shorter, and loses a tick when a silo crashes. The planned time of a tick, and making up for one lost tick, came out of it.

CodeRabbit's plan in the issue was read as a second opinion. The plan says what was taken from it and what was not.

## Code review

Three agents reviewed the change: the scheduler, the tests, and the generator with the documents. For each of them another one tried to refute the findings, mostly with a probe of its own. Of 15 findings 14 held:

| Finding | What happened |
|---|---|
| Two silos that start for the first time together can stop one of them | Fixed, section 1. Seen in one of about 200 to 20 starts, depending on the probe, and in none of 600 with Redis as the membership table |
| One failed write can start an interval twice | Fixed, section 3 |
| A silo that is still joining counts as active | Fixed, section 3 |
| The cluster tests waited only for the last crumb of a tick, but the crumbs end in any order | Fixed. A probe saw it about once in 250 to 700 runs |
| A test that failed while the slow crumb was held never ended | Fixed |
| No test for occurrences exactly at a tick, a tick before the last one, and a stored time without its kind | Tests added |
| No test that a silo does not start when the scheduler cannot | Test added |
| 13 tests failed with Danish or Finnish settings | Fixed |
| Silos with different crumb libraries: the scheduler starts only the crumbs that its own silo knows, and nothing reports the others | Documented, see below |
| Five statements in the documents: the review that was not there yet, the log level of a wrong expression, the missing package name, "two package references", and the diagram of the projects | Fixed |

Refuted: a reminder that an older version registered keeps its odd ticks. No older version ever started the scheduler in an application, and no occurrence would be lost.

## Reviews of the pull request

CodeRabbit and a bot with Grok reviewed the pull request. For each group of findings one agent checked them against the sources of Orleans 10.4.2 and with probes, and a second one tried to break its verdict.

| Finding | Verdict |
|---|---|
| A failed question for the active silos skips a lost tick (CodeRabbit) | True and intended, and now in `architecture.md`. It needs a lost tick and a failing membership table one interval later. To run the interval anyway could run what was missed in an outage. To keep it open needs a second field in the state |
| Slow starts of crumbs can stop a silo that joins | Partly true, fixed in section 1. Starts are not slow: 10,000 took 0.2 seconds. But a storage that hangs, or a trigger registered by hand that waits for its work, has this effect |
| A start that fails is no error on its trace | True, fixed: the span `crumble.action` gets the status `Error`. The spans of the volume trigger and of `CrumbExecutor` still have no status |
| A tick slightly before its time waits a whole interval | Does not happen. Orleans waits until its own clock shows the time, and takes the time of the tick from the same clock: none of 500,000 waits ended early. The proposed tolerance takes a tick that is almost an interval late for the next one, which starts crumbs before they are due, or loses an interval |
| A wrong interval that comes at runtime is not checked | It is checked: .NET runs the check for each new value. The tick starts its crumbs and is remembered, then it fails, and the old interval stays. This is now in `architecture.md` |
| To make up for a lost tick, a silo must have been active for a minute | True, intended and documented. It does not depend on the interval |
| The storage of the cluster tests does not check versions | True, but it hides nothing. `WriteLastTickAsync` was broken in nine ways, and the unit tests found each. A lost answer and a conflict at the first start were run once in a cluster with real versions, and both work |
| `ReceiveReminder` does not check the name of the reminder | True, but the grain has only one |

## Open

- **Silos with different libraries.** There is one scheduler in the cluster, and it reads the trigger registry of its silo. The same goes for the volume trigger. For messages, each silo polls the queues of its own crumbs. The documents now say that all silos need the same libraries. To support different ones, or at least to report it, is a decision for 424-201, which defines the contract between triggers and hosts.
- **A wrong CRON expression or time zone** is a warning at each tick. The generator could report the expression in the build.

## Not checked

- The time trigger with a grain storage other than memory and Redis.
- A rolling update in which the silos have different intervals. The tests cover the change of the interval on one scheduler.
- A silo whose clock is wrong by more than the second between the full interval and the tick.
