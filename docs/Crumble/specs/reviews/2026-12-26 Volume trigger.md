# Volume trigger

## Overview

This review covers [the plan](../2026-12-26%20Make%20the%20volume%20trigger%20run%20crumbs%20for%20new%20entities.md) for issue 424-196, step 5 of milestone 3 in [planning.md](../../planning.md). `AddVolumeActions()` starts the polling with the silos. A new blob starts its crumbs once, also when all silos were stopped in between, and a synchronised crumb also starts for a changed blob. Nothing is remembered for each blob. The Playground shows it, and an integration test covers it on Azurite.

The code follows the plan. What the code review changed is marked in the sections and listed at the end.

**What is different for a user:** there was no working trigger before, so nothing breaks. The public types of the polling grains are gone, and the settings have `SettlingTime` in addition to `PoolingInterval`.

## What Was Done

### 1. What a sweep starts

As planned, in `VolumeActionPoolingGrain`. One detail: the listing asks for the metadata of the blobs, because the mark of a folder in a hierarchical account is there.

**From the code review:** a state that got lost is a warning also when a starting silo finds it, and not only a tick. After such a loss the silos are often restarted, so that is the more likely way.

### 2. The polling grain

As planned, with `VolumeActionPoolingState` and `VolumeSweep` as records.

**From the code review:**

- **The grain takes the mark "not stored" along when it moves** (`IGrainMigrationParticipant`). When a silo stops while a call waits for one of its grains, Orleans moves the grain to another silo and takes its state from memory along. After a failed write that is a position that the storage does not have, and the sweep went on from it. So more than one page could start twice.
- **A start that cannot store its time begins again** at the next call. Before, that call found the time in memory and registered the reminder, although nothing was stored.

### 3. Listing less

As planned: `Volumes.GetPrefixes`.

### 4. The path filter

As planned: `VolumeFilter`.

**From the code review:** a path must also begin with the literal beginning of the filter. The matcher takes `in//2026/a.txt` for `in/2026/a.txt`. A listing with the prefix `in/2026/` never has that name, but one for the filter of another crumb can. So the other crumb decided what this one got.

### 5. `AddVolumeActions()`

As planned, in `EntryPoint.cs`, with `VolumeActionsBootstrap`, `VolumePoolingSettingsValidator` and `Volumes` for the names of the containers.

**From the code review:** a silo that references the package without `AddVolumeActions()` now does nothing at a tick, as the plan says. It did so only without a `BlobServiceClient`. With one, it polled with the default settings and set the reminder back to 10 minutes. The internal setting `IsTurnedOn` tells the grain.

### 6. Start, do not wait

As planned, in `CrumbAssemblyEmitter` and `ActionModel`.

### 7. Telemetry

As planned. **From the code review:** the entry of a sweep in the log does not count a crumb that could not be started.

### 8. The Playground

As planned. Checked by hand under Aspire, with three silos and an interval of one minute:

| Step | Result |
|---|---|
| `POST /dev/files/in/a.txt` | The crumb runs once, at the next sweep |
| `in/b.txt`, and the silo of the grain is killed right after it | Another silo starts the crumb at the next minute |
| All silos are stopped, `in/c.txt` comes, the silos start | The crumb starts 36 seconds later |
| Two more minutes | Each file has exactly one run, and the logs of the silos have no warning of the trigger |

This was done before and after the fixes of the first code review, with the same result. Only the last change of the grain, the mark that moves along (section 2), came later. A cluster test covers it.

### 9. Tests

As planned, and the integration tests run in their own job `volumes` of `Crumble.AllTests.yml`.

| Suite | Before | Now |
|---|---|---|
| `Actions.Volume.AzureStorageBlobs.Orleans/test` | 2 | 126 |
| `Actions.Volume.AzureStorageBlobs.Orleans/testint` (Azurite) | none | 5 |
| `Runtime.Orleans/testint` | 66 | 69 |
| `SourceGenerator.Orleans/test` | 221 | 224 |

The unit tests use a container in memory (`TestVolume`) that lists as Azure does, with a clock of its own. The cluster tests of the runtime use it too, so the timer, the storage and the crumbs are the real ones there.

The code was broken on purpose in more than 60 ways, one at a time. Tests failed for each of them, for two only after a test was made stricter, and for one only after a new test (see Grok below). The most important ones:

| Broken | A test that fails |
|---|---|
| The two ends of the span | `An_entity_that_comes_during_a_sweep_starts_its_crumb_once_wherever_it_is`, `An_entity_from_the_second_of_the_first_start_is_new` |
| The clock of the silo instead of the one of the storage | `The_clock_of_a_silo_may_be_wrong` |
| A position from the future goes back to the present, without the settling time | `An_entity_too_young_for_the_sweep_that_corrects_the_start_is_not_lost` |
| New and changed are mixed up | `Only_a_synchronized_crumb_starts_for_a_changed_entity` |
| The sweep goes on although the position was not stored | `A_position_that_cannot_be_stored_holds_the_sweep` |
| A stop does not give the page up, or waits for the listing | `A_silo_that_stops_gives_the_page_up_without_a_position`, `A_silo_that_stops_does_not_wait_for_a_listing` |
| A listing without a limit | `A_listing_that_hangs_is_given_up_after_a_minute` |
| The prefixes of the update instead of those that the sweep began with | `A_sweep_finishes_with_its_prefixes_when_an_update_makes_them_narrower` |
| The grain moves without the mark that its position is not stored | `A_position_that_was_not_stored_holds_the_sweep_also_on_the_next_silo` (cluster) |
| `IsPooling` waits for the page | `A_silo_joins_while_the_storage_does_not_answer` (cluster) |
| The grain needs a client to activate | `A_silo_without_volume_actions_takes_a_tick_and_does_nothing` (cluster) |

### 10. Documentation

As planned.

## Code review

Four agents reviewed the change: the grain, the storage with the filter and the generator, the tests, and the documents. For each of them another one tried to refute the findings with a probe of its own. 22 of 23 findings held, four of them reported twice, and all but one are fixed:

- **Medium:** a cluster test waited for one of three crumbs and then expected all of them. It failed in 2 of 48 runs under load, and its job is required to merge.
- **Medium:** a lost state without a warning (section 1).
- The five other changes to the code above (sections 2, 4, 5 and 7), each of low severity.
- Two promises of the plan without a test: a silo that joins during a page, and a grain that activates without a client. Both have one now.
- `architecture.md` said that a wrong clock at the first start is noticed and corrected. That is so only when it is ahead by more than the time until the first tick. It now says what happens otherwise.
- A silo that does not know the volume keeps the grain until it stops, because each tick keeps it active. The log and `architecture.md` sounded as if another silo took over.
- A client with a `GeoRedundantSecondaryUri` can list the second location, which is behind the first one. Blobs that are missing there would never start their crumbs. The documentation says that the client must not have it. The trigger cannot find out.
- The public pages gave the interval as the longest delay, without the settling time, and did not say what a key can be.
- `*.*` in a filter also matches a name without a dot. This is how the matcher works, and the documentation says it now.

Not fixed here: a trigger attribute that is written through an alias registers nothing, and nothing reports it. That is older than this change and the same for all three triggers. It is in [planning.md](../../planning.md).

**The fixes were reviewed the same way**, by two agents and two that checked them. All nine findings held:

- **The first fix for the grain that moves was wrong.** It kept the grain from moving (`[Immovable]`). But then the calls that wait for it fail, and a silo that starts at that moment does not start. With a write of 400 ms in progress that happened in 12 of 40 tries, and in none before the fix. Now the grain moves and takes the mark along: 0 of 40.
- **Medium:** `architecture.md` said that a synchronised crumb starts when a blob is complete. It can start for the blob while it is still empty, and starts again after the last change. The plan has the same mistake in its limits.
- The longest delay left out the time of the sweep itself, `events.md` left out that the stop of the last silo loses the crumbs that wait, and `planning.md` said that every stop does.
- `architecture.md` did not say when a lost state gives no warning, and that the log entry of a sweep has only the pages since a restart.
- `events.md` took the first start of the application for the border between old and new files. It is the first start of the volume.
- A comment in `VolumeFilter` had an example that was not true.
- When a silo without `AddVolumeActions()` has the grain at the very first start, the first tick comes after the default interval. This happens once and loses nothing, so it is only documented.

**CodeRabbit** had seven comments on the pull request, one of them major, and looked at the fixes again. Six were right and are fixed:

- **Major:** the documentation promised too much for a crumb that only sends a message to a queue ("when every blob counts"). A start that is lost before it has sent its message is still lost. When that must never happen, the application that stores the blob has to send the message, and to send it later when it stopped between the two.
- `events.md` left out the time of the check itself in the longest delay, and `planning.md` said "once" without the page whose crumbs can start twice.
- The Azurite test of a restart stopped the silos as soon as the crumbs had run. The position is stored a moment later, so a stop between the two would have started them again. Now the test waits until the stored position is behind the blobs. It also compared the runs of two crumbs after waiting for only one of them.
- The cluster test of a position that was not stored waited one second for the silo to begin its stop. Now it asks the grain until it does not answer any more. The five deliberate mistakes in the code that this test is there for still make it fail, in each of four runs.

One is not done:

- **`in/*.txt` also finds `in//a.txt`.** The matcher skips an empty part in the name of a blob. Such a name mostly comes from a slash too many in an upload, and a crumb that silently never starts is worse than one that starts. It is documented and has a test now.

**Grok** had two important findings and five small ones, on a commit before the fixes for CodeRabbit. Four agents shared them, and each tried to refute its part with the source of Orleans 10.4.2 and of the Azure client and with probes. This was right and is fixed:

- **A setting that is too long for any date passed the start.** With a `SettlingTime` of `TimeSpan.MaxValue` each sweep failed with a warning and no crumb started. With such a `PoolingInterval` each tick logged an error when the reminder was already there. Now the silo does not start, as `architecture.md` says. The limits are the first and the last date of .NET, because every shorter value works, also a settling time of 30 days.
- **No test had a blob that comes shortly before a wrong first start is corrected.** There is one now.
- `architecture.md` left out the settling time in that correction. It also said that the log entry of a sweep is information "when it found something", which can be read as "when a filter matches".

These are not done, because they are wrong or not worth a change:

| Finding | Why not |
|---|---|
| A limit of 49.7 days for `PoolingInterval` | Orleans 10 has no such limit any more. Reminders of 50, 100 and 365 days were registered and ticked on a test clock |
| Settings are not checked when they are loaded again | They are. The options are validated each time they are created. With a wrong value each tick logs an error that names the setting, and the polling goes on after the correction, without a loss |
| A position from the future should go back to the present, not to the present less the settling time | That would lose new blobs for good. No sweep has looked at the last 30 seconds yet, and after a first start the first tick comes a whole interval later, so these blobs are new. Blobs from before the start count as new in two rare cases: when the settling time is longer than the interval and a clock is ahead by more than an interval, and after a lost state, when the old reminder ticks soon after the start. Their crumbs have not started before |
| The number of new or changed blobs should count only those that a filter matches | It is what the entry says, and it shows a filter that matches nothing. A page that is tried again is not counted twice |
| `IsFolder` should not create an enumerator for a blob without metadata | It creates none: 0 bytes were measured |
| The start should end when the silo is stopped during it | True, the start goes on to its end. That usually costs a second or two, and more only with a slow storage and many volumes. When the start gives up instead, the orderly stop becomes a failed start with four errors in the log. The time trigger starts the same way |
| A check for the storage of the grains | The first silo does not start without it, and the error of Orleans names it. Only a silo that is set up differently from the others would notice it later |
| `$logs` and `$blobchangefeed` as volumes | The files of the change feed are not finished when they appear. `$logs` is a container for a logging that Microsoft advises to replace. Of the names with a dollar sign, the blob trigger of Azure Functions also takes only `$root` and `$web` |
| Public types are gone or internal, which is a breaking change | True, but nothing was published, and only tests used them |

**A known rest:** a silo that starts in the moment when the silo of a trigger grain stops can still lose its call to that grain, in rare cases, and then it does not start. Its next start works. The time trigger makes the same calls, so a second try belongs to both. It is in [planning.md](../../planning.md).

## Not checked

- **A real storage account.** What Azure does with the times of a blob is from its documentation and from recordings of the real service in the repository of its SDK, not from a test of this trigger. That goes for accounts with a hierarchical namespace or with versioning in particular.
- A volume with millions of blobs. The calls and the time for it are calculated from smaller ones.
