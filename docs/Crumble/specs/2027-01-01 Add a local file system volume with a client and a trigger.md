# Add a local file system volume with a client and a trigger

Issue [424-482](https://linear.app/424fun/issue/424-482/add-a-local-file-system-volume-with-a-client-and-a-trigger), road map 1.0: "polish solution for Orleans". It builds on the volume events ([spec](2026-12-26%20Make%20the%20volume%20trigger%20run%20crumbs%20for%20new%20entities.md), 424-196) and on the blob volume client ([spec](2026-12-26%20Finish%20the%20blob%20volume%20client.md), 424-197).

The issue is older than 424-192, which calls every trigger an *event*. This plan uses the present names: `[VolumeEvent]` for `[VolumeAction]`, `AddFileVolumeEvents()` for `AddFileVolumeActions()`, `Events.Volume.*` for `Actions.Volume.*`.

## Problem

Only Azure Blob Storage can be a volume. Without Azure, or its emulator, no crumb can start for a file or read one: not in local development, not in a test, not on a single server with a folder.

A folder cannot simply take the place of a container:

- The trigger for blobs finds new blobs by their time of creation, which only the storage sets. A file can arrive with any time. Measured on NTFS and in a Linux container, this is what such a trigger would do for files:

  | What happens to the file | Windows | Linux |
  |---|---|---|
  | Created in the folder | Found | Found |
  | Written under another name, then renamed | Found | Found |
  | Finished earlier and moved into the folder | **Missed** | **Missed** |
  | In a folder that is moved into the volume | **Missed** | **Missed** |
  | An older file, copied into the folder | Found, but **missed** after `robocopy` | **Missed** when the copy keeps the time |
  | Unpacked from an archive | Found, but **missed** when Explorer unpacks a zip | **Missed** |
  | Already there, and changed | Right, but **new** when a file is renamed over it | **New** |

- Nothing says in which store a volume is. `AddBlobVolumes()` makes Blob Storage the store of all volumes, and the trigger takes every `[VolumeEvent]` for a container.

## Questions from the issue

The issue has a recommendation for each. This plan follows all of them. The pull request asks the owner to confirm them.

| Question | Answer |
|---|---|
| Remember each file? | **Yes**, as 16 bytes for a file: a hash of its name, and one of its last write time and length. Nothing else gives the right result for every row of the table above. 100,000 files are 2 MB in the grain storage |
| What if the folder does not exist at the first start? | The first **complete** listing counts as the first start, so a disk that is mounted late does not start the crumbs of all its files |
| What does an empty folder mean? | When the volume had files and its folder has **nothing at all** in it, the sweep logs a warning and forgets nothing: on Linux a disk that is not mounted looks like this. The issue names a price: a file that comes back under a known name is changed, not new. For a folder that is itself the inbox, with a `report.csv` each day, a crumb would start once and never again. So the state also has a mark that the folder was empty, and in the next sweep a known file with another time or length is new. A disk that comes back has its files unchanged, so they start nothing |
| Which volume does a crumb get that no volume has started? | `default`, as 424-197 has decided. When the application names its volumes and `default` is not one of them, the crumb is not created, and the error in the log names its class |
| What about several silos? | One grain sweeps for the whole cluster, and the crumbs run on any silo. So all silos must see the same files. Where the folder is can differ from silo to silo |
| Share code with the blob trigger? | The map of stores and the path filter go to `Runtime.Core`. What the polling of both stores has in common goes to a new project `Events.Volume.Orleans`. The general contract of a trigger stays with 424-201 |
| This issue or 424-197 first? | 424-197, which is merged |

The mark is the one place where the plan goes further than the issue. It also adds four answers that the issue leaves open:

| Question | Answer |
|---|---|
| The state grows, and an entity of Azure Table storage holds 1 MiB. Split it, or set a limit? | **A documented limit.** One state per volume, as one block of bytes. With Azure Table storage as the grain storage it fits about 40,000 files, with Redis and Blob Storage there is no such limit. A split by folder would not help the most common case, one folder with many files |
| `AddBlobVolumes()` together with `AddFileVolume("scans", …)`? | The silo does not start. The issue wants an application with a file volume to name its blob volumes too, and a call that says "all volumes" cannot be one of them. The message says to use `AddBlobVolume()` |
| A crumb listens to a volume without a store, or to one whose events are not turned on? | The silo does not start, and the message names the crumb. This holds for blobs too: `AddBlobVolumeEvents()` alone no longer says where the volumes are, it needs `AddBlobVolumes()` or `AddBlobVolume(key)`. Otherwise a forgotten `AddFileVolume()` would become a container that does not exist, with a warning at each tick |
| A last write time in the future? | A time up to one `SettlingTime` ahead is a clock that is a little off, and the file waits. A later one was set by somebody, for example by a copy that keeps the times, and that happens when the content is complete. So the file counts as settled |

## Current State

| What | Where |
|---|---|
| `AddBlobVolumes()` replaces the `IVolumeClientFactory` with the one for blobs, so that every volume is a container | `src/Crumble/Volume.AzureStorageBlobs/src/EntryPoint.cs:14` |
| `AddVolumeEvents()` has the settings and starts the polling | `src/Crumble/Events.Volume.AzureStorageBlobs.Orleans/src/EntryPoint.cs:18` |
| The start of a silo takes the key of every volume event for the name of a container, and asks for a `BlobServiceClient` | `src/Crumble/Events.Volume.AzureStorageBlobs.Orleans/src/VolumeEventsBootstrap.cs:19` |
| The grain of a volume polls it: a reminder starts a timer, and each turn of the timer handles one page. What holds for every store (the order of state and reminder, the lost state, the stop of the silo, a state that was not stored, the span, the metric and the log of a start) is mixed with what holds for blobs (the span of time, the pages) | `src/Crumble/Events.Volume.AzureStorageBlobs.Orleans/src/VolumeEventPoolingGrain.cs` |
| The glob filter and the lookup of the crumbs of each volume are internal to the blob events | `VolumeFilter.cs`, `VolumeCrumb.cs`, `Volumes.cs` in the same folder |
| The trigger tells the crumb its volume, and the injected client opens it | `VolumeEventPoolingGrain.cs`, `src/Crumble/Runtime.Core/src/Volume/VolumeKeys.cs` |
| The rules of a path for all stores: no `\`, and no part that ends with a `.`. An empty part is fine, because a blob can have one | `src/Crumble/Runtime.Core/src/Volume/VolumePaths.cs` |
| The contract of the client, which each store has to keep | `src/Crumble/Volume.Abstractions/src/IVolumeClient.cs` |
| `IFileSystem` is used in the whole repository. No build check refuses `System.IO` | `Directory.Packages.props:158` |

What a probe with .NET 10 showed on Windows 11 and in a Linux container, beyond what the issue says:

- **A named pipe looks like an empty file** (`Attributes` is `Normal`, `Length` is 0), and opening it for reading blocks until somebody writes. One `mkfifo` in the folder would stop the trigger for ever.
- **A name that is not UTF-8** (Linux) is listed with `U+FFFD` in it, and no path opens that file. An unpaired surrogate in a path is written as `U+FFFD`, so it creates a file with another name.
- **A folder that can be listed but not entered** (`r--`) throws for each file in it, not for the folder.
- **Renaming over a file that is open** is an `UnauthorizedAccessException` on Windows, also with `FileShare.Delete`. On Linux it works, and the reader keeps the old content.
- **Opening a folder** as a file is an `UnauthorizedAccessException`, as a file without the right to read it.
- **Opening `<volume>/in` on Windows** also opens the folder `In`, and a listing that starts at a link shows what is behind it, without a link in it.
- **`LinkTarget`** opens the file on Windows: 2.3 seconds for 20,000 files, against 0.02 seconds for the attribute `ReparsePoint`, which the listing already has. Every link has this attribute.
- **`Exists` is false** for a file whose folder may not be entered, as if it were not there. `Length` throws the right exception.
- **.NET takes an advisory lock on Linux.** A program that wants a file for itself alone is noticed there too, when it is a .NET program.
- **`MockFileSystem`** opens a folder as an empty stream, moves a file over a folder, does not follow links, and cannot create a link to nothing. Links have the attribute `ReparsePoint` and a `LinkTarget`, as on a real system.

Two models showed what the first draft of the trigger got wrong: the one of the state (in 100,000 random sequences of events the rules below start no old file, lose no new one, and start none twice without a crash), and one with two silos of Orleans 10.4.2. With Azure Table storage as the grain storage, a state of 46,000 files in one folder was stored, and 38,000 in 4,000 folders. More than 983,040 bytes of JSON are an exception.

## Proposed Changes

### 1. Projects

| Project | Content |
|---|---|
| `Runtime.Core` | New: `VolumeMap` (section 2), and `VolumeFilter`, now public. It needs `Microsoft.Extensions.FileSystemGlobbing` |
| **`Volume.FileSystem`** (new) | `AddFileVolume()`, the client, and the listing of a folder, which the trigger uses too |
| **`Events.Volume.Orleans`** (new) | What the polling of all stores shares: the settings, the start of the polling, the base of the grains, and the start of a crumb |
| `Events.Volume.AzureStorageBlobs.Orleans` | Keeps the grain for blobs and its state. `AddVolumeEvents()` becomes `AddBlobVolumeEvents()` |
| **`Events.Volume.FileSystem.Orleans`** (new) | `AddFileVolumeEvents()` and the grain for files |

The assemblies are `42.Crumble.<project>`, the namespace is `_42.Crumble`.

Orleans takes the type of a grain from its class name, and the state and the reminder belong to that type. So `VolumeEventPoolingGrain` keeps its name and its state, and the one for files is `FileVolumeEventPoolingGrain` with an interface of its own.

### 2. Which store a volume is in

```csharp
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddFileVolume("scans", "/mnt/data/scans")
    .AddBlobVolume("invoices")
    .AddFileVolumeEvents()
    .AddBlobVolumeEvents();
```

`VolumeMap` in `Runtime.Core` says for each key which store it is in, and for a file volume also its folder. The clients and the triggers of all stores ask the same map. It is an options class, which the calls fill.

```csharp
public sealed record VolumeRegistration(string VolumeKey, string Store, string? Folder = null);

public sealed class VolumeMap
{
    public string? StoreOfAll { get; set; }             // of an application that names no volume
    public IReadOnlyCollection<VolumeRegistration> Volumes { get; }
    public void Add(VolumeRegistration volume);
    public VolumeRegistration? Find(string volumeKey);
}

// for a store: its factory of clients, and the map to add volumes to
public static OptionsBuilder<VolumeMap> AddVolumeStore<TFactory>(this IServiceCollection services, string store);
```

- **The clients.** Each store registers its `IVolumeClientFactory` under its name as a keyed service. The one `IVolumeClientFactory` of the application is then `MappedVolumeClientFactory`. It takes the key of the volume from the context, asks the map and passes the call on. A custom factory that an application registers after the stores still wins, for example `NullVolumeClientFactory`.
- **An application with only blobs** names no volume, as today: `AddBlobVolumes()` sets `StoreOfAll`.
- **When the host starts**, a validator of the map refuses a volume in two places (two stores, or two folders), and `AddBlobVolumes()` next to a volume in another store. The message names the volume, and the crumbs that listen to it. The same registration twice is one.
- **When the polling starts**, a volume event whose volume has no store stops the silo, and so does one whose store has no events turned on. The message names the crumb.
- **A client for a volume without a store** is an `InvalidOperationException` with the key and the calls that register a volume. `CrumbExecutor` logs it with the class of the crumb.
- `AddBlobVolume(key)` refuses a key that cannot be the name of a container in the call itself.

### 3. What all polling shares: `Events.Volume.Orleans`

Almost all of it is moved from the blob events.

- `VolumePoolingSettings` and its validator. Each trigger has its own settings, as named options under the name of its store: `AddFileVolumeEvents(settings => …)` does not change the interval of the blobs. So `Configure<VolumePoolingSettings>()` without a name has no effect any more, and `ConfigureAll` is the call for all stores. The documentation says so, and a message of the validator names the store.
- `VolumeEventsBootstrap` starts the polling of each volume at the stage `Active`. It asks the map for the store, and the `IVolumePooling` of that store checks the volume and calls its grain.
- `VolumePoolingGrain<TState>`, the base of both grains: the key, the reminder, the timer with one page per turn, the state that is stored before anything else starts, its flag in a migration, the lost state, and the start of a crumb with its span, metric, log entry, volume and event. A store adds its first state, the work of one page, and whether a sweep has to begin at once.
- A grain can be on a silo that does not know its volume, or has no events of its store. So it takes everything of its store as optional, and does nothing there but keep the reminder.
- The tag `blobPath` of the span becomes `path`, because it is now the one of every store.

Three tests of the blob events change for more than the name of the call: the settings now have a name (`TestPolling`, `EntryPointTests`), and the tag of the span (`VolumeEventSpanTests`).

### 4. The trigger for files

#### What it remembers

```csharp
[GenerateSerializer]
internal sealed record FileVolumeEventPoolingState(
    [property: Id(0)] string[]? Parts,          // the folders that were listed completely; null before the first start
    [property: Id(1)] string[]? Unlisted,       // folders in these parts whose files are old, because nobody could read them
    [property: Id(2)] byte[]? Files,            // for each folder its path, and 16 bytes for each of its files
    [property: Id(3)] bool WasEmpty = false);   // the last sweep found nothing at all in the volume
```

For each file two hashes of 8 bytes: of its name, and of its last write time and length. The hashes are the start of a SHA-256, so they are the same in every version, and nobody can give a file a name that looks known. The files are grouped by folder, because a sweep can only say of a whole folder which of its files are gone.

A **part** is the folder that a filter needs: the text before its first `*`, cut after the last `/`. `in/invoice-*` needs `in/`. So a folder is always listed completely, and a sweep can say which of its files are gone.

#### How a sweep walks

It begins at the folder of the volume and goes down to the folders of the parts, name by name as the listings have them. It never opens the folder of a part directly. So `in/**` does not find the folder `In` on Windows, a part that is a link is not followed, and a filter such as `C:/Windows/**` finds nothing. In each listing it skips:

- links: the attribute `ReparsePoint` and a `LinkTarget`, which is read only when the attribute is there,
- the names that the client refuses (section 5), with one warning per sweep that has their number and one example,
- the temporary files of the client.

The listing of one folder is read in one go, and only name, time and length of each file are kept. A listing that stays open while crumbs start could miss a file that somebody replaces.

#### What a sweep does

| The file | Result |
|---|---|
| Unknown, in a part that was listed before | New: starts all crumbs whose filter matches |
| Unknown, in a part that is listed for the first time, or below an entry of `Unlisted` | Remembered, and nothing starts |
| Known, with the same time and length | Nothing |
| Known, with another time or length | Changed: starts the matching crumbs with `IsSingleAndSynchronized`. After an empty volume (`WasEmpty`) it is new |
| Known, and its folder was listed without it, or a folder above without this folder | Forgotten |

*Another*, not *later*: a file that is renamed over a known one can be older.

Before a file starts a crumb, the sweep reads its time and length again (`Refresh()`), because on NTFS a listing has old values of a file that is open. It compares these values again and remembers them, not the ones of the listing. Then:

- **It is younger than `SettlingTime`**: it waits for the next sweep.
- **It cannot be opened for reading**, because of a lock or a missing right: a warning with its path, and it waits too. So its crumbs start at the first sweep that can open it. The file is opened with `FileShare.ReadWrite | FileShare.Delete` and closed at once.
- **It is gone**: nothing. This is no error.
- **It is empty**: it is not opened, except on Windows, because it could be a pipe.

What the state has of a file that waits stays as it was: a new file stays unknown, and a changed one keeps its old time and length. Otherwise a changed file would be new at the next sweep. A known file that is new because of `WasEmpty` is forgotten instead, so it is still new then.

Files that start no crumb are remembered without any of this. So a later filter does not take them for new.

#### The first start, and a wider filter

`Parts` are the folders that a sweep has listed from begin to end. The first start stores an empty list, registers the reminder, and starts the first sweep at once, in a turn of the timer: the start of the silo does not wait for it. With the first tick, one interval later, all files that come until then would count as old. The sweep remembers all files, and when it is complete, its parts go into `Parts`. When it is interrupted, the next tick begins it again.

A wider or a new filter is the same for its part of the volume. Its sweep has to begin at once too, also in a rolling update, when the grain is still on a silo of the old version. So each silo that starts tells the grain which parts it needs:

```csharp
internal interface IFileVolumeEventPoolingGrain : IGrainWithStringKey
{
    [AlwaysInterleave]
    Task<bool> IsPooling(string[] parts);   // notes the parts, and is false when somebody has to call StartPooling()

    Task StartPooling(string[] parts);
}
```

The grain notes the parts that it does not have and lists them, in a sweep that begins now or right after the one that is running. To remember files it needs no crumb, so an old silo can do it. A silo that joins during a sweep does not wait for a page. The grain has `[PreferLocalPlacement]`, so that the one of a new volume begins on the silo that knows it.

Parts that no filter needs any more stay in `Parts`, with their files. So during a rolling update the old and the new version do not forget each other's files.

#### What can be missing

| What happens | Result |
|---|---|
| The folder of the volume does not exist or cannot be read | A warning, and the sweep ends. Nothing is forgotten |
| The folder of the volume has no entry at all, and the state has files or `Unlisted` | The same, with one warning when it happens and not at each tick. The state gets the mark `WasEmpty`, until a complete sweep |
| A folder below cannot be read | A warning with its path. Its files, and all below it, stay as they are. When its files would count as old now, it becomes an entry of `Unlisted` |
| A folder of `Unlisted` was read, or the one above it was listed without it | The entry goes away at the end of the sweep, and not before: after a crash in the middle, the rest of its files must still be old |
| A folder is deleted during the sweep | Nothing. The next sweep forgets its files. When the folder of the volume is gone or empty too, the sweep ends with a warning, because a disk was removed |

#### Pages

- A page is 5,000 entries, from as many folders as it takes, or a part of one large folder. A thread of the pool (`Task.Run`) does everything that touches a file: the listing, `Refresh()` and the opening. It can take seconds, and a turn of the grain must not block its thread.
- The crumbs of a page start in the turn. Then the state is stored, when a crumb of the page has started. Everything else that has changed is stored at the end of the sweep. So a sweep without news writes nothing, and a crash starts the crumbs of at most 5,000 files again.
- The walk itself is not stored. After an interruption the next sweep begins at the front, and what is known starts nothing.
- When the silo stops, all crumbs of the file that is just starting start, and then the state is stored with this file. So a stop starts no crumb twice. The sweep does not wait for a file system that hangs.
- While a state cannot be stored, nothing else starts, as for blobs. But the state of files can be too large for the storage, and then it can only get smaller when files go. So the next tick tries to store it again, and when that fails, it sweeps without starting a crumb or remembering a file, only to forget the ones that are gone. The warning has the number of files and the size of the state.

### 5. The client for files

`AddFileVolume(key, folder)` comes with `IFileSystem` (`TryAddSingleton<IFileSystem, FileSystem>()`) and the client. The folder must be a full path, and not one with `\\?\` or `\\.\`, or the host does not start. It can be a link itself. Nothing ever creates it.

**Names.** A path follows the rules of all stores (`VolumePaths`). In a file volume each part must also be a name that means one file on every system, or the path is an `ArgumentException`. The list is fixed and does not ask the system:

- no empty part, so no `/` at the begin or the end and no `//`,
- none of `\ : * ? " < > |`, no control character, no `U+FFFD` and no half of a surrogate pair,
- no `.` and no space at the end,
- none of the names that Windows reserves: the text before the first dot, without spaces at its end, is not `CON`, `PRN`, `AUX`, `NUL`, `CONIN$`, `CONOUT$`, or `COM` or `LPT` with a digit (also `¹`, `²` or `³`), in upper or lower case. Windows 11 no longer shows a mistake in this list, older versions do,
- not the name of a temporary file of the client.

So full paths, drive letters, `..` and alternate data streams are refused. As a last check, `GetFullPath` must return the full path of the folder, followed by exactly the parts of the path. It finds short names such as `LONGFI~1.TXT`, which open another file. The folder itself can be in any form, and it is resolved at each call, because Windows can do that for a short name only when the folder is there.

**Links.** Before a file is opened, each part of its path below the folder of the volume is checked. One with a `LinkTarget` is an `ArgumentException`, because the path leads somewhere else. The check is for links that are there, not against somebody who exchanges a folder in this very moment.

| Method | What it does |
|---|---|
| `GetContent` | Opens the file with `FileShare.ReadWrite \| FileShare.Delete`, so that a reader does not stop a writer that shares the file. `null` when there is no such file, or when it is a folder. This comes only from the exceptions that say it, never from `Exists`: a file in a folder that may not be entered is an exception. An empty file is an empty stream without being opened, except on Windows, because of pipes |
| `WriteContent` | Refuses a stream that stands at its end, as the client for blobs does. Creates missing folders below the one of the volume. Writes a file `.<guid>.partial` next to the target and renames it over the target, so that nobody reads half a file. On Windows a file that is open cannot be replaced, so it tries again for two seconds (`UnauthorizedAccessException`, or the sharing violation that a virus scanner causes). Then it throws and says that the file is open, maybe by the crumb itself. A folder or a read-only file in its place is an exception at once. A failure deletes the temporary file |
| `GetModel`, `WriteModel` | `System.Text.Json` with `VolumeSettings.SerializerOptions`, and the same results as the client for blobs: a missing file, a `null`, JSON that does not fit. A model is serialised in memory first |
| `GetItems` | All files whose path starts with the text, in all folders below, found by the same walk as the one of the trigger. So it compares upper and lower case on every system, and shows nothing behind a link. It skips links, refused names, temporary files, and folders below the one of the volume that it may not read. A refused name in the text is an `ArgumentException`, and a folder that is not there is an empty list |

In each method a folder of the volume that is missing or cannot be read is an exception. An empty list or a `null` would say that all files are gone.

`IVolumeClient` promises that a reader never gets a mix of two versions. A file that another program changes in place breaks that, and no store can prevent it. So the contract says: when it is replaced as a whole, as `WriteContent` does. It also says that a store can refuse more names than the two rules for all.

Everything that touches a file runs on a thread of the pool, and no method goes on in the turn of the grain that calls it, as in the client for blobs.

### 6. The build refuses `System.IO`

`Volume.FileSystem` and `Events.Volume.FileSystem.Orleans` get the package `Microsoft.CodeAnalysis.BannedApiAnalyzers` with one shared `BannedSymbols.txt`: `File`, `FileInfo`, `Directory`, `DirectoryInfo`, `FileSystemInfo`, `Path`, `FileStream`, `FileSystemWatcher`, `DriveInfo`, `RandomAccess`, the constructors of `StreamReader` and `StreamWriter` that take a path (one line for each), and `System.IO.Enumeration`. `RS0030` is an error there. `Stream`, `FileMode` and the exceptions stay allowed.

### 7. Playground

- The Aspire host creates a folder `42-crumble-playground` in the temporary folder of the user, and gives its path to the three silos, which share it.
- The silo registers `AddBlobVolume("default")`, `AddFileVolume("drop", folder)` and both events.
- A crumb of the examples starts for `in/**/*.txt` of the volume `drop`, reads the file, and writes a model to `out/`.
- `POST /dev/drop/{name}` of the development application writes the body of a request into `in/`, under another name first, as a program that hands over files should.

### 8. Tests

| Where | What |
|---|---|
| `Runtime.Orleans/test` | The map: named volumes, all in one store, two stores, two folders, no store. `VolumeFilterTests` move here with the class |
| `Events.Volume.AzureStorageBlobs.Orleans/test` | The tests stay, but for the three of section 3. New: the blob grain leaves a volume in another store alone, a volume without a store, a store without its events |
| `Volume.FileSystem/test` | The client on `MockFileSystem`: names, links, all methods, listing, registration |
| `Volume.FileSystem/testint` | The client in a real temporary folder: links and junctions, replacing an open file, pipes, names that are not UTF-8, folders without rights, upper and lower case, short names |
| `Events.Volume.FileSystem.Orleans/test` | The grain on `MockFileSystem`: each row of the tables in section 4, the order of starting and storing, restarts, crashes, a stop of the silo, wider and narrower filters, a silo that asks for other parts, a state that is too large. And random sequences of events against a simple model |
| `Events.Volume.FileSystem.Orleans/testint` | A cluster in the test process on a real temporary folder: each row of the table in *Problem*, silos that stop and start, reading and writing through an injected client |
| `Events.Volume.AzureStorageBlobs.Orleans/testint` | A cluster with a blob volume and a file volume (Azurite, so it is in this project) |

`Crumble.AllTests.yml`: the four new projects need no Docker, so they become steps of the required job `tests` on Linux. A new job `files` runs the same four on `windows-latest`.

### 9. Documentation

`IVolumeClient.cs` (its contract), `docs/Crumble/architecture.md` (projects, volumes, what a silo needs, grains, volume clients, extension points), `concept.md`, `planning.md`, `docs/42for.net/crumble/events.md`, `overview.md`, `introduction.md`, `deployment.md`, `docs/github/workflows.md` and `CLAUDE.md`.

## Limits

They go into the documentation:

- A file that another program is still writing is noticed only while its last write is younger than `SettlingTime`, or when the writer has locked it: on Windows, and on Linux only for .NET programs. A writer that pauses longer starts the crumbs with half a file. It should use a name that the filter does not match, and rename the file at the end. A program that changes a file in place, instead of replacing it, can also give a reader a mix of both versions.
- On Windows a file that is open cannot be replaced. A crumb that writes the file it has read must close the stream first.
- A file or folder that is renamed inside the volume is new. One that is deleted and created again between two sweeps is changed. A replacement with the same time and the same length is not noticed.
- When a filter gets wider, the files that are already in the new part are not new. In a part that an earlier version has listed, the files since its last sweep are new.
- Files that come while the grain is on a silo without the crumb are old for it, when another crumb there listens to the same folder. Blobs have the same limit.
- When a volume key gets another folder, all files with unknown paths are new.
- A filter such as `in/invoice-*` also walks through all folders below `in/`, and a state keeps the files of folders that no filter needs any more.
- Files with refused names start no crumb.
- The filter is case-sensitive, also on Windows. The paths of the client follow the file system.
- A crash during `WriteContent` can leave a file `.<guid>.partial`. Nothing removes it.
- All silos must see the same files. Where the folder is can differ.
- The state grows with the number of files: 2 MB for 100,000. Azure Table storage as the grain storage holds about 40,000. When it is full, nothing starts until files are deleted, and after a restart the crumbs of the last page start again. Other storages have limits of their own.
- An empty folder at the first start can be a disk that is not mounted yet. Then all its files are new later. And after an empty folder, a file that changed while the disk was away is new.
- On Windows, a file that is open during the first sweep can look changed when it is closed later.
- A Windows folder that is mounted into a container is slow: about 5 seconds for 10,000 files.
- Network shares were not tried.

## Out of scope

- The general contract of a trigger and a store (424-201).
- A `FileSystemWatcher`. It can lose events and sees nothing while the silo is down. Later it could make a sweep start earlier.
- Deleting or moving an entity through `IVolumeClient`.
- Network shares, and folders that differ from silo to silo.

## Alternatives considered

- **The time of creation or of the last change, as for blobs.** Misses files in five of the seven cases above.
- **A hash of the whole path in one flat list**, without folders. Smaller for many small folders, but a sweep could not tell which files were in a folder that it cannot read, and would forget them.
- **A state for each folder**, in grains of their own. It removes the limit of Azure Table storage only for volumes with many folders, and makes a start of 10,000 folders 10,000 writes.
- **The price of the issue for an empty folder**, without the mark `WasEmpty`. In the simplest layout, a volume that is itself the inbox, a file with a daily name such as `report.csv` would start its crumbs only once.
- **Parts that end inside a name**, such as `in/invoice-`. The state has no names, so a sweep could not tell which known files in `in/` are gone, and would forget the others.
- **`AddBlobVolumes()` as the store of all volumes that are not named.** A misspelled key of a file volume would become a container that does not exist, with a warning at each tick instead of an error at the start.
- **Two grains without a shared base.** About 150 lines with the order of state and reminder, the lost state and the stop of a silo would exist twice. 424-196 needed a review round for them.
