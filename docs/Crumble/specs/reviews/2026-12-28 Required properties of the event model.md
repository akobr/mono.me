# Required properties of the event model

## Overview

This review covers [the plan](../2026-12-28%20Make%20Event%20and%20Executor%20of%20EventModel%20required.md) for issue 424-562. An event that is registered by hand without its attribute, or without the delegate that starts its crumb, does not compile any more. Before, it compiled and failed only in a running silo, with a message that did not say why.

**What is different for a user:** nothing for crumbs with `[TimeEvent]`, `[MessageEvent]` or `[VolumeEvent]`, because the generated code always set both. Code that creates an `EventModel` by hand has to set `CrumbKey`, `Event` and `Executor`. No package is published, so no application has to change.

## What Was Done

### 1. The model

As planned: `Event` and `Executor` in `src/Crumble/Runtime.Core/src/Events/EventModel.cs` are `required`. The generator, the runtime and the Playground needed no change.

### 2. The test helpers

As planned, in `EventRegistryTests.cs`, `EntryPointTests.cs` and `TestPolling.cs`. No test was added, removed or given another assertion. The time events of `EventRegistryTests` have the expression `0 * * * *`, which no test reads.

### 3. Documentation

As planned, in the section "The event registry" of `docs/Crumble/architecture.md`. It says three more things that whoever writes such a model needs, and that no compiler checks:

- `CrumbKey` and `Executor` need the key of the same crumb. Only the delegate decides which crumb runs.
- The delegate of a message has to wait for its crumb, or the message is deleted too early. The one of a time or a volume event should only start it.
- `IsSingleAndSynchronized` has to be set as the crumb has it.

### 4. Verification

| What | Result |
|---|---|
| Full build of all Crumble projects | No error. Both `CS8618` of `EventModel.cs` are gone, and the other 79 warnings are the same as on `main` |
| Unit tests and cluster tests | All 801 pass, as many as on `main` before the change |
| Integration tests on Azurite (`Journal`, message events, volume events, blob volumes) | All 62 pass on the development machine |
| A temporary project that references `Runtime.Core` | Compiles with a complete model. Without `CrumbKey`, `Event` or `Executor` it gets `CS9035` with the name of the property |
| The example of the documentation, in a temporary project with the generator and a crumb of that name | Compiles without a warning |
| Playground | Built, not run |

### 5. The code review

Three agents reviewed the change, each for one question: the code with its tests, the documents, and what is missing. Two others tried to refute the findings. Nothing was wrong in the code. The first one also took the recording delegate out of `TestPolling` in a copy, and 43 tests failed, so the delegate that does nothing hides no mistake.

| Finding | Result |
|---|---|
| `architecture.md` did not say that `CrumbKey` is part of the event id of a time event in the journal | Right, and added |
| Of several events of one crumb for the same volume or queue, only the first `Executor` and the first `IsSingleAndSynchronized` count | Right, but it matters only when the models of one crumb contradict each other. The documentation says now that the value has to be the one of the crumb |
| The plan says that the registry compares `Executor` by its reference | Not exact: two delegates are equal when they have the same target and the same method. What the plan concludes, that a model registered twice is kept once, is right |

### 6. What is left

Nothing of this issue. As the plan says, a `null!` that is set on purpose still fails only in the silo, and 424-201 decides where `RegisterEvent` belongs.
