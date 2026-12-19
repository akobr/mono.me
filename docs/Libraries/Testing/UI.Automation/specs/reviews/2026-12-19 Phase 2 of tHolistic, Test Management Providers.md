# Phase 2 of tHolistic: Test Management Providers

Linear: [424-432](https://linear.app/424fun/issue/424-432/tholistic-a-testing-platform-over-the-uiautomation-libraries-with-test).

## Overview

Phase 2 is the second phase of the [tHolistic roadmap](../../tholistic-plan.md#roadmap), as [tHolistic Phases 1 to 3](../2026-12-19%20tHolistic%20Phases%201%20to%203.md) details it. It executes the spec [Test Management Providers](../2026-12-19%20Test%20Management%20Providers.md). A test management system is now a provider, `ITestManagementProvider`, with one contract per capability, and a suite registers one list of them. `Reporting:CaseSystem` names the system whose cases and recordings the tools around a suite read (`CaseSystem`). `Abstractions` names the recording sets, so every publisher, store and source names them the same way. Recordings can be read back (`ITestRecordingSource`) and kept in a recording store: a folder, built into `Runtime`, or an Azure Blob container, the new package `42.Testing.UI.Automation.Storage.AzureBlob`. Repository mode, the new package `42.Testing.UI.Automation.Reporting.Repository`, keeps the cases as markdown files and their recordings in the store. Testiny implements every capability, the recording source included. The admin suite's tools, its recording script and the recording player's helper go through the contracts or a store instead of Testiny's client. The pilot is the CLI suite's Schemas area: its 24 cases as case files, their checks, and repository mode next to Testiny in the `recording` profile. The work is on the branch `feat/424-432`. Before this review, 80 tracked files changed (3014 lines added, 750 removed), and 137 files are new: 111 under `src/`, and under `docs/` the 24 case files and 2 package readmes. A review of the phase found 16 problems, three of them twice; all were fixed, and they are marked "after the review" below. No test ran against a target, and nothing was written to Testiny, Azure or another service; the export's reads of Testiny were refused (section 7). What needs a target, Testiny or Azure is in [Left for after the merge](#left-for-after-the-merge).

| Run | Result |
|---|---|
| `dotnet test --project src/Libraries/Testing/UI.Automation.Abstractions/test` | 64 passed, 0 failed. A new project |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime/test` | 500 passed, 0 failed. 456 before the phase; 40 new, and 4 after the review |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime.TUnit/test` | 55 passed, 0 failed. No file of the library changed |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Reporting.Testiny/test` | 175 passed, 0 failed. 130 before; 37 new for the recording source, the provider and the publisher, 6 for the markdown of a case, and 2 after the review |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Review.Anthropic/test` | 19 passed, 0 failed. 18 before; 1 after the review |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Reporting.Repository/test` | 78 passed, 0 failed. A new project |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Storage.AzureBlob/test` | 40 passed, 1 skipped: the explicit test against a real container. A new project; 4 of the tests came after the review |
| `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)\|(Category=Coverage)]"` | 111 passed, 0 failed, no target. 100 before; 11 new. `ProjectSettingsTerminalSelfTests`, flaky in Phase 1, passed on the first run |
| `dotnet run --project src/Platform/Cli.AutomationTests/src -- --list-tests` | 384 tests: the 372 of before, the 11 new, and the explicit `TestinyCaseExport.ExportCaseFiles` |
| `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"` | 28 passed. 10 before; 16 new, and 2 after the review |
| `dotnet test --project src/Platform/UI.Admin.AutomationTests/src`, without a target, before the review | 287 tests: 37 passed, 250 skipped, 0 failed |
| `npm test` in `docs/42for.net` | 52 passed in 12 suites, 26 in `recording-player.test.mjs` and 26 in `recording-player-server.test.mjs`. 27 before |
| `dotnet build --no-incremental` of every project that references a UI.Automation library: the 7 library test projects, `Automation.Shared` and its tests, both suites | 0 errors and no new warning. The two warnings in changed files are on lines unchanged since `HEAD`: `TestinyClient.cs:187` SA1202 and `TestinyReporterProviderTests.cs:284` SA1143 |
| `Invoke-ScriptAnalyzer` 1.25.0 on `Record-Tests.ps1` | 0 errors and 14 warnings. `HEAD` has 13 (12 `PSAvoidUsingWriteHost` and the BOM); the new one is the `Write-Host "Case system: …"` line, in the script's style |
| actionlint 1.7.12, the binary and the `rhysd/actionlint:1.7.12` image with shellcheck, on the four changed workflows, `Platform.Cli.Recordings.yml` and `Platform.UI.Admin.AutomationTests-checks.yml` | 2 findings, both on lines of `HEAD` that the phase did not change: `actions/checkout@v3` (`Docs.42for.net.yml:22`) and `concurrency: queue: max` (`Platform.Cli.AutomationTests.yml:92`, a key that actionlint 1.7.12 does not know) |
| By hand, then restored byte for byte: `SCH-DEF-05.md` with a wrong test and priority | `CaseFiles_MatchTheTests`, `EveryCaseFile_MatchesItsRow` and `CaseFiles_AreCopiedToTheOutput` fail |
| The real-container test against a local Azurite container, started and stopped for it, before the review made the test explicit | Passed with a SAS URL, and with a connection string and `ContainerUrl`. The container was empty afterwards |
| A Debug pack of `Storage.AzureBlob` into a scratch folder | It has `package-readme.md`, the icon, `LICENSE`, `THIRD-PARTY-NOTICES.md` and the Description. Its dependencies are `Abstractions`, Azure.Identity 1.21.0, Azure.Storage.Blobs 12.30.1 and Microsoft.Extensions.Configuration.Binder 10.0.14 |
| `RecordingSelectionUpdate` with Cases `TC-2, 18`, locally, before the review | `recording-needs.json` is `{"caseSystem":"Testiny","publishers":["Testiny"],"store":null}`, and cases 2 and 18 are selected |
| `RecordingFreshnessCheck` with an empty Testiny key, before the review | It fails before any request with "Reporting:Testiny: ApiKey is empty": its source comes from the case system |
| `Record-Tests.ps1 -Preview -NoContainer -Selection Cases -Cases TC-2,18` | It prints "Case system: Testiny; publishing to: Testiny." and selects 2 tests, then stops as expected at "No mock UI answers at http://127.0.0.1:4174". Its parameters are those of `HEAD` |
| The player's helper over a scratch folder store, the page in headless Chromium | The endpoints answer. The panel and the button read "Open from the folder store/cli", and the Project field is hidden |
| The recording summary of `Platform.Cli.AutomationTests.yml`, in bash, on a sample `recordings.jsonl` | 1 Testiny publication, 1 failed one and 1 set of the folder store; 0 for an empty run |

## What Was Done

### 1. One list of providers (`Abstractions`, `Runtime`)

In `src/Libraries/Testing/UI.Automation.Abstractions/src/`, namespace `_42.Testing.UI.Automation`:

| Type | What it holds |
|---|---|
| `ITestManagementProvider` (new) | `System`, and `NormalizeCaseId(string id)` with a default: it refuses null, trims, and gives null for an empty id |
| `ITestRunReporterProvider`, `ITestCaseStepSourceProvider`, `ITestRecordingPublisherProvider` | They derive from it and drop their own `System`. Their comments name a capability, no longer "a reporter provider" |
| `ITestRecordingSourceProvider` (new) | Section 3 |
| `ITestCaseStepSourceProvider.ReadsLocalCases` and `ILocalTestCaseStepSource` (new), after the review | `ReadsLocalCases` is false by default. A step source whose cases are files at hand implements `ILocalTestCaseStepSource.FindCaseId(id)`: the id of the case that has the id or the alias, such as `SCH-TYP-06` for 491 |
| `TestCaseDetails` | Its `Id` is the case's own id, also when a link named the case by an alias. After the review it has `Preconditions`, null by default (section 5.1) |

`UI.Automation.Abstractions.csproj` changed only its Description and a comment.

In `Runtime`:

- `IUiAutomationSetup.TestManagementProviders => []` replaces `ReporterProviders`, and `RecordingStoreProviders => []` is new (section 4). `AutomationSessionOptions` has both, and `FromSetup` copies them. `AutomationSession.RecordingStore` is new.
- `ReporterSelection`, `TestCaseStepCatalog.Create` and `RecordingPublisherFactory.Create` take each capability with `OfType<…>()`. `Reporting:Systems` still chooses the reporters, and a step source and a publisher still follow the sections that exist. `ReporterSelection` keeps its messages and adds one: "Reporting:Systems names '{system}', whose provider does not report runs; reporters: …". `RecordingPublisherFactory` now asks for "a test management provider that publishes recordings".
- `ReportingSettings.CaseSystem` is `Reporting:CaseSystem`. A system's settings stay in `Reporting:<System>`, and no setting, variable or secret is renamed.
- Both setups register `TestManagementProviders`. The admin suite's is `[TestinyReporterProvider.Instance]`; the CLI suite's is in section 8.

`Reporting/CaseSystem.cs`, `public sealed class CaseSystem`:

| Member | What it does |
|---|---|
| `Resolve(settings, setup, logger?)`, `Find(settings, setup, logger?)` | An explicit `Reporting:CaseSystem` names a registered provider, in any case. Without it, the system is the one provider that reads cases and whose `Reporting:<System>` section exists. Both throw `UiAutomationSettingsException` when the named system is unknown or reads neither cases nor recordings, and when two systems qualify without the setting (the message names it). When none qualifies, `Find` gives null and `Resolve` throws, naming the systems that read cases |
| `Provider`, `System`, `Section` | The provider, its name, and `Reporting:<System>` |
| `ReadsCases`, `ReadsRecordings`; after the review `ReadsLocalCases` | What the provider can do |
| `NormalizeCaseId(id)`; after the review `CanonicalCaseId(id)` | For a system whose cases are local, `CanonicalCaseId` is the step source's `FindCaseId`, so an alias gives its case's id; otherwise, and for an id that no case has, `NormalizeCaseId` |
| `CreateStepSource()`, `CreateRecordingSource()` | They throw `UiAutomationSettingsException` when the system lacks the capability. A provider's error is wrapped as "Reporting:{System}: {message}". The sources get the setup's services with the run's `IConfiguration`, an `ILoggerFactory` and the `IRecordingStore`, made lazily from `Recording:Store` |

| Deviation | Reason |
|---|---|
| `CaseSystem` takes the settings and the setup (`Resolve`, `Find`), not a list of providers | The sources it makes need the setup's services and the run's configuration and store |
| An explicit `Reporting:CaseSystem` does not need its section, and it may name a provider that only reads recordings | The provider checks its own section and names what is missing ("Reporting:Testiny: ApiKey is empty"). The freshness check needs only recordings |
| The default `NormalizeCaseId` gives null for an empty or blank id | An empty id names no case |
| `AutomationSessionOptions.ReporterProviders` is renamed `TestManagementProviders` too, a public name | The options mirror the setup's one list |
| After the review: `ReadsLocalCases`, `ILocalTestCaseStepSource` and `CaseSystem.CanonicalCaseId`, which the spec does not have | Without them the narration checks needed the snapshot in repository mode too, and the canonical id of an alias was the alias: with `Reporting:CaseSystem` `Repository`, `-Cases SCH-TYP-06` would not select a test linked by `[TestCase(491)]`. `RepositoryProvider.NormalizeCaseId` is unchanged: it has no catalog of cases, and the check of the case files relies on it as it is |

### 2. Recording sets (`Abstractions`)

| Type | What it holds |
|---|---|
| `RecordingSetFileKind(Artifact, Suffix, Label)` | One file of a set |
| `RecordingSetFiles` | The kinds in upload order: `Captions` (`recording.vtt`, `.vtt`), `Chapters` (`chapters.vtt`, `.chapters.vtt`), `Srt`, `Timeline`, `TerminalCast`, `TerminalLog`, `Review`, and `Video` (`recording.webm`, `.webm`) last. `All` in that order, `ForArtifact` (exact) and `ForSuffix` (any case) |
| `RecordingSetName(CaseId, Date, Commit, Suffix)` | `Prefix` (`case-`), `BaseName` (`case-<id>-<yyyyMMdd>-<commit>`) and `FileName`. `Create(caseId, recordedAt, commit)`: the day of `recordedAt` in its own offset, the commit's first 7 characters. `ShortCommit`, `CasePrefix` (`case-<id>-`), `IsCaseId`. `TryParse(fileName, out name)` reads from the end, with the suffix `(\.[A-Za-z0-9]+)*`, so `case-SCH-TYP-06-20261219-3a6b6db.timeline.json` is the timeline of `SCH-TYP-06` |
| `RecordingSetFile(Name, Suffix, Size, Locator)` | `FromName(name, size, locator)`: null unless the name is a set file's, with a suffix |
| `RecordingSet(System, CaseId, BaseName, Date, Commit, Files, Complete)` | `Find(kind)`, and `Group(system, caseId, files)`: the case id in any case, the sets newest day first, then by first appearance, the files in `RecordingSetFiles` order, then by name. A set is complete with its `.webm` |

`TestinyRecordingPublisher` uses them: its private `Files` table and `Short()` are gone, it loops over `RecordingSetFiles.All`, and its title takes `RecordingSetName.ShortCommit`. `BaseName(long, DateTimeOffset, string)` stays as a wrapper of `RecordingSetName.Create`. The names, labels and order of the files, the skip of a set whose video is there and the same-set check are unchanged; a new test pins the 8 names and titles.

| Deviation | Reason |
|---|---|
| `RecordingSetName` is a record of the parsed parts. `Create` throws `ArgumentException` for an id outside `[A-Za-z0-9](?:[A-Za-z0-9._-]*[A-Za-z0-9])?` and a commit outside `[A-Za-z0-9_]+` | A name that `TryParse` cannot read back makes a set that no source finds |
| So a `Recording:Commit` whose first 7 characters are not letters, digits or `_` now fails Testiny's publication: each linked case gets a publication with the error, and nothing is uploaded | Before, such a set went up under a name that the shared parser cannot read. Real commits are git SHAs, and `local` still works, so real names do not change |
| `RecordingSetFileKind`, `RecordingSetFile.FromName`, `RecordingSet.Find` and `RecordingSet.Group` go beyond the spec | Publishers, stores and sources share one layout and one grouping |

### 3. Reading recordings back (`Abstractions`, Testiny)

`ITestRecordingSource` and `ITestRecordingSourceProvider` are as specified.

In `src/Libraries/Testing/UI.Automation.Reporting.Testiny/src/`:

| Type | What was done |
|---|---|
| `TestinyReporterProvider` | It implements the four capability contracts. `NormalizeCaseId` gives the digits that `TestinyCaseIds.TryParse` takes: "12" for `TC-12`, `12` and `TC-0012`, "1234" for `TC1234` and ` 1234 `, "77" for `tc_77`; null for `SCH-TYP-06`, `TC-12-3`, `0` and an empty or blank id. `CreateRecordingSource(services, section)` checks the section with `BindOptions` and throws `InvalidOperationException` with every error, as `Create` does. It uses the named `Testiny` client of `IHttpClientFactory` when there is one, else the process's shared client |
| `TestinyRecordingSource` (new) | `(TestinyClient, TestinyOptions, int limit = DefaultLimit)`, with `ProjectId >= 1` and `limit >= 1`. `DefaultLimit` is 200, as many blobs as the freshness check read. `Locator(id, blobId)` is `<id>/<blob id>`. `ListAsync(caseId)` makes the freshness check's read, `POST blob/find` of `case-<digits>-%` newest first, and groups the blobs with `RecordingSet.Group`; a size is Testiny's, rounded, or 0. API errors are thrown as they come. `OpenAsync(file)` parses the locator, else throws `ArgumentException` (`ParamName` `file`) without a request, and reads `GET blob/raw/{id}/{blobId}` into a read-only `MemoryStream` |
| `Api/TestinyClient.cs` | `DownloadBlobAsync(id, blobId, expectedBytes = 0, …)`: the same route as bytes, with the time limit that an upload of that size gets. The private send core reads a 2xx body through a reader function; other answers, errors and time limits are as before |

| Deviation | Reason |
|---|---|
| A file is read into memory as bytes | The client had only a text download, and a stream that outlives its request is hard to bound in time. A file is at most `MaxAttachmentBytes`, 25 MiB by default |
| `ListAsync` gives no sets, without a request, for an id that is not Testiny's | As `TestinyStepSource` has no steps for one. A caller can call `NormalizeCaseId` first |
| A blob without an id or a blob id is left out | A set is never complete with a file that cannot be opened. The blobs of `blob/find` have their ids in practice |
| Within one day, the sets are ordered by their newest blob, through `RecordingSet.Group` | The old freshness check went by blob id alone; for real uploads the newest set is the same |

### 4. The recording store (`Abstractions`, `Runtime`, `Storage.AzureBlob`)

In `Abstractions`:

| Type | What it holds |
|---|---|
| `IRecordingStore`, `StoredFile(Path, Size, LastModified)` | As specified. `PutAsync` throws `RecordingStoreConflictException` when the path exists; `OpenAsync` throws `FileNotFoundException` |
| `IRecordingStoreProvider` | `Kind`, and `Create(services, section)` with the section `Recording:Store:<Kind>` |
| `RecordingStoreConflictException(path, innerException?)` | `Path`, and the message "The recording store has {path} already; a file of a store is never overwritten." |
| `RecordingStorePaths` | `Separator` (`/`), `IsPath`, `IsPrefix`, `CheckPath`, `CheckPrefix`, `Combine` and `NameOf`. A name is not empty, `.` or `..`, and has none of `\ : * ? " < > \|` and no control character |
| `RecordingStoreSets.WriteAsync(store, folder, baseName, artifacts, open)` and `RecordingSetWrite(BaseName, Files, AlreadyStored, Error)` | It lists `<folder>/<baseName>.` first: with the video there, the set is `AlreadyStored` with the paths it has. Otherwise it writes in `RecordingSetFiles` order, the video last. A file that is there, or a conflict, is kept and listed, never overwritten; a file whose `open` gives null is left out; any other exception stops the set with the `Error` "{baseName}{suffix}: {message}". Cancellation throws, and a bad base name or folder is an `ArgumentException` |
| `RecordingStoreSets.ListAsync(store, system, folder, caseId)` | The folder's direct children, grouped by `RecordingSet.Group`, newest first. A file's locator is its store path |

In `Runtime`:

| File | What it holds |
|---|---|
| `Settings/RecordingStoreSettings.cs`, `FolderStoreSettings.cs`, `AzureBlobStoreSettings.cs` | `RecordingSettings.Store`: `Kind`, `Prefix` (`NormalizedPrefix` trims spaces and `/`), `Folder:Path` (relative to the test assembly's directory), `AzureBlob:ContainerUrl`, `AzureBlob:ConnectionString` and `AzureBlob:Container`; `FolderKind`, `AzureBlobKind` and `IsConfigured` |
| `Settings/SettingsValidator.cs` | `RecordingStoreSection` and `ValidateRecordingStore(store, kinds)`, run whenever the section exists: a valid prefix, a kind, a path for `Folder`, a known kind (only when the kinds are given; the hint names the AzureBlob package), a `ContainerUrl` or a `ConnectionString` for `AzureBlob` (a connection string with `Container` when there is no `ContainerUrl`), and a `ContainerUrl` that is an absolute http(s) URL, shown masked |
| `Settings/SettingsRedaction.cs` | `ConnectionString` is a secret word. The query of a key whose last segment is `ContainerUrl` shows as `…?***`. The masked values include that query, its `sig=` value (raw and unescaped) and the bound connection string |
| `Storage/FolderRecordingStore.cs` | `(root, IFileSystem?)`, `Kind` `Folder`, `Root` as a full path. `PutAsync` opens the file with `FileMode.CreateNew` and `FileShare.None`: an existing file is a conflict, and a failed copy deletes what it wrote. `ListAsync` reads the prefix's folder recursively, sorted, with an ordinal `StartsWith` |
| `Storage/PrefixedRecordingStore.cs` (internal) | Applies `Recording:Store:Prefix` |
| `Storage/RecordingStoreFactory.cs` | `Create(settings, providers, services, logger, fileSystem?)`: null without a kind and a section; it validates and throws `UiAutomationSettingsException`. `Folder` is `new FolderRecordingStore(settings.ResolvePath(Folder:Path), …)`; another kind goes to its registered provider with `Recording:Store:<Kind>`, and a refusal is wrapped as "Recording:Store:{Kind}: …". With a prefix, the store is wrapped |
| `Reporting/ReporterServices.cs` (internal) | It answers `IRecordingStore` when there is one, given as a value or made on first use, and `For(…)` reuses an instance. `AutomationSession` makes one per session, in `StartAsync` and in `ReplayAsync`, and gives it to the reporters, the step catalog, the publishers and the reviewers |

`src/Libraries/Testing/UI.Automation.Storage.AzureBlob/src/`, namespace `_42.Testing.UI.Automation.Storage.AzureBlob`. The project is packable, with a Description and PackageTags. It references Azure.Identity, Azure.Storage.Blobs, Microsoft.Extensions.Configuration.Binder and `Abstractions`, all already in `Directory.Packages.props`, and gives `InternalsVisibleTo` to its tests. `src/Libraries/Directory.Build.proj` finds it by glob, and the CI paths `src/Libraries/Testing/UI.Automation.*/**` cover it.

| Type | What it holds |
|---|---|
| `AzureBlobStoreOptions` | `SectionName` (`Recording:Store:AzureBlob`), `ContainerUrl`, `ConnectionString`, `Container`, `Validate(sectionPath)`, and `Masked(url)`, which replaces the query with `?***` |
| `AzureBlobRecordingStore(BlobContainerClient)` | `StoreKind` and `Kind` (`AzureBlob`), and `Location`, the container's URL without its query. `ListAsync` is `GetBlobsAsync` with the prefix and `BlobTraits.Metadata`, sorted by path. `PutAsync` is `UploadAsync` with `IfNoneMatch = ETag.All` and the content type. `OpenAsync` is `DownloadStreamingAsync`; a 404 is `FileNotFoundException`. A 404 `ContainerNotFound` of any of the three is an `InvalidOperationException` that names the container |
| `AzureBlobRecordingStoreProvider(TokenCredential?, BlobClientOptions?)` | `Instance`, `Kind`, `BindOptions(section)` (an `InvalidOperationException` with every problem, each naming its key under the section's path), `CreateContainerClient(options, credential?, clientOptions?)` and `Create(services, section)` |

| Deviation | Reason |
|---|---|
| The runtime applies `Recording:Store:Prefix` (`PrefixedRecordingStore`). A store's paths stay relative to it, so the files are at `<prefix>/<case id>/…`; there is no prefix by default | No store provider has to handle the prefix |
| `Folder` is built into `RecordingStoreFactory`, not an `IRecordingStoreProvider`, and it wins over a registered `Folder` | It needs `settings.ResolvePath` |
| The store is checked and made whenever a `Recording:Store` section exists, also outside recording mode and in `ReplayAsync` | So the tools can read a store |
| The validator refuses an unknown kind only when it gets the kinds | The settings loader has no setup. The session factory always passes them |
| The runtime takes `ContainerUrl` or `ConnectionString`, as the spec says | Whether a connection string also needs a container is the package's to check (next row) |
| The package has a third setting, `Recording:Store:AzureBlob:Container`. With `ConnectionString`, the container is `Container`, else the one that `ContainerUrl` names; with neither, the provider refuses | A connection string names an account, not a container |
| A `ContainerUrl` with a SAS (`sig=`) signs in with the SAS alone. An http URL needs a SAS or a connection string. With both settings, the connection string wins and the URL only names the container; a `Container` that differs from the URL's is refused | The SDK cannot combine a SAS and a token, and a token is sent only over https |
| The credential is the constructor's, else a `TokenCredential` of the services, else a new `DefaultAzureCredential` | A consumer or a test can give its own |
| More checks than the spec asks: the URL is a container's, not an account's or a blob's, and the container's name follows Azure's rules. No message shows the query or the connection string, and a connection string that the SDK refuses gives a fixed message without its inner exception | A folder belongs in `Recording:Store:Prefix`. The SDK's message might quote the connection string |
| A listing leaves out names that are not store paths, and the folder placeholders (`hdi_isfolder`) of an account with a hierarchical namespace | Every listed path can be opened |
| The store never creates its container, and a missing one is an error that names it, not an empty listing | A missing container means wrong settings, and a put would fail too. A failed put leaves no blob, as a block blob is committed whole |
| `FolderRecordingStore` ignores the content type | A file keeps none |
| After the review, only 409 `BlobAlreadyExists` and 412 `ConditionNotMet` are conflicts; another 409 or 412, such as `ContainerBeingDeleted`, `ContainerDisabled` or `LeaseIdMissing`, is a failure | `RecordingStoreSets.WriteAsync` keeps a conflict as a stored file, so a set written into a container being deleted was reported as stored |

Closed last, after the fix: the runtime's `AzureBlobStoreSettings` has `Container` too, so the description of the settings shows it, and the runtime's check refuses a connection string without `Container` or `ContainerUrl` with its own message (`RecordingStoreSettingsTests`), before the provider is asked.

### 5. Repository mode (`Reporting.Repository`)

`src/Libraries/Testing/UI.Automation.Reporting.Repository/src/`, assembly `42.Testing.UI.Automation.Reporting.Repository`, namespace `_42.Testing.UI.Automation.Reporting.Repository`, packable, with `InternalsVisibleTo` its tests. It references `Abstractions` only, and the packages Microsoft.Extensions.Configuration.Binder, Microsoft.Extensions.Logging.Abstractions, TestableIO.System.IO.Abstractions and its Wrappers, and YamlDotNet, all already in `Directory.Packages.props`. The internal types are `RepositoryRunSummary`, `RepositoryRunCase`, `RepositoryResultsLine` and `RepositoryJsonContext`.

#### 5.1 The case file

| Type | What it holds |
|---|---|
| `RepositoryCase(Id, Title, Priority, Test, Aliases, Preconditions, Steps, Properties, Path)` | `Path` is the file's path below the cases folder, with `/`. `Properties` holds the suite's own keys: a scalar as a string (null for `~`, `null` or nothing), a sequence as a list, a mapping as a dictionary. `Folder`, `FileId`, `Text(key)` (such as `role`), `List(key)` (such as `modes` or `covers`; a scalar is a list of one), `IsNamedBy(id)` (the id or an alias, any case) and `HasAlias(id)` |
| `RepositoryCaseAlias(System, Id)` | `System` is the key of `links` as written, such as `testiny` |
| `RepositoryCaseProblem(Path, Line, Message)` | `ToString()` is "`<path>, line N: <message>`" |
| `RepositoryCaseFile(Path, Case, Problems)` | `IsValid` |
| `RepositoryCaseParser` | `PreconditionsHeading`, `StepsHeading`, `ExpectedPrefix` (`Expected:`), `ProviderKeys` (`id`, `title`, `priority`, `test`, `links`) and `Parse(text, path)`, which never throws |

The front matter is read with YamlDotNet's `YamlStream`, so its lines are exact. It is required, between `---` lines. `id` and `title` are required, and `id` must be a case id (`RecordingSetName.IsCaseId`); `priority` and `test` are single values; `links` maps a system to an id or a list of ids. A duplicate key and broken YAML are problems. Without a usable id and title the file has no case; other problems of the front matter keep it.

The body is read by a hand-written parser. Only a heading at the start of a line, outside a code fence, counts. `## Preconditions` is optional and kept as written. `## Steps` is one ordered list, `N.` at column 0, numbered from 1 without gaps: a step's action is its marker line with the indented lines right after it, and an indented `Expected:` line, with the indented lines after it, is its expected result. CRLF and LF are both read, and a BOM is stripped. The example of the spec parses.

| Deviation | Reason |
|---|---|
| The parser reports more than the spec lists: a gap or a wrong first number, an `Expected:` line before any step, one that is not indented, a second or an empty one, a line in Steps that is not a step (such as a `###` heading), a repeated section (its second copy is ignored), and a missing or empty Steps section. Any problem of the body leaves the case without steps | The grammar is strict, so every rule is checked |
| Other indented paragraphs and indented fences inside a step are ignored as notes | Notes for people, like the text outside the sections |
| `test` is optional to the parser | The provider does not need it. The check of the case files requires it (5.5) |
| After the review, the `## Preconditions` reach `TestCaseDetails.Preconditions`. The QA review masks them as it masks the steps (`RecordingReviewBuilder.Request`), and `ReviewPrompt.Brief` adds a `Preconditions:` line under the case's title. `timeline.json` and `summary.md` do not show them | The spec makes them part of the case's description, and nothing read them. `timeline.json` keeps its schema v1 |

#### 5.2 Folders and the index

`RepositoryCases.Load(path, fileSystem?)` reads every `*.md` below the folder except `README.md`, sorted by path; a file that cannot be read is a problem. `RepositoryCaseCatalog(root, exists, files)` has `Root`, `Exists`, `Files`, `Cases`, `Problems`, `Empty(root)`, `Find(id)` (the case of the id first, else by an alias, in any case; the first file wins), `FindById(id)` and `FindBroken(id)` (a file `<id>.md` whose front matter cannot be used). The pilot's folders, its copy to the output and its index page are in section 8.

| Deviation | Reason |
|---|---|
| A `README.md` in the cases folder is not a case | A folder can carry a page for people; every other `*.md` is a case |

#### 5.3 Ids and aliases

A link resolves by the case's id, else by an alias in its `links`, so `[TestCase(491)]` finds `SCH-TYP-06` through `links: { testiny: 491 }`. `RepositoryProvider.NormalizeCaseId` is the trimmed id when `RecordingSetName.IsCaseId` takes it, else null. The step source answers with the case's own id, the publisher puts a set under it, and the reporter names the cases by it.

After the review, the timeline names a case by its own id too. `TestCaseStepCatalog.FindLinkedCaseAsync` answers a `LinkedCase(System, Details)` (`Runtime/src/Recording/LinkedCase.cs`), and `TestScope.TimelineCasesAsync` names the case `details?.Id ?? link.Id`. The review of a recording matches the timeline's case on that id, and `RecordingReviewBuilder` names the review's case `details.Id`. The recording player's `linksOf` (`recording-set.js`) links a `Repository` case by its own id and its file, never through the Testiny template.

| Deviation | Reason |
|---|---|
| The timeline takes the system of the source that answered only when that source resolved the link to another id | Testiny's timelines stay as they were, without `system` |
| `NormalizeCaseId` checks only the form of an id | The provider is a stateless singleton without the section, so it cannot resolve an alias. `CaseSystem.CanonicalCaseId` does, through `RepositoryStepSource` (section 1) |

In the pilot Testiny is listed first, and the step sources are asked in that order, so a link that both read (`[TestCase(491)]`, `$case` 491) takes its steps from Testiny, and its timeline names the Testiny case 491, also in the set that the folder store keeps under `SCH-TYP-06`.

#### 5.4 The provider

`RepositoryProvider : ITestRunReporterProvider, ITestCaseStepSourceProvider, ITestRecordingPublisherProvider, ITestRecordingSourceProvider`, with `SystemName` (`Repository`), `Instance`, a constructor `(string? baseDirectory = null)` that defaults to `AppContext.BaseDirectory`, `BindOptions(section)` and `CasesPathOf(options, fileSystem?)`. `RepositoryOptions` binds `Reporting:Repository`: `CasesPath` (`cases`), `CaseUrlTemplate` with `{CaseId}` and `{Path}`, each escaped, and `Runs` (false), with `FormatCaseUrl(case)` and `Validate(section)`. The provider takes `IFileSystem`, `ILoggerFactory`, `IConfiguration` and `IRecordingStore` from the services. It reads the case files once per session's services (a `ConditionalWeakTable`) and logs each problem once, as a warning that names the file and the line.

| Capability | What was done |
|---|---|
| Step source | `RepositoryStepSource`: `GetCaseAsync(id)` resolves an id or an alias and answers `TestCaseDetails(case.Id, Title, CaseUrl, Steps, Preconditions)`. A file with broken front matter gives its file name's id without a title or steps; an unknown id gives null. `Cases` is the catalog. After the review it is an `ILocalTestCaseStepSource` (`FindCaseId`), and the provider's `ReadsLocalCases` is true |
| Publisher | `RepositoryRecordingPublisher`: each applicable link is resolved to its case's id, once; a link of no case is skipped. It writes with `RecordingStoreSets.WriteAsync(store, caseId, RecordingSetName.Create(…), …)`, is `AlreadyPublished` when the video is there, titles the set "Recording yyyy-MM-dd commit7", and lists store paths. Without a store, `CreateRecordingPublisher` refuses: "Repository mode publishes the recordings into the recording store, and Recording:Store is not configured; set Recording:Store:Kind to Folder (with Recording:Store:Folder:Path) or to a registered kind such as AzureBlob (with Recording:Store:AzureBlob:ContainerUrl)." |
| Recording source | `RepositoryRecordingSource`: `ListAsync` resolves an alias, else takes the id as given, and calls `RecordingStoreSets.ListAsync(store, "Repository", id, id)`; `OpenAsync` opens the locator. It refuses without a store, as the publisher does |
| Reporter | `RepositoryRunReporter`, with `Runs`: the last report of each test counts. At `CompleteAsync` it writes `runs/<yyyyMMdd-HHmmss of StartedAt in UTC>-<commit7>/results.jsonl` in the runtime's format (a run line, then the results, the case links named by their ids) and `summary.md`: the run, the commit, the times, the environment, the totals, a row per case (its link, title, worst outcome, tests, and relative links to its sets of this commit, else its newest set), the count of unlinked tests and the warnings. A folder that exists gets `-2` up to `-10`. The commit is `Recording:Commit`, else the run's sha, else `local`. With `Runs` and no store, `Create` throws |

| Deviation | Reason |
|---|---|
| Without `Runs`, `Create` gives a reporter that writes nothing, instead of refusing | `ReporterSelection` takes every reporter whose section exists, and the pilot has `Reporting:Repository` for the step source and the publisher |
| `CasesPath` is relative to `AppContext.BaseDirectory`, or to the constructor's directory, not to `UiAutomationSettings.BaseDirectory` | The package references only `Abstractions` |
| The case URL template has `{Path}` besides `{CaseId}` | So it can link the file on GitHub |
| The package does nothing about a store's prefix | The runtime applies `Recording:Store:Prefix` (section 4), so the publisher writes `<case id>/…` and the reporter `runs/…` |

#### 5.5 The check of the case files

`RepositoryTest(Folder, Class, Method, Variant, Cases)` is the check's input: `Name` (`Class.Method` or `Class.Method(Variant)`), `CaseFolder` (`Folder/Class`), `Of(testClass, method, testsNamespace, variant?, cases?)` (with null cases, the `[TestCase]` links of the method and the class), `FolderOf(testClass, testsNamespace)` and `Links(case, system)`. `RepositoryCases.Validate(path, tests, systems?, fileSystem?)` and `Validate(catalog, tests, systems?)` return the problems, and `IdOfFile(path)` gives a file's id. The rules, in this order:

1. The cases folder exists.
2. Every file parses, and its `id` is its file name (ordinal).
3. The ids are unique, in any case.
4. The aliases are unique per system, compared in that system's canonical form when its provider is given.
5. No alias is another case's id.
6. An alias of a given provider's system is one of its ids.
7. No id is read by another system: its `NormalizeCaseId` gives null. The repository's own provider is skipped.
8. The file names its `test`, the test exists, the file sits in the test's `CaseFolder`, and the test links the case by its id or an alias.
9. Every link meant for the repository (no system, or `Repository`) that no other system reads has its file.

| Deviation | Reason |
|---|---|
| `Validate` takes the other systems' providers | Rule 7 needs their `NormalizeCaseId`. The suites pass `setup.TestManagementProviders` |
| Rules 5 and 6 are more than the spec asks, and the aliases are compared in each system's canonical form | An alias that names another case, or that is no id of its system, cannot resolve to its own case |
| Rule 9 covers only the links that no other system reads, or that name `Repository` | Otherwise every test of the pilot with a Testiny id and no file would fail: `[TestCase(491)]` needs no file, `[TestCase("SCH-TYP-06")]` does |

The CLI suite's comparison of each row with its file is in section 8.

### 6. The tools without Testiny

| Tool | What was done |
|---|---|
| Case snapshot (`Narration/CaseStepsSnapshotUpdate.cs`) | It reads through `CaseSystem.CreateStepSource()` of the resolved case system, with `ProjectId` from its section, and, after the review, names the cases by `CanonicalCaseId`. As before it asserts, and writes nothing, when a case has no steps. `case-steps.json` has a first field, `system` (`"system": "Testiny"`), which `CaseStepsSnapshot.Write` emits before `project`. After the review it skips for a system whose cases are local |
| Narration checks (`NarrationTests`, the new `NarrationChecks` and `CaseStepsSnapshotSource`) | `NarrationChecks` runs the three checks over any `ITestCaseStepSource`, with the messages of before; `ForSnapshot(snapshot)` serves the snapshot as one. The ids are normalized by the `NormalizeCaseId` of the provider that the snapshot's `system` names, so `TestinyCaseIds` is no longer used. After the review, `NarrationTests.Load` finds the case system (`ToolSettings.FindCaseSystem`). For one whose cases are local, the checks read `CreateStepSource()` with `CanonicalCaseId`, need no snapshot, and the third check is `LinkedCasesAsync`: every linked case has its file, and no `[TestCase]` is blank. The blank check was split out of `SnapshotCases`, so both paths keep it |
| `TestNarration`, `RecordingSelector` | `Read`, `Parse` and the selector's constructor take a normalizer, `Func<string, string?>` |
| Freshness check (`RecordingFreshnessCheck`, the new `RecordingFreshness`) | It takes the case system's `CreateRecordingSource()`, then the newest complete set with a timeline, and compares its `sourceHash`. The `::warning` annotations, `RECORDING_WARNINGS` and the console output are as before |
| Recording selection (`RecordingSelectionUpdate`) | It loads `ToolSettings` and selects with the case system's normalizer, `CanonicalCaseId` after the review; `Cases(ids)` normalizes each id. With `RECORDING_NEEDS` it writes `recording-needs.json` (the new `RecordingNeeds`): `caseSystem`; `publishers`, the publisher providers whose section exists; and `store`, `Folder` with its resolved path or `AzureBlob` with its URL without the query and `azureSignIn` (true without a SAS or a connection string). No secret is written |
| `Narration/ToolSettings.cs` (new) | `Load()` (the `recording` profile or `UITESTS_PROFILE`, the user secrets, the test parameters), `ResolveCaseSystem`, `FindCaseSystem` (after the review), `Provider(system)` and `Providers`, over `PlatformAutomationSetup` |
| `scripts/Record-Tests.ps1` | The selection runs with `RECORDING_NEEDS`, and the script prints "Case system: …; publishing to: …; recording store: …". Its preflight checks what the needs name: the Testiny key only when Testiny publishes or is the case system (with the message of before), a folder store that can be written (a probe file), and `az account show` for an `AzureBlob` store with `azureSignIn`. `-Cases` takes ids of the case system. A container run mounts a folder store at `/store` and passes the store's user secrets as `UITESTS_` variables. The table and the gap lines put `TC-` only before Testiny's ids |
| CI check of recordings (`Platform.UI.Admin.Recordings-check.yml`) | Its header comment only: the freshness check reads the newest recording on the case in the case system, Testiny, through its recording source |
| Player helper (`docs/42for.net/tools/recording-player-server.mjs`) | `--store folder:<path>` and `--store blob:<container URL>`, with `--prefix`; without `--store`, Testiny as before. The layout is `<prefix>/<case id>/case-<id>-<yyyyMMdd>-<commit7>.<suffix>`, and only complete sets are listed, newest day first, then by their newest file. A folder path is resolved against `INIT_CWD`, else the current directory, and a missing folder stops the helper at its start. A container is read with the SAS of `RECORDINGS_SAS`, else with a token of `az account get-access-token --resource https://storage.azure.com/`, cached and asked for again 5 minutes before it expires; one listing at the start checks the access. The URL is https, or http on localhost (Azurite). New endpoints: `GET /source`, `/store/cases?q=` (part of an id, at most 200), `/store/sets?case=` and `/store/raw/<case id>/<file name>` with the inert headers of Testiny's raw files; the `/testiny/*` endpoints are unchanged, and each family answers 404 when it is not the source. The key, the SAS and the token reach neither the page nor a message |
| Player (`index.html`, `player.js`, `recording-set.js`, `player.css`) | `sourceOf`, `caseLabel` and `rawPathOf` name the source: "Open from Testiny", "Open from the folder <name>" or "Open from Azure Blob <account>/<container>[/<prefix>]". With a store, the Project field is hidden and a case is labelled by its id. The ids `testiny-*` and the classes `.testiny*` became `source-*` and `.source*`. `SetFile` takes ids with `-` and `.`, and `setFileOf(name)` gives `{ base, caseId, date, commit, suffix }`. Dropping files is unchanged |
| CLI catalogue check | Section 8 |
| Catalogue pages | The CLI's page, section 8 |

| Deviation | Reason |
|---|---|
| `case-steps.json` names its system, and the committed file gained the line | The plain narration checks run without the `recording` profile, where no case system is configured, so the snapshot says which system it holds |
| `TestNarration.Read`, `Parse` and `RecordingSelector` require the normalizer | Testiny stays out of them |
| `RecordingSelectionUpdate` writes `recording-needs.json` | The script needs the case system and the store without reading the settings itself |
| The script's key and store checks run after the build and the selection | That is where the needs are known |
| The script refuses an `AzureBlob` store that needs a sign-in in a container run without `-InImage` | The tests' container has no `az` session |
| After the review, the CI check of recordings reads Testiny only. The store branch of the first pass is gone, and with it `id-token: write` and `azure/login`; the Testiny secret reaches only the step that had it at `HEAD`. `docs/github/naming-convention.md` is unchanged in the end | The admin suite registers neither the repository provider nor a store, so the store branch could not run, and it gave the pull request's job an OIDC token and the secret to a second step. Reading recordings from a store waits for a suite that registers both |
| The local path of the narration checks is covered only by `NarrationChecksTests.NarratedStepsAndLinkedCases_FollowTheCaseFiles_AlsoForAnAlias` | The admin suite registers only Testiny |
| The helper has one source per run: `--store` replaces Testiny | The button names one source, and a store needs no Testiny key |
| A container URL with a query is refused, as are credentials in it and a path after the container on `*.blob.core.windows.net` | No SAS ends up in a process list or a shell's history |
| `--prefix` is an option of its own | The store's layout has a prefix, and the spec gave no way to set it |
| The admin suite's catalogue page is unchanged | All its cases are in Testiny |

### 7. Moving cases out of Testiny

| File | What it holds |
|---|---|
| `src/Platform/Cli.AutomationTests/src/Coverage/TestinyCaseExport.cs` (new) | `ExportCaseFiles`, `[Explicit]`, `[Category(Coverage)]` and `[Unreported]`, driven by `EXPORT_SECTION` and `EXPORT_OVERWRITE` |
| `Coverage/CaseFileExport.cs` (new) | The rules of the export, without I/O: `FindSection`, `Preconditions`, `Render`, `Check` and the YAML quoting. The front matter comes from the row, with the Testiny id as an alias |
| `UI.Automation.Reporting.Testiny/src/TestinyCaseMarkdown.cs` (new), `TestinyStepSource.GetCaseMarkdownAsync` | A case as markdown: its id, title, link, precondition and steps, whose cells keep the marks of their leaves |
| `TestinySteps.cs` | A markdown mode: code, bold and italic marks kept, text escaped, lists and links. The plain output is unchanged |
| `Api/TestinyTestCase.cs` | `PreconditionText` |

The export writes CRLF and UTF-8 without a BOM, reads each file back before it writes it, and does not write a file that would read back wrong. The row's title always wins; a different Testiny title is a note. To run it once a key reads project 2SC: `EXPORT_SECTION=Schemas UITESTS_PROFILE=recording dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/TestinyCaseExport/*" --output Detailed`, with `EXPORT_OVERWRITE=1` to rewrite the files.

After the review, in markdown mode, an item of a list clears its prefix even when it is empty, so an empty last item no longer turns the next paragraph into an item. A `code_block` is a fence of its lines, with more backticks than the longest run inside and at least 3; in plain mode its lines are joined by new lines.

| Deviation | Reason |
|---|---|
| The export did not run against Testiny. The admin suite's key cannot read project 2SC: `GET project/1` (2SP) answers 200, `GET project/2` 403, and `testcase/find` in project 2 403 `API_ACCESS_DENIED` (0 cases with `omitForbidden`). The run wrote nothing. The 24 cases were read instead with the Testiny MCP tools, read only; their markdown was brought to the export's (inline code, LF instead of CRLF, a cell's paragraphs joined by new lines), and a temporary explicit test wrote the files through `CaseFileExport.Preconditions`, `Render` and `Check`. The test was deleted, and it is not in the test list. The key was never printed, logged or written | The CLI suite has no user secrets on this machine. The files follow the export's rules, and their review (section 8) matched Testiny |
| The Testiny library was extended, outside the suite's folder | It did not expose the precondition, and its plain steps dropped the code marks, which would break names such as `<rst>` |
| The lines Covers and Automated are always left out of the preconditions, not only when they repeat the row; a line that differs from the row is printed as a note, and a "Mode U" counts as no mode | The Automated lines of the restore cases in Testiny still name the old tests |
| The export is in the `Coverage` category | It is explicit, so the category filters never run it |

### 8. The pilot (`Cli.AutomationTests`)

- **The case files.** The 24 cases of Schemas are in `docs/Platform/Cli.AutomationTests/cases/Schemas/`: `SchemaTypeTests/SCH-TYP-01.md` to `SCH-TYP-05.md`, `SchemaAnnotationTests/SCH-ANN-01.md` to `SCH-ANN-05.md`, `SchemaDescendantTests/SCH-DSC-01.md` to `SCH-DSC-05.md`, `SchemaDefinitionTests/SCH-DEF-01.md` to `SCH-DEF-05.md`, `SchemaContextTests/SCH-CTX-01.md`, and `SchemaRestoreTests/SCH-TYP-06.md`, `SCH-ANN-06.md` and `SCH-DSC-06.md`. Every file parses. Its front matter, preconditions and steps match Testiny, and its title, role, modes and covers match its row. The export's only notes are for the three restore cases, whose Testiny "Automated:" lines still name the old tests; their files name `SchemaRestoreTests.Schema_Restore(type|annotation|descendant)`.
- **`Cli.AutomationTests.csproj`** references `UI.Automation.Reporting.Repository`, and after the review `UI.Automation.Storage.AzureBlob`. It copies the case files to `cases/` of the output (`None`, `LinkBase="cases"`, `PreserveNewest`).
- **`CliAutomationSetup`**: `TestManagementProviders = [TestinyReporterProvider.Instance, RepositoryProvider.Instance]`, and after the review `RecordingStoreProviders = [AzureBlobRecordingStoreProvider.Instance]`.
- **`testsettings.recording.json`**: `Recording:Store` is the folder `TestResults/recordings`, `Reporting:CaseSystem` is `Testiny`, and `Reporting:Repository` has `CasesPath` (`cases`) and a `CaseUrlTemplate` to the file on GitHub. After the review its comment gives the path of a set, `TestResults/recordings/<id>/case-<id>-<yyyyMMdd>-<commit7>.<suffix>`, and says that a run of its own tries the Azure Blob store with `UITESTS_Recording__Store__Kind=AzureBlob` and `UITESTS_Recording__Store__AzureBlob__ContainerUrl`.
- **The catalogue check.** `Catalogue.cs` reads a linked reference, `[REF](link)`, and keeps the link. `CatalogueCase` has `CaseFileLink`, `HasNoTestiny`, `CaseId`, `CaseIdName`, `CaseIdLiteral`, `CaseFileTest` and `CaseFilePath`. `CatalogueTests` allows an empty Testiny cell for a case with a file, adds `EveryCaseFile_MatchesItsRow`, and names a case by its id in its messages and expected attributes (`[TestCase("REF")]` for a row without Testiny). `CatalogueVariants` takes the reference as `$case`; the messages for Testiny rows are unchanged. The new `CatalogueCaseFiles.cs` has `RowProblems`, `Orphans` and `Compare` (title, priority, role, modes, covers and test).
- **The check of the case files.** The new `Coverage/CaseFiles.cs` knows the cases folder, a row's link and the suite's tests for `Validate`, one per variant. `Coverage/CaseFilesTests.cs` has `CaseFiles_MatchTheTests` (`RepositoryCases.Validate` with the setup's providers) and `CaseFiles_AreCopiedToTheOutput`.
- **`test-cases.md`.** The 24 Schemas references link their files. The intro says where the cases are, Testiny, the case files or both, and a "Case files" paragraph gives the format; a variant's `$case` may be the reference. After the review, the 24 one-line summaries of Schemas are gone, and the page says that the files have the preconditions and steps.
- **CI.** `Platform.Cli.UnitTests.yml` also runs when `docs/Platform/Cli.AutomationTests/cases/**` changes. After the review, the recording summary of `Platform.Cli.AutomationTests.yml` counts Testiny's publications without an error, the failed ones, and apart the sets of the folder store (system `Repository`), which is never uploaded.

| Deviation | Reason |
|---|---|
| The folder store is `TestResults/recordings`, next to `TestResults/artifacts` and relative to the test assembly, not a bare `recordings` | It is not in CI's `RESULTS_DIR`, because the artifacts of a public repository must hold no recordings |
| `Platform.Cli.UnitTests.yml` and its row in `docs/github/workflows.md` changed, beyond the spec | The checks of the files run when the files change |
| After the review, the suite registers the Azure Blob store | The spec has the suite try it in a run of its own. Without the provider, `Kind` `AzureBlob` failed the validator, while the profile's comment said it would work |
| After the review, the Schemas summaries are removed from `test-cases.md` | As the spec says in 5.2: the files have the steps, and nothing checked the summaries against them |
| After the review, the summary of the CLI workflow counts per system | `recordings.jsonl` has a line per case and system, so the `Repository` lines of the 24 cases were counted as Testiny cases |

| Done when | State |
|---|---|
| A recording run of the Schemas area publishes each set to Testiny and to the folder store | Left for after the merge: it needs a target |
| The player opens a set from the folder through its helper | Shown on a scratch folder store. A set of a real run is left for after the merge |
| The case-file check and the catalogue check pass | Done: 111 passed in SelfTest and Coverage |
| The admin suite's tools run unchanged against Testiny, through the contracts | Through the contracts, without Testiny: the 28 checks pass, the selection ran, and the freshness check takes Testiny's source from the case system. The runs that read Testiny need its key: left for after the merge |

### 9. Docs

| File | Change |
|---|---|
| `docs/Libraries/Testing/UI.Automation/readme.md` | The intro has seven packages, test management and recording stores, and a link to the spec. The packages table and the diagram gain `Reporting.Repository` and `Storage.AzureBlob`. The `Recording` settings gain the `Store:*` rows, with the note that the store is checked and made whenever the section exists; the secrets gain `ConnectionString` and the query of a `ContainerUrl`. The `Reporting` settings gain `CaseSystem`. "Reporting" became "Test management", with the capability table and "The case system", "Repository mode" (the case file, the `Reporting:Repository` keys, the check of the files) and "The recording store"; "The contract" became "The reporter contract", and "Add a reporter" became "Add a test management provider". Publishing and the expected results describe the providers, the shared naming of sets and the order of the step sources. The `[TestCase]` row, the adoption step, the Limits, and the player's "Watching" bullets changed too. After the review: `ReadsLocalCases`, `CanonicalCaseId` and the preconditions |
| `docs/Libraries/Testing/UI.Automation/tholistic.md` | Repository mode, the Azure Blob store and their packages are no longer planned. The diagram has `Cli --> Repo`, the capability table a row "Canonical case ids", and Phase 2's row its state and this review |
| `docs/Libraries/Testing/UI.Automation.Abstractions/package-readme.md` | Rewritten: `ITestManagementProvider` and its four capability contracts, the recording sets, the store's contracts and the reviewer; after the review `ILocalTestCaseStepSource` |
| `docs/Libraries/Testing/UI.Automation.Runtime/package-readme.md` | Test management with `CaseSystem`, the folder store of `Recording:Store`, and the redaction of a connection string and of a container URL's query |
| `docs/Libraries/Testing/UI.Automation.Reporting.Testiny/package-readme.md` | A provider with every capability: `NormalizeCaseId`, the step source with `GetCaseMarkdownAsync`, the publisher's naming and `TestinyRecordingSource` |
| `docs/Libraries/Testing/UI.Automation.Reporting.Repository/package-readme.md` (new) | The package's readme; after the review the preconditions and the alias resolution |
| `docs/Libraries/Testing/UI.Automation.Storage.AzureBlob/package-readme.md` (new) | The layout, the never-overwrite rule, no deletes, the container never created, the three settings, the registration, a JSON example and the link to the readme |
| `docs/Platform/Cli.AutomationTests/automation-tests.md` | The `recording` profile row; "Repository mode" under "Record a test" (the order of the providers, the case files, the folder store, watching through the helper, CI, and after the review "An Azure Blob store"); "The case files" (`CaseFilesTests`, `EveryCaseFile_MatchesItsRow`, `TestinyCaseExport`). Also the `Catalogue_IsWellFormed` row, the self tests, step 9 of "Automating a case", the Testiny section and the Troubleshooting rows, after the review one for a missing `ContainerUrl` |
| `docs/Platform/Cli.AutomationTests/test-cases.md` | Section 8 |
| `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` | `Record-Tests.ps1` with `recording-needs.json`, `-Cases` and the store at `/store`; `RecordingFreshnessCheck` and the CI check (Testiny; a store waits); the player's `--store`; the snapshot's `system`; a paragraph "The case system" (`ToolSettings`, `CaseSystem`); the `recording` profile row, the Testiny intro and a Troubleshooting row |
| `docs/github/workflows.md` | The rows of `Platform.Cli.UnitTests`, `Platform.UI.Admin.Recordings-check`, `Platform.Cli.AutomationTests` and `Platform.Cli.Recordings` |
| `CLAUDE.md` | The tech stack, the `Testing/UI.Automation.*` line with the two new packages, the rows of both suites, and the line of the CI check of recordings |
| `.github/workflows/Docs.42for.net.yml` | The comment above `test_job` only |

| Deviation | Reason |
|---|---|
| The player's usage is in the readme's "Watching" bullets, not in `docs/42for.net` | `docs/42for.net` has no page about the player |
| The comment of `Platform.UI.Admin.AutomationTests-checks.yml` still says that the explicit Narration tools need Testiny | It holds for the admin suite, whose case system is Testiny |

The development guide, which explains all of it with examples, is Phase 3.

### 10. Tests

| Project | New tests and fakes |
|---|---|
| `UI.Automation.Abstractions/test` (new) | `UI.Automation.Abstractions.UnitTests.csproj`: assembly `42.Testing.UI.Automation.Abstractions.UnitTests`, an executable on Microsoft.Testing.Platform with xunit.v3, Shouldly and the TRX report, in `42.mono.slnx`. `RecordingSetNameTests`, `RecordingSetTests`, `RecordingStorePathsTests`, `RecordingStoreSetsTests` and `TestManagementProviderTests`, over a `MemoryRecordingStore`: 64 tests |
| `UI.Automation.Runtime/test` | `Reporting/TestManagementProvidersTests` (6), `Reporting/CaseSystemTests` (7, and after the review 2 of `CanonicalCaseId`), `Storage/FolderRecordingStoreTests` (10), `Storage/RecordingStoreFactoryTests` (4) and `Settings/RecordingStoreSettingsTests` (8); 3 new cases in `SettingsRedactionTests`, and 2 in `AutomationSessionTests`: the store reaches the providers, and there is none without the setting. The fakes `FakeCaseProvider`, `FakeRecordingSource`, `FakeRecordingStoreProvider` and `MemoryRecordingStore`. After the review `FakeStepSource.Aliases`, `Timeline_NamesACaseLinkedByAnAlias_ByItsOwnId`, `Review_OfACaseLinkedByAnAlias_NamesTheCaseByItsOwnId`, and the preconditions in `RecordingReviewBuilderTests` |
| `UI.Automation.Reporting.Testiny/test` | `TestinyRecordingSourceTests` (17), 15 in `TestinyReporterProviderTests`, and 5 in `TestinyRecordingPublisherTests` with one more assertion in its `BaseName` theory. `FakeTestiny` keeps blobs (`AddBlob`, `Blobs`) and answers `POST testcase/upload-attachment/{id}`, `POST blob/find` (the like pattern, newest first, the limit) and `GET blob/raw/{id}/{blobId}`; `Fakes/FakeBlob`. `TestinyCaseMarkdownTests` (6, and 2 after the review) |
| `UI.Automation.Review.Anthropic/test` | After the review, the preconditions in `ReviewPromptTests` (1) |
| `UI.Automation.Reporting.Repository/test` (new) | `UI.Automation.Reporting.Repository.UnitTests.csproj`, as the Abstractions project, with Microsoft.Extensions.Configuration and the TestingHelpers. `RepositoryCaseParserTests` (31), `RepositoryCasesTests` (13), `RepositoryProviderTests` (13), `RepositoryRunReporterTests` (9), `RepositoryRecordingPublisherTests` (6), `RepositoryCaseCatalogTests` (3) and `RepositoryOptionsTests` (3), with `CaseFiles`, `Samples/SchemaSampleTests` (a class to read with `RepositoryTest.Of`) and the fakes `MemoryRecordingStore`, `FakeServices`, `ListLogger` and `NumericSystem` (a provider with Testiny-like ids) |
| `UI.Automation.Storage.AzureBlob/test` (new) | `UI.Automation.Storage.AzureBlob.UnitTests.csproj`. `AzureBlobRecordingStoreTests` (16, and 4 after the review), `AzureBlobRecordingStoreProviderTests` (20) and `AzureBlobContainerTests` (1, explicit). `Fakes/FakeBlobService` is an `HttpPipelineTransport` with the Blob service in memory: Put Blob with `If-None-Match: *`, List Blobs with a prefix, pages and metadata, Get Blob with a range, and 404 `ContainerNotFound`; it records every request. With `FakeRequest`, `FakeResponse`, `RecordedRequest`, `FakeBlob`, `FakeCredential`, `FakeServices` and `Stores` (clients over the fake, without retries) |
| `Cli.AutomationTests` | `SelfTests/CaseFileRulesSelfTests` (7), `CoverageRulesSelfTests.CatalogueVariants_ACaseOnlyInItsFile_IsLinkedByItsReference`, `CaseFilesTests` (2) and `CatalogueTests.EveryCaseFile_MatchesItsRow` |
| `UI.Admin.AutomationTests` (`Narration`, `[Unreported]`) | `NarrationChecksTests` (6, and after the review `NarratedStepsAndLinkedCases_FollowTheCaseFiles_AlsoForAnAlias`), `RecordingFreshnessTests` (5), `RecordingNeedsTests` (4), and in `RecordingSelectorTests` `Cases_TakeIdsOfTheCaseSystem_InAnyFormItReads` and after the review `Cases_TakeTheReferenceOrTheAlias_OfACaseThatATestLinksByItsAlias`. `TestNarrationTests` takes the normalizer |
| `docs/42for.net/test` | `recording-player-server.test.mjs`: the names of sets, the store's settings, the folder store through a real helper over a temporary folder (cases, sets, files, `/source`, the refusals, the 404s, `connect-src 'self'`, a foreign Host, a POST), and Azure Blob against a fake local server (the SAS across pages, a bearer token, a 403 without the SAS, a missing blob, the helper serving the container's sets). `recording-player.test.mjs`: a store's set with a reference id, `sourceOf`, `caseLabel`, `rawPathOf`, and after the review the links of repository cases |

What spec section 10 asks for, and where it is:

| Spec section 10 | Test |
|---|---|
| `RecordingSetName` with numeric ids and references, a name without a date or commit refused; the default `NormalizeCaseId` trims | `RecordingSetNameTests`, `TestManagementProviderTests` |
| `OfType` finds a step source that is not a reporter, and `ReporterSelection` ignores it | `TestManagementProvidersTests` |
| `Reporting:CaseSystem` is ambiguous with two systems that read cases | `CaseSystemTests` |
| The folder store: put, list and open; a second put is a conflict; a set is skipped when its video exists | `FolderRecordingStoreTests`, and `RecordingStoreSetsTests` in `Abstractions` |
| The validator refuses an unknown kind and a missing path | `RecordingStoreSettingsTests`, `RecordingStoreFactoryTests` |
| The parser takes the example of 5.1, and refuses a missing `id`, a gap in the numbers, an `Expected:` line without a step, and front matter that is not a mapping | `RepositoryCaseParserTests` |
| Aliases resolve, and a duplicate alias is a problem | `RepositoryCaseCatalogTests`, `RepositoryCasesTests` |
| The publisher puts a set in order, the video last, into a store in memory; the reporter writes its summary | `RepositoryRecordingPublisherTests`, `RepositoryRunReporterTests` |
| Azure Blob against a fake transport: `If-None-Match: *`, a conflict on 409, a listing by prefix; an explicit test against a real container | `AzureBlobRecordingStoreTests`, `AzureBlobContainerTests` |
| `TestinyRecordingSource` with the freshness check's reads; `NormalizeCaseId` gives "12" for `TC-12` and null for `SCH-TYP-06` | `TestinyRecordingSourceTests`, `TestinyReporterProviderTests` |
| The suites: the check of the case files, the catalogue check with files, the narration checks with a step source in memory, the freshness check against a fake recording source | `CaseFilesTests`, `EveryCaseFile_MatchesItsRow`, `CaseFileRulesSelfTests`; `NarrationChecksTests`; `RecordingFreshnessTests` |
| The helper with a folder store and with a container answered by a fake server; `SetFile` with a reference | `recording-player-server.test.mjs`, `recording-player.test.mjs` |

| Deviation | Reason |
|---|---|
| After the review, the test against a real container is `[Fact(Explicit = true)]`, runs with `--explicit only`, and needs variables of its own, `AZUREBLOB_STORE_TESTS_CONTAINER_URL` or `AZUREBLOB_STORE_TESTS_CONNECTION_STRING`. Its cleanup passes the cancellation token and catches a cancellation, and the project no longer references Microsoft.Extensions.Configuration.EnvironmentVariables | The first version was a plain `[Fact]` gated on `UITESTS_Recording__Store__AzureBlob__ContainerUrl`, the variable that a suite reads, so a solution run in a shell that set it wrote into that container |
| The fake transport follows the service's rules: its 409 comes from applying `If-None-Match: *`, not from a canned answer | So the test of the header checks it. The SDK sends `include=Metadata` with a capital M, so the fake compares it in any case |
| `Abstractions`, `Runtime` and `Reporting.Repository` each have their own `MemoryRecordingStore` | No test project references another's fakes |

## Left for after the merge

These runs need a target, Testiny or Azure. None of them ran in this phase:

| Run | Expected |
|---|---|
| A recording run of the Schemas area that publishes, against the local API: `UITESTS_PROFILE=dev,recording`, `UITESTS_Recording__Publish=true` and `UITESTS_Recording__Commit=<commit>`, with a Testiny key that may write to 2SC, and `dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Area-Schemas]"`. Then the same through `Platform.Cli.Recordings.yml` with that filter | Each passing test's set is on its Testiny case and in the folder store, `TestResults/recordings/<id>/` of the output, under the case file's id. `recordings.jsonl` has a Testiny line and a Repository line per case. A second local run of the same commit on the same day stores nothing again, as the videos are there. In CI the summary counts the Testiny cases and, apart, the sets of the folder store, which is not uploaded |
| `npm run player -- --store folder:<the run's TestResults/recordings>` in `docs/42for.net`, then "Open from the folder" | The page lists the Schemas cases by their ids and plays a set of the run, with its captions, chapters, timeline and review |
| A run of its own against a real Azure Blob container: `UITESTS_Recording__Store__Kind=AzureBlob` and `UITESTS_Recording__Store__AzureBlob__ContainerUrl` with Storage Blob Data Contributor, and the explicit `AZUREBLOB_STORE_TESTS_CONTAINER_URL=… dotnet test --project src/Libraries/Testing/UI.Automation.Storage.AzureBlob/test --explicit only`. Then `--store blob:<container URL>` in the helper | The sets go under `<case id>/` in the container; no blob is overwritten. The explicit test puts, lists and opens its set, gets the conflict, and removes its blob if the role allows. The helper lists and plays the container's sets |
| `CaseStepsSnapshotUpdate` and `RecordingFreshnessCheck` of the admin suite, with a Testiny key that reads 2SP | `case-steps.json` is written again through the case system's step source, with no difference unless the cases changed in Testiny. The freshness check reads the newest sets through `TestinyRecordingSource` and warns as it did through `TestinyClient` |
| `TestinyCaseExport` with `EXPORT_SECTION=Schemas`, `EXPORT_OVERWRITE=1` and a key that reads 2SC | The 24 files are written again with no difference, which checks the files written without it (section 7) |

Phase 2 is done once a recording run of the Schemas area has published each set to Testiny and to the folder store, and the player has opened one from the folder.
