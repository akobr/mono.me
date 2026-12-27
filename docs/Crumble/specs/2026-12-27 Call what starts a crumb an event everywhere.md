# Call what starts a crumb an event everywhere

Issue [424-192](https://linear.app/424fun/issue/424-192/choose-one-name-for-triggers-events-or-actions), road map 1.0: "prepare all abstraction and all core concepts". It settles the open decision "Naming" in [planning.md](../planning.md), and blocks 424-199, which aligns the rest of the published documentation with the code.

## Problem

The thing that starts a crumb by itself, a time, a message or a new entity in a volume, has three names:

| Where | Name | Example |
|---|---|---|
| Published documentation, `docs/42for.net/crumble/` | event | `[TimeEvent("42 */1 * * *")]` |
| Code, `src/Crumble/` | action | `[TimeAction("42 */1 * * *")]`, `AddTimeActions()` |
| Internal documentation, `docs/Crumble/`, and most comments, log messages and tests | trigger | "The time trigger" |

So an example from the published documentation does not compile, and a reader has to learn that the three words mean the same.

**The decision is made in the issue: the name is "event", in the code and in the documentation.** Nothing is published yet, so a rename costs nobody anything now. After the 1.0 packages it would break every application.

## Current State

From the code at `df7b49db5`.

| What | Where |
|---|---|
| `ActionAttribute`, `TimeActionAttribute`, `MessageActionAttribute`, `VolumeActionAttribute` | `src/Crumble/Abstractions/src/Actions/` |
| Unused copies of the three attributes | `src/Crumble/Actions.{Time,Message,Volume}.Abstractions/` |
| `ActionModel<TAction, TInput>`, `IActionRegister`, `IActionRegistry`, `ActionRegistry`, `ActionRegistryOptions` | `src/Crumble/Runtime.Core/src/Actions/` |
| The metric `crumble.actions` (`Telemetry.Actions`) | `src/Crumble/Runtime.Core/src/Telemetry/Telemetry.cs:17` |
| The span `crumble.action`, and the tag `actionType` on the span and the metric | `TimeActionsSchedulerGrain.cs:225`, `MessageProcessor.cs:144`, `VolumeActionPoolingGrain.cs:324` |
| The tag `triggerTimeUtc` on the span of a time event | `TimeActionsSchedulerGrain.cs:230` |
| The generator: it looks for the text `TimeAction`, `MessageAction` and `VolumeAction`, and writes `ActionRegistrations.g.cs` with `RegisterActions()` | `CrumbSyntaxReader.cs:233-256`, `CrumbAssemblyEmitter.cs:157-262`, `CrumbActionModel.cs`, `CrumbActionType.cs` |
| The check `CRUMB0006`, "Trigger does not match the crumb" (`TriggerMismatch`) | `CrumbDiagnostics.cs:51`, `CrumbValidator.cs:237-250,401` |
| `AddTimeActions()`, `AddMessageActions()`, `AddVolumeActions()`, `TimeActionsSettings`, the bootstraps and the grains | `src/Crumble/Actions.*.Orleans/src/` |
| The journal: the properties `#Crumble.Exec.ActionType` and `#Crumble.Exec.ActionId`, and the columns `ActionType` and `ActionId` | `src/Crumble/Journal.AzureStorageTables/src/` |
| Nine project folders `Actions.*` and test projects in them, with their assembly names | `42.mono.slnx:18-28`, `.github/workflows/Crumble.AllTests.yml` |
| The word "trigger" for the same thing | about 130 lines of `src/Crumble`, `docs/Crumble/{architecture,concept,planning}.md`, `CLAUDE.md`, `docs/github/workflows.md` |

## Proposed Changes

### 1. The rule

| Old | New |
|---|---|
| `Action` as this concept, in any name | `Event` |
| "action", "trigger" as a noun for this concept, in comments, messages, test names and documentation | "event": a time event, a message event, a volume event |
| `trigger` as a variable of the type `ActionModel<,>` | `model` |

These stay:

- `System.Action`, and "action" or "trigger" in their ordinary meaning, such as the triggers of a GitHub workflow or `RegisterOperationAction` of Roslyn.
- "Trigger" as a verb of plain English in the published documentation, where it does not name the concept.
- The existing files in `docs/Crumble/specs/`. They are historical, also when they mention the old names.
- `Pooling` in names such as `VolumeActionPoolingGrain`. It should be "polling", but it is another concept.

There are no aliases and no `[Obsolete]` types for the old names, because no package has been published.

### 2. Attributes, registry and generated code

| Old | New |
|---|---|
| `ActionAttribute` | `EventAttribute` |
| `TimeActionAttribute`, `MessageActionAttribute`, `VolumeActionAttribute` | `TimeEventAttribute`, `MessageEventAttribute`, `VolumeEventAttribute` |
| `ActionModel<TAction, TInput>.Action` | `EventModel<TEvent, TInput>.Event` |
| `IActionRegister.RegisterAction` | `IEventRegister.RegisterEvent` |
| `IActionRegistry.GetActions` | `IEventRegistry.GetEvents` |
| `ActionRegistry`, `ActionRegistryOptions` | `EventRegistry`, `EventRegistryOptions` |
| `ActionRegistrations.g.cs`, `ActionRegistryExtensions_{hash}`, `RegisterActions()` | `EventRegistrations.g.cs`, `EventRegistryExtensions_{hash}`, `RegisterEvents()` |
| `CrumbActionModel`, `CrumbActionType`, `CrumbModel.Actions`, `ReadActions` | `CrumbEventModel`, `CrumbEventType`, `CrumbModel.Events`, `ReadEvents` |
| `CrumbDiagnostics.TriggerMismatch`, "Trigger does not match the crumb" | `EventMismatch`, "Event does not match the crumb". The id `CRUMB0006` stays |

`EventAttribute` has the same short name as `System.Diagnostics.Tracing.EventAttribute`. That does not matter: it is an abstract base class that no application writes, and generated code uses only full names.

The folders `Actions/` in `Abstractions`, `Runtime.Core` and `Runtime.Orleans` become `Events/`, and so do the entries for them in the three `.DotSettings` files.

### 3. The packages of the events

| Old project and assembly | New |
|---|---|
| `Actions.Time.Orleans` | `Events.Time.Orleans` |
| `Actions.Message.AzureStorageQueue.Orleans` | `Events.Message.AzureStorageQueue.Orleans` |
| `Actions.Volume.AzureStorageBlobs.Orleans` | `Events.Volume.AzureStorageBlobs.Orleans` |
| `Actions.{Time,Message,Volume}.Abstractions` | `Events.{Time,Message,Volume}.Abstractions` |

With them go their test projects and namespaces, `InternalsVisibleTo`, `42.mono.slnx`, the project references and the paths in `Crumble.AllTests.yml`. The name of its required job, "Generator, runtime and cluster tests", stays, because branch protection asks for it.

| Old | New |
|---|---|
| `AddTimeActions()`, `AddMessageActions()`, `AddVolumeActions()` | `AddTimeEvents()`, `AddMessageEvents()`, `AddVolumeEvents()` |
| `TimeActionsSettings`, `TimeActionsSettingsValidator` | `TimeEventsSettings`, `TimeEventsSettingsValidator` |
| `TimeActionsBootstrap`, `MessageActionsBootstrap`, `VolumeActionsBootstrap` | `TimeEventsBootstrap`, `MessageEventsBootstrap`, `VolumeEventsBootstrap` |
| `ITimeActionsSchedulerGrain`, `TimeActionsSchedulerGrain` | `ITimeEventsSchedulerGrain`, `TimeEventsSchedulerGrain` |
| `IVolumeActionPoolingGrain`, `VolumeActionPoolingGrain`, `VolumeActionPoolingState` | `IVolumeEventPoolingGrain`, `VolumeEventPoolingGrain`, `VolumeEventPoolingState` |

The unused `*.Abstractions` copies are only renamed. What happens to them is part of 424-201.

### 4. Names that are stored or sent

These are names in data, so whoever already has such data notices the change:

| Old | New | Who notices |
|---|---|---|
| Metric `crumble.actions` | `crumble.events` | Dashboards and alerts |
| Span `crumble.action`, tag `actionType` | `crumble.event`, `eventType` | Dashboards and queries of traces |
| Tag `triggerTimeUtc` | `eventTimeUtc` | The same |
| Properties `#Crumble.Exec.ActionType`, `#Crumble.Exec.ActionId` | `#Crumble.Exec.EventType`, `#Crumble.Exec.EventId` | Nobody: only the journal reads them, and nothing in Crumble sets them |
| Columns `ActionType`, `ActionId` of the journal table | `EventType`, `EventId` | A reader of an existing table. They have always been empty |
| Grain types `timeactionsscheduler`, `volumeactionpooling` | `timeeventsscheduler`, `volumeeventpooling` | A cluster that keeps its grain storage and reminders over the update, see below |
| Reminder `TimeActionsScheduling` | `TimeEventsScheduling` | The same |

Orleans names a grain type after its class, so the two grains of the time and the volume events are new grains after the update. In a cluster whose storage survives the update:

- The time scheduler starts without a known last tick, and its first tick runs what was due in the last interval.
- Each volume counts as started for the first time: what came between the last sweep and the update starts nothing.
- The reminders of the old grains stay in the reminder table, and Orleans logs an error at each tick, because the old grain class is gone. They have to be deleted by hand.

`[GrainType]` with the old names would avoid this, but it would keep the old word in the stored data forever. Nothing is published, and the only known cluster is the Playground, whose Redis starts empty each time. So there is no migration. The review and the pull request say this.

`MessageProgressGrain` keeps its name, and so does its state.

### 5. The word "trigger"

- **Code:** comments, XML documentation, log messages, test names and the names of test classes. `TriggeredCrumbs`, `TriggerClusterFixture`, `TriggerGrainTests`, `TriggerRegistryTests` and `SchedulerTriggerTests` become `EventCrumbs`, `EventClusterFixture`, `EventGrainTests`, `EventRegistryTests` and `SchedulerEventTests`. `MessageTriggerTests` and `VolumeTriggerTests` become `MessageEventTests` and `VolumeEventTests`. `ActionBasedCrumbs` of the Playground becomes `EventBasedCrumbs`.
- **Internal documentation:** `concept.md`, `architecture.md`, `planning.md`, `source-generator-issue.md`, with their headings and the links to them. `concept.md` no longer needs its paragraph about the three names, and `planning.md` loses the open decision.
- **Published documentation:** the package `42.Crumble.Events.Time.Orleans`, `AddTimeEvents()` and the like, "event" in place of "trigger", and the notes "For now the attribute has the name `[MessageAction]` in the code" are gone. Other differences between these pages and the code stay for 424-199.
- **Repository:** `CLAUDE.md`, `docs/github/workflows.md`, and the step and job names of `Crumble.AllTests.yml`.

### 6. Commits

Each one builds and passes the tests:

1. Attributes, registry and generated code (section 2).
2. The packages of the events (section 3).
3. Stored and sent names (section 4, without the grains of commit 2).
4. The word "trigger" in the code (section 5).
5. Documentation (section 5).

### 7. Verification

- The build of all Crumble projects has no error and no warning that it did not have before.
- All Crumble tests pass, as many as before: the unit tests, the cluster tests, and the ones on Azurite.
- A search over `src/Crumble`, the documentation and the workflow finds "action" and "trigger" only in the meanings of section 1.
- The generated code of the Playground's `Examples` project has the new names.
- The site in `docs/42for.net` builds without a dead link.
