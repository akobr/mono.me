# Test Management Providers

> **Status:** plan, before implementation. It details Phase 2 of the [tHolistic roadmap](../tholistic-plan.md#roadmap). Linear: [424-432](https://linear.app/424fun/issue/424-432/tholistic-a-testing-platform-over-the-uiautomation-libraries-with-test). The decisions of 2026-12-19 and the choices this spec makes are in [Decisions](#decisions).

## Problem

The tests of both suites link test cases with `[TestCase]`. Three things happen to those cases: a run reports its results to them, the recording mode reads their steps, and a recording run publishes its videos to them. The libraries do all three through contracts keyed by a system name, so another tool than Testiny is possible in principle. In practice four things stand in the way:

- **A system has to pose as a reporter.** The step source and the recording publisher are found only as extra interfaces of a reporter provider, in the list `IUiAutomationSetup.ReporterProviders`.
- **Recordings live only in Testiny.** A recording set is a group of attachments on a Testiny case. There is no store of the platform's own: no folder, no blob container. Testiny keeps every set, because its API key cannot delete an attachment.
- **Cases live only in Testiny.** Each suite's catalogue, `test-cases.md`, has a row per case and a one-line summary with *Pre*, *Steps* and *Expect*, but no expected result per step. The steps themselves are in Testiny; the admin suite keeps a copy in `case-steps.json`.
- **The tools around the suites call Testiny directly.** The case snapshot, the freshness check of recordings, the recording script, the CI check of recordings, the recording player's helper and the CLI catalogue check all read Testiny or its ids.

So a suite cannot keep its cases in the repository, and a second tool would mean rewriting each of these tools.

## Current State

### The contracts

All in `src/Libraries/Testing/UI.Automation.Abstractions/src/`:

| Contract | What it does |
|---|---|
| `ITestRunReporterProvider.cs` | `System`, and `Create(services, section, run)`, which returns the run's `ITestRunReporter`. The section is `Reporting:<System>` |
| `ITestCaseStepSource.cs`, `ITestCaseStepSourceProvider.cs` | `GetStepsAsync(id)` and `GetCaseAsync(id)`, which returns `TestCaseDetails` (title, link, steps). The provider is "implemented by a reporter provider whose system also holds the steps of its cases" |
| `ITestRecordingPublisher.cs`, `ITestRecordingPublisherProvider.cs` | `PublishAsync(RecordingSubmission)`, which returns a `RecordingPublication` per case. The provider is "implemented by a reporter provider whose system also keeps recordings" |
| `TestCaseLink.cs` | `Id` and `System`; a link without a system "is meant for every reporter" (`AppliesTo`) |
| `TestCaseAttribute.cs` | `[TestCase(1234)]` or `[TestCase("TC-1234")]`, and `System` to restrict a link to one system |

Nothing reads a recording back: the contracts only publish.

### How the runtime finds them

| Where | What |
|---|---|
| `UI.Automation.Runtime/src/IUiAutomationSetup.cs:18` | `ReporterProviders`, the one list of providers |
| `Reporting/ReporterSelection.cs:14-57` | The reporters: none unless `Reporting:Enabled`; then `Reporting:Systems`, or every provider whose section exists (`:28-30`) |
| `Recording/TestCaseStepCatalog.cs:32-60` | The step sources: the reporter providers that are also `ITestCaseStepSourceProvider` (`OfType` at `:41`) and whose `Reporting:<System>` section exists (`:43`) |
| `Recording/RecordingPublisherFactory.cs:13-37` | The publishers of `Recording:Publish`: the reporter providers that are also `ITestRecordingPublisherProvider` (`:22`). Without one, the session does not start (`:33`) |
| `AutomationSession.cs:237-249` | Both are made only in recording mode: the catalog at `:239`, the publishers at `:245-248`. `recordings.jsonl` lists what was published (`:31`) |
| `TestScope.cs:775-793` | `PublishRecordingAsync`: the submission with `Recording:Commit` (`:779`), sent to every publisher |
| `Settings/RecordingSettings.cs:64-70`, `Settings/SettingsValidator.cs:226-228` | `Recording:Publish` needs `Recording:Commit` |

### Testiny

| Where, in `UI.Automation.Reporting.Testiny/src/` | What |
|---|---|
| `TestinyReporterProvider.cs:15` | One class implements all three providers. `BindOptions` (`:28`) is public, and the admin suite's tools use it |
| `TestinyStepSource.cs:6-9`, `TestinySteps.cs:7-11` | Reads a case with `POST /testcase/find` and its steps from the Slate documents of its rich texts |
| `TestinyRecordingPublisher.cs:16-25` | The files of a set, the video last: captions, chapters, SRT, timeline, terminal cast and log, QA review, video |
| `TestinyRecordingPublisher.cs:45` | `BaseName(long caseId, …)`: `case-<id>-<yyyyMMdd>-<commit7>`; the id is a number |
| `TestinyRecordingPublisher.cs:89-93` | A set whose video is there already is not uploaded again |
| `TestinyCaseIds.cs:6-7` | `"1234"` and `"TC-1234"` are case ids; the digits are taken |

### The tools that assume Testiny

| Tool | Where | Its use of Testiny |
|---|---|---|
| Case snapshot | `src/Platform/UI.Admin.AutomationTests/src/Narration/CaseStepsSnapshotUpdate.cs:9-12`, `:32-33` | Reads every case through `TestinyReporterProvider.Instance` and writes `case-steps.json` |
| Narration checks | `Narration/NarrationTests.cs:6-10`, `Narration/TestNarration.cs:174` | Compare the narration with the snapshot; ids in Testiny's canonical form through `TestinyCaseIds` |
| Freshness check | `Narration/RecordingFreshnessCheck.cs:10-14`, `:30-32`, `:64-77` | Binds `Reporting:Testiny`, makes a `TestinyClient` and reads the newest `case-<id>-*.timeline.json` of the case |
| Recording selection | `Narration/RecordingSelectionUpdate.cs:8-9`, `Narration/RecordingSelector.cs:10` | `Cases` selects by Testiny ids |
| Recording script | `src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1:4`, `:10-11`, `:25`, `:50` | Publishes to the Testiny cases, needs `UITESTS_Reporting__Testiny__ApiKey`, and `-Cases` takes Testiny ids |
| CI check of recordings | `.github/workflows/Platform.UI.Admin.Recordings-check.yml:3-7`, `:52-60` | Runs the freshness check with a read-only Testiny key |
| Player helper | `docs/42for.net/tools/recording-player-server.mjs:1-16`, `:23`, `:38` | Serves the player and forwards its reads to Testiny's API. A set's file name must have a numeric id |
| Player | `docs/42for.net/public/tools/recording-player/index.html:19`, `:44-46` | "Open from Testiny", shown when the helper serves the page. Dropping a set's files works without Testiny |
| CLI catalogue check | `src/Platform/Cli.AutomationTests/src/Coverage/Catalogue.cs:100`, `Coverage/CatalogueTests.cs:45-46`, `:203`, `:246-248` | Each row's Testiny id is a unique number, and the row's test links exactly that id |
| Catalogues | `docs/Platform/UI.Admin.AutomationTests/test-cases.md`, `docs/Platform/Cli.AutomationTests/test-cases.md` | A Testiny column; "Each Testiny folder is a folder of `Tests/`, and each sub-folder is a test class" |
| Setups | `UI.Admin.AutomationTests/src/PlatformAutomationSetup.cs:31`, `Cli.AutomationTests/src/CliAutomationSetup.cs:28` | `ReporterProviders = [TestinyReporterProvider.Instance]` |

```mermaid
flowchart LR
    Setup["IUiAutomationSetup.ReporterProviders"] --> Testiny["TestinyReporterProvider"]
    Testiny -->|"ITestRunReporter"| Runs["Testiny runs"]
    Testiny -->|"ITestCaseStepSource"| Steps["Testiny cases and steps"]
    Testiny -->|"ITestRecordingPublisher"| Sets["Testiny attachments"]
    Tools["Snapshot, freshness check, script, CI check, player helper"] -->|"Testiny API, directly"| Steps
    Tools -->|"Testiny API, directly"| Sets
```

## Proposed Changes

A **test management system** (here: a system) is where the cases that tests link are kept. Its **provider** offers what the system can do. Each capability is a contract, and a provider implements the ones its system has:

| Capability | Contract | Testiny | Repository (new) |
|---|---|---|---|
| Report a run | `ITestRunReporterProvider` | A Testiny test run | A run summary in the recording store, optional |
| Read a case: title, link, steps | `ITestCaseStepSourceProvider` | `POST /testcase/find` | The case files |
| Publish a recording | `ITestRecordingPublisherProvider` | Attachments of the case | The recording store |
| Read recordings back | `ITestRecordingSourceProvider`, new | Blobs of the case | The recording store |
| Canonical case ids | `ITestManagementProvider.NormalizeCaseId`, new | The digits of `1234` or `TC-1234` | The reference, such as `SCH-TYP-06` |

Testiny stays the only external system. **Repository mode** is the second provider: the cases are markdown files in the repository, and the recordings go to a **recording store**, a folder or an Azure Blob container.

```mermaid
flowchart LR
    Setup["IUiAutomationSetup.TestManagementProviders"] --> TP["Testiny provider"]
    Setup --> RP["Repository provider"]
    TP --> TS["Testiny"]
    RP --> Files["Case files in the repository"]
    RP --> Store["Recording store"]
    Store --> Folder["Folder"]
    Store --> Blob["Azure Blob container"]
    Tools["Snapshot, freshness check, script, CI check"] -->|"the contracts"| Setup
    Helper["Player helper"] -->|"Testiny API, folder or blob"| TS
    Helper --> Store
```

### 1. One list of providers (`Abstractions`, `Runtime`)

- A new base interface, `ITestManagementProvider`, has `System` and `NormalizeCaseId`. The four provider contracts derive from it and drop their own `System`. A provider class keeps its one `System` property.
- `NormalizeCaseId(string id)` returns the id in the system's canonical form, or null when the id is not one of the system's. By default it returns the trimmed id. Testiny's returns the digits that `TestinyCaseIds` takes.
- `IUiAutomationSetup.TestManagementProviders` replaces `ReporterProviders`. Each suite changes one line.
- The runtime picks each capability with `OfType<…>()`: in `ReporterSelection`, `TestCaseStepCatalog.Create` and `RecordingPublisherFactory.Create`. The doc comments of the step-source and publisher providers stop saying "implemented by a reporter provider".
- A system's settings stay in `Reporting:<System>`, whatever it offers. Renaming the section would rename every `UITESTS_Reporting__Testiny__*` variable, the CI secrets and the docs, and change no behaviour.
- `Reporting:Systems` keeps choosing the reporters. A step source and a publisher still follow the sections that exist.
- A new setting, `Reporting:CaseSystem`, names the system whose cases the tools read: their steps for the narration, their recordings for the freshness check. By default it is the one configured system that reads cases. Two such systems without the setting stop the tools with a message that names it.

### 2. Recording sets (`Abstractions`)

The naming of a set moves out of `TestinyRecordingPublisher` into `Abstractions`, so that every publisher, the store and the player name sets the same way:

- `RecordingSetFiles`: the files of a set and their suffixes, in upload order with the video last (from `TestinyRecordingPublisher.cs:16-25`).
- `RecordingSetName.Create(caseId, recordedAt, commit)` returns `case-<id>-<yyyyMMdd>-<commit7>`. `TryParse(fileName)` returns the id, the date, the commit and the suffix, anchored at the end, so an id may contain `-`: `case-SCH-TYP-06-20261219-3a6b6db.timeline.json` is the timeline of `SCH-TYP-06`.
- `RecordingSet(System, CaseId, BaseName, Date, Commit, Files, Complete)` and `RecordingSetFile(Name, Suffix, Size, Locator)`. A set is complete when its video is there; a terminal recording renders one too (`TerminalRecorder`). `Locator` is what the source needs to open the file: a blob id for Testiny, a path in the store.

### 3. Reading recordings back (`Abstractions`, Testiny)

```csharp
// Lists and reads the recording sets of a case, newest first, e.g. for the freshness check of recordings.
public interface ITestRecordingSource
{
    string System { get; }

    Task<IReadOnlyList<RecordingSet>> ListAsync(string caseId, CancellationToken cancellationToken = default);

    Task<Stream> OpenAsync(RecordingSetFile file, CancellationToken cancellationToken = default);
}

public interface ITestRecordingSourceProvider : ITestManagementProvider
{
    ITestRecordingSource CreateRecordingSource(IServiceProvider services, IConfiguration section);
}
```

`TestinyRecordingSource` takes the reads that `RecordingFreshnessCheck.cs:64-77` makes today: the blobs of the case named `case-<id>-%`, then the file's content.

### 4. The recording store (`Abstractions`, `Runtime`, `Storage.AzureBlob`)

```csharp
// Where recordings are kept apart from a test management system. Paths use '/', relative to the store's root.
public interface IRecordingStore
{
    string Kind { get; }

    Task<IReadOnlyList<StoredFile>> ListAsync(string prefix, CancellationToken cancellationToken = default);

    // Throws RecordingStoreConflictException when the path exists: a file is never overwritten.
    Task PutAsync(string path, Stream content, string contentType, CancellationToken cancellationToken = default);

    Task<Stream> OpenAsync(string path, CancellationToken cancellationToken = default);
}

public sealed record StoredFile(string Path, long Size, DateTimeOffset LastModified);

public interface IRecordingStoreProvider
{
    string Kind { get; }

    IRecordingStore Create(IServiceProvider services, IConfiguration section);
}
```

- **Layout:** `<prefix>/<case id>/case-<id>-<yyyyMMdd>-<commit7>.<suffix>`, so the store's sets are named like Testiny's and a dropped set plays the same way.
- **Writes:** the files of a set go in `RecordingSetFiles` order, with the video last. A path that exists is a conflict, never an overwrite: a folder opens the file with `FileMode.CreateNew`, and a blob is put with `If-None-Match: *`. A set whose video exists is skipped, as Testiny's is.
- **No deletes:** the store keeps every set, like Testiny. Retention is the store's own business, such as a lifecycle rule on the container.
- **Settings:** `Recording:Store:Kind` (`Folder` or `AzureBlob`) and `Recording:Store:Prefix`, plus the kind's section:
  - `Recording:Store:Folder:Path`, relative to the test assembly's directory like `ArtifactsPath`;
  - `Recording:Store:AzureBlob:ContainerUrl`, with `DefaultAzureCredential` (the Storage Blob Data Contributor role to write, Reader to read);
  - or `Recording:Store:AzureBlob:ConnectionString`, which is a secret: user secrets or `UITESTS_Recording__Store__AzureBlob__ConnectionString` only. `SettingsRedaction` knows secrets by the words Password, AccessKey, ApiKey, Secret and Token (`Settings/SettingsRedaction.cs:8-14`), so it gains ConnectionString, and the query of a `ContainerUrl`, which may hold a SAS, is masked too.
- **The folder store** is built into `Runtime`. **The Azure Blob store** is a new package, `42.Testing.UI.Automation.Storage.AzureBlob`. It references `Abstractions`, plus `Azure.Storage.Blobs` 12.30.1 and `Azure.Identity` 1.21.0, which `Directory.Packages.props` already pins.
- `IUiAutomationSetup.RecordingStoreProviders` registers the kinds beyond `Folder`. When `Recording:Store` is configured, the services that a provider gets (`ReporterServices`) answer `IRecordingStore`. The validator refuses an unknown kind and a missing path or URL.

### 5. Repository mode (`Reporting.Repository`)

A new package, `42.Testing.UI.Automation.Reporting.Repository`, with the system name `Repository`. It references `Abstractions` and `YamlDotNet` 18.1.0, which the repository already pins.

#### 5.1 The case file

One markdown file per case: YAML front matter, then sections. The case's id is its catalogue reference, and the file is named after it.

```markdown
---
id: SCH-TYP-06
title: "`schema type restore --version` stores an earlier version; configurations that break it need `-f`"
priority: Medium
test: SchemaRestoreTests.Schema_Restore(type)
links:
  testiny: 491
role: Owner
modes: [P]
covers: [restore, arg0, --version, -f, --force]
---

## Preconditions

- A type schema of `unt` that requires `req` (v1), then one that does not (v2), then a `unt` configuration without `req`.

## Steps

1. Run `schema type restore unt --version 1`.
   Expected: refused with exit 2 and the non-complying key; no new version.
2. Run it again with `-f`.
   Expected: version 3 is stored, with a warning.
```

The provider reads `id`, `title`, `priority`, `test`, `links` and the steps. Every other key belongs to the suite: the CLI suite's `role`, `modes` and `covers` are the columns of its catalogue, and its catalogue check reads them. The grammar is strict, so a hand-written parser is enough and no Markdown library is needed:

- The front matter is required. `id`, `title` and at least one step are required too.
- `## Preconditions` is optional; its text becomes part of the case's description.
- `## Steps` holds one ordered list, numbered from 1 without gaps. An item's first paragraph is the step's action. An indented line `Expected: …` is its expected result, which is optional.
- Text outside these sections is a note for people, and the provider ignores it.

#### 5.2 Folders and the index

- The files of a suite live in `docs/Platform/<Suite>/cases/`, in folders that mirror `Tests/`: `cases/<folder of Tests>/<class>/<id>.md`, such as `cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md`.
- The test project copies them to its output, as `cases/` next to the test assembly (`<None Include … LinkBase="cases" CopyToOutputDirectory="PreserveNewest" />`). A run outside the repository, such as in the recording container, still has them.
- The suite's `test-cases.md` stays its index page: the sections, a table per class, and a row per case. In repository mode, the row's reference links the case file, and its one-line summary goes, because the file has the steps.

#### 5.3 Ids and aliases

- A link resolves by the case's id, or else by an alias in its `links`. `[TestCase(491)]` finds `SCH-TYP-06` through `links: { testiny: 491 }`.
- So an existing suite can turn on repository mode without changing a `[TestCase]`, and a new suite links references: `[TestCase("SCH-TYP-06")]`.
- A reference does not look like a Testiny id, so Testiny leaves it out, and its `UnmappedTests` policy applies. That holds for references of three parts: `TestinyCaseIds` takes letters, an optional `-` or `_`, then digits, so a two-part id such as `ACC-06` would be read as Testiny case 6.
- Reports, publications and the timeline name the case by its id, never by the alias.

#### 5.4 The provider

| Capability | In repository mode |
|---|---|
| Step source | Reads `Reporting:Repository:CasesPath` (default `cases`, relative to the test assembly's directory) once per run and keeps the parsed cases. A file that does not parse is a warning that names it and its line, and its case has no steps. `CaseUrlTemplate` makes a case's link, for example to the file on GitHub |
| Publisher | Puts the set into the recording store under `<prefix>/<case id>/`. Without `Recording:Store`, the provider refuses to make a publisher, with a message that names the setting |
| Recording source | Lists and opens the store's sets of a case |
| Reporter | Optional, with `Reporting:Repository:Runs`. At the end of the run, it puts `runs/<yyyyMMdd-HHmmss>-<commit7>/results.jsonl` and a `summary.md` (each case's outcome, with links to its sets) into the store |

#### 5.5 The check of the case files

A reusable check, `RepositoryCases.Validate(path, tests)`, returns the problems, and each suite calls it from a plain TUnit test. These are its rules:

- Every file parses, and its `id` is its file name.
- Ids and aliases are unique across the suite, and no id is one that another system would read as its own: `NormalizeCaseId` of every other registered system returns null for it.
- The file's folder is the folder and class of its `test`, and the test exists and links the case: by its id, or by one of its aliases.
- Every test that links a case has its file.

The CLI suite's catalogue check also compares each row with its file, for the cases that have one: title, priority, role, modes, covers and test.

### 6. The tools without Testiny

| Tool | Change |
|---|---|
| Case snapshot (`CaseStepsSnapshotUpdate`) | Reads through the step source of `Reporting:CaseSystem`. In repository mode the snapshot is not needed: the narration checks read the case files |
| Narration checks (`TestNarration`, `NarrationTests`) | Canonical ids from `NormalizeCaseId` of the case system instead of `TestinyCaseIds`. Steps from the snapshot, or from the case files |
| Freshness check (`RecordingFreshnessCheck`) | Reads the newest complete set through `ITestRecordingSource` of the case system, instead of `TestinyClient` |
| Recording selection | `Cases` takes ids of the case system: Testiny ids, references or aliases |
| `Record-Tests.ps1` | The preflight checks what the case system needs: the Testiny key, or the store (a folder that can be written, or an Azure sign-in through `az account show`). `-Cases` takes ids of the case system |
| CI check of recordings | Runs the freshness check against the case system: the read-only Testiny key as today, or the store's container through `azure/login` with a reader role. Without either, it adds a notice and passes, as it does today without the key |
| Player helper | Gets sources besides Testiny: `--store folder:<path>` and `--store blob:<container URL>` (a SAS from `RECORDINGS_SAS`, or a token from `az account get-access-token --resource https://storage.azure.com/`). Its `SetFile` pattern accepts ids with `-`. The page's button names the source |
| CLI catalogue check | A row's Testiny cell may be empty when the case has a file. Ids stay unique per system |
| Catalogue pages | The intro says where the cases are: Testiny, the case files, or both while a suite moves |

### 7. Moving cases out of Testiny

`TestinyCaseExport`, an explicit test in the CLI suite (later the admin suite too), writes a case file for every catalogue row of a section:

- the front matter from the row: reference, title, priority, role, modes, covers, test and the Testiny id as an alias;
- the preconditions from the Testiny case's precondition, without its leading reference;
- the steps through `TestinyStepSource`.

A file that exists is not overwritten unless `EXPORT_OVERWRITE=1`. The export is a one-time move per section, and the diff is reviewed like any change.

### 8. The pilot (`Cli.AutomationTests`)

- The Schemas area, 24 cases, gets case files through the export.
- The suite registers both providers. The recording profile configures `Reporting:Repository` and a folder store, `Recording:Store:Folder:Path` = `recordings`, next to the run's artifacts, so a recording run publishes each set to Testiny and to the folder.
- The suite's case system stays Testiny. The pilot adds repository mode next to it, and no suite leaves Testiny in this phase.
- The Azure Blob store is tested by its own package. The suite tries it in a run of its own, with a container named by `UITESTS_Recording__Store__AzureBlob__ContainerUrl`.

**Done when:**

- a recording run of the Schemas area publishes each set to Testiny and to the folder store;
- the player opens a set from the folder through its helper;
- the case-file check and the catalogue check pass;
- the admin suite's tools run unchanged against Testiny, through the contracts.

### 9. Docs

- `docs/Libraries/Testing/UI.Automation/readme.md`:
  - the packages table gains `Reporting.Repository` and `Storage.AzureBlob`;
  - "Reporting" becomes "Test management", with the capability table, `Reporting:CaseSystem` and the case file;
  - "Recording" gains `Recording:Store`;
  - "Add a reporter" becomes "Add a test management provider".
- [tholistic.md](../tholistic.md): the capabilities move from planned to done.
- `docs/Platform/Cli.AutomationTests/automation-tests.md` and `test-cases.md`: the case files, the export and the store. `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`: the neutral tools and `Reporting:CaseSystem`.
- `docs/42for.net`: the player's page and its helper's usage.
- The new packages get the `package-readme.md` that each package of the libraries has.
- The development guide (Phase 3) explains all of it with examples.

### 10. Tests

- **`UI.Automation.Abstractions/test`:** `RecordingSetName` creates and parses names with numeric ids and with references, and refuses a name without a date or commit. The default `NormalizeCaseId` trims the id.
- **`UI.Automation.Runtime/test`:**
  - `OfType` discovery finds a step source that is not a reporter, and `ReporterSelection` ignores it;
  - `Reporting:CaseSystem` is ambiguous with two systems that read cases;
  - the folder store: put, list and open; a second put is a conflict; a set is skipped when its video exists;
  - the validator refuses an unknown store kind and a missing path.
- **`UI.Automation.Reporting.Repository/test`:**
  - the parser takes the example of [5.1](#51-the-case-file);
  - it refuses a missing `id`, a gap in the step numbers, an `Expected:` line without a step, and front matter that is not a mapping;
  - aliases resolve, and a duplicate alias is a problem;
  - the publisher puts a set in order, video last, into an in-memory store;
  - the reporter writes its summary.
- **`UI.Automation.Storage.AzureBlob/test`:** against a fake transport (`HttpPipelineTransport`): a put with `If-None-Match: *`, a conflict on `409`, and listing by prefix. An explicit test runs against a real container when its URL is set.
- **`UI.Automation.Reporting.Testiny/test`:** `TestinyRecordingSource` against the fake `HttpMessageHandler`, with the reads that the freshness check made. `NormalizeCaseId` returns `"12"` for `"TC-12"` and null for `"SCH-TYP-06"`.
- **Suites:** the case-file check, the catalogue check with files, the narration checks with a step source in memory, and the freshness check against a fake recording source.
- **`docs/42for.net/test`:** the helper with a folder store, and with a blob container answered by a fake server; `SetFile` with a reference.

## Decisions

Taken before this spec:

| Date | Decision | Answer |
|---|---|---|
| 2026-12-19 | tHolistic and the packages | tHolistic is the platform's name in the docs, in Linear and in the branch. The code stays in `42.Testing.UI.Automation.*`, and its contracts grow |
| 2026-12-19 | The shape of a case in the repository | One file per case, with front matter and numbered steps, in folders that mirror `Tests/`, and an index page per suite |
| 2026-12-19 | The place in the roadmap | Phase 2, right after the scenario models; the later phases move down |
| 2026-12-19 | External systems | Testiny only for now, behind contracts that another system can implement |

Choices of this spec, open to review:

| Choice | Why | The alternative |
|---|---|---|
| A system's section stays `Reporting:<System>` | No secret, variable or CI setting is renamed | `TestManagement:<System>`, with `Reporting:<System>` kept as an alias for a while |
| The case's id is its catalogue reference, with the Testiny id as an alias | The reference is already unique and readable, and existing `[TestCase(491)]` links keep working | Numeric ids in the files too, which tie the repository to Testiny's numbering |
| The case files live in `docs/Platform/<Suite>/cases/` and are copied to the test output | Cases are documentation, and the docs workflow keeps docs under `docs/` | Next to the tests in `src/Platform/<Suite>/cases/`, which needs no link in the project file |
| `test-cases.md` stays the index, written by hand, and is checked against the files | One change per pilot section, and the index keeps its prose | An index generated from the files by an explicit test, once a whole suite has moved |
| A strict grammar and a hand-written parser for the body | No Markdown dependency, and every rule can be checked | Markdig, for any Markdown in a step |
| The repository reporter is optional and writes to the store | The repository keeps no run results, and CI's artifacts already have `results.jsonl` | No reporter in repository mode |
| The pilot runs repository mode next to Testiny | No history and no recording is lost while the format settles | The Schemas area leaves Testiny in this phase |
| The Azure Blob store is a package of its own | The other suites and packages do not take the Azure SDK | The store in `Runtime`, behind a feature switch |

## Later

- Another external system, such as TestRail, Qase, Xray or Azure Test Plans: a provider package each, which implements the contracts it can.
- A suite leaves Testiny: its case system becomes `Repository`, its index is generated from the files, and its Testiny ids stay as aliases for the history.
- Testiny with the store: the video in the store, a link to it on the Testiny case, for sets above `MaxAttachmentBytes`.
- The plan of a run (Phase 4) lists the cases by system and id.
