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

**A cluster that keeps its grain storage and its reminders over this update** has new grains for the time and the volume events:

- The time scheduler starts as in a new cluster.
- Each volume counts as started for the first time. The blobs that came between the last sweep and the update start nothing.
- The reminders of the old grains have to be deleted by hand, because their grain classes are gone.

What Orleans does with such an old reminder was not tried. The plan expects an error in the log at each tick.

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

### 8. What is left

- The differences between the published pages and the code that are not about this name, such as the `DateTimeOffset` in the time example of the overview: 424-199.
- The unused copies of the attributes, `Events.{Time,Message,Volume}.Abstractions`, are only renamed: 424-201.
