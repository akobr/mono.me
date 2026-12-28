# 07 Cases and test management

## What you will learn

How a test links the case it proves, and how a suite registers the systems that keep its cases: Testiny, the case files of the repository, or both. What each system can do for a run, and which one the tools around a suite read. The checks that keep the CLI suite's catalogue, its case files, its tests and the command tree of `sform` in step.

## Case links

**The problem.** A run says which methods passed. A reader wants to know which behavior works: the case, written for people, with its steps and their expected results. The runtime needs a link from each test to its case that it reads without guessing.

**The concept.** `[TestCase]` is that link. It goes on a test method or on its class, and it takes the case's id: a number, such as `[TestCase(275)]`, or a string, such as `[TestCase("SCH-TYP-06")]`. A test may link several cases, and several tests may link one case. On a class, the link applies to every test of the class. The engine adapter reads each attribute as a `TestCaseLink` (`ToLink()`):

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/TestCaseLink.cs#TestCaseLink -->
```csharp
public sealed record TestCaseLink(string Id, string? System)
{
    public bool AppliesTo(string system)
    {
        return System is null || string.Equals(System, system, StringComparison.OrdinalIgnoreCase);
    }
}
```

A link without `System` applies to every system. `[TestCase("…", System = "Testiny")]` restricts it to one system. A reporter and a publisher see only the links that apply to their system.

A case has a **reference**, such as ANN-SET-01, by which the catalogue and the case files name it, and an id in each system that keeps it, such as Testiny's 275. `[TestCase]` takes the id of a system: Testiny's number, or the id of a case file, which is the file's reference ([Ids and aliases](#ids-and-aliases)).

**Example.** ANN-SET-01 is the CLI suite's case 275 in Testiny. Its test links the case, names the role it needs, and names what it covers of the CLI:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Annotations/AnnotationEditTests.cs#AnnotationEditTests.Story_SetGet_RoundTrip -->
```csharp
[Test]
[TestCase(275)]
[Elementary]
[UserRole(Role.Editor)]
[Covers("story set", "arg0")]
[Covers("story get", "arg0")]
public async Task Story_SetGet_RoundTrip()
{
    var key = CliData.ResponsibilityKey();

    await Step(1, "Run sform story set");
    var set = (await Sform(InProject("story", "set", key))).ShouldSucceed();
    await Assert.That(set.JsonNode()["AnnotationKey"]!.GetValue<string>()).IsEqualTo(key);

    await Step(2, "Run sform story get");
    var annotation = (await Sform(InProject("story", "get", key))).ShouldSucceed().JsonNode();
    await Assert.That(annotation["AnnotationKey"]!.GetValue<string>()).IsEqualTo(key);
    await Assert.That(annotation["AnnotationType"]?.GetValue<string>()).IsEqualTo("Responsibility");
    await Assert.That(annotation["Name"]!.GetValue<string>()).IsEqualTo(key["rst.".Length..]);
    await Assert.That(annotation["ProjectName"]!.GetValue<string>()).IsEqualTo(Project);
    await Assert.That(annotation["ViewName"]!.GetValue<string>()).IsEqualTo(View);
}
```

`Step(n, "…")` has its home in [03](03-browser-tests.md#steps-and-because), and `[Covers]` in [The catalogue check](#the-catalogue-check). A variant of JSON models links its case by `$case` in place of `[TestCase]`; [10](10-scenario-models.md#a-variants-identity-and-case) explains it.

**What goes wrong.**

- An id that a system does not read is left out of that system. Testiny's reporter says so in a warning of the run: `[TestCase("{id}")] of {test} is not a Testiny test case id (a number such as 1234, or TC-1234); it is ignored.`
- A link to an id that the system does not have is not checked by default. With `Reporting:UnmappedTests` `Warn` or `Fail`, Testiny checks the ids once at the start and warns: `{n} [TestCase] id(s) are no test cases of project {ProjectId}, and their results are not reported: …`.
- A test without any link is an unmapped test ([08](08-reporting.md)).

**Reference.** [Test management](../readme.md#test-management), [A variant's identity and cases](../readme.md#a-variants-identity-and-cases), [Attributes and filters](../readme.md#attributes-and-filters).

## Systems and providers

**The problem.** Cases live in different places: in Testiny, in markdown files next to the code, and tomorrow perhaps in another tool. The runtime must not depend on any one of them, and a suite must be able to use two at once while it moves its cases.

**The concept.** A test management system comes into a suite through its **provider**, an `ITestManagementProvider`. The provider has the system's name, `System`, and brings an id into the system's canonical form, `NormalizeCaseId`:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/ITestManagementProvider.cs#ITestManagementProvider -->
```csharp
public interface ITestManagementProvider
{
    // The system's name, e.g. "Testiny": Reporting:<System>, the names in Reporting:Systems and Reporting:CaseSystem,
    // and TestCaseAttribute.System.
    string System { get; }

    // The id in the system's canonical form, e.g. "12" for Testiny's "TC-12"; null when the id is not one of the
    // system's. By default the trimmed id, and null for an empty one.
    string? NormalizeCaseId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        var trimmed = id.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
```

The name is the same everywhere: the settings section `Reporting:<System>`, the names in `Reporting:Systems` and `Reporting:CaseSystem`, and `TestCaseAttribute.System`. The suite's setup ([02](02-first-test.md#the-setup-of-a-suite)) lists its providers in `IUiAutomationSetup.TestManagementProviders`. The runtime finds no provider by reflection.

**Example.** The admin suite has one system:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/PlatformAutomationSetup.cs#PlatformAutomationSetup.TestManagementProviders -->
```csharp
public IReadOnlyList<ITestManagementProvider> TestManagementProviders { get; } = [TestinyReporterProvider.Instance];
```

The CLI suite has two, Testiny first and then the repository:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/CliAutomationSetup.cs#CliAutomationSetup.TestManagementProviders -->
```csharp
public IReadOnlyList<ITestManagementProvider> TestManagementProviders { get; } = [TestinyReporterProvider.Instance, RepositoryProvider.Instance];
```

The order matters. When two systems know a case, the first of the list gives its steps, its title and its link. So the CLI suite's recordings of the Schemas cases take their expected results from Testiny.

**What goes wrong.**

- A name that no registered provider has stops the start of a reported run: `Reporting:Systems names 'TestRail', but no reporter provider is registered for it; registered: Testiny.`
- A provider that refuses its section stops the start too. The runtime puts the section in front of the provider's message, such as `Reporting:Testiny: ApiKey is empty; …`. Every test then fails with `UI automation is not available: …`.
- Reporting on, and no section of a registered provider: `Reporting:Enabled is true, but no reporter is selected; set Reporting:Systems or add a Reporting:<System> section for one of: Testiny.`

**Reference.** [Test management](../readme.md#test-management), [Add a test management provider](../readme.md#add-a-test-management-provider).

## Capabilities

**The problem.** Systems differ in what they can do. Testiny hosts runs, keeps attachments and serves its cases over an API. A folder of markdown files holds cases and nothing else. One interface with every method would make a provider fake what its system lacks.

**The concept.** Each capability is a contract of its own, derived from `ITestManagementProvider`. A provider implements the contracts its system has, and the runtime takes each capability from every provider that has it:

- `ITestRunReporterProvider`: report a run ([08](08-reporting.md)).
- `ITestCaseStepSourceProvider`: read the steps, the title and the link of a case.
- `ITestRecordingPublisherProvider`: publish a recording to its case ([09](09-recordings.md#publishing)).
- `ITestRecordingSourceProvider`: read the recordings of a case back ([09](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1)).

**Example.** The contract of the steps shows the shape that every capability has: a `Create…` method that takes the services and the provider's settings section.

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/ITestCaseStepSourceProvider.cs#ITestCaseStepSourceProvider -->
```csharp
public interface ITestCaseStepSourceProvider : ITestManagementProvider
{
    // Whether the step source reads its cases from files at hand, without a service or a secret (an
    // ILocalTestCaseStepSource), e.g. repository mode: the tools around a suite then read the cases through it, in place
    // of a snapshot, and resolve an alias to its case's id. False by default.
    bool ReadsLocalCases => false;

    ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section);
}
```

`Reporting:Enabled` switches reporting on. Every other capability is on while the provider's section `Reporting:<System>` exists. So the `recording` profile of a suite reads the steps of Testiny cases without reporting the run.

Who asks for a capability, and how many providers answer:

```mermaid
flowchart LR
    dispatcher["The dispatcher<br/>Reporting:Enabled"] -->|"ITestRunReporterProvider"| every["Every provider that has the capability<br/>and is switched on"]
    recording["Recording mode<br/>Recording:Enabled"] -->|"ITestCaseStepSourceProvider"| every
    publish["Publishing<br/>Recording:Publish"] -->|"ITestRecordingPublisherProvider"| every
    tools["The tools around a suite"] -->|"ITestCaseStepSourceProvider<br/>ITestRecordingSourceProvider"| one["One provider: the case system<br/>Reporting:CaseSystem"]
```

**What goes wrong.**

- Publishing without a section of a system that publishes stops the run: `Recording:Publish needs a system that keeps recordings: configure Reporting:<System> (e.g. Reporting:Testiny with its ProjectId and ApiKey) of a test management provider that publishes recordings.` Publishing itself is in [09, Publishing](09-recordings.md#publishing).
- A system named in `Reporting:Systems` that cannot report: `Reporting:Systems names '{system}', whose provider does not report runs; reporters: …`.
- A section switches its capabilities on even when its settings are incomplete. In recording mode, a Testiny section without a key is a warning, and the run goes on without the expected results: `The steps of Testiny cases are not read, so the recordings show no expected results: ApiKey is empty; …`.

**Reference.** [Test management](../readme.md#test-management) (the table of capabilities by system), [`Reporting`](../readme.md#reporting).

## The case system

**The problem.** A run asks every system. The tools around a suite work outside a run: the snapshot of the cases' steps, the narration checks, the selection of the tests to record and the check that recordings are fresh. [09](09-recordings.md) is their home: [Narration and its checks](09-recordings.md#narration-and-its-checks) and [the recording selector and the freshness check](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1). With two systems registered, they need to know which one to read, or two systems give two answers for one case.

**The concept.** The **case system** is the one system those tools read. `CaseSystem` of the runtime resolves it:

- `Reporting:CaseSystem` names it: any registered provider that reads cases or recordings. Its section need not exist.
- Unset, it is the one registered provider that reads cases (`ITestCaseStepSourceProvider`) and whose section `Reporting:<System>` exists.
- `CaseSystem.Resolve` gives it or throws a `UiAutomationSettingsException` whose message names `Reporting:CaseSystem`. `CaseSystem.Find` gives null when there is none, for a check that passes with a notice then.
- It gives what the tools need: `ReadsCases`, `ReadsRecordings`, `ReadsLocalCases`, `CanonicalCaseId`, `CreateStepSource` and `CreateRecordingSource`.

**Example.** The CLI suite's `recording` profile configures both systems and names Testiny as its case system:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/testsettings.recording.json#$.Reporting -->
```json
{
  "CaseSystem": "Testiny",
  "Testiny": {
    "BaseUrl": "https://app.testiny.io/api/v1/",
    "ProjectId": 2
  },
  "Repository": {
    "CasesPath": "cases",
    "CaseUrlTemplate": "https://github.com/akobr/mono.me/blob/main/docs/Platform/Cli.AutomationTests/cases/{Path}"
  }
}
```

**What goes wrong.** Each message names the setting to change:

- Two configured systems and no choice: `Reporting:CaseSystem is not set, and 2 configured systems read cases: Testiny, Repository; set Reporting:CaseSystem to the system whose cases the tools read.`
- A name that no provider has: `Reporting:CaseSystem names '{name}', but no test management provider of the setup has that system; registered: …`.
- A provider that cannot serve the tools: `Reporting:CaseSystem names '{name}', whose provider reads neither cases nor recordings.`
- No system at all: `No system reads the cases of the tests: configure Reporting:<System> of one of: Testiny, or set Reporting:CaseSystem.`
- A tool that needs recordings from a system that keeps none: `The case system {System} (Reporting:CaseSystem) reads no recordings: its provider is no ITestRecordingSourceProvider.`

**Reference.** [The case system](../readme.md#the-case-system).

## Testiny

**The problem.** The cases of both suites were written in Testiny, where people read the runs and watch the recordings. A suite needs the runs, the steps and the recordings of those cases without code of its own for Testiny's API.

**The concept.** `42.Testing.UI.Automation.Reporting.Testiny` is the provider of Testiny, `TestinyReporterProvider.Instance`, and it has every capability:

- **Runs.** A run is a classic Testiny test run of the linked cases ([08](08-reporting.md)).
- **Steps.** `TestinyStepSource` reads a case's steps, its title and its link (`Reporting:Testiny:CaseUrlTemplate`). `GetCaseMarkdownAsync` reads a case as markdown, which the CLI suite's `TestinyCaseExport` writes into case files.
- **Recordings.** A recording is a set of attachments of its case. `TestinyRecordingSource` finds them by their names, because Testiny cannot list the attachments of a case.
- **Ids.** `NormalizeCaseId` takes the digits of `1234` or `TC-1234`, and gives none for any other id:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Reporting.Testiny/src/TestinyCaseIds.cs#TestinyCaseIds -->
```csharp
public static partial class TestinyCaseIds
{
    public static bool TryParse(string? id, out long caseId)
    {
        caseId = 0;
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        var match = IdPattern().Match(id.Trim());
        return match.Success
            && long.TryParse(match.Groups["digits"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out caseId)
            && caseId > 0;
    }

    // An optional prefix of letters with an optional '-' or '_', then the digits: 1234, TC-1234, TC1234.
    [GeneratedRegex(@"^(?:[A-Za-z]+[-_]?)?(?<digits>[0-9]{1,18})\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
```

The settings are the section `Reporting:Testiny`. `ProjectId` is the numeric id of the project: 1 for the admin suite's `2SP`, 2 for the CLI suite's `2SC`. `ApiKey` is a secret. It goes into the user secrets of the test project as `Reporting:Testiny:ApiKey`, or into the variable `UITESTS_Reporting__Testiny__ApiKey`, never into a committed file. Two profiles of each suite configure Testiny: `reporting-testiny` reports the run, and `recording` reads the steps of the cases, and publishes the recordings when `Recording:Publish` is set.

**What goes wrong.**

- No key: `ApiKey is empty; set Reporting:Testiny:ApiKey in the user secrets of the test project or in an environment variable (UITESTS_Reporting__Testiny__ApiKey).`
- No project: `ProjectId is required: the numeric id of the Testiny project (Reporting:Testiny:ProjectId).`
- The ids of a test are ids of the configured project. Another `ProjectId` does not remap them: each `[TestCase]` then has to name a case of that project.

**Reference.** [Testiny](../readme.md#testiny), [`Reporting:Testiny`](../readme.md#reportingtestiny); the suites' pages: [admin](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#testiny), [CLI](../../../../Platform/Cli.AutomationTests/automation-tests.md#testiny).

## Repository mode

**The problem.** A case in an external tool is far from its test. A pull request that changes a test cannot change its case, so the reviewer sees one half of the change. Reading the case needs a key, so a check of a pull request from a fork cannot read it.

**The concept.** Repository mode keeps the cases as markdown files of the repository, next to the code. `42.Testing.UI.Automation.Reporting.Repository` is its provider, `RepositoryProvider.Instance`, and its system is `Repository`. It reads the case files without a service or a secret, so its step source is local (`ReadsLocalCases`). It runs alone or next to Testiny.

The section `Reporting:Repository` switches it on; no key there is a secret. `CasesPath` is the folder of the case files, `CaseUrlTemplate` the link of a case, and `Runs` writes a summary of each reported run. Publishing, the recording source and the run summaries write into the recording store of `Recording:Store`, which has its home in [09](09-recordings.md#recording-stores-folder-and-azure-blob).

The CLI suite is the pilot:

- `CliAutomationSetup` registers Testiny, then the repository ([Systems and providers](#systems-and-providers)).
- `Reporting:CaseSystem` stays `Testiny` ([The case system](#the-case-system)).
- The 24 cases of the Schemas area have case files in `docs/Platform/Cli.AutomationTests/cases/Schemas/`, besides their Testiny cases. The 8 cases of `sform run` in `cases/Configurations/ConfigRunTests/` have only their files. The build copies them to `cases/` next to the test assembly, which `CasesPath` reads.
- A published recording of such a case goes to the folder store, under the case file's id, and to its Testiny case when it has one: a recording of `sform run` is in the store only.

**Example.** The provider's cases are at hand, so the tools read them without a snapshot and without a key:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Reporting.Repository/src/RepositoryProvider.cs#RepositoryProvider.ReadsLocalCases -->
```csharp
public bool ReadsLocalCases => true;
```

The CLI suite's `recording` profile switches repository mode on, with the folder that the build fills and the link of a case on GitHub:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/testsettings.recording.json#$.Reporting.Repository -->
```json
{
  "CasesPath": "cases",
  "CaseUrlTemplate": "https://github.com/akobr/mono.me/blob/main/docs/Platform/Cli.AutomationTests/cases/{Path}"
}
```

**What goes wrong.**

- A store that is not configured stops the provider: `Repository mode publishes the recordings into the recording store, and Recording:Store is not configured; set Recording:Store:Kind to Folder (with Recording:Store:Folder:Path) or to a registered kind such as AzureBlob (with Recording:Store:AzureBlob:ContainerUrl).`
- A folder that is not there is a warning, and the repository has no cases: `The cases folder {Path} (Reporting:Repository:CasesPath) does not exist, so the repository has no cases.`
- A case file that is not copied to the output is not read. `CaseFilesTests.CaseFiles_AreCopiedToTheOutput` fails with `{path} in {output} differs from the repository's; build again.`

**Reference.** [Repository mode](../readme.md#repository-mode), [The recording store](../readme.md#the-recording-store); the CLI suite's [Repository mode](../../../../Platform/Cli.AutomationTests/automation-tests.md#repository-mode); the plan of the providers, [Test Management Providers](../specs/2026-12-19%20Test%20Management%20Providers.md).

## Case files

**The problem.** A case file is read by the runtime, for its steps and their expected results, and by people, as a page of the repository. It needs a shape that a parser reads without guessing and that still reads well.

**The concept.** A **case file** holds one case. Its place mirrors the tests: `cases/<folder of Tests>/<class>/<id>.md`, named after the case's id. It has two parts:

- **The front matter**, YAML between two lines `---`. `id` and `title` are required. `priority`, `test` and `links` are optional. `test` is `<Class>.<Method>`, or `<Class>.<Method>(<variant>)` for a variant. Every other key is the suite's own (`RepositoryCase.Properties`), such as the CLI suite's `role`, `modes` and `covers`.
- **The body.** `## Steps` holds one ordered list, numbered from 1. An `Expected:` line indented under a step is that step's expected result. `## Preconditions` is optional. Any other text is a note for people.

**Example.** The case file of SCH-TYP-06, whole:

<!-- excerpt: docs/Platform/Cli.AutomationTests/cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md -->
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

A type schema of `unt` that requires `req` (v1), then one that does not (v2), then a `unt` configuration without `req`.

## Steps

1. `schema type restore unt --version 1`
   Expected: Refused with exit 2 and the non-complying key; no new version.
2. `schema type restore unt --version 1 -f`
   Expected: "Restored v1 of the schema for 'unt' as v3."
3. `schema type restore unt --version 3`
   Expected: "v3 is already the current version of the schema for 'unt'.", exit 42.
4. `schema type restore unt --version 2`; `schema type restore unt --version 1 --force`
   Expected: "Restored v2 of the schema for 'unt' as v4."; then "Restored v1 of the schema for 'unt' as v5."
```

A case file can be written by hand, or from its Testiny case by the CLI suite's `TestinyCaseExport` (with `EXPORT_SECTION`), an explicit test: it carries TUnit's `[Explicit]`, so it runs only when a `--treenode-filter` names it, never with the rest of the suite. The export reads each file back with the repository's parser before it writes it.

**What goes wrong.** A file that does not parse is a warning that names the file and its line, and its case has no steps: `The case file {File} of {Path} has a problem at line {n}: {Message} (a case whose body does not parse has no steps).` The messages of the parser say what to write:

- `id is required: the case's reference, which names its file, e.g. id: SCH-TYP-06.`
- `title is required: what the case shows, in one line.`
- `## Steps is required: one ordered list of the case's steps, numbered from 1.`
- `an Expected: line that is not indented under step {n}: indent it like the step's text.`

**Reference.** [Repository mode](../readme.md#repository-mode); the CLI suite's [The case files](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-case-files).

## Ids and aliases

**The problem.** A case that moves from Testiny into a file keeps its old id in the tests, in old runs and in old recordings. Every link to it must still find it. And two systems must never read one id as two different cases.

**The concept.** A case file's `id` is its **reference**, such as `SCH-TYP-06`: the name of its file, of its folder in the recording store, and of its recordings. `links` lists the case's ids in other systems, its **aliases**: `testiny: 491`. A link finds a case by its id or by an alias. So the variant that links Testiny case 491 finds `SCH-TYP-06`:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaRestoreTests.json#$.Schema_Restore.$variants[0] -->
```json
{ "$name": "type", "$case": 491, "kind": "type", "annotations": ["<rst>", "<unt>"], "address": ["unt"], "configured": "<unt>" }
```

Each system has its own canonical form of an id, `NormalizeCaseId`. Testiny reads `491` and `TC-491` as case 491, and reads no id such as `SCH-TYP-06`. The case system compares cases by `CanonicalCaseId`. For a system whose cases are at hand (`ReadsLocalCases`), that is the id of the case that has the id or the alias, so `491` is `SCH-TYP-06`. For any other system it is `NormalizeCaseId`. A local step source finds the case by `FindCaseId`:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/ILocalTestCaseStepSource.cs#ILocalTestCaseStepSource -->
```csharp
public interface ILocalTestCaseStepSource : ITestCaseStepSource
{
    // The id of the case that has the id or the alias, e.g. SCH-TYP-06 for 491 (links: { testiny: 491 }); null when no
    // case has it.
    string? FindCaseId(string id);
}
```

`RepositoryCases.Validate` checks the ids and the aliases of a suite's case files against its tests and its registered providers ([The catalogue check](#the-catalogue-check)).

**What goes wrong.**

- An id that another system reads as its own. A case named `CFG-12` is Testiny's case 12: `{path}: Testiny reads the id CFG-12 as its case 12, so a link of it would name both; give the case an id that no other system reads, such as a reference of three parts (SCH-TYP-06).`
- An alias in two cases: `The testiny alias {id} is in {n} cases: …`. The message writes the system as the file's `links` does.
- An alias that its system does not read: `{path}: the testiny alias {id} is not a Testiny id.`
- An id with other characters: `the id '{id}' cannot name a case: letters, digits, '.', '_' and '-', starting and ending with a letter or a digit (it names the case's file, its folder of recordings and their names).`

**Reference.** [Test management](../readme.md#test-management) (canonical case ids), [The case system](../readme.md#the-case-system), [Repository mode](../readme.md#repository-mode).

## Catalogues

**The problem.** A suite has hundreds of cases. A reviewer needs one page that lists them with their ids, their priority and their test, ordered as the tests are, so that a gap or a stray test shows at a glance.

**The concept.** Each suite's `test-cases.md` is its **catalogue**, the index page of its cases. Its sections are the folders of `Tests/`, the heading of each sub-folder names its class, and each case has a row. The CLI suite's rows have eight columns, the admin suite's seven, without Covers:

```markdown
| Reference | Testiny | Title | Priority | Role | Mode | Covers | Test |
```

The **Mode** column says how the test must run, one letter or more per row. Each catalogue lists its modes at its top:

- both suites: P, in a disposable project (`[DisposableProject]`, [05](05-test-data.md#a-disposable-project-for-destructive-tests));
- the admin suite: B, on the mock and on deployed targets; D, desktop only (`[DesktopOnly]`); Ph, phone only (`[PhoneOnly]`); M, mock only (`[MockOnly]`);
- the CLI suite: U, the leased user's signed-in home, the default that the column leaves out; F, a fresh home (`[FreshSignIn]`); M, machine credentials and no user (`[MachineOnly]`); T, a pseudo terminal (`[Terminal]`); E, the fake editor; X:`<Feature>`, only where `Target:Features` lists the feature (`[RequiresFeature]`).

So M is mock only in the admin suite and machine only in the CLI suite. The guide calls these the catalogue's modes, apart from the recording mode, repository mode and skip mode.

**Example.** The row of the case of [Case links](#case-links), under the heading ``### Get and Set (`AnnotationEditTests`)``:

```markdown
| ANN-SET-01 | 275 | `story set` creates an annotation, and `story get` returns it | Elementary | Editor | | `set`, `arg0`, `get`, `arg0` | `Story_SetGet_RoundTrip` |
```

In repository mode, the reference links the case file, and the row keeps its Testiny id while the case is in both systems:

```markdown
| [SCH-TYP-06](cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md) | 491 | `schema type restore --version` stores an earlier version; configurations that break it need `-f` | Medium | Owner | P | `restore`, `arg0`, `--version`, `-f`, `--force` | `SchemaRestoreTests.Schema_Restore(type)` |
```

The **Test** column has three forms: `<Method>` of the heading's class, `<Method>(<variant>)` for a variant of that class, and `<Class>.<Method>(<variant>)` for a variant of another class of the section's folder.

**What goes wrong.** A catalogue that no test reads goes stale. The CLI suite checks its catalogue against the tests ([The catalogue check](#the-catalogue-check)). The admin suite checks its tests against a snapshot of the cases' steps (the narration checks, [09](09-recordings.md#narration-and-its-checks)).

**Reference.** The catalogues, [admin](../../../../Platform/UI.Admin.AutomationTests/test-cases.md) and [CLI](../../../../Platform/Cli.AutomationTests/test-cases.md); the admin suite's [The catalogue](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-catalogue).

## The catalogue check

**The problem.** The catalogue, the case files and the tests describe the same cases in three places. A row can change while its test stays, and a test can appear that no row plans. Without a check that compares them, they drift apart, and nobody notices until a reader trusts a wrong row.

**The concept.** The **catalogue check** of the CLI suite compares the three. It needs no target and no secret, so it runs on every pull request that touches the CLI, its tests, the catalogue or the case files. `CatalogueTests` (category `Coverage`) compares `test-cases.md` with the tests of `Tests/`:

- `Catalogue_IsWellFormed`: every row parses, the references and the Testiny ids are unique, and the counts of the sections match.
- `EveryCase_IsAutomated`: the gap, every row whose test does not exist yet, with the attributes it needs.
- `EveryAutomatedCase_MatchesItsRow`: every test agrees with its row: its place, `[TestCase]`, role, modes, priority and covers.
- `EveryTest_HasACase`: every test of `Tests/`, and every variant, is planned by a row.
- `EveryCaseFile_MatchesItsRow`: every case file agrees with its row.

`CaseFilesTests.CaseFiles_MatchTheTests` checks the case files against the tests by the library's rules, `RepositoryCases.Validate`:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Coverage/CaseFilesTests.cs#CaseFilesTests.CaseFiles_MatchTheTests -->
```csharp
[Test]
public void CaseFiles_MatchTheTests()
{
    var fileSystem = new FileSystem();
    var folder = CaseFiles.Folder(fileSystem, RepositoryRoot.Find(fileSystem));
    var catalog = RepositoryCases.Load(folder, fileSystem);
    var problems = RepositoryCases.Validate(catalog, CaseFiles.Tests(typeof(CaseFilesTests).Assembly), new CliAutomationSetup().TestManagementProviders);

    if (problems.Count > 0)
    {
        Assert.Fail($"{problems.Count} problem(s) of the {catalog.Files.Count} case file(s) of {folder}:\n  {string.Join("\n  ", problems)}");
    }
}
```

The Covers column of a row names what the case covers of the CLI. **`[Covers]`** says the same on the test: the command path as the steps type it after `sform`, then the options, the fixed values and the positional arguments of that command whose effect the test checks. The check compares the two. One `[Covers]` per command of the steps, so the row `set`, `arg0`, `get`, `arg0` is the two `[Covers]` of the test in [Case links](#case-links).

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Attributes/CoversAttribute.cs#CoversAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class CoversAttribute(string command, params string[] items) : Attribute
{
    // The command path, e.g. "account", "story kv set", "account machine create".
    public string Command { get; } = command;

    // Options, fixed values and arguments of that command: "-r", "--resolved", "--protection=public", "arg0".
    public IReadOnlyList<string> Items { get; } = items;

    // The $name of the variant of the method's JSON models that covers it; null when every variant does.
    public string? Variant { get; init; }
}
```

**What goes wrong.** Each message names what to change:

- A row without its test: `{n} of {m} cases of docs/Platform/Cli.AutomationTests/test-cases.md have no test yet ({k} automated). Each needs the method in the class below, with these attributes and [Covers] that match the Covers column, …`, then each class with its methods.
- A test that differs from its row: `{n} difference(s) between the {k} automated cases and their rows in docs/Platform/Cli.AutomationTests/test-cases.md:`, then each row with lines such as `[TestCase(275)] is missing.` or `priority Elementary: [Elementary] is missing.`
- A test that does not link its case file: `{path}: its test {name} does not link the case (it links …); give it its id {id} or an alias (…).`
- A test that links a reference without a file: `{test}: [TestCase("{id}")] links no case file; add {CaseFolder}/{id}.md.`
- Outside the repository, such as a copy of the output, the catalogue is not at hand. The tests of `CatalogueTests` skip with `The test assembly runs outside the repository (no 42.mono.slnx above {dir}), so docs/Platform/Cli.AutomationTests/test-cases.md is not at hand.` `CaseFiles_MatchTheTests` then checks the copy of the case files next to the assembly, and `CaseFiles_AreCopiedToTheOutput` skips.

**Reference.** The CLI suite's [The catalogue check](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-catalogue-check) (every rule of a match), [The case files](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-case-files) and [Automating a case](../../../../Platform/Cli.AutomationTests/automation-tests.md#automating-a-case).

## Command coverage

**The problem.** A catalogue can have a test for every row and still miss an option of the CLI that no case was written for. A new option of `sform` then ships without a test, and no check fails.

**The concept.** Command coverage compares every `[Covers]` of the suite with the command tree of `sform`. `CommandCoverageTests` (category `Coverage`, no target) reads the tree from the build of the CLI, `42.Platform.Cli.dll`, through `System.Reflection.MetadataLoadContext`, without running any code of the CLI. An item is a command, an alias, an option form, a positional argument or a fixed value of an option. Today that is 1176 items, and every one is covered. Two files of the suite complete the tree: `coverage-values.json` lists the options whose values come from a fixed set, and `coverage-exceptions.json` lists, each with its reason, the items that only tests that may skip cover, such as the tests of a feature that a target may lack. The five tests:

- `CommandTree_IsReadFromTheCli`: the reader, on stable commands.
- `Covers_NameOnlyWhatSformHas`: every `[Covers]` names what `sform` has.
- `CoverageValues_MatchTheCli`: `coverage-values.json` against the CLI.
- `CoverageExceptions_ListTheFeatureGatedItems`: `coverage-exceptions.json` against the tests.
- `EveryCommandOptionArgumentAndValue_IsCovered`: the gap.

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Coverage/CommandCoverageTests.cs#CommandCoverageTests.EveryCommandOptionArgumentAndValue_IsCovered -->
```csharp
[Test]
public async Task EveryCommandOptionArgumentAndValue_IsCovered()
{
    var report = Report();

    if (report.Uncovered.Count > 0)
    {
        Assert.Fail(report.DescribeUncovered());
    }

    await Assert.That(report.Uncovered.Count).IsEqualTo(0);
}
```

**What goes wrong.**

- A new option without a case fails the run. The message lists what is left, grouped by command, one line per kind. Before the suite's cases were automated, the message began:

  ```text
  907 of 946 items of sform's command tree are covered by no [Covers] of the tests (15 [Covers] read): commands 90 of 99, aliases 33 of 35, option forms 580 of 600, arguments 74 of 81, values 130 of 131.
  …
  account points grant [AccessPointGrantCommand]
    command   grant
    option    -p, --point, -r, --role
    argument  arg0 (AccountId)
    value     --role=Reader, --role=Contributor, --role=ContributorWithSecrets, --role=Administrator, --role=Owner
  ```

- A `[Covers]` with a typo: `{n} [Covers] name something sform does not have:`, then each with what the command has instead.
- Option forms compare exactly. `-r` and `--role` are two items, and a test covers each form it uses.

**Reference.** The CLI suite's [Command coverage](../../../../Platform/Cli.AutomationTests/automation-tests.md#command-coverage), [`coverage-values.json`](../../../../Platform/Cli.AutomationTests/automation-tests.md#coverage-valuesjson) and [`coverage-exceptions.json`](../../../../Platform/Cli.AutomationTests/automation-tests.md#coverage-exceptionsjson).

## Try it

The catalogue check, the check of the case files and the command coverage need no target and no secret, only the build. They run in the CI workflow `Platform.Cli.UnitTests.yml` on every pull request that touches the CLI, its tests, the catalogue or the case files.

```bash
dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[Category=Coverage]"
```

The check of the case files alone:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/CaseFilesTests/*"
```

To see the checks fail, change the `testiny` alias of `docs/Platform/Cli.AutomationTests/cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md` from `491` to `492` and run the first command again. Two checks fail:

- `CaseFiles_MatchTheTests`: `Schemas/SchemaRestoreTests/SCH-TYP-06.md: its test SchemaRestoreTests.Schema_Restore(type) does not link the case (it links 491); give it its id SCH-TYP-06 or an alias (492).`
- `EveryCaseFile_MatchesItsRow`: `links: the file's testiny alias is 492, the row's Testiny id is 491 (links: { testiny: 491 }).`

Put `491` back.

## Where to go next

- [08 Reporting](08-reporting.md): what a reporter does with the links of a run.
- [09 Recordings](09-recordings.md): the steps of a case in a recording, publishing to its case, the recording stores and the tools of the case system.
- [10 Scenario models](10-scenario-models.md): `$case`, the link of a variant.
- [15 Extending the platform](15-extending-the-platform.md): a provider of another test management system.
