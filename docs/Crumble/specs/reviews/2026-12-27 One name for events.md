# One name for events

## Overview

This review covers [the plan](../2026-12-27%20Call%20what%20starts%20a%20crumb%20an%20event%20everywhere.md) for issue 424-192. What starts a crumb by itself has one name now, *event*, in the code, in the generated code, in the telemetry and in all documents. It was "action" in the code, "event" in the published pages and "trigger" in the comments and the internal documents. The open decision "Naming" in [planning.md](../../planning.md) is gone.

It is a rename. No behaviour changes, except where a name is the identity of stored data, see section 4.

**What is different for a user:** nothing is published, so nobody has to change an application. The examples of the published pages have the attribute names of the code now. In a cluster that keeps its storage over this update, the grains of the time and volume events are new ones, see section 4.

## What Was Done

### 1. The rule

As planned. No alias and no `[Obsolete]` type has an old name.

### 2. Attributes, registry and generated code

As planned: the attributes in `Abstractions/src/Events/`, the model and the registry in `Runtime.Core/src/Events/`, `MessageModel` in `Runtime.Orleans/src/Events/`, and the generator, which looks for `TimeEvent`, `MessageEvent` and `VolumeEvent` and writes `EventRegistrations.g.cs`.

### 3. The packages of the events

As planned. The plan says "nine project folders", but there are six folders `Events.*` with eleven projects, five of them tests.

### 4. Names that are stored or sent

As planned: the metric `crumble.events`, the span `crumble.event` with the tags `eventType` and `eventTimeUtc`, the properties and columns `EventType` and `EventId` of the journal, and the two grains with their reminder `TimeEventsScheduling`.

**A cluster that keeps its grain storage and its reminders over this update** has new grains for the time and the volume events. They start as for the first time, and the log does not say so:

- **Some crumbs do not start.** What was due between the last tick of the old version and the first start of the new one starts nothing. The same goes for the blobs that came after the last sweep of the old version, or in the 30 seconds before it (the settling time), and for the pages that were left of an unfinished sweep.
- **Some crumbs start twice when silos of both versions run at the same time**, because the old and the new grains both work. These are the crumbs of what is due, or comes into a volume, between the first start of the new version and the last tick of the old one. When all old silos stop first, nothing starts twice.
- **The old reminders stay in the table**, and Orleans logs errors at each of their ticks. They do no other harm. They have to be deleted by hand, and only after the last old silo has stopped, because an old silo registers them again. They are `TimeActionsScheduling` of the grain `timeactionsscheduler/default`, and `VolumePooling` of each grain `volumeactionpooling/VolumePooling:{volume key}`.

The plan is wrong in one point: the first tick of the new time scheduler does not run what was due in the last interval. The scheduler stores the time of its first start before it registers its reminder, so it runs only what is due after that.

For the time events this was tried in a test cluster, see section 6. For the volume events it follows from the code.

### 5. The word "trigger"

As planned, with these details:

- **A sentence about the component, not the event, names the component.** "The trigger creates no container" is "the polling creates no container" now, because an event creates nothing.
- **The order of the registry in a test.** The generator registers the events in the order of its files, which are named after the classes. `EventCrumbs` comes before `ScheduledCrumbs`, while `TriggeredCrumbs` came after it. So `EventRegistryTests` expects the same rows in the new order.
- **The steps and one job of `Crumble.AllTests.yml` have new names**, such as "Message event tests on Azurite". The required check keeps its name.
- "Trigger" stays in the published pages as a verb, in the internal ones for the trigger bindings of Azure Functions, and in the names of older plans and reviews.

### 6. Verification

| What | Result |
|---|---|
| Full build of all Crumble projects | No error, and the same 84 warnings as before, rule by rule |
| Unit tests and cluster tests | All 735 pass, as many as before, after each of the four commits of code, on Windows and in the pull request |
| Integration tests on Azurite (`Journal`, message events, volume events, blob volumes) | All 49 pass in the jobs `journal`, `queues` and `volumes` of the pull request. They did not run on the development machine, where Docker did not answer |
| Generated code of the Playground's `Examples` project | Only new names |
| Old names outside the historical documents | None found |
| The update of a cluster that keeps its storage, time events only: two new silos start at 12:07 with the state and the reminder of an old scheduler whose last tick was at 12:00, and a crumb is due every 5 minutes. A temporary test, not committed | Without old silos 12:05 never runs, and 12:10, 12:15 and 12:20 run once each. With an old scheduler that still ticks, 12:05 runs once and the other three run twice. Without the old class Orleans logs "Could not deliver reminder tick" at each old tick |
| Site in `docs/42for.net` | Builds |
| Playground | Not run, because it needs Docker too |

### 7. The code review

Four agents reviewed the change, each for one question: the naming, the code, the documents, and the build with its workflow. Two others checked the findings. Nothing was wrong in the code or the build. Seven places were worded badly, and all are fixed:

- `architecture.md` said that a message event spreads the work over the silos. It is the polling of the queue that does this.
- `architecture.md` still called a time event a timer in one place.
- `overview.md` said that a volume event is a change in a source. It is a new entity by default.
- `CLAUDE.md` called the journal "event journaling", which has another meaning now. It records the executions of crumbs.
- `architecture.md` and `planning.md` had the date of the day before.
- Two comments in tests said that an event starts, or that the scheduler waits for an event. A crumb starts, and the scheduler waits for the delegate.

### 8. The reviews of the pull request

**CodeRabbit** had one comment, a minor one: the update can skip blobs, but `architecture.md` says "Nothing is lost". The fact is right, but that sentence is about something else: a silo that does not know the volume, where the grain keeps its type and its state. So the sentence stays. What a new class name means for a grain is now below the table of the grains.

**Grok** had two important findings and four small ones, on commit `67c004c`. One is fixed in another way than proposed:

- **The note about the update was incomplete.** It said nothing about time events that are lost, or about crumbs that start twice. Section 4 and the pull request say both now. The reason that Grok gave is wrong, though: it expected the first tick to go back one interval and to run the last time events again after each restart. A first start stores its time before the first tick, and a restart keeps the stored tick. Two tests check the first start: `The_first_start_remembers_its_time_before_it_registers_the_reminder` and `What_was_due_before_the_first_start_does_not_run`.

The others need no change here:

| Finding | Why not |
|---|---|
| The pull request links to a review document that does not exist | It was right for the commit that Grok read. The document came with the next push |
| The two copies of `TimeEventAttribute` differ | Right, and older than this change. 424-201 decides about the unused copies |
| The dictionaries of `EventRegistryOptions` are not safe for several threads | All events are registered through the options, before anything reads them |
| `Contains(model)` compares `Executor` by reference | This is enough to find a library that is added twice, and a test checks it |
| `Event` and `Executor` of `EventModel` are not `required` | Right, and worth doing, but it changes a public type and not a name. It belongs to the cleanup of the API before 1.0 |
| Dashboards, alerts and readers of the journal need the new names | They are in the table of the pull request. The two context properties of the journal were missing there and are added |
| Older plans and reviews keep the old names | As intended |

### 9. What is left

- `required` for the properties of `EventModel`, see section 8. No issue has it yet.
- The differences between the published pages and the code that are not about this name, such as the `DateTimeOffset` in the time example of the overview: 424-199.
- The unused copies of the attributes, `Events.{Time,Message,Volume}.Abstractions`, are only renamed: 424-201.
