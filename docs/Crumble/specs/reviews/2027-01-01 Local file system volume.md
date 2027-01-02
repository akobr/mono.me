# Local file system volume

## Overview

This review covers [the plan](../2027-01-01%20Add%20a%20local%20file%20system%20volume%20with%20a%20client%20and%20a%20trigger.md) for issue [424-482](https://linear.app/424fun/issue/424-482/add-a-local-file-system-volume-with-a-client-and-a-trigger). A folder can be a volume: `AddFileVolume(key, folder)` gives crumbs a client for its files, and `AddFileVolumeEvents()` starts crumbs for new ones. An application can have volumes in both stores, and says for each one where it is. The Playground shows it.

The code follows the plan. Where it differs, and what the code review changed, is marked in the sections.

**What is different for a user of the blob volumes:**

- `AddVolumeEvents()` is now `AddBlobVolumeEvents()`. It no longer says where the volumes are, so it needs `AddBlobVolumes()` or `AddBlobVolume(key)` next to it.
- The settings of the polling belong to a store. `Configure<VolumePoolingSettings>()` without a name has no effect any more. Use the callback of the call, `ConfigureAll`, or the name of the store.
- A silo does not start when a crumb listens to a volume without a store, or to one whose events are not turned on.
- The tag `blobPath` of the span is now `path`, and the log entry of a crumb that could not be started has `Path` instead of `BlobPath`.

What is stored did not change. The grain for blobs keeps its class name, its state and its reminder.

## What Was Done

### 1. Projects

As planned: `Volume.FileSystem`, `Events.Volume.Orleans` and `Events.Volume.FileSystem.Orleans` are new.

### 2. Which store a volume is in

As planned, with `VolumeMap`, `VolumeMapValidator`, `MappedVolumeClientFactory` and `AddVolumeStore<TFactory>()` in `Runtime.Core`.

**From the code review:**

- **The names of the stores are public**, `BlobStorage.StoreName` and `FileStorage.StoreName`. Settings that are bound with `ConfigureAll` do not follow a change of the configuration, so a user needs the name to bind them.
- **A volume that moves to another store** logs an information at each tick of the old grain. Before, a warning said that its events were not turned on, which was wrong.

### 3. What all polling shares: `Events.Volume.Orleans`

As planned: `VolumePoolingGrain<TState>`, `VolumeEventsBootstrap`, `IVolumePooling`, and the settings with a name per store.

**From the code review:** the mark "not stored", which a grain takes along when it moves, keeps its old name. It had a new one, so during an update a silo of the other version would not have found it.

### 4. The trigger for files

As planned: `FileVolumeEventPoolingGrain`, `FileSweep`, and `KnownFiles` for the 16 bytes of a file. Details that the plan does not have:

- **`Parts` keeps a folder inside another one while `Unlisted` is not empty.** Of the entries of both lists, the one closest to a file decides whether it is old. Without this, a part inside an unlisted folder would become old again.
- **A sweep that only forgets** and can be stored is followed by a normal sweep at the next tick, and not at once.
- When the state cannot be stored, a tick can log the warning twice: for the try at its begin and for the one at its end.

**From the code review:**

- **A dead mount is skipped.** .NET stops in the middle of a listing when one of the folders is a mount that does not answer, so one such mount in a volume would have stopped all its events. After such an exception the folder is listed again, with its files and the names of its folders apart. Then only the folder of this mount is skipped, with a warning.
- **A disk that goes away during a listing.** On Linux the listing goes on then, and has names of files that are gone. They counted as deleted, and would have started their crumbs again when the disk was back. Now such a file stays known until a later listing does not have its name, and the volume has to be there when a file of a listing is gone. A volume that has something when a sweep begins and nothing later counts as empty. In the first sweep of all this means that the first listing waits until something is there again.
- **A file with a time after the year 9999** counts as written at the last moment that .NET knows. Before, no sweep and no listing got past such a file.
- **The state has one more field, `UnreadSinceEmpty`.** After an empty volume, a known file with another time or length is new. That mark went away with the first complete sweep, also for a folder that this sweep could not read. Now it stays for such a folder.
- **A volume that can no longer be read in the middle of a sweep** is one warning, and not one for each file or folder.
- **A folder that may be listed but not entered** is one folder that cannot be read. With the listing in two parts, each folder in it was one.
- **A new filter while the volume is empty**: its folder can only be listed when something is there again, and the files that are there at that moment start nothing. This stays, because the other way would start all old files of a disk that comes back. A warning says it now, and so does `architecture.md`.

### 5. The client for files

As planned, in `FileVolumeClient`, with `VolumeFolder` for everything that touches the folder, and `FileStorage` for the rules of names. Details:

- **A name has at most 255 characters.** The plan has no limit. Linux counts bytes, so a shorter name with many letters outside ASCII can still be too long there. Then it is a missing file for a reader, and an error for a writer.
- **A write on Windows tries 100 times** with 20 ms between them, which takes two to three seconds. With a fixed time of two seconds, a busy computer had only a few tries.

**From the code review:**

- **A listing that ends early was not an error.** When the folder of the volume went away while a caller worked on the files, `GetItems` ended as if it was complete. It is an exception now.
- **One dead mount broke the listing of the folder it is in**, see section 4. Now only a listing that needs this mount is an error.
- **A write on Windows failed when another program had just deleted the old file.** It tries again now.
- The message about a file that cannot be replaced also names a missing right as a reason.
- A path with a part that is too long for the system gives no content. It was an exception.
- All ways to write the path of a device are refused for the folder, such as `//?/C:/data` or `\??\C:\data`.
- A folder that becomes a link after the one above it was listed is left out.

### 6. The build refuses `System.IO`

As planned, with `BannedSymbols.txt` in `Volume.FileSystem`, which both projects share.

### 7. Playground

As planned. Checked by hand under Aspire, with three silos and an interval of one minute, after the fixes of the first review:

| Step | Result |
|---|---|
| `POST /dev/drop/a.txt`, and a file with a time from 2020 is moved into `in/` | Both crumbs run once, at the next sweep |
| `POST /dev/files/in/b.txt`, the volume in Blob Storage | Its crumb runs once |
| `POST /dev/drop/a.txt` again | Nothing starts, because the crumb is for new files only |
| Everything in the folder is moved away for over a minute and comes back, then `a.txt` is replaced | Only `a.txt` starts its crumb again |
| `c.txt` comes, and two of the three silos are killed right after it | The crumb runs once, 83 seconds later |

### 8. Tests

As planned. The client and the trigger need no Docker, and run on Linux and Windows.

| Suite | Before | Now |
|---|---|---|
| `Volume.FileSystem/test` | none | 133 |
| `Volume.FileSystem/testint` | none | 71. Some skip themselves, because they are for the other system or need something that the computer or the user does not have: 5 on Windows and 4 on Linux |
| `Events.Volume.FileSystem.Orleans/test` | none | 159 |
| `Events.Volume.FileSystem.Orleans/testint` | none | 10. One skips itself on GitHub's Windows machines, because the rights of a folder do not hold for their user |
| `Runtime.Orleans/test` | 126 | 179 |
| `Events.Volume.AzureStorageBlobs.Orleans/test` | 127 | 90, because the 41 tests of the filter moved to the runtime |
| `Events.Volume.AzureStorageBlobs.Orleans/testint` (Azurite) | 6 | 7 |
| `Volume.AzureStorageBlobs/test` | 45 | 47 |

`RandomSequenceTests` and `RandomCrashTests` compare the grain with a simple model (`VolumeModel`) in random sequences of files, disks that go away, rights, filters and crashes.

What no test can have on every computer was tried in Linux containers with FUSE and tmpfs: a dead mount in the root and below it, a mount of another user, a volume that is unmounted or loses its rights in the middle of a listing, and a folder that becomes a link.

### 9. Documentation

As planned.

## Code review

Four agents reviewed the change: the client, the map of stores with the shared polling, the trigger, and the tests. For each of them another one tried to refute the findings with probes of its own.

All 30 findings held: 14 about the code, 15 about the tests, and one text in the log. None of them was of high severity.

**The code.** 12 of the 14 findings changed it. They are in sections 2 to 5. Two stay as they are and are documented:

- **A new filter while the volume is empty** (section 4). The fix that the reviewer proposed started every old file of a disk that came back, five of five in a test.
- **A silo that stops before it has listed a new folder forgets that it was asked to.** The grain can go to a silo of the old version, which does not know the new filter. Files that come until the next silo of the new version starts are old then. To prevent it, the grain would have to store what it was asked for. This is a small gap in an update, and `architecture.md` has it.

**The tests.** The reviewer changed the code in about 150 wrong ways, one at a time. Tests failed for about 120 of them. Some of the others change nothing that anybody can see. The rest were 15 findings, promises without a test that can fail. All have one now, and each new test was seen to fail with its mistake:

| Broken | A test that fails now |
|---|---|
| A sweep that only forgets counts a new folder as listed | `A_part_is_not_listed_while_the_state_cannot_be_stored`, which could not fail before |
| The state in the middle of a sweep has the new folders already | `A_crash_before_a_new_part_is_listed_leaves_its_files_old` |
| A stop in the last page removes the mark of an empty volume | `The_mark_of_an_empty_volume_stays_when_the_silo_stops_in_the_last_page` |
| A file without the right to read it ends the sweep | `A_file_that_nobody_can_open_starts_in_the_first_sweep_that_can` |
| A file that is deleted during the listing ends it, or a file of a cloud folder counts as a link | `A_listing_has_a_file_that_only_looks_like_a_link_and_not_one_that_is_deleted_meanwhile` |
| The client needs the turn of its grain, or uses files in it | `No_call_needs_or_holds_the_turn_of_a_grain` |
| `IsPooling` waits for the page | `A_silo_joins_while_the_disk_does_not_answer` (cluster) |
| The grain of a new volume begins on any silo | `The_grain_of_a_new_volume_begins_on_the_silo_that_has_it` (cluster) |
| A link is not refused | `A_link_is_refused_and_not_listed`, without a real link, which Windows does not let every account create |
| The temporary file of a write is not next to its target | `Content_is_written_next_to_its_file_and_nobody_sees_it_before_its_end` |
| A volume in another store needs a folder | `A_volume_in_another_store_needs_no_folder` |
| A volume with only refused names is empty | `A_volume_with_something_that_no_path_can_have_is_not_empty` |
| A silo without the volume begins a sweep | `A_silo_that_does_not_have_the_folder_lists_nothing` |
| The timer of a sweep does not keep the grain alive | Every test with a timer: `TestTimers` refuses such a timer |
| Details: how refused names are counted, a warning for a young file that is locked, `COM²`, a cancelled write that goes on | Cases in the tests for each of them |

One text in the log was wrong for files: after a failed page the next tick does not "go on from there", it tries again.

**One fix had broken something**, and only a new test found it. The first fix for a dead mount always listed the folders apart. Then a folder with a refused name above the one of a filter, such as `aux` for `aux/in/**`, was skipped without the warning about refused names. It is in this warning again (`A_name_that_no_path_can_have_is_a_warning_above_the_folder_of_a_filter_too`).

### The review of the fixes

The fixes were reviewed the same way: one agent for the code and one for the documentation, and for each of them another one that tried to refute the findings. All 13 findings held, and one of them was a limit that the documentation already had. One was of medium severity, the others of low.

**The code.** All seven findings changed it. Each new test was seen to fail without its change:

| Broken | A test that fails now |
|---|---|
| A disk that goes away during the first sweep of all is an empty volume, and later all its files are new | `A_disk_that_is_removed_during_the_first_sweep_has_its_first_listing_later` |
| A disk that is away for a moment during a listing loses files, which start their crumbs again | `A_disk_that_is_away_for_a_moment_during_a_listing_forgets_nothing` |
| A volume that may be listed but not entered is an empty list in `GetItems` | `A_volume_that_can_only_be_listed_is_an_exception_and_not_empty` (Linux), `A_volume_that_can_only_be_listed_cannot_be_read` |
| A folder like this is one warning for each folder in it | `A_folder_that_can_only_be_listed_cannot_be_read` |
| A volume that dies between two folders is one warning for each folder that is left | `A_volume_that_dies_between_two_folders_has_one_warning` |
| A folder whose files cannot be read stays open until the next garbage collection, so its disk cannot be unmounted | `The_folders_are_not_opened_when_the_files_cannot_be_read` |
| A second new folder in an empty volume has no warning | `Each_new_part_has_its_warning_while_the_volume_is_empty` |

The cases with a disk were also repeated in containers with real mounts, and with 100,000 files.

**The documentation.** The medium finding was about it. The documentation said that a disk that is away for a while starts nothing. This is wrong when a crumb writes into the empty mount point in the meantime: the volume is not empty then, all its files are forgotten without a warning, and they are new when the disk comes back. The polling cannot see the difference between this and a volume whose files somebody has deleted. So the documentation now says to register a folder on the disk, and not its mount point. Without the disk this folder is missing, so nothing is written or forgotten, and the first start waits for the disk too.

The public pages also say now that network shares have not been tested. Three other texts were corrected: what the log entry of a sweep counts, when `GetItems` is an exception, and that the names of files are in the journal too.

**What stays:**

- A disk that is away for a moment during the very first listing. The files that are gone in this moment are new in the next sweep, because nobody knows them yet.
- `GetItems` has nothing when the disk goes away during the listing of the volume's own folder, as with a disk that is not mounted. An exception would also come when somebody deletes the last file of an inbox in this moment.
- The warning about a new folder in an empty volume comes at each tick when the interval is longer than 15 minutes, because Orleans removes the grain from memory in between.

**These fixes were reviewed once more**, in the same way. Two findings of low severity held, and both are fixed:

- A file that is gone during a listing stays known since the fix above. In the first sweep after an empty volume this was wrong for a file that came back with another time: it counted as changed and not as new, so its crumb never started. Now the mark of the empty volume stays for its folder (`The_mark_of_an_empty_volume_stays_for_a_file_that_is_gone_during_the_listing`).
- The fix for a disk that goes away during the first sweep held only when the disk was back before the next one. Now the first listing waits as long as the volume is empty. When somebody really deletes the last file in the first sweep, the first file that comes later starts nothing, and the warning says so.

**What was tried at the end**, with the final code: 4,800 random sequences with the reviewer's own model lost nothing, and started nothing twice as long as the state could be stored. In them the disk also goes away for a moment in the middle of a listing. 2.5 million sweeps over a real disk that was mounted and unmounted all the time forgot nothing and started nothing.

### CodeRabbit

CodeRabbit has 13 comments on the pull request. They were taken as a second opinion, and each was checked in the code:

| Comment | Result |
|---|---|
| A silo with a volume event starts when no volume events are turned on at all | It is so, as with time and message events, and as it was before. A check would need a part of the events in each silo, and an application that only calls crumbs registers them too. `architecture.md` says it now |
| A name can have more than 255 bytes on Linux | Known (section 5) and in the tests. With a limit in bytes, existing files with long names, for example in Japanese, would start no crumb on Windows. `architecture.md` has it now |
| On Linux a file that is locked and still empty starts its crumbs | It is so. An empty file is not opened there, because it can be a pipe, and opening one waits for a writer. `architecture.md` has it now |
| Somebody can replace a file by a link between the check and the opening | It is so, and `architecture.md` had it only for folders |
| An upload that fails leaves a temporary file in the Playground | Fixed |
| The endpoint of the Playground takes names that the volume refuses | Stays. Any program can write such a file, and the warning of the sweep shows it |
| Four tests wait for a time and not for what has to happen, or leave something open when they fail | Fixed |
| Three tests use files without `IFileSystem` | Stays. It has no rights of Windows, no handles and no archives, and a program that unpacks an archive does not know it either |

### Grok

On 2027-01-02 a review by Grok was checked in the same way. It is of the commit `cc1929225`, so some of it was fixed or documented before it was read. Four things in it held:

| Finding | Result |
|---|---|
| A file is replaced without a flush, so after a power loss it can be empty or have half of its content | Fixed. `WriteContent` flushes to the disk before it renames (`Content_is_on_the_disk_before_it_replaces_the_file`). On Windows with an SSD a write took 2 to 7 ms longer |
| Hard links are not detected | True, and nothing tells one from a file. The documentation now says that only programs that you trust should be able to write into the folder |
| The comment in `KnownFiles` says too much about hashes of 64 bits | True. Somebody can make two names of their own that look the same, but not one that looks like the file of somebody else. The comment says so now |
| An empty mount point counts as the first listing | Known and documented. To wait for the first file would make the first file of each new inbox an old one. The advice to use a folder on the disk was not complete: this folder must not exist below the mount point too. CodeRabbit's second review had found this as well, and that a file which changed while its disk was away is new |

The others did not hold, or stay as they are:

| Finding | Why |
|---|---|
| Tests of the rights fail on Windows | Fixed in `758866bfe`, the next commit, in the way that the finding proposes. CI passes since then |
| Threads pile up when a disk does not answer | They do not. 100 ticks during a listing that hung started no second one, because the sweep still runs. A timeout like the one for blobs would leave a blocked thread behind each time, because .NET cannot cancel a listing. What does hold is that the polling of this volume stands still. Issue 424-615 has it for network shares |
| A link can be exchanged between the check and the opening | Documented, see CodeRabbit above |
| `.partial` files stay after a crash | Documented. A sweep that deletes them could delete the one of a slow writer |
| `Configure<VolumePoolingSettings>()` without a name has no effect | Planned and documented. No package was released, and `AddVolumeEvents()` is gone, so an application has to change this place anyway |
| The parts that were asked for are lost when the grain moves | Known, see "Code review" above. Taking them along helps only when Orleans migrates the grain, and a silo that stops mostly deactivates it |
| Upper and lower case, the reminder of the old store, the new name of the tag `path` | Intended and documented |
| The `LateTimes` tests run only on Linux | They run on Windows too |
| `ConfigureAwait(false)` is missing in some places | These run inside `Task.Run`, where there is no turn of a grain to go back to |
| The state is stored after every page | Only after a page that has started a crumb. Otherwise a crash would start the crumbs of several pages again |

## Not checked

- **Network shares.** The plan leaves them out, and the documentation says so.
- **macOS.** All tests ran on Windows 11 and in Linux containers.
- **An update with two real versions of an application.** The tests restart the grain with other filters, or start a silo that has more volumes.
- **More than 100,000 files.** A reviewer measured the sweep alone. On Linux, 100,000 known files took 0.6 to 0.8 seconds and a state of 1.6 MB. On Windows, 20,000 known files took 0.2 seconds, and 20,000 new ones 8.7 seconds, because each one is opened.
