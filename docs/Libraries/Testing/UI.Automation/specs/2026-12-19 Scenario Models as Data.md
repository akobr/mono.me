# Scenario Models as Data

> **Status:** plan, before implementation. It details Phase 1 of the [tHolistic roadmap](../tholistic-plan.md#roadmap) (Option B, with the [decisions](../tholistic-plan.md#decisions) of 2026-12-18). The decisions of 2026-12-19 and the choices this spec makes are in [Decisions](#decisions). Linear: [424-432](https://linear.app/424fun/issue/424-432/tholistic-a-testing-platform-over-the-uiautomation-libraries-with-test), the issue of the whole platform; this phase has no issue of its own.

## Problem

Neither UI automation suite has a data-driven test. A case that differs from another only in its data is a test method of its own, with its own copy of the steps.

The CLI's schema area shows it best. `sform story schema` has three kinds of schema, `type`, `annotation` and `descendant`, and the catalogue gives each kind the same cases: set and get, history, edit, delete and restore, and the breaking check for two of them. The tests of one case differ in the noun, the address of the schema and the annotation that holds the configuration. The three restore tests are the most alike: 0.83 to 0.94, the Jaccard similarity of their token trigrams with the literals masked. The admin suite has no such family: its closest pair, at 0.73, differs in the role.

TUnit can run one method over several rows, but three things on `main` stand in the way:

- **A row's identity is positional.** `TestIdentityFactory` adds a hash of TUnit's `TestId` to the id of every test that runs as several instances, and that `TestId` counts the rows. Reordering the rows moves the ids, and with them the seeds of the generated data, the artifact folders and the keys of the reports.
- **The case link belongs to the method.** Every row reports to the method's `[TestCase]`, while the CLI catalogue has one Testiny case per row.
- **The CLI catalogue check knows one test per method.**

The tHolistic prototype read the variants of a test from a JSON file next to its class, with `$name` and other descriptors ([C11–C13](../tholistic-prototype-concepts.md#c11-json-model-embedded-next-to-the-test)). This spec brings that onto TUnit's `TestDataRow<T>`, adds an optional case per variant (decision 2), and proves it on the three restore cases of the CLI.

## Current State

- **No data-driven test, no embedded file.** `UI.Admin.AutomationTests`, `Cli.AutomationTests` and `Automation.Shared` use none of `[Arguments]`, `[MethodDataSource]`, `[ClassDataSource]` and `[Matrix]`. Neither suite's project has an `EmbeddedResource` item, and neither has a JSON file under `Tests/`. The only `EmbeddedResource` item under `src/` is `Runtime`'s `terminal.html` (`UI.Automation.Runtime.csproj:22`).
- **The identity of a test** (`src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/TestIdentityFactory.cs`). `Create` (lines 20–38) builds `<assembly>/<class>/<method>`, adds `/<display name>` when it differs from the method name, and adds `#<hash>` of TUnit's `TestId` when the method or its class has data rows, or the test has `[Repeat]` (`IsOneOfSeveral`, lines 31, 53–61 and 82–85). The `TestId` is positional: `Probe.Elsewhere.ProbeTests.1.1.Run(Probe.Elsewhere.Model).1.2.0` for the second row of the probe below. The id keys the seeds (`Runtime/src/AutomationSession.cs:359`), the artifact folder (`Runtime/src/Artifacts/ArtifactCollector.cs:122-130`), and the planned and reported tests (`Runtime/src/Reporting/ReportingDispatcher.cs:88`). The session builds the planned tests from every discovered test when it starts (`Runtime.TUnit/src/UiAutomationSession.cs:144`).
- **The case links.** `FindCases` (lines 64–80) reads `[TestCase]` of the method and of its class by reflection, once per class and method, so every row of a method links the same cases. The Testiny reporter sets each linked case to the worst result of all the tests that link it (`Reporting.Testiny/src/TestinyTestRunReporter.cs:17`, `:415`, `:441`). A recording is published to each linked case as `case-<id>-<yyyyMMdd>-<commit>`, and a set whose video is there already is not uploaded again (`TestinyRecordingPublisher.cs:44-48`, `:89-93`): of two tests that link one case, one recording per day and commit is published.
- **TUnit 1.78**, checked with a probe on 2026-12-19 (net10.0, TUnit 1.78.0):
  - `[MethodDataSource]` on a static method that returns `IEnumerable<TestDataRow<T>>` works. `DisplayName` names the test (`--list-tests` shows `Run(flat)`), `Skip` skips it with the reason, and `Categories` land in `TestDetails.Categories`, so `--treenode-filter "/**[Category=Smoke]"` selects that row alone.
  - `TestContext.Current.Metadata.DisplayName` is the row's `DisplayName`, and `TestDetails.TestMethodArguments[0]` is the instance the source yielded. TUnit calls the source once per process.
  - A data source that throws gives one failed test named after the method, with the exception's message, and exit code 2.
  - `Tests\Probe\ProbeTests.json`, embedded without `DependentUpon`, is named `<RootNamespace>.Tests.Probe.ProbeTests.json`: from the folders, whatever the namespace. With `DependentUpon="%(Filename).cs"` it is named after the first type of the `.cs` file, without `.json`, so a record declared above the class renames it.
  - On `main` the namespaces of all 119 files under the suites' `Tests/` mirror their folders, so a model file's resource name is the class's full name plus `.json`.
- **The CLI suite acts on categories.** `[MachineOnly]`, `[Terminal]`, `[DisposableProject]` and `[RequiresFeature]` add categories that `CliTest` reads (`Cli.AutomationTests/src/CliTest.Roles.cs:78-91`, `:165-175`), and so does `[FreshSignIn]` (`CliTest.cs:454`). A row's `Categories` would switch these modes on for that row alone.
- **The CLI catalogue check** (`Cli.AutomationTests/src/Coverage/CatalogueTests.cs`) matches each row of [test-cases.md](../../../../Platform/Cli.AutomationTests/test-cases.md) with one method. The Test cell is a method name (`Catalogue.cs:106`), planned in the class of the row's sub-folder heading (`CatalogueCase.cs:28-46`). `Load` (lines 378–403) and `Loaded.Find` (413–417) work per method. `Compare` (229–325) wants exactly the row's id in `[TestCase]` (245–249) and compares the row's Covers with the method's `[Covers]` by counts (`CatalogueCovers.cs:19-74`). `EveryTest_HasACase` (162–196) and `ExpectedAttributes` (199–227) think in methods too. Each Testiny folder of project `2SC` is a section and each sub-folder a test class, and a reference is `<section>-<sub-folder>-<n>`. The command coverage counts the `[Covers]` of a `[Skip]` method as gated (`CoversUsage.cs:54`).
- **The admin suite's tools read C# only.** `Narration/TestNarration.cs` reads `[TestCase]` and `Step(n, …)` from the sources with Roslyn, `NarrationTests.cs` checks them against `case-steps.json` (`CaseStepsSnapshot`), `RecordingSelector.cs` picks the changed tests from a git diff of `src/Platform/UI.Admin.AutomationTests/src` (lines 14, 61–62), and `RecordingFreshnessCheck.cs` compares a hash of the test's source. A JSON model or a `$case` would escape all four. The suite's plain checks follow `Checks/RegexOptionsTests.cs`: category `Checks`, `[Unreported]`, skipped outside the repository.
- **The pilot's three tests** (`Cli.AutomationTests/src/Tests/Schemas/`): `SchemaType_Restore` (`SchemaTypeTests.cs:218-262`, SCH-TYP-06, #491), `SchemaAnnotation_Restore` (`SchemaAnnotationTests.cs:224-267`, SCH-ANN-06, #489) and `SchemaDescendant_Restore` (`SchemaDescendantTests.cs:231-276`, SCH-DSC-06, #490). Each has `[Test]`, `[TestCase(<id>)]`, `[UserRole(Role.Owner)]`, `[DisposableProject]` and one `[Covers("story schema <kind> restore", "arg0", …, "--version", "-f", "--force")]`, and the same four steps. They differ in:

  | | type | annotation | descendant |
  |---|---|---|---|
  | Annotations created | `<rst>`, `<unt>` | `<rst>` | `<rst>`, `<unt>` |
  | The schema's address | `unt` | `<rst>` | `<rst> unt` |
  | The configuration that breaks version 1 | `<unt>` | `<rst>` | `<unt>` |
  | How sform names the schema | `the schema for 'unt'` | `the schema for '<rst>'` | `the schema for 'unt' under '<rst>'` |
  | `[Covers]` arguments | `arg0` | `arg0` | `arg0`, `arg1` |

## Proposed Changes

How a variant travels:

```mermaid
flowchart LR
    Json["SchemaRestoreTests.json<br/>embedded next to the class"] --> Reader["ScenarioModels<br/>Runtime"]
    Reader --> Rows["JsonModels.Read<br/>Runtime.TUnit"]
    Rows --> Tests["TUnit: one test per variant<br/>Schema_Restore(type), …"]
    Tests --> Identity["TestIdentityFactory<br/>id from $name, case from $case"]
    Reader --> Identity
    Identity --> Uses["Seeds, artifacts, results.jsonl,<br/>Testiny, recordings"]
    Reader --> Catalogue["CatalogueTests of the CLI<br/>one row per variant"]
```

### 1. The model file

- **Place and name:** `<Class>.json` next to `<Class>.cs` in `Tests/<Folder>/`, embedded without `DependentUpon`. Its resource name is then `<RootNamespace>.<folders>.<Class>.json`, which is the class's full name plus `.json` while the namespace mirrors the folders (the rule of both suites). A project embeds all its models with one item: `<EmbeddedResource Include="Tests\**\*.json" />`.
- **Shape:** one of tHolistic's shapes (C12). The root is an object keyed by the names of `[Test]` methods of the class, and each value is a non-empty array of variants. A variant is an object.
- **Descriptors:** the keys of a variant that start with `$`.

  | Key | Required | Value | Becomes |
  |---|---|---|---|
  | `$name` | yes | Lowercase words joined by hyphens (`^[a-z0-9]+(-[a-z0-9]+)*$`), at most 40 characters, unique in the method | The display name `<Method>(<name>)`, and through it the test's id |
  | `$case` | no | A positive integer or a non-empty string | The variant's only case link, in place of the method's and the class's `[TestCase]`, for every reporter (like `[TestCase(<id>)]` without `System`) |
  | `$labels` | no | An array of unique, non-empty strings | The variant's categories (`TestDataRow.Categories`) |
  | `$skip` | no | A non-empty string | The skip reason (`TestDataRow.Skip`) |

  Any other key that starts with `$` is an error. The other keys are the model.
- **Reserved labels:** a label cannot be a category of `AutomationCategories` (`Elementary`, `Serial`, `Maintenance`, `Area-…`). Their attributes do more than add a category (`[Serial]` adds parallel constraints), and the method's attributes decide them for all its variants. The CLI suite also refuses its own categories (section 6).
- **The model:** the other keys bind to the method's parameter type, an immutable record, by the rules of section 2: camelCase names (matched in any case), no unknown key, every required constructor parameter present, no `null` for a non-nullable property, enum values as names, numbers as numbers.
- **Syntax:** comments and trailing commas are allowed, as in `testsettings*.json` and the CLI's `coverage-*.json`. A key twice in one object is an error.

The pilot's file (section 5):

```jsonc
{
  // SCH-TYP-06, SCH-ANN-06 and SCH-DSC-06 of docs/Platform/Cli.AutomationTests/test-cases.md: a Testiny case each.
  "Schema_Restore": [
    { "$name": "type", "$case": 491, "kind": "type" },
    { "$name": "annotation", "$case": 489, "kind": "annotation" },
    { "$name": "descendant", "$case": 490, "kind": "descendant" }
  ]
}
```

### 2. The model reader (`Runtime`)

A new folder `Scenarios/` in `src/Libraries/Testing/UI.Automation.Runtime/src` (namespace `_42.Testing.UI.Automation.Runtime.Scenarios`). It does not depend on TUnit. It uses System.Text.Json with reflection, because the models are the tests' own types and no source-generated context knows them.

```csharp
public static class ScenarioModels
{
    public static string ResourceNameOf(Type testClass);                // "<full name of the class>.json"
    public static ScenarioModelFile? Find(Type testClass);              // cached per class; null without the resource
    public static ScenarioModelFile Parse(string json, string source);  // for the tools and the tests
}

public sealed class ScenarioModelFile
{
    public string Source { get; }                                       // "SchemaRestoreTests.json"
    public IReadOnlyList<string> Methods { get; }                       // the keys, in file order
    public IReadOnlyList<ScenarioVariant> VariantsOf(string method);    // empty without the key
}

public sealed record ScenarioVariant(
    string Source, string Method, int Index, string Name, TestCaseLink? Case,
    IReadOnlyList<string> Labels, string? Skip, JsonElement Model)
{
    public string DisplayName => $"{Method}({Name})";
    public object Bind(Type modelType);
    public T Bind<T>();
}

public sealed class ScenarioModelException : Exception
{
    public IReadOnlyList<string> Problems { get; }
}
```

- `Find` reads the resource `ResourceNameOf(testClass)` from the class's assembly once and keeps the result, an error included, so every caller gets the same message.
- `Parse` checks the whole file by section 1, except the model, and collects every problem before it throws one `ScenarioModelException`. A problem names the file, the method, the variant (its index, and its `$name` when it has one) and what is wrong, for example `SchemaRestoreTests.json: Schema_Restore[2]: $name is missing.`
- `Model` is the variant without its descriptors.
- `Bind` binds `Model` with `JsonSerializerDefaults.Web` plus `UnmappedMemberHandling.Disallow`, `RespectRequiredConstructorParameters`, `RespectNullableAnnotations`, `NumberHandling = Strict`, comments and trailing commas allowed, and `JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)`. A failure becomes a `ScenarioModelException` with the variant and the path of the `JsonException`, without its line numbers, which count in `Model` and not in the file: `SchemaRestoreTests.json: Schema_Restore[1] (annotation): $.kind: The JSON value could not be converted to SchemaKind.`
- `$case` becomes a `TestCaseLink` (Abstractions) without a system; a number is written in invariant digits, as `TestCaseAttribute(long)` writes it.

### 3. `JsonModels` (`Runtime.TUnit`)

```csharp
public static class JsonModels
{
    // One TestDataRow per variant of the method: DisplayName "<method>(<$name>)", Categories from $labels, Skip from $skip.
    public static IReadOnlyList<TestDataRow<TModel>> Read<TModel>(Type testClass, string method);
}
```

A test takes its variants through `[MethodDataSource]` and a one-line static method of its class:

```csharp
public static IEnumerable<TestDataRow<SchemaRestoreModel>> Kinds()
    => JsonModels.Read<SchemaRestoreModel>(typeof(SchemaRestoreTests), nameof(Schema_Restore));
```

`Read` checks everything before it returns, so that TUnit turns any problem into one failed test named after the method, with every problem in its message (the probe's case):

- the resource exists. If it does not, the message names the expected resource, the resources of the assembly that end with `.<Class>.json` (a folder that does not match the namespace) and the `EmbeddedResource` item;
- the file parses (section 2);
- every key of the file is a public `[Test]` method of the class, and the method has a key;
- the method has no TUnit `[DisplayName]`, which would replace the variant's name;
- every variant binds to `TModel`.

TUnit calls the source once per process and passes the instance it yielded to the test, so a model must not change.

### 4. A variant's identity and `$case` (`TestIdentityFactory`)

`TestIdentityFactory` finds a test's variant from its class, its method and its display name: `ScenarioModels.Find`, then the variant whose `DisplayName` is the test's. It depends neither on the order of the rows nor on the argument instance. A file that does not parse gives no variant here; the method's failed test (section 3) says why.

| | A test without models | A variant |
|---|---|---|
| Id | As today | `<assembly>/<class>/<method>/<method>(<name>)`, without `#<hash>`. The hash stays only for class rows or `[Repeat]` |
| Cases | `[TestCase]` of the method and the class | The variant's `$case` alone when it has one, else as today |
| Categories | TUnit's | TUnit's, `$labels` included |

New static members keep the rules testable without a `TestContext`: `FindVariant(Type classType, string methodName, string? displayName)` and `CasesOf(Type classType, string methodName, ScenarioVariant? variant)`. For a variant, `IsOneOfSeveral` leaves the method's rows out.

What follows without other changes:

- A variant keeps its seeds, its artifact folder and its key in `results.jsonl` when its file is reordered or extended.
- The planned tests carry the variants' cases from the start of the session, so the Testiny run plans 489, 490 and 491, and each variant's result goes to its own case. A case that several tests link still gets the worst of their results.
- A recording takes the steps of the variant's case (`TestCaseStepCatalog`) and is published to that case, and its QA review compares it with that case.
- TUnit skips a `$skip` variant before its hooks, as it skips a test by an attribute, so `[assembly: ReportResults]` (both suites have it) reports it (checked by hand, section 9). A case that several variants share is then SKIPPED while one of them is skipped.

### 5. The pilot (`Cli.AutomationTests`)

- **The project:** `<EmbeddedResource Include="Tests\**\*.json" />` in `Cli.AutomationTests.csproj`, next to the `None` items (lines 56–61).
- **New in `Tests/Schemas/`**, one type per file:
  - `SchemaKind.cs`: `public enum SchemaKind { Type, Annotation, Descendant }`;
  - `SchemaRestoreModel.cs`: `public sealed record SchemaRestoreModel(SchemaKind Kind);`;
  - `SchemaRestoreTests.json`: the file of section 1;
  - `SchemaRestoreTests.cs`: `[Area(Area.Schemas)] public sealed class SchemaRestoreTests : CliTest`, with `Kinds()` (section 3) and one test.

```csharp
// SCH-TYP-06: schema type restore --version stores an earlier version; configurations that break it need -f.
// SCH-ANN-06: schema annotation restore --version stores an earlier version; a configuration that breaks it needs -f.
// SCH-DSC-06: schema descendant restore --version stores an earlier version; a configuration that breaks it needs -f.
// (The description of the three old comments, once, with what differs per kind.)
[Test]
[MethodDataSource(nameof(Kinds))]
[UserRole(Role.Owner)]
[DisposableProject]
[Covers("story schema type restore", "arg0", "--version", "-f", "--force")]
[Covers("story schema annotation restore", "arg0", "--version", "-f", "--force")]
[Covers("story schema descendant restore", "arg0", "arg1", "--version", "-f", "--force")]
public async Task Schema_Restore(SchemaRestoreModel model)
{
    await CreateDisposableProjectAsync();
    var target = Target.Of(model.Kind, CliData.ResponsibilityKey());
    // The setup and the four steps of the old tests, on target.Annotations, Address, Configured and Subject.
    await Step(1, $"Run sform story schema {target.Noun} restore --version 1");
    // ...
}

// What differs per kind (the table of the Current State).
private sealed record Target(string Noun, string[] Annotations, string[] Address, string Configured, string Subject)
{
    public static Target Of(SchemaKind kind, string rst) => kind switch { /* type, annotation, descendant */ };
}
```

- The step titles name the kind, as each case's steps do ("Run sform story schema annotation restore --version 1"). The CLI suite has no narration check, and each variant's recording takes its expected results from its own case.
- The three old methods and their comments go.
- `--list-tests` shows `Schema_Restore(annotation)`, `Schema_Restore(descendant)` and `Schema_Restore(type)` instead of the old names. Each of the 271 cases still has one test.

### 6. The catalogue check (`Cli.AutomationTests`)

**The catalogue.** The three rows stay where they are: under the headings of their kinds, in their Testiny sub-folders, with their references, ids and descriptions. Only their Test cells change:

| Row | Test before | Test after |
|---|---|---|
| SCH-TYP-06 (491) | `SchemaType_Restore` | `SchemaRestoreTests.Schema_Restore(type)` |
| SCH-ANN-06 (489) | `SchemaAnnotation_Restore` | `SchemaRestoreTests.Schema_Restore(annotation)` |
| SCH-DSC-06 (490) | `SchemaDescendant_Restore` | `SchemaRestoreTests.Schema_Restore(descendant)` |

The Test cell gets two forms besides `<Method>`: `<Method>(<variant>)` for a variant of a method of the heading's class, and `<Class>.<Method>(<variant>)` for a variant of a method of another class in the section's folder. Only a variant names another class, because the variants of one method may be cases of several sub-folders.

**`Catalogue` and `CatalogueCase`.** The Test cell is parsed into `ClassName` (the named class, else the heading's), `Method` and `Variant` (null for a plain row). `Test` ends with `(<variant>)`, so it stays unique per row. A cell of another form, or a named class without a variant, is a problem of `Catalogue_IsWellFormed`.

**`Load` and `Loaded.Find`.** A method that has models in its class's file (`ScenarioModels.Find`) becomes one found test per variant, and `Find` matches the class, the method and the variant. A model file that does not parse is a problem of `EveryTest_HasACase`, and its variants are not found.

**A variant row** matches its test by the rules of today and these:

- **Place:** `Tests/<Folder>/<Class>.json` exists too.
- **Case:** the variant's `$case` is the row's Testiny id. A method with variants has no `[TestCase]`: in this catalogue one row is one case and the Testiny ids are unique, so two variants never share a case.
- **Role, modes, features and priority:** the attributes of the method and the class, for each variant row of the method, as for a plain row.
- **Labels:** no label is a category of the suite (`CliCategories`, `Requires-…`, `Machine-…`). `CliTest` acts on them (see the Current State), and the row's modes would no longer show in the attributes.
- **Covers:** compared once per method, against the Covers of all its variant rows in catalogue order, as if one row listed them. The counts then add up: the pilot's rows list `arg0`, `--version`, `-f` and `--force` three times and `arg1` once, and its three `[Covers]` give three commands for each of them and one for `arg1`. The check cannot tell which variant covers which command, because the method's `[Covers]` cover its variants together. A difference names the method and its rows.
- **Model:** every variant binds to the method's parameter type (`ScenarioVariant.Bind(Type)`). A model error then fails the coverage checks of a pull request, which need no target (`Platform.Cli.UnitTests.yml`), and not only a run against a target.

**`EveryTest_HasACase`:** every variant is planned by a row of its class, method and variant, and no plain row plans a method with models. **`EveryCase_IsAutomated` and `ExpectedAttributes`:** a variant row without its test asks for `[Test]`, `[MethodDataSource(…)]` and its other attributes without `[TestCase]`, and for `{ "$name": "<variant>", "$case": <id>, … }` under the method in `<Class>.json`.

**`CoversUsage`** (line 54): a method whose every variant has `$skip` is gated like a `[Skip]` method.

### 7. The guard in the admin suite

`Checks/ScenarioModelsTests.cs` in `UI.Admin.AutomationTests` (category `Checks`, `[Unreported]`, like `RegexOptionsTests`) has one test. It fails when:

- a class of the assembly has embedded models (`ScenarioModels.Find` is not null), or
- a source file of `src/Platform/UI.Admin.AutomationTests/src` names `JsonModels` (this part is skipped outside the repository).

Its message says that the suite's narration checks, case snapshot, recording selector and freshness check read only C# and `[TestCase]`, and it points to this spec. It runs with the other checks, in the solution and in `Platform.UI.Admin.AutomationTests-checks` on every pull request that touches the tests. A later spec teaches the four tools JSON models and `$case`, and removes the guard.

### 8. Docs

- `docs/Libraries/Testing/UI.Automation/readme.md`: a section "Variants from JSON models" between "Tests without a browser: `AutomationTest`" and "Attributes and filters", with the file, the descriptors, `JsonModels`, a variant's identity and cases, and the errors. The `[TestCase]` row of the attribute table names `$case`. "Limits": a tree node filter selects all the variants of a method (a label selects some), and `[DisplayName]` does not go with JSON models.
- `docs/Libraries/Testing/UI.Automation.Runtime/package-readme.md`: `ScenarioModels`. `docs/Libraries/Testing/UI.Automation.Runtime.TUnit/package-readme.md`: `JsonModels` and a variant's identity.
- `docs/Platform/Cli.AutomationTests/automation-tests.md`: "Write a test" (a test with variants, after the example), "Attributes" (`[MethodDataSource]` with `JsonModels`, and no `[TestCase]` on a method with variants), "The catalogue check" (the forms of the Test cell and the rules of a variant row), "Automating a case" (a variant row).
- `docs/Platform/Cli.AutomationTests/test-cases.md`: the **Test** column in the introduction, "each sub-folder is a test class" with its exception, and the three rows.
- `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`: the guard, in "Write a test" next to the regex options.
- `CLAUDE.md`: the Cli row (one test, or one variant of a test, per case) and the libraries (`Runtime`: the model reader; `Runtime.TUnit`: `JsonModels` and `$case`).

### 9. Tests

- **Runtime** (`test/Scenarios/`, xUnit v3 and Shouldly, with fixture files embedded in the test project):
  - `Parse` of a valid file: the methods in order, every descriptor, the model without its descriptors, comments and trailing commas;
  - every problem of section 1: the root, a method's value, a variant, `$name`, `$case`, `$labels` (a reserved label too), `$skip`, an unknown `$` key and a duplicate key; several problems in one exception, each with the file, the method, the variant and the path;
  - `Bind`: an unknown property, a missing required parameter, a `null`, an enum as a number or with a wrong name, a number as a string;
  - `Find`: a fixture class with its file, one without, and a broken file that gives the same exception twice.
- **Runtime.TUnit:**
  - `JsonModels.Read`: the rows' display names, categories and skips; a key without a `[Test]` method; a method without a key; `[DisplayName]`; a missing resource with the near match; every problem at once;
  - `TestIdentityFactory`: `FindVariant` by display name; a variant's id without the hash, and with it for class rows or `[Repeat]`; the same ids after the fixture file is reordered; `$case` in place of the method's and the class's links; no variant from a broken file.
- **Cli.AutomationTests** (`SelfTests/CoverageRulesSelfTests.cs`, category `SelfTest`): the forms and problems of the Test cell; the Covers of a method's rows as one row; a variant's case; the reserved labels; the gating of a method whose variants are all skipped.
- **The pilot:**
  - `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)|(Category=Coverage)]"` passes without a target;
  - `dotnet run --project src/Platform/Cli.AutomationTests/src -- --list-tests` lists the three variants and none of the old names;
  - `UITESTS_PROFILE=dev dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/SchemaRestoreTests/*"` passes three tests against a target, each in a disposable project of its own;
  - `Platform.Cli.AutomationTests.yml` with that filter and `report_testiny`: the Testiny run has 489, 490 and 491, each passed;
  - `Platform.Cli.Recordings.yml` with that filter, after the merge: each case gets the recording of its variant;
  - by hand, not committed: a `$skip` on one variant shows it skipped in `results.jsonl` and SKIPPED in Testiny, and a misspelled `kind` fails `Schema_Restore` with the message of section 2 and fails `EveryAutomatedCase_MatchesItsRow`.
- **The guard:** `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Checks]"` passes, and fails once a JSON file and a `JsonModels` call are added by hand.

## Decisions

Taken before this spec:

| Date | Decision | Answer |
|---|---|---|
| 2026-12-18 | Name and place | Extend `Runtime` (the reader) and `Runtime.TUnit` (`JsonModels`, the identity); no new package |
| 2026-12-18 | Variants and Testiny | A variant reports to the method's `[TestCase]`, or to its own `$case` instead |
| 2026-12-19 | The pilot | The CLI's three restore cases: SCH-TYP-06 (491), SCH-ANN-06 (489) and SCH-DSC-06 (490) |
| 2026-12-19 | The admin suite | Not in this phase. A check refuses JSON models until the suite's tools read them |
| 2026-12-19 | Tracking | No Linear issue of its own; this spec is the plan. The platform's issue, 424-432, created later that day, links it |

Choices of this spec, open to review:

| Choice | Why | The alternative |
|---|---|---|
| The rows stay under their kinds' headings and name the method's class | The Testiny folders, the references and the descriptions stay; three Test cells change | A heading "Restore (`SchemaRestoreTests`)": the three cases move to a new Testiny sub-folder, and their references no longer follow `<section>-<sub-folder>-<n>` |
| In the CLI suite every variant has a `$case`, and its method no `[TestCase]` | One row is one case, and the catalogue's Testiny ids are unique | One variant on the method's `[TestCase]`, the others with `$case` |
| A label cannot be a category with a meaning | The CLI suite switches modes on categories, and `[Serial]` is more than its category | Labels as attributes, such as a per-variant Elementary, which the catalogue check would read from the JSON |
| A variant's id has no positional hash | `$name` is unique in the method, so the order of the file does not matter | TUnit's `TestId` hash, which moves with the order |
| Embedded without `DependentUpon`, found by the class's full name | One rule for every file, since the namespaces mirror the folders | `DependentUpon`, as in tHolistic: the name follows the first type of the `.cs` file and loses `.json` |
| camelCase JSON, comments and trailing commas allowed | Like the other JSON of the suites and of the libraries | PascalCase, as in tHolistic's examples |
| `$name` in lowercase kebab-case, at most 40 characters | Short display names and artifact folders | Free text |

## Later

- The rest of the schema family, once the pilot has run: history, edit and delete of the three kinds, the breaking check of two, and set and get.
- The admin suite: its narration checks compare a method's narration with every case of its variants, and its case snapshot, recording selector and freshness check count the JSON models; then the guard goes. That is a spec of its own, for when the suite has a family to merge.
- The plan of a run (Phase 4) lists the variants with their cases.
