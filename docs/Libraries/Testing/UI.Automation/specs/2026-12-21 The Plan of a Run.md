# The Plan of a Run

> **Status:** plan, before implementation. It details Phase 4 of the [tHolistic roadmap](../tholistic-plan.md#roadmap) and is the first part of [tHolistic: Phases 4 to 6](2026-12-21%20tHolistic%20Phases%204%20to%206.md). Linear: [424-433](https://linear.app/424fun/issue/424-433). The decisions taken before it and the choices it makes are in [Decisions](#decisions).

## Problem

- **Nobody can see what a run is going to run.** The filter, the attributes and the JSON models select the tests, and only TUnit knows the result. The first line of `results.jsonl` lists the reported tests, but not the filter, the parallel constraints or the skips. A run without a target writes no file at all.
- **A test that stops running is silent.** A renamed category, a lost `[TestCase]` or a removed variant makes a run smaller, and the run still passes.
- **Two runs cannot be compared.** A reviewer cannot ask "what does this branch run that `main` does not?". The next parts of this work move pages, runners and tests between projects, and they need that answer.
- **A broken data source can disappear.** When the data source of a test fails at discovery, its failed test has no category, so a category filter leaves it out. The run passes, and no message names the test.
- **Two variants of one case share a recording set.** A set is named by the case, the day and the commit. When two variants of a test link the same case, the second one finds the video of the first one and is not published. The three variants that exist today link one case each, so no recording is lost yet.

## Current State

Short names for the folders: **Abstractions**, **Runtime**, **Runtime.TUnit**, **Testiny** and **Repository** are `src/Libraries/Testing/UI.Automation.Abstractions`, `…Runtime`, `…Runtime.TUnit`, `…Reporting.Testiny` and `…Reporting.Repository`. Line numbers are of commit `3a742140f`.

### The session

- `UiAutomationSession` (Runtime.TUnit, `src/UiAutomationSession.cs`) has the hooks:
  - `ConfigureDiscovery` (80), before discovery, resets the static state and loads the settings;
  - `StartAsync` (123), before the first test, returns without settings (127), replays (132), returns without a target (138), and otherwise starts the session (152) with the tests of the classes without `[Unreported]` as `PlannedTests` (144);
  - `StopAsync` (183), after the last test, returns when there is no session (196) and attaches `results.jsonl` to TUnit's session (204).
- `CreateOptions` of the same class asks the setup for its providers and services. A run without a target never calls it today.
- `AutomationSession.StartAsync` (Runtime, `src/AutomationSession.cs`, 181) resolves the sign-in flow and the user pool (198), draws the seed (200), picks the run id (202) and creates the run directory (204). The browser provider (217), the target check (267) and the reporters with the first line of `results.jsonl` (271) follow.
- `TestIdentityFactory.Create` (Runtime.TUnit, `src/TestIdentityFactory.cs`, 26) builds the stable identity of a test and finds its variant. `TestIdentity` (Abstractions, `src/TestIdentity.cs`) does not hold the variant.
- `ResultsFile` (Runtime, `src/Reporting/ResultsFile.cs`) is the pattern of a file of the run: `FileName`, `IFileSystem`, UTF-8 without a byte order mark, and `Read`, which throws `FileNotFoundException`.
- The JSON files of the platform name their schema: `42.ui-automation.timeline.v1` (`src/Recording/RecordingTimeline.cs:15`) and `42.ui-automation.review.v1`. `results.jsonl` names none.

### The case ids by system

- `ITestManagementProvider.NormalizeCaseId(id)` gives the canonical form of an id. It is pure.
- Testiny's provider takes `1234` and `TC-1234`, and gives `null` for `SCH-TYP-06`. It needs no settings.
- Repository mode's provider takes every id that can name a file, so it also takes `491`. Only its step source knows that `491` is an alias of `SCH-TYP-06` (`ILocalTestCaseStepSource.FindCaseId`), and that needs the section `Reporting:Repository`.
- The CLI suite registers both, the admin suite only Testiny. The section `Reporting:Repository` is only in the CLI's `recording` profile, and 24 of the CLI's 271 cases have a case file.
- The base settings of both suites have no section `Reporting:Testiny`. Only the profiles `recording` and `reporting-testiny` have it.
- `CaseSystem.CanonicalCaseId` (Runtime, `src/Reporting/CaseSystem.cs`) already resolves an alias, but only for the one system of `Reporting:CaseSystem`. The plan needs every system.

### TUnit 1.78

Checked with probes on 2026-12-21. Only the row about `$skip` was read in the engine's code and not run:

| Fact | What follows |
|---|---|
| `After(TestDiscovery)` lists the tests filtered by the path part of the filter only, without categories and constraints. It also runs for `--list-tests` and for a filter that matches nothing | The plan cannot be built there. The roadmap and the guide say that it is, so they change ([section 9](#9-docs)) |
| `Before(TestSession)` lists exactly the selected tests, with categories, constraints, limiters and the skips of attributes | The plan is built there |
| `Before(TestSession)` does not run when every selected test is skipped by an attribute or failed at discovery. `After(TestSession)` still runs, with the same data | `After(TestSession)` is the fallback |
| Neither hook runs for zero selected tests or for `--list-tests` | Such a run has no plan |
| An exception in `Before(TestSession)` fails every test, and none is reported | The code of the plan never throws |
| The order of the tests and of a test's categories differs between runs | Everything is sorted |
| A test whose data source failed has a `TestId` that ends with `_DataGenerationError`, no category, and the exception in its result. `TestDiscoveryContext.AllTests` still has it, unless the path part of the filter leaves it out | The adapter can warn about it |
| TUnit sets the reason of a `$skip` when it builds the test, so `Before(TestSession)` has it, as it has the reasons of the attributes | The plan can hold every skip that is known before the first test |
| `TestSessionContext.AddArtifact` works in `Before(TestSession)` too | The plan is attached as soon as it is written |
| `TestSessionContext.TestFilter` is the filter as given, or `null` | It goes into the plan as it is |

**The two suites**, read in `Before(TestSession)` of runs without a target, two runs of each suite:

- The CLI suite selects 383 tests and the admin suite 312. The 2 and 3 tests that are missing are `[Explicit]`.
- No two tests of a suite have the same id.
- The two runs of a suite have the same ids, cases, categories, constraints and skip reasons.
- 23 admin tests, those with `[MockOnly]` or `[RequiresPurge]`, have the reason of a run without a target as their skip reason.

### Recording sets

- `RecordingSetName` (Abstractions, `src/RecordingSetName.cs`) names a set `case-<id>-<yyyyMMdd>-<commit7>`, and reads a name from its end. The id may contain `-`. The commit is at most 7 letters, digits and `_`.
- `RecordingStoreSets.WriteAsync` (`src/RecordingStoreSets.cs`, 38) and `TestinyRecordingPublisher` (Testiny, `src/TestinyRecordingPublisher.cs`, 74) do not publish a set whose video is there. Both list the files by `<base name>.`, with the dot.
- `TestinyRecordingSource.DefaultLimit` (Testiny, `src/TestinyRecordingSource.cs:15`) is 200 files, about 25 sets of 8 files. A test pins the number (`TestinyRecordingSourceTests.cs:26`).
- The helper of the recording player (`docs/42for.net/tools/recording-player-server.mjs:60`) has its own pattern of the name.
- `$name` is letters in lower case and digits, in words joined by `-`, at most 40 characters.

## Proposed Changes

### 1. The records of the plan (`Runtime`)

A new folder `Runtime/src/Planning/` with the namespace `_42.Testing.UI.Automation.Runtime.Planning`. All types are engine-neutral. A member that the guide excerpts has no overloads.

```csharp
// RunPlan.cs
public sealed record RunPlan(
    string Schema,
    string Suite,
    [property: JsonPropertyOrder(1)] IReadOnlyList<PlannedTest> Tests,
    string? Filter = null,
    PlanSeed? Seed = null)
{
    public const string SchemaName = "42.ui-automation.plan.v1";

    public static RunPlan Create(string suite, string? filter, PlanSeed? seed, IEnumerable<PlannedTest> tests);

    public static IReadOnlyList<PlanChange> Compare(RunPlan before, RunPlan after);
}

// PlanSeed.cs
public sealed record PlanSeed(int Value, bool Fixed);

// PlannedTest.cs
public sealed record PlannedTest(
    string Id,
    IReadOnlyList<string> Categories,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Cases,
    bool Reported,
    string? Variant = null,
    string? Skip = null,
    PlanConstraints? Constraints = null,
    string? Model = null);

// PlanConstraints.cs, PlanExclusion.cs, PlanGroup.cs, PlanLimiter.cs
public sealed record PlanConstraints(
    IReadOnlyList<PlanExclusion>? NotInParallel = null,
    IReadOnlyList<PlanGroup>? ParallelGroups = null,
    PlanLimiter? Limiter = null,
    IReadOnlyList<string>? DependsOn = null);

public sealed record PlanExclusion(IReadOnlyList<string> Keys, int? Order = null);

public sealed record PlanGroup(string Name, int Order);

public sealed record PlanLimiter(string Name, int Limit);
```

What each member holds:

| Member | Content |
|---|---|
| `Suite` | The name of the assembly of the suite's setup, or of the entry assembly without a setup |
| `Filter` | The filter as it was given. `null` without one |
| `Seed` | The seed of the generated data. `Fixed` is `true` when `Execution:Seed` sets it. `null` when the run draws none: a run without a session and without `Execution:Seed` |
| `Tests` | Every selected test, sorted by `Id` |
| `Id` | `TestIdentity.Id` |
| `Variant` | The variant's `$name`. `null` for a test without JSON models |
| `Categories` | `TestIdentity.Categories`, sorted. `$labels` are among them |
| `Cases` | The canonical case ids by system ([section 3](#3-the-case-ids-by-system-runtime)). Empty for a test without a case |
| `Reported` | `false` for a class with `[Unreported]`. The test is in the plan, because it runs, but it is not in `results.jsonl` |
| `Skip` | The reason of a skip that is known before the first test ([section 4](#4-the-plan-from-tunits-tests-runtimetunit)) |
| `Constraints` | The parallel constraints. `null` for a test without any |
| `Model` | Reserved. `null` in this phase. The work on the [input and output models](2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md) fills it with `ScenarioVariant.ModelHash` (`sha256:…`), so that a change of a test's data shows in the comparison |

The plan holds no results, no run id and no time.

**`Create`** makes the canonical plan:

- It sets the schema and turns an empty filter into `null`.
- It sorts the tests, the categories, the systems, the case ids, the keys, the constraints and the dependencies, always with `StringComparer.Ordinal`. `Cases` becomes a `SortedDictionary`, because the serializer writes a dictionary in its own order.
- Two tests with one id are an `ArgumentException`: `Two tests of the run have the id '<id>', so a plan cannot tell them apart.` It never makes one row of the two, because the claims of the reports, the seeds of the data and the artifact folders are also keyed by the id.
- A `null` in one of the lists is an `ArgumentException` that names the list. The reader needs this check, because the serializer does not look for `null` inside a list.

Two equal plans are not equal by `==`, because a record compares its lists by reference. `Compare` is the comparison.

**The constraints** are the ones TUnit was told, all of them, sorted. TUnit 1.78 uses only the first one of each kind. The plan does not repeat that rule, because it belongs to TUnit and may change.

- `NotInParallel` has one item per `NotInParallelConstraint`. An empty list of keys means that the test runs alone, as in TUnit. `Order` is `null` for TUnit's default order.
- `ParallelGroups` has one item per `ParallelGroupConstraint`.
- `Limiter` is the full name of the limiter's type and its limit. It depends on the settings: `[BrowserStackSessionLimit]` sets one only with BrowserStack.
- `DependsOn` holds the ids of the tests this test waits for, as TUnit resolved them, so indirect ones too.

### 2. The file `plan.json` (`Runtime`)

The file is `<ArtifactsPath>/<RunId>/plan.json`, next to `results.jsonl`.

```json
{
  "schema": "42.ui-automation.plan.v1",
  "suite": "42.Platform.Cli.AutomationTests",
  "filter": "/**[(Category=Area-Schemas)|(Category=Area-SignIn)]",
  "seed": {
    "value": 1234,
    "fixed": true
  },
  "tests": [
    {
      "id": "42.Platform.Cli.AutomationTests/_42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreTests/Schema_Restore/Schema_Restore(type)",
      "categories": [
        "Area-Schemas",
        "DisposableProject"
      ],
      "cases": {
        "Repository": [
          "SCH-TYP-06"
        ],
        "Testiny": [
          "491"
        ]
      },
      "reported": true,
      "variant": "type"
    },
    {
      "id": "42.Platform.Cli.AutomationTests/_42.Platform.Cli.AutomationTests.Tests.SignIn.LogoutTests/Register_NewUser_CreatesAccountAndProject",
      "categories": [
        "Area-SignIn",
        "FreshSignIn",
        "Requires-Registration",
        "Terminal"
      ],
      "cases": {
        "Testiny": [
          "250"
        ]
      },
      "reported": true,
      "constraints": {
        "notInParallel": [
          {
            "keys": [
              "registration-user"
            ],
            "order": 2
          }
        ]
      }
    }
  ]
}
```

This is the committed example `Runtime/test/Planning/Fixtures/plan.json` (new). A unit test compares it with the writer's output, and the guide shows it. It shows two tests of a run with the `recording` profile, the only profile whose plan has ids of `Repository`. A real run has more tests.

- **The form.** camelCase names, indented, UTF-8 without a byte order mark. Every line ends with LF on every system, the last one too. The names of the systems are written as they are. A member that is `null` is left out, as in `results.jsonl` and `timeline.json`. `categories`, `cases` and `reported` are always there.
- **The characters.** The writer uses `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`, because ids and type names hold `+`, `<` and quotes. The file is never put into HTML as it is.
- **The serializer.** `PlanJsonContext` (new, internal), a source-generated context like `TimelineJsonContext`. Its options are built in code (`JsonSerializerDefaults.Web`, `WriteIndented`, `NewLine`, `WhenWritingNull` and the encoder), because `JsonSourceGenerationOptions` has no encoder. `RespectRequiredConstructorParameters` and `RespectNullableAnnotations` are on, so the reader refuses a missing member.

```csharp
// RunPlanFile.cs
public static class RunPlanFile
{
    public const string FileName = "plan.json";

    // Writes <runDirectory>/plan.json and returns its path.
    public static string Write(IFileSystem fileSystem, string runDirectory, RunPlan plan);

    // Reads a plan back.
    public static RunPlan Read(IFileSystem fileSystem, string path);

    // What a run does with its plan: writes it, logs its path, and compares it with Execution:ComparePlan. An error is a
    // warning of the log, never an exception. Returns the path, or null when the plan was not written.
    public static string? WriteForRun(UiAutomationSettings settings, RunPlan plan, string runDirectory, IFileSystem fileSystem, ILogger logger);
}
```

**`Write`** creates the directory when it is missing, writes `plan.json.tmp` next to the target and moves it over `plan.json`. So a reader never sees half a plan.

**`Read`** works in three steps:

1. It parses the file and checks `schema`. This comes first, because the serializer would report the missing members of another schema and not the schema.
2. It deserializes the plan.
3. It passes the content through `RunPlan.Create`. So a plan that was edited by hand is sorted again, and the checks of `Create` are in one place.

| Input | What happens |
|---|---|
| No file | `FileNotFoundException`: `The plan <path> does not exist.` |
| Not JSON | `InvalidDataException`: `<path> is not a plan of a run: <the serializer's message>` |
| Another schema, or none, also when the file is not a JSON object | `InvalidDataException`: `<path> has the schema '<schema>', and this version reads '42.ui-automation.plan.v1'.` Without a schema it says `'none'` |
| The right schema, but a missing member or a `null` that is not allowed | `InvalidDataException`: `<path> is not a plan of a run: <the serializer's message>` |
| Two tests with one id, or a `null` in a list | `InvalidDataException`: `<path> is not a plan of a run: <the message of Create>` |
| An unknown member | Ignored. A new member keeps the schema's version, and a removed or changed one needs a new version. This is the rule of the [contract sketch](../tholistic-contract.md) |

### 3. The case ids by system (`Runtime`)

A test links a case by one id, and each system has its own form of it. `PlanCases` (new, `Planning/PlanCases.cs`) finds the forms:

```csharp
public sealed class PlanCases
{
    // The system of a link that no provider reads and that names no system itself.
    public const string UnknownSystem = "Unknown";

    public PlanCases(UiAutomationSettings settings, AutomationSessionOptions options);

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Of(IReadOnlyList<TestCaseLink> links);
}
```

For each link, in this order:

1. **Every registered provider that the link applies to** (`TestCaseLink.AppliesTo`) is asked for its form:

   | Provider | Asked how |
   |---|---|
   | It does not say `ReadsLocalCases` (Testiny) | `NormalizeCaseId`. No settings and no request are needed, so the ids are in every plan |
   | Its cases are files at hand (`ReadsLocalCases`), and its section `Reporting:<System>` exists | `FindCaseId` of its step source: `491` gives `SCH-TYP-06`. A link without a case file gives nothing |
   | Its cases are files at hand, without its section | Not asked. Its `NormalizeCaseId` takes `491` too, and `Repository: 491` would be wrong |

2. **A link that no provider took** goes to the first provider it applies to whose `NormalizeCaseId` takes it. So `SCH-TYP-06` is an id of `Repository` without the section too, and only the aliases need the section.
3. **A link that is still left** keeps its id as written, under the link's own `System`, or under `Unknown`. So no link disappears from the plan, and a misspelled id is easy to find.

An id is in a list once. The plan never asks an external system, because a plan must be possible offline and must not change when someone edits a case in that system.

**The step source** of a local provider is made once per plan, with `ReporterServices` over the setup's services, the configuration of the settings, a logger that writes nothing, and no recording store. The logger is silent because the problems of the case files are not the plan's subject: a session that reads the cases logs them, and the CLI's `CaseFilesTests` checks them.

- A step source that throws (for example, for an empty `Reporting:Repository:CasesPath`) is one warning: `The plan has no ids of <System>: <message>`. The provider then counts as one without its section.
- A folder of cases that does not exist does not throw. Repository mode then has no cases, so the plan has only the ids that rule 2 gives.

### 4. The plan from TUnit's tests (`Runtime.TUnit`)

`RunPlanFactory` (new, internal, `src/RunPlanFactory.cs`) turns the selected `TestContext`s into a `RunPlan`:

```csharp
internal static class RunPlanFactory
{
    public static RunPlan Create(UiAutomationSettings settings, string suite, string? filter, IReadOnlyList<TestContext> tests, PlanCases cases);

    // The constraints of one test; null when it has none. dependsOn: the ids of the plan.
    internal static PlanConstraints? ConstraintsOf(IEnumerable<IParallelConstraint> constraints, IParallelLimit? limiter, IReadOnlyList<string> dependsOn);

    // The TestIds of the tests whose data source failed at discovery and that the filter left out.
    internal static IReadOnlyList<string> LeftOutDataSources(IEnumerable<string> discovered, IEnumerable<string> selected);
}
```

- **The identity** comes from `TestIdentityFactory.Create`, as for the results. `TestIdentity` gets a new member, set by the factory from the variant it finds:

  ```csharp
  // The $name of the variant of the JSON models the test runs; null for a test without one.
  public string? Variant { get; init; }
  ```

  It is also in the planned tests of `results.jsonl`. Older files still read, because the member is optional.
- **The skip** is `context.Execution.SkipReason`: the reason of `[RequiresEngine]`, `[RequiresProvider]`, `[MockOnly]`, `[RequiresPurge]` or of a `$skip`. The attributes decide from the settings, so the same commit with the same settings gives the same reason. Two rules:
  - The reason of a run without a target (`UiAutomationSession.SkipReason`) is left out. It says nothing about the test, and only the tests with one of these attributes would show it.
  - The reason passes through `SettingsRedaction.CreateRedactor(settings, includeEmails: true)`, because CI uploads the artifacts of a public repository.

  A skip that is decided later is not in the plan: `GetSkipReason`, a recording selection (`Recording:Tests`), and `Skip.Test` in a test. The results have it.
- **A dependency** is mapped from TUnit's `TestId` to the id of the plan. A dependency that is not in the run keeps TUnit's `TestId`.
- **The seed** is `Execution:Seed`, fixed, or `null`. The session replaces it by the seed it draws.

### 5. When the plan is written

`AutomationSessionOptions` gets one member:

```csharp
// The plan of the run; the session adds the seed and writes plan.json into the run directory. Not written when null.
public RunPlan? Plan { get; set; }
```

**`UiAutomationSession`** gets four private methods:

| Method | What it does |
|---|---|
| `CreatePlan(context, settings, options)` | Builds the plan with `RunPlanFactory`. It may throw. The guide shows it |
| `AddPlan(context, settings, options)` | Sets `options.RunId` from `AutomationSession.NewRunId`, and `options.Plan` from `CreatePlan`. After an exception `Plan` stays `null`, and the log has the warning `The plan of the run was not written: <message>` |
| `FinishPlan(context, settings, options)` | Calls `RunPlanFile.WriteForRun` when there is a plan and the run directory has no `plan.json` yet. Then it attaches the file to TUnit's session with `context.AddArtifact`, as `StopAsync` does with `results.jsonl` |
| `WarnAboutDataSources(context)` | Warns about the broken data sources that the filter left out: tests of `context.TestDiscoveryContext.AllTests` whose `TestId` ends with `_DataGenerationError` and that are not in `context.AllTests`. One warning per test: `The data source of <Class>.<Method> failed at discovery, and the filter left its test out of the run: <the message of the exception in its result>` |

**No exception leaves the last three.** Each one catches every exception and logs a warning, because an exception in `Before(TestSession)` fails every test. A duplicate id is such an exception: the tests run, and the run has no plan.

**`StartAsync`**, after the replay branch and before the return without a target:

1. It calls `WarnAboutDataSources`.
2. **Without a target** it makes the options, calls `AddPlan` and `FinishPlan`, and returns. `CreateOptions` is inside a `try` here, with the same warning. A run without a target does not ask the setup for its providers today, so a setup that throws there must not start to fail the self tests.
3. **With a target** it makes the options as today and calls `AddPlan` before it starts the session. It calls `FinishPlan` in a `finally` around the start, so also after a failed or a cancelled one.

**`AutomationSession.StartAsync`** calls `RunPlanFile.WriteForRun` right after it created the run directory, with `options.Plan with { Seed = new PlanSeed(seed, settings.Execution.Seed is not null) }`. So the plan is there before the browser starts and before the target check, and a run whose start fails can still say what it wanted to run. Two cases are left for `FinishPlan`:

- A start that fails earlier, at the sign-in flow or the user pool. The run draws no seed then, so the plan has only a fixed one.
- A write that failed. It is tried once more, and a second failure is a second warning.

**`StopAsync`** is the fallback. A new static flag says whether `StartAsync` ran. When it did not, the settings loaded and the run is no replay, `StopAsync` does steps 1 and 2 before its return without a session, also when there is a target. `Reset` clears the flag, because an IDE runs several sessions in one process.

| Run | Plan |
|---|---|
| With a target | Written by the session. `results.jsonl` follows after the target check |
| With a target, and the start fails | Written, also when the start fails before the first line of `results.jsonl` |
| Without a target | Written into `<ArtifactsPath>/<RunId>/`, alone |
| Every selected test skipped by an attribute, or failed at discovery | Written after the last test, by the fallback |
| Two tests with one id | None, and a warning. The tests run |
| Settings that do not load | None: the artifacts path is not known. Every test fails with the message of the settings |
| A replay (`Reporting:ReplayFile`) | None: no test runs |
| `--list-tests`, or a filter that matches nothing | None: TUnit runs no session hook |

A run without a target now leaves one small file per suite in the build output, also under `dotnet test --solution 42.mono.slnx`. The folder is git-ignored.

The log has one line, `ui-automation: Plan of the run: <path>`.

### 6. Comparing two plans

`RunPlan.Compare(before, after)` returns typed changes with one stable line of text each:

```csharp
// PlanChange.cs, PlanChangeKind.cs
public enum PlanChangeKind { Added, Removed, Changed }

// TestId: null for a change of the run itself. Part, Before and After: only for Changed.
public sealed record PlanChange(PlanChangeKind Kind, string? TestId, string? Part = null, string? Before = null, string? After = null)
{
    public override string ToString();
}
```

| Change | Text |
|---|---|
| A test only in `after` | `+ <id>` |
| A test only in `before` | `- <id>` |
| A part of a test that differs | `~ <id>: cases Testiny 491 -> 492` |
| A part of the run that differs | `~ run: filter /**[Category=Elementary] -> none` |

- **The order.** The changes of the run first, then the tests by id. A test with several changed parts has one line per part, in the order of the table below.
- **A renamed test** is a `-` and a `+`, because the id is the only link between two plans.
- **The text** of an empty value is `none`. A line break in a value becomes a space, so one change is always one line.

| Part | Its text |
|---|---|
| `suite`, `filter` (run) | The value |
| `seed` (run) | The value of a fixed seed. A random seed counts as `none`, so two runs with random seeds do not differ |
| `variant`, `skip`, `model` | The value |
| `categories` | `Area-SignIn, Terminal` |
| `cases <System>`, one part per system | `491, 492` |
| `reported` | `true` or `false` |
| `notInParallel` | `registration-user (order 2)`. Several keys of one constraint are joined by ` + `, several constraints by `; `. Without keys: `alone` |
| `parallelGroups` | `ui-automation-serial (order 0)` |
| `limiter` | `<type> (limit 5)` |
| `dependsOn` | The ids, joined by `, ` |

**The setting.** `ExecutionSettings` gets one member:

```csharp
// The plan.json of another run: the run logs how its own plan differs from it. Relative to the directory of the test
// assembly. Empty: no comparison.
public string? ComparePlan { get; set; }
```

`WriteForRun` reads that file after it wrote the run's own plan, and logs one of:

- `The plan is the same as <path>.`
- `The plan differs from <path>, <n> change(s):`, then one line per change;
- the warning `The plan was not compared with <path>: <message>`, for a file that is missing or not a plan.

It writes nothing else and never changes the result of the run, because a different plan is often what a pull request wants. It works without a target. So "what does this branch run that `main` does not" is one run on each side:

```bash
# In a worktree of main. The log names the file: "ui-automation: Plan of the run: <path>".
dotnet run --project src/Platform/Cli.AutomationTests/src

# On the branch.
UITESTS_Execution__ComparePlan="<path>" dotnet run --project src/Platform/Cli.AutomationTests/src
```

- **Use `dotnet run`.** `dotnet test` does not show the `ui-automation:` lines of a run that passes.
- **Compare one suite at a time.** With `dotnet test --solution` the variable reaches both suites, and one of them is then compared with the plan of the other. Every test differs, and the line `~ run: suite …` says why.
- **Use the same filter and the same profile on both sides.** A profile changes skips, limiters and the ids of `Repository`.

**Why a setting** and not a test or a tool. A test cannot do it, because it is itself a part of the run and sees no second plan. A tool would be one more executable, and it could not make a plan, because only TUnit knows the selection. The run already has the plan, the settings and the log.

### 7. The levels of adoption

Decision 13 of [the plan](../tholistic-plan.md#decisions) says that the plan of a run reports each test's level (0 to 4) and its next step. This phase gives the facts and not the level, because level 2 is not known before the test runs, and level 4 does not exist yet:

| Level | What shows it |
|---|---|
| 1, case links | `cases` in the plan |
| 2, `Step(n, "…")` for each step | Not in the plan. The recording and the narration checks know it |
| 3, the input model | `variant` today, and `model` once the input models are there |
| 4, declared prerequisites | Not built yet |

The report of the levels reads the plan together with the recordings and the source. It is [later](#later) work. The row of decision 13 in the roadmap gets this sentence.

### 8. The variant in the name of a recording set (`Abstractions`)

A set of a variant is named `case-<id>-<yyyyMMdd>-<commit7>-<variant><suffix>`, for example `case-491-20261221-3a6b6db-type.webm`. A set of a test without a variant keeps its name.

- The variant is there for **every** test that is a variant, also when it is the only one of its case. So the name does not depend on what other variants link.
- `-` in the variant is written as `_`: `two-words` gives `…-3a6b6db-two_words`. A name is still read from its end. A `$name` has no `_`, so the way back is exact.
- The name reads in one way only. The part before the last one is either the day (8 digits), and then the last part is the commit, or the commit (at most 7 characters), and then the last part is the variant. A probe with 400,000 generated names read all of them right.
- Every older name reads as before, with `Variant` `null`. A reader of an older version does not see the sets with a variant.
- The three variants of the CLI's `SchemaRestoreTests` get new names, although each has a case of its own. A set that was published before keeps its old name and still reads.

```csharp
public sealed partial record RecordingSetName(string CaseId, DateOnly Date, string Commit, string Suffix, string? Variant = null)
{
    public string BaseName => string.Create(CultureInfo.InvariantCulture, $"{Prefix}{CaseId}-{Date:yyyyMMdd}-{Commit}{VariantPart}");

    public static string Create(string caseId, DateTimeOffset recordedAt, string commit, string? variant = null);

    private string VariantPart => Variant is null ? string.Empty : $"-{Variant.Replace('-', '_')}";
}
```

- **`Create`** refuses a variant that is not letters and digits in words joined by `-` (`^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*\z`): `'<variant>' cannot name a recording set: the name of a variant is letters and digits in words joined by '-'.`
- **`TryParse`** uses the pattern with one more group, `…-(?<commit>[A-Za-z0-9_]{1,7})(?:-(?<variant>[A-Za-z0-9_]+))?(?<suffix>…)\z`, and turns `_` back into `-`.
- **`RecordingSet`** gets `string? Variant = null` as its last parameter, and `Group` fills it from the name. The sets of a case are still listed together, newest first.
- **`RecordingStoreSets.WriteAsync`** changes only the form it names in its message, `case-<id>-<yyyyMMdd>-<commit>[-<variant>]`.

What uses the name:

| Place | Change |
|---|---|
| `TestinyRecordingPublisher`, `RepositoryRecordingPublisher` | Pass `submission.Test.Variant` to `RecordingSetName.Create`. The title of a variant's set is `Recording 2026-12-21 3a6b6db (type)`, and Testiny still adds ` · <kind>`. `TestinyRecordingPublisher.BaseName` gets the optional `variant` |
| `TestinyRecordingPublisher`, the listing | Keeps only the files whose name starts with exactly `<base name>.`. The search uses `like`, where `_` often stands for any character. Whether it does in Testiny was not tried, and the check makes it not matter |
| `TestinyRecordingSource.DefaultLimit` | 500 instead of 200, the page size that the player's helper asks Testiny for. A case with several variants has more sets, and the listing takes one page |
| `RepositoryRunSummary.Recordings` | The sets of the commit, of every variant. Without one, the newest set of each variant. The link's text gets the variant: `2026-12-21 3a6b6db (type)` |
| `recordings.jsonl`, `reviews.jsonl` (`AutomationSession.LogPublications`, `ReviewLine`) | A new key `variant`. `test` stays `<Class>.<Method>`, because the recording script joins on it |
| `Platform.Cli.AutomationTests.yml` | The summary says `Published <n> set(s) to Testiny` and `QA reviews: <n> review(s)`, not `case(s)`, because a case can have several. The comment on the uploaded artifact also names `plan.json` |
| The player's helper, `recording-player-server.mjs` | `SetFile` gets the variant's group between the commit and the suffix. `setFileOf`, `setsOf` and `completeSetsOf` return `variant`, `null` without one |
| The player's page, `player.js`, the list of sets | `2026-12-21 · 3a6b6db · type` |
| The player's page, an opened set | The line below the title (`player.js`) and the row `Test` of the details (`recording-set.js`) show the class with the display name, `SchemaRestoreTests.Schema_Restore(type)`. Both take it from one new function of `recording-set.js`. Today both show only `SchemaRestoreTests.Schema_Restore` |

The freshness check of the admin suite, its selector and the table of `Record-Tests.ps1` read recordings per case. The admin suite has no variant yet, so nothing changes for it now. [Shared Code and JSON Models in the Recording Tools](2026-12-21%20Shared%20Code%20and%20JSON%20Models%20in%20the%20Recording%20Tools.md) makes them read the variant, on `RecordingSet.Variant`.

These still share one set per case, day and commit: the rows of `[Arguments]`, a `[Repeat]`, two tests that link one case, and one test on two layouts. The reference says so in its limits.

### 9. Docs

| Page | Change |
|---|---|
| `guide/11-the-plan-of-a-run.md` | The sketches become excerpts: the record `TestIdentity` with `Variant`, the whole fixture `plan.json`, `UiAutomationSession.CreatePlan`, `RunPlan.Create`, `RunPlan.Compare`, and the unit test that compares two plans. "Not built yet" goes. The text says `Before(TestSession)`, not "after discovery", and answers the run without a target and the `[Unreported]` tests. "What goes wrong" has the messages of this spec, and "Try it" the two commands of section 6 |
| `guide/readme.md` | Sketches only for Phases 5 and 6 (line 37), the rows of the plan in the contents and the index (61, 93 and 125; their reference is the new section), and a row for `Execution:ComparePlan` |
| `guide/01-overview.md` | `plan.json` in the evidence of a run and in the sequence of a run |
| `guide/08-reporting.md`, `guide/14-validating-changes.md`, `guide/16-troubleshooting.md` | `plan.json` next to `results.jsonl`; comparing the plans before a push that moves or renames tests; the new warnings |
| `guide/09-recordings.md`, `guide/10-scenario-models.md` | The name of a variant's set in the text and the diagram, with the new excerpt of `RecordingSetName.BaseName`; two variants of one case are two sets |
| `readme.md`, the reference | A new section "The plan of a run" after "The dispatcher and `results.jsonl`"; `ComparePlan` in the table of `Execution`; the steps of "How a run works"; the files of a run; the names of the sets; the limits: no plan for the last rows of section 5's table, a warning that `dotnet test` does not show, and the sets that still collide |
| `tholistic.md`, `tholistic-plan.md` | Phase 4 done, with links to this spec and its review. The check allows sketches only for Phases 5 and 6 (`tholistic.md:98`). "The hook after discovery" becomes "the hook before the first test" in the mapping, in the table of the projects and in the roadmap. The sentence of section 7 in decision 13 |
| `tholistic-contract.md` | The set's name with a variant. The open question "Variants of one case recorded on one day" is closed |
| `docs/Libraries/Testing/UI.Automation.Abstractions/package-readme.md`, and those of `Runtime`, `Runtime.TUnit`, `Reporting.Testiny` and `Storage.AzureBlob` | The plan, and the name of a set |
| `docs/Platform/Cli.AutomationTests/automation-tests.md`, `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` | `plan.json` in the results of a run; in the CLI suite's page, the names of the pilot's sets |
| `docs/github/workflows.md` | The summary of `Platform.Cli.Recordings` counts sets, not cases |
| `CLAUDE.md` | The plan, `Execution:ComparePlan` and the name of a set, in the entry of the UI.Automation libraries |

Comments that spell out the name of a set change with it: `RecordingSetName.cs`, `RecordingSetFile.cs`, `RecordingStoreSets.cs`, `RepositoryRecordingPublisher.cs`, `TestinyRecordingPublisher.cs`, `TestinyRecordingSource.cs`, the header of `recording-player-server.mjs`, and `src/Platform/Cli.AutomationTests/src/testsettings.recording.json`.

`GuideExcerpts` (`src/Platform/UI.Admin.AutomationTests/src/Checks/GuideExcerpts.cs:37`) moves Phase 4 from `PhasesToCome` to `DonePhases`. Two self tests in `GuideExcerptTests.cs` use Phase 4 as the example of a phase to come, and they take Phase 5:

- `ASketch_OfAPhaseThatIsDone_Fails_AndEverySketchIsListed` (line 397). Its expected message ends with `Phase 5, 6` instead of `Phase 4, 5, 6`, and its list of sketches (422) changes too. Its sample calls `RunPlan.Read`, which does not exist, so it gets another line;
- `AFenceOfCSharpOrJson_WithoutAMarker_Fails_AndAMarkerWithoutAFence` (456).

**Two excerpts of today break** when their code changes: `TestIdentity` in chapter 11, and `RecordingSetName.BaseName` in chapter 9. The commit that changes the code also changes the excerpt, because the checks must pass at every commit. The rest of the docs can follow in the commit of the docs.

The review is `reviews/2026-12-21 Phase 4 of tHolistic, The Plan of a Run.md` (new, with the day it is finished).

### 10. Tests

**`Runtime/test/Planning/`** (new, xUnit, Shouldly, `MockFileSystem`). The project embeds `Planning\Fixtures\*.json`, as it embeds the models of `Scenarios`.

- `RunPlanTests`: `Create` gives the same plan for any order of the tests, categories, systems, keys and case ids; an empty filter is `null`; a duplicate id and a `null` in a list are refused with their messages. The tests compare the written text, because `==` compares the lists by reference.
- `RunPlanCompareTests`: every row of the tables in section 6, with its exact text; two random seeds are no change, and a fixed seed against a random one is; a renamed test; several parts of one test; the order; a line break in a value; two equal plans give nothing.
- `RunPlanFileTests`:
  - the example plan, built in the test, is written as the committed fixture (line ends normalized), and reads back as the same content;
  - no `plan.json.tmp` is left, an existing `plan.json` is replaced, and every line ends with LF, the last one too;
  - a plan whose tests are not sorted reads back sorted;
  - every row of the table of `Read`, an unknown member included;
  - `WriteForRun`: the same plan, a different one, a missing file and a broken file to compare with, and a file system that throws. Each gives its log line and no exception.
- `PlanCasesTests`: an external id without a section; an alias with a section; a local provider without a section is not asked; the first provider that takes a link nobody took; `Unknown`, and the link's own system; a link restricted to one system; one id once; a step source that throws, with one warning. The fakes of today are not local providers, so `LocalProvider` and `LocalCases` move from `Reporting/CaseSystemTests.cs`, where they are private, into `Fakes/`.

**`Runtime/test`**, existing classes: `AutomationSessionTests` (the plan is in the run directory with the drawn or fixed seed; no plan without `Plan`) and `TargetCheckTests` (a failed target check leaves `plan.json` and no `results.jsonl`).

**`Runtime.TUnit/test`**: `RunPlanFactoryTests` (new) for `ConstraintsOf` (a key with and without an order, alone, a group, `[Serial]`'s pair, a limiter, dependencies, nothing gives `null`) and `LeftOutDataSources`; `TestIdentityFactoryTests` for `Variant`. These tests have no TUnit session, so the hooks themselves are checked by the runs below.

**The names of the sets**: `RecordingSetNameTests` (round trips with ids and variants that look like days and commits, old names, a refused variant), `RecordingSetTests` (two variants of one case, day and commit are two sets), `TestinyRecordingPublisherTests` (the name, the title, and a listed file of another variant is not taken), `TestinyRecordingSourceTests` (the new limit), `RepositoryRecordingPublisherTests` (two variants with one case publish two sets), `RepositoryRunReporterTests` (the sets of the commit for each variant, else the newest of each), and in `Runtime/test/Recording/` `TestScopeRecordingTests` and `TestScopeReviewTests` (`variant` in `recordings.jsonl` and `reviews.jsonl`).

**The player**, in `docs/42for.net/test/`: `recording-player-server.test.mjs` (a name with a variant; two variants of one case, day and commit are two sets; the three `deepEqual` checks at lines 90, 99 and 136 get `variant: null`) and `recording-player.test.mjs` (the row `Test` with a display name; a timeline without one keeps today's text).

**Runs without a target**, whose results go into the review:

1. The CLI suite and the admin suite each run twice at one commit. The second run compares with the first one and says that the plan is the same. No run warns about a duplicate id. The plans have 383 and 312 tests, plus the tests this part adds.
2. The CLI suite again, once with `--treenode-filter "/**[Category=Coverage]"` against the plan of the whole suite: the filter and the missing tests show.
3. Edits by hand, not committed. In `SchemaRestoreTests.json` a `$case` changed to 492 shows as `cases Testiny 491 -> 492`, and a `$skip` on another variant shows as `skip none -> <reason>`. The same file made invalid, with a category filter, gives the warning about the data source.
4. `--list-tests` and a filter that matches nothing leave no plan. A run of one `[MockOnly]` test of the admin suite, chosen by its name, gets its plan from the fallback.

`main` writes no plan before this work is merged. So the base for this pull request is a run at the commit that finishes this part: it has no change of a suite's tests, so its plan is the plan of `main`.

**Done when:**

- two runs of the same commit, with the same settings and the same filter, give plans without a difference, in both suites and without a target;
- a run with a target has `plan.json` next to `results.jsonl`, also when its target check fails;
- two variants of one test that link one case publish two sets, and the player lists both (shown by the unit tests, because no suite has such variants);
- chapter 11 of the guide has only excerpts, and the categories `Checks` and `Narration` pass;
- the unit tests of the five libraries, the self tests and coverage checks of the CLI suite, and `npm test` in `docs/42for.net` pass.

## Decisions

Taken before this spec:

| Date | Decision | Answer |
|---|---|---|
| 2026-12-18 | Decision 1, the place of the code | The writer in `Runtime`, the hook in `Runtime.TUnit`. No new package |
| 2026-12-18 | Decision 2, variants and cases | A variant reports to the method's `[TestCase]` or to its own `$case`. So two variants can share a case |
| 2026-12-20 | Decision 13, the levels of adoption | Five levels, and the plan of a run reports them. Section 7 says how far this phase goes |
| 2026-12-20 | The input and output models | The plan can list each test's `ModelHash`. Its place is `model` |
| 2026-12-21 | The order of the work | The plan comes first, because the later parts compare plans before and after a move |

Choices of this spec, open to review:

| Choice | Why | The alternative |
|---|---|---|
| The plan is built in `Before(TestSession)`, with `After(TestSession)` as the fallback | Only there are the selected tests known, with their categories and constraints | `After(TestDiscovery)`, as the roadmap says: it lists tests that do not run |
| A run without a target writes a plan too | Most comparisons need no target, and the checks of a pull request have none | A plan only with a session. Then nobody could compare a pull request |
| Two tests with one id: no plan, and a warning | The plan must not stop the tests, and must not hide a test. No suite has such tests today | A failed run, which stops the tests for a problem of a report. Or one row for both, which hides a test |
| `Execution:ComparePlan`, one setting | One command, no new project, and it works in every suite | A test or an executable, see section 6 |
| A difference is only logged | A pull request often changes the plan on purpose | A failure, with a list of allowed changes to maintain |
| A random seed stays in the file and is not compared | A person needs it to repeat the run | Leaving it out. `results.jsonl` has it only for runs with a target |
| `[Unreported]` tests are in the plan, with `reported: false` | They run, and a check that stops running must show | Leaving them out, as the planned tests of `results.jsonl` do |
| A link that no provider reads is kept, under `Unknown` if needed | A misspelled id must be visible | Leaving it out with a warning |
| An alias becomes an id of `Repository` only when its section exists | Without the section nobody knows the case files, and `491` would be a wrong id of `Repository` | Always reading the case files, which needs a path that the settings do not have |
| No request to an external system | The plan works offline and depends only on the commit and the settings | The canonical id from Testiny, which also needs a key |
| The skip reasons of attributes are in the plan, except "no target" | They depend only on the settings, and a test that starts to skip must show | No skips: a skipped test would look like one that runs |
| Members that are `null` are left out | The same as the other JSON files of a run, and a plan of 271 tests stays readable | Writing `null` everywhere |
| Unknown members are ignored, an unknown schema is refused | The rule of the contract sketch. The next part adds a value for `model` | Refusing unknown members, so that every new member needs a new version |
| The plan has the facts of the levels, not the level | Level 2 is not known before the test runs | A level in the plan that is a guess |
| The variant is always in the name of a variant's set | The name depends on the test alone | Only when two variants share a case: a new variant would rename the sets of the old one |
| The variant is after the commit, with `_` for `-` | Old names stay readable, and the case, the day and the commit keep their places | A hash, or the test's key, which nobody can read; the variant in the case id, which mixes two things |

## Later

- **The report of the levels of adoption**, from the plans, the recordings and the source.
- **The model's hash** in `model`: part 3 of this work, the input and output models.
- **The variant in the admin suite's recording tools**: part 2 of this work.
- **A comparison in CI**: the plan of `main` kept as an artifact, and the difference in the summary of a pull request. It waits until a workflow runs the suites on pull requests.
- **Retries and timeouts** in the plan, when a comparison misses them.
