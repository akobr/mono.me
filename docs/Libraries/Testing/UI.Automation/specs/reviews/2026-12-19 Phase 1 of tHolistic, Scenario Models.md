# Phase 1 of tHolistic: Scenario Models

Linear: [424-432](https://linear.app/424fun/issue/424-432/tholistic-a-testing-platform-over-the-uiautomation-libraries-with-test).

## Overview

Phase 1 is the first phase of the [tHolistic roadmap](../../tholistic-plan.md#roadmap), as [tHolistic Phases 1 to 3](../2026-12-19%20tHolistic%20Phases%201%20to%203.md) details it. It executes the spec [Scenario Models as Data](../2026-12-19%20Scenario%20Models%20as%20Data.md). A test method can now take its variants from `<Class>.json`, embedded next to its class. Each variant has a `$name` and, optionally, its own case (`$case`), labels (`$labels`) and skip reason (`$skip`), and its model binds strictly to the test's record. `Runtime` reads and checks the files (`ScenarioModels`). `Runtime.TUnit` turns the variants into TUnit's data rows (`JsonModels`) and gives each variant an id without TUnit's positional hash, linked to its `$case`. The pilot is the CLI suite's three schema restore cases. They are now one method, `SchemaRestoreTests.Schema_Restore`, with the variants `type`, `annotation` and `descendant`, and the CLI catalogue check knows variant rows. The admin suite gets a guard that refuses JSON models until its tools read them. The work is on the branch `feat/424-432`: 23 tracked files changed (956 lines added, 233 removed) and 37 new files under `src/`. A review of the phase found five problems, all fixed; they are marked "after the review" below. What needs a target, Testiny or the merge is in [Left for after the merge](#left-for-after-the-merge).

| Run | Result |
|---|---|
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime/test` | 456 passed, 0 failed. 387 before the phase; the 69 new are in `Scenarios/` |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime.TUnit/test` | 55 passed, 0 failed. 39 before; 16 new: 8 in `JsonModelsTests`, 8 in `TestIdentityFactoryTests` |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Reporting.Testiny/test` | 130 passed, 0 failed. No file of the library changed |
| `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)\|(Category=Coverage)]"` | 100 passed, 0 failed, 0 skipped, no target. 94 before; 6 new self tests. An older test is flaky (section 9) |
| `dotnet run --project src/Platform/Cli.AutomationTests/src -- --list-tests` | 372 tests. `Schema_Restore(type)`, `Schema_Restore(annotation)` and `Schema_Restore(descendant)` are there. `SchemaType_Restore`, `SchemaAnnotation_Restore` and `SchemaDescendant_Restore` are not |
| `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"` | 10 passed. 9 before, and the guard |
| `dotnet build` of the 8 projects that reach the two Runtime libraries: both libraries and their tests, `Automation.Shared` and its tests, both suites | Succeeded. A rebuild from scratch shows no warning in a file of this phase. The older StyleCop warnings of other files stay |
| A scratch TUnit 1.78 probe outside the repository, `[MethodDataSource]` over `TestDataRow<T>` | `--list-tests` lists `Run(flat)`. A `$skip` row is skipped with its reason. `--treenode-filter "/**[Category=Smoke]"` selects only the labelled row. A source that throws gives one failed test named after the method, with every problem in the message. Comments and trailing commas work in the embedded file. At `Before(TestSession)` the planned test is `PLANNED Run(flat) \| Probe/.../Run/Run(flat) \| cases=491`, without a hash. A `[DisplayName]` on the class renames every row (section 3) |
| By hand, then restored: `"kind": "anotation"` in `SchemaRestoreTests.json` | `EveryAutomatedCase_MatchesItsRow` fails with `SCH-ANN-06 (489) Tests/Schemas/SchemaRestoreTests.Schema_Restore(annotation): model: SchemaRestoreTests.json: Schema_Restore[1] (annotation): $.kind: The JSON value could not be converted to _42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreModel.` `--treenode-filter "/*/*/SchemaRestoreTests/*"` gives one failed test, `Schema_Restore`, with the same message |
| By hand, then restored byte for byte: a misspelled kind in one variant and an unknown key in another | One failed test, `Schema_Restore`: `[Test Failure] ScenarioModelException: 2 problems in the JSON models:` and one `- SchemaRestoreTests.json: …` line each. `EveryAutomatedCase_MatchesItsRow` lists a `model:` line under SCH-ANN-06 and SCH-DSC-06 |
| By hand, then restored: a `terminal` label, `$case` 492, an extra variant, a key `Nope`, and a Test cell that names the class without a variant | Each gives its message, among them "names the class SchemaRestoreTests without a variant", "Nope is not a public [Test] method", "no row … plans this variant", "$case is 492, the row's Testiny id is 489", the `$labels` category message, and the method's Covers difference "[Covers] list `arg1`, the row does not" |
| By hand, then removed: `Tests/GuardProbe/` in the admin suite, with a JSON model, a `JsonModels.Read` source and the `EmbeddedResource` item | The guard fails with `_42.Platform.UI.Admin.AutomationTests.Tests.GuardProbe.GuardProbeTests has the embedded JSON models _42.Platform.UI.Admin.AutomationTests.Tests.GuardProbe.GuardProbeTests.json (of Probe).` and `src/Platform/UI.Admin.AutomationTests/src/Tests/GuardProbe/GuardProbeTests.cs:8 names JsonModels.` Without the probe, git shows no change to the admin project and the 10 checks pass again |

## What Was Done

### 1. The model file

As specified:

- `<Class>.json` sits next to `<Class>.cs`, embedded without `DependentUpon`.
- The root is keyed by the names of the class's test methods. Each value is a non-empty array of variants.
- The descriptors are `$name`, `$case`, `$labels` and `$skip`. Any other key that starts with `$` is an error.
- A label cannot be one of `AutomationCategories`: `Elementary`, `Serial`, `Maintenance` or `Area-…`.
- Comments and trailing commas are allowed. A key twice in one object is an error.
- The pilot's file is the spec's, word for word.

| Deviation | Reason |
|---|---|
| An empty root object is a problem: "the root object names no test method." | A file without methods is a mistake, not models of nothing |
| Labels are compared without case, both for duplicates and for the reserved names: `serial` is refused like `Serial` | A reserved name cannot pass in another case |
| `$name` is matched with `\z`, not `$`. The message prints the spec's pattern | In .NET, `$` also matches before a final newline, so `"x\n"` would pass |
| A duplicate key is written `<path>: the key appears more than once.`: `Restore: …` at the root, `$case: …` for a descriptor, `$.options.items[0].force: …` in a model. The parser compares the exact name. A name written twice in another case within one model (`Kind` and `kind`) is refused by `Bind` (section 2) | The model's names match in any case, which only the binding knows. After the review, `Bind_RefusesANameTwice_AlsoInAnotherCase` showed that System.Text.Json refuses `Kind`/`kind` and `count`/`COUNT` with these options |
| A variant's prefix carries its `$name` whenever `$name` is a non-empty string, even an invalid one | The prefix still points to the variant when the name itself is the problem |

### 2. The model reader (`Runtime`)

New in `src/Libraries/Testing/UI.Automation.Runtime/src/Scenarios/`, namespace `_42.Testing.UI.Automation.Runtime.Scenarios`, one type per file:

| File | What it holds |
|---|---|
| `ScenarioModels.cs` | `ResourceNameOf` (the class's full name plus `.json`), `Find` and `Parse`. `Find` keeps one `Lazy` per class, an error included, so every caller gets the same exception instance. A dynamic assembly gives `null` |
| `ScenarioModelFile.cs` | `Source`, `Methods` (in file order) and `VariantsOf`. The constructor is internal |
| `ScenarioVariant.cs` | The spec's record, with `DisplayName` (`<Method>(<Name>)`), `Bind(Type)` and `Bind<T>()`. The internal `Location` starts each problem: `SchemaRestoreTests.json: Schema_Restore[1] (annotation)` |
| `ScenarioModelException.cs` | `ScenarioModelException(IReadOnlyList<string> problems, Exception? innerException = null)` and `Problems`. The message is the one problem, or `N problems in the JSON models:` with a `- <problem>` line each |
| `ScenarioModelParser.cs` | Internal. It collects every problem of the file before it throws |

`Bind` uses the spec's options. A missing required constructor parameter gets the path `$`.

| Deviation | Reason |
|---|---|
| The bind message keeps System.Text.Json's wording. For a wrong enum value of a record's constructor parameter, it names the record (`…converted to _42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreModel.`), not the enum (`SchemaKind`) as in the spec's example | System.Text.Json names the type whose constructor it reads. The path (`$.kind`) already points to the value. The variant's prefix, the path and the removal of ` Path: … \| LineNumber …` are as specified |
| The options also set `AllowDuplicateProperties = false` | So that `Kind` and `kind` in one model fail (section 1) |
| After the review, every failure of `Bind` is a `ScenarioModelException`. `NotSupportedException` and `InvalidOperationException` give `<Type> cannot be bound: …`, for example a constructor parameter that binds to no property, or two properties with one JSON name. Any other exception gives `<Type> refused the model: <ExceptionType>: …`, with a `TargetInvocationException` unwrapped. Every message is one line | The first version caught only `JsonException` and `NotSupportedException`. A probe showed a bare `InvalidOperationException` for an unbound constructor parameter, and a bare `ArgumentOutOfRangeException` for a constructor that checks its values. Such an exception had no file, method or variant, and it stopped the callers that collect problems (`JsonModels.Read`, `CatalogueVariants.Compare`) at the first variant |

### 3. `JsonModels` (`Runtime.TUnit`)

`src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/JsonModels.cs` has `Read<TModel>(Type testClass, string method)`. It returns one `TestDataRow<TModel>` per variant:

- `DisplayName` is `<method>(<$name>)`;
- `Categories` come from `$labels`, `null` without labels;
- `Skip` comes from `$skip`.

`Read` runs every check of the spec first and throws one `ScenarioModelException` with all the problems. A key names a public `[Test]` method of the class, inherited ones included (the internal `IsTest`). The constructor of `TestDataRow<T>` was checked in the referenced TUnit.Core 1.78.0: `(T Data, string? DisplayName = null, string? Skip = null, string[]? Categories = null, [CallerArgumentExpression] string? DataExpression = null)`.

| Deviation | Reason |
|---|---|
| `[DisplayName]` is refused on the method, the class and the assembly. The check looks for `DisplayNameFormatterAttribute`, the base of `[DisplayName]` (the internal `FindDisplayNameFormatter`). The message says where: "on the method", "on the class X" or "on the assembly Y" | The probe showed that a `[DisplayName]` on the class renames every row of the class ("ClassLevel" instead of "Run(one)"), as one on the method does |
| A missing resource also lists the resources that end with `.<Class>`, besides those that end with `.<Class>.json` | An item with `DependentUpon` names the file after the first type of the `.cs` file and drops `.json` |

### 4. A variant's identity and `$case` (`TestIdentityFactory`)

As specified, in `src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/TestIdentityFactory.cs`:

| Member | What it does |
|---|---|
| `FindVariant(Type classType, string methodName, string? displayName)` | Finds the variant by its display name, whatever the order of the rows. `null` for a test without models, and for a file that does not parse |
| `CasesOf(Type classType, string methodName, ScenarioVariant? variant)` | The variant's `$case` alone, or else the `[TestCase]` links of the method and the class |
| `Create(TestContext)` | Finds the variant. A variant's id is `<assembly>/<class>/<method>/<method>(<name>)`, without `#<hash>`. Class rows and `[Repeat]` keep the hash |

Every caller goes through `Create(TestContext)`: `UiAutomationSession.cs:144` and `:265`, `AutomationTest.cs:69` and `:142`. So the planned tests carry each variant's id and case from the start of the session, with no change to the callers. The probe showed it (the table of the overview).

| Addition | Reason |
|---|---|
| The public overload `IsOneOfSeveral(TestDetails, ScenarioVariant?)`. The old `IsOneOfSeveral(TestDetails)` stays and passes `null` | The variant leaves the method's rows out of the decision; the old public signature keeps working |
| The internal `Create(Type, string, string?, string? instanceId, IEnumerable<string> categories, ScenarioVariant?)`, which `Create(TestContext)` calls; the internal `FindVariant(ScenarioModelFile?, string, string)`; the internal `IsOneOfSeveral(int, int, int, ScenarioVariant? = null)` | The rules can be tested without a `TestContext`, as the spec asks |
| `$labels` are added to the categories before `Distinct` | TUnit already includes them, but the internal `Create` also gets categories without TUnit. A label counts once |

### 5. The pilot (`Cli.AutomationTests`)

| File | Change |
|---|---|
| `Cli.AutomationTests.csproj` | `<EmbeddedResource Include="Tests\**\*.json" />`, next to the `None` items, with a comment |
| `Tests/Schemas/SchemaKind.cs` (new) | `public enum SchemaKind { Type, Annotation, Descendant }` |
| `Tests/Schemas/SchemaRestoreModel.cs` (new) | `public sealed record SchemaRestoreModel(SchemaKind Kind);` |
| `Tests/Schemas/SchemaRestoreTests.json` (new) | The file of spec section 1 |
| `Tests/Schemas/SchemaRestoreTests.cs` (new) | `[Area(Area.Schemas)]`, `Kinds()` through `JsonModels.Read`, and `Schema_Restore(SchemaRestoreModel)` with `[Test]`, `[MethodDataSource(nameof(Kinds))]`, `[UserRole(Role.Owner)]`, `[DisposableProject]` and the spec's three `[Covers]` |
| `SchemaTypeTests.cs`, `SchemaAnnotationTests.cs`, `SchemaDescendantTests.cs` | The restore methods and their comments are gone. Each class comment says which variant took over its restore case |

The behaviour of the old tests is kept:

- the setup: a responsibility, and a unit of it for type and descendant. Version 1 of the schema requires `req`, version 2 does not. Then `config set <configured> -x a=1`;
- step 1: the restore is refused, naming the configured key and the view, and `get` still shows version 2;
- step 2: `-f` gives "Restored v1 of {subject} as v3.";
- step 3: `--version 3` ends with `NoWorkNeeded` (42) and says "v3 is already the current version of {subject}.";
- step 4: version 4, then `--force` gives version 5;
- at the end, `get` prints the content of version 1 as version 5.

Above the method are the three `// SCH-XXX-06:` comments with the catalogue's titles, then the old description once, with what differs per kind. The step titles name the kind, for example "Run sform story schema annotation restore --version 1". `EveryCase_IsAutomated` passes, so every case of the catalogue still has its test.

| Deviation | Reason |
|---|---|
| The nested record of what differs per kind is `SchemaTarget`, not `Target` | `CliTest` already has a protected property `Target` (a `CliTarget`, used for `Target.View`). A nested type of that name would hide it (CS0108) |
| `SchemaTarget.Of(SchemaKind, CliData)` takes the data generator, not `(SchemaKind, string rst)` | `CliData` is an instance property, which a static `Of` cannot reach. With it, `Of` makes the responsibility key, and the unit key only for type and descendant, as the old tests did |

### 6. The catalogue check (`Cli.AutomationTests`)

As specified:

- **The catalogue:** only the three Test cells of `docs/Platform/Cli.AutomationTests/test-cases.md` changed, to `SchemaRestoreTests.Schema_Restore(type)`, `(annotation)` and `(descendant)`.
- **`Catalogue` and `CatalogueCase`:** one regular expression parses the Test cell into `ClassName` (the named class, else the heading's), `Method` and `Variant`. `CatalogueCase.Name` is the method, or `<Method>(<variant>)`, and `Test` ends with it, so it stays unique. `Catalogue_IsWellFormed` refuses a cell of another form and a named class without a variant.
- **`Load` and `Loaded.Find`:** `FoundTest(Type, Method, ScenarioVariant? Variant)`. A method with models in `ScenarioModels.Find(type)` is one found test per variant. `Find` matches the class, the method and the variant, with the existing fallback for a misplaced class. A file that does not parse goes to `ModelProblems`, its class to `BrokenModels`, and its variants are not found.
- **A variant row:** its `<Class>.json` must exist next to the `.cs`. Its `$case` must be the row's Testiny id, and the method has no `[TestCase]`. No label may be a category of the suite. Every variant binds to the method's parameter type, and a binding problem is reported as `model: <problem>`. Role, modes, features and priority are checked per row by the existing code.
- **Covers:** `EveryAutomatedCase_MatchesItsRow` groups the variant rows by method. It compares the method's `[Covers]` once, with `CatalogueVariants.OneRow(rows)`: the first row, with all the rows' Covers in catalogue order. A difference names the method and its rows.
- **`EveryTest_HasACase`:** every variant must be planned by a row of its class, method and variant. No plain row may plan a method with variants. The `[TestCase]` id check runs once per method instead of once per variant.
- **`EveryCase_IsAutomated` and `ExpectedAttributes`:** a variant row asks for `[Test] [MethodDataSource(…)]` and its other attributes, without `[TestCase]`, and adds `; in <Class>.json under "<Method>": { "$name": "<v>", "$case": <id>, … }`.
- **`CoversUsage`:** a method whose every variant has `$skip` is gated like a `[Skip]` method (`CatalogueVariants.AreAllSkipped`).

| Deviation | Reason |
|---|---|
| The rules of a variant row are in a new type, `Coverage/CatalogueVariants.cs`: `Compare`, `OneRow`, `IsSuiteCategory` and `AreAllSkipped`, not in `CatalogueTests` | The self tests can call them |
| `Catalogue_IsWellFormed` also refuses a variant that is no valid `$name`: not the pattern, or longer than 40 characters | Such a row could never match a variant. Its own problem is clearer than a missing test |
| A Test cell with a problem drops the row, like a row with the wrong number of cells | The row cannot be matched. The section count then differs too, and a `$case` with that row's id is "the Testiny id of no row" |
| The Covers are compared once per method over the automated variant rows only | A row without its variant is reported once, by `EveryCase_IsAutomated` |
| A variant row needs `[MethodDataSource]` and exactly one parameter | Without them the variants never reach the method, and the model has no type to bind to |
| A key of the JSON that is no public `[Test]` method of its class is a problem | `JsonModels.Read` refuses it only at run time; the catalogue check finds it without a target |
| An embedded `Tests.*.json` resource whose class does not exist is a problem | A folder that does not follow the namespace, or a class renamed without its file, would leave the models unread |
| A variant's `$case` must be the Testiny id of some row | As a `[TestCase]` id already must |
| A plain test whose rows plan variants, while its class has no models of the method, gets its own message | "No row plans this test" would point the wrong way |
| A class whose file does not parse is not also reported as "no row plans this test" | The parse problems are the cause |
| The suite's categories are the constants of `CliCategories`, found by reflection, plus `RequiresMachineAttribute.MachinePrefix`. A value that ends with `-` is a prefix. The comparison ignores case | A new category of the suite is refused without a change here. Case as in section 1 |
| A group of missing rows names all its sub-folders | One class may hold the variants of several sub-folders |
| After the review, `CoversUsage.Read(Assembly)` calls a new internal `Read(Assembly, Func<Type, ScenarioModelFile?>)`, and `ModelsOf` is internal | A self test can run the gating itself, with models of its own (section 9) |
| Three failure messages changed. `EveryAutomatedCase_MatchesItsRow` starts "N difference(s) between the M automated cases and their rows". `EveryTest_HasACase` starts "N problem(s) of the tests of Tests/ and their JSON models with the catalogue". `CoverageReport`'s gated-only list says "([Skip], or $skip on every variant)" | A method's Covers difference is not one case's. The check now finds problems of the models too. The gating has a second cause |

### 7. The guard in the admin suite

`src/Platform/UI.Admin.AutomationTests/src/Checks/ScenarioModelsTests.cs` has category `Checks` and `[Unreported]`, like `RegexOptionsTests`. Its one test, `NoTest_TakesJsonModels_UntilTheSuitesToolsReadThem`, fails when:

- a type of the assembly has embedded models: `ScenarioModels.Find` is not null, or throws for a broken file;
- a `.cs` file under the project's source folder, without `bin/` and `obj/`, has the identifier `JsonModels`.

Its message names the four tools that read only C# (the narration checks, the case snapshot, the recording selector and the freshness check) and points to the spec's section 7. It runs with the other checks, in the solution and in `Platform.UI.Admin.AutomationTests-checks`.

| Deviation | Reason |
|---|---|
| The guard reads identifiers with Roslyn (`IdentifierNameSyntax`), not text | A comment or a string does not count, so the guard's own file passes |
| Outside the repository it still checks the embedded models, then skips with a reason | The part that needs no repository still runs, rather than passing silently |

The admin suite's recording selection (`RecordingSelection.NameOf`) still names a test `<Class>.<Method>`, so one entry would select every variant of a method. The readme's Limits say so, and the guard keeps the suite free of variants until its tools learn them.

### 8. Docs

| File | Change |
|---|---|
| `docs/Libraries/Testing/UI.Automation/readme.md` | A section "Variants from JSON models" between "Tests without a browser: AutomationTest" and "Attributes and filters": the file, the descriptors and the reserved labels, `JsonModels`, a variant's identity and cases, the errors, and a member table of the four public types. The `[TestCase]` row names `$case`, and a filter example selects one method. Three new Limits: a tree node filter selects all the variants of a method (a label selects some), `[DisplayName]` does not go with JSON models, and `Recording:Tests` names a test `<Class>.<Method>`. The Packages table, the test-id sentence, the artifact folder note and the `Step(n, …)` sentence mention variants |
| `docs/Libraries/Testing/UI.Automation.Runtime/package-readme.md` | A bullet for `ScenarioModels` |
| `docs/Libraries/Testing/UI.Automation.Runtime.TUnit/package-readme.md` | Bullets for `JsonModels` and a variant's identity, and a `[MethodDataSource]` example |
| `docs/Platform/Cli.AutomationTests/automation-tests.md` | "A test with variants" after the example in "Write a test". "Attributes": a `[MethodDataSource]` row, and no `[TestCase]` on a method with variants. "The catalogue check": the three forms of the Test cell and the rules of a variant row. "Automating a case": a step for a variant row. Smaller updates: the introduction, the exception to one class per sub-folder, the new self tests, the `$skip` gating, `$case` in the Testiny section, and a Troubleshooting row |
| `docs/Platform/Cli.AutomationTests/test-cases.md` | The introduction: the three forms of the Test column with `$name` and `$case`, and the exception to "each sub-folder is a test class". The three rows |
| `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` | A "Write a test" bullet after the regex options: why each case stays a `[TestCase]` method, and what the guard fails on |
| `CLAUDE.md` | The Cli.AutomationTests row (one test, or one variant of a test, per case) and the `Testing/UI.Automation.*` line (`ScenarioModels`, `JsonModels`, `TestIdentityFactory`) |

Beyond the spec:

- `CLAUDE.md` and `docs/github/workflows.md`: the `Platform.UI.Admin.AutomationTests-checks` workflow's `Checks` also refuse JSON models;
- `docs/Libraries/Testing/UI.Automation/tholistic.md`: Phase 1's state is "Implemented", with a link to its review, and it is done once the pilot has run in CI and reported each variant to its own Testiny case. The Principles rows name `$case`, and the package table and the layers diagram mention the JSON models.

The docs follow the code where it deviates: `[DisplayName]` on the method, the class or the assembly, the bind message that names the record, labels without case, `[MethodDataSource(…)]` in `ExpectedAttributes`, the Covers once per method, and the guard's Roslyn. After the review, the CLI's Troubleshooting row gives both forms of the message (the problem itself, or `N problems in the JSON models:` with a line each), and the readme's "Errors" describes the two new kinds of `Bind` problems.

`tholistic-plan.md`, which also describes Phase 1, is unchanged.

### 9. Tests

| Project | New tests and fixtures |
|---|---|
| `UI.Automation.Runtime/test` (xUnit v3, Shouldly) | `<EmbeddedResource Include="Scenarios\Fixtures\*.json" />`. In `Scenarios/`: `ScenarioModelsParseTests`, `ScenarioVariantBindTests` and `ScenarioModelsFindTests`; the model types `SampleKind` and `SampleModel`, and after the review `UnboundModel` and `CheckedModel`; the fixtures `ModelledTests` and `BrokenModelsTests` with their files, and `UnmodelledTests` |
| `UI.Automation.Runtime.TUnit/test` | `<EmbeddedResource Include="Fixtures\**\*.json" />`. `JsonModelsTests` (8) and 7 new methods in `TestIdentityFactoryTests` (8 tests; one theory has two rows). Fixtures in `Fixtures/`: `FixtureKind`, `KindModel`, `VariantTests`, `TroubledTests`, `NamedClassTests` and `BrokenTests` with their files, and `MisplacedTests` with its file in `Elsewhere/` |
| `Cli.AutomationTests` (`SelfTests/CoverageRulesSelfTests.cs`, category `SelfTest`) | `Catalogue_TestCell_FormsAndProblems`, `CatalogueVariants_CaseAndModel`, `CatalogueVariants_Labels_NoCategoryOfTheSuite`, `CatalogueVariants_OneRow_TheCoversOfAMethodsRows`, `CatalogueVariants_EveryVariantSkipped_IsGated`, and after the review `CoversUsage_Read_GatesAMethodWhoseVariantsAreAllSkipped` |
| `UI.Admin.AutomationTests` | The guard (section 7) |

What spec section 9 asks for, and where it is:

| Spec section 9 | Test |
|---|---|
| `Parse`: the methods in order, every descriptor, the model without its descriptors, comments and trailing commas; every problem of section 1; several problems in one exception | `ScenarioModelsParseTests` |
| `Bind`: an unknown property, a missing required parameter, `null`, an enum as a number or with a wrong name, a number as a string | `ScenarioVariantBindTests`. After the review also a name twice in another case, a type that cannot be bound, and a constructor that refuses the model |
| `Find`: a class with its file, one without, a broken file that gives the same exception twice | `ScenarioModelsFindTests` |
| `JsonModels.Read`: the rows, a key without a `[Test]` method, a method without a key, `[DisplayName]`, a missing resource with the near match, every problem at once | `JsonModelsTests` |
| `TestIdentityFactory`: `FindVariant`, the id without the hash and with it, the same ids after a reorder, `$case` in place of the links, no variant from a broken file | The 7 new methods of `TestIdentityFactoryTests`, the variant's labels included |
| The CLI self tests: the Test cell, the Covers as one row, a variant's case, the reserved labels, the gating of a method whose variants are all skipped | The six self tests above |
| The pilot and the guard without a target, and the hand checks of a misspelled `kind` and of the guard | The table of the overview |

| Deviation | Reason |
|---|---|
| "The same ids after the fixture file is reordered" is tested with two inline JSON strings, through `ScenarioModels.Parse`, the internal `FindVariant(file, …)` and a TUnit-style positional `TestId` | Two fixture classes cannot share a full name, so a reordered copy of a fixture file is not possible |
| Every fixture method with a parameter has `[MethodDataSource]`, and the fixture's non-test key `Helper` is a private method | TUnit's analyzers run in the xUnit project too: TUnit0038 wants a data source on a test with a parameter, and TUnit0014 warns about a public method without `[Test]` |
| After the review, `CoversUsage_Read_GatesAMethodWhoseVariantsAreAllSkipped` runs `CoversUsage.Read` on the real `Schema_Restore`: its three `[Covers]` are not gated with the embedded models, all three are gated when every variant has `$skip`, and none is gated when one variant runs. It also checks that `ModelsOf` returns `SchemaRestoreTests.json` with its 3 variants | `CatalogueVariants_EveryVariantSkipped_IsGated` passed the result of `AreAllSkipped` into a usage built by hand, so it never ran the code that `CoversUsage.Read` changed |

One older test is flaky: `ProjectSettingsTerminalSelfTests.StoryTree_InATerminal_ShowsTheProjectsName_ItsRedirectedOutputTheBuiltInTag`.

- It fails in about half of the full SelfTest and Coverage runs, mostly the first run after a build.
- The error is an `IOException`: `tree.txt` is "being used by another process". The test reads sform's redirect file right after the pseudo terminal exits.
- It passed in every run of its class alone (4 of 4), and in every run with `--maximum-parallel-tests 4` (4 of 4).
- This phase touches neither sform, the terminal code nor the test.

## Left for after the merge

These runs need a target, Testiny or `main`, so none of them ran in this phase:

| Run | Expected |
|---|---|
| `UITESTS_PROFILE=dev dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/SchemaRestoreTests/*"`, against the local API | Three tests pass, each in a disposable project of its own |
| `Platform.Cli.AutomationTests.yml` with that filter and `report_testiny` | The Testiny run has 489, 490 and 491, each passed. In a run of its own, a `$skip` on one variant, by hand and not committed, shows it skipped in `results.jsonl` and SKIPPED in Testiny |
| `Platform.Cli.Recordings.yml` with that filter | Each case gets the recording of its variant, and its QA review compares it with that case |

Phase 1 is done once the pilot has run in CI and reported each variant to its own Testiny case.
