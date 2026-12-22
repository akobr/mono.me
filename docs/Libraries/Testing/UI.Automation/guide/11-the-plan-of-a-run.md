# 11 The plan of a run

## What you will learn

What the plan of a run is: the tests a run is going to execute, with their cases, categories and constraints, written once before the first test. Why the same commit gives the same plan, and how a run compares its plan with the plan of another run.

## The plan file

**The problem.** A run selects its tests by its filter and by the attributes of the tests, and only TUnit knows the result of that selection. The first line of `results.jsonl` holds the identities of the reported tests and nothing about the filter, the parallel constraints or the seed. A run without a target starts no session, so it writes no `results.jsonl` at all. A reader who wants to know what a run is going to do needs a file of its own.

**The concept.** `plan.json` is the run's plan: what the run is going to execute, written once before the first test. `UiAutomationSession` builds it in its `Before(TestSession)` hook, because only there is TUnit's selection final: after discovery TUnit still lists the tests that the filter leaves out. `RunPlanFactory` turns the selected tests into a `RunPlan` of `Runtime`, and `RunPlanFile` writes it to `<ArtifactsPath>/<RunId>/plan.json`, next to `results.jsonl`. It holds:

- the suite, the filter of the run and the seed of its data, `fixed` when `Execution:Seed` set it;
- the tests, sorted by id, each with its categories and its case ids by system;
- for each test, whether it is reported, its variant, the reason of a skip that an attribute decided, and its parallel constraints, such as `[Serial]` or a `[NotInParallel]` key;
- for each test that reads shared fixtures, their keys in `fixtures`, such as `annotation-queries` ([12, Fixtures shared by key](12-step-libraries-and-shared-fixtures.md#fixtures-shared-by-key)). They come from the attributes of the test's class, so a test that an attribute skips has them too. A fixture does not limit what runs in parallel, so the keys are no constraint.

A plan holds no results. The results stay in `results.jsonl` ([08 Reporting](08-reporting.md#the-dispatcher-and-resultsjsonl)). A skip that is decided later, such as a recording selection or `Skip.Test` in a test, is in the results only.

Every run that selects tests writes a plan:

- **With a target**, the session writes it right after it creates the run directory, before the browser starts and before the target check. So a run whose start fails still says what it wanted to run.
- **Without a target** no session starts, and the hook writes the plan alone into `<ArtifactsPath>/<RunId>/`. Most comparisons need no target, and neither do the checks of a pull request.
- **When every selected test is skipped by an attribute, or failed at discovery**, TUnit runs no `Before(TestSession)`, and `After(TestSession)` writes the plan.

The tests of an `[Unreported]` class, such as the narration checks, run but are not in `results.jsonl`. The plan lists them with `"reported": false`. So a check that stops running shows, and the reported tests of a plan are the planned tests of its results.

**Example.** A planned test has the identity that its results have, `TestIdentity`. A variant of JSON models has its `$name` in `Variant`:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/TestIdentity.cs#TestIdentity -->
```csharp
public sealed record TestIdentity(
    string Id,
    string DisplayName,
    string ClassName,
    string MethodName,
    string Assembly,
    IReadOnlyList<string> Categories,
    IReadOnlyList<TestCaseLink> Cases)
{
    // The $name of the variant of the JSON models the test runs; null for a test without one.
    public string? Variant { get; init; }
}
```

The committed example of the file is a fixture of the unit tests, which compare it with the writer's output. It holds two tests of the CLI suite in the `recording` profile, the only profile whose plan has ids of `Repository`. The variant `type` of `SchemaRestoreTests` links Testiny case 491 by its `$case`, and the case file `SCH-TYP-06.md` names `testiny: 491` in its `links`, so the plan has the variant's case in both systems. A member that is `null` is left out, as in `results.jsonl`:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/test/Planning/Fixtures/plan.json -->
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

The hook builds the plan from TUnit's selected tests, with the case ids that `PlanCases` finds for each system. It asks no external system, so a plan works offline:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/UiAutomationSession.cs#UiAutomationSession.CreatePlan -->
```csharp
private static RunPlan CreatePlan(TestSessionContext context, UiAutomationSettings settings, AutomationSessionOptions options)
{
    var suite = (setup?.GetType().Assembly ?? Assembly.GetEntryAssembly())?.GetName().Name ?? "unknown";
    return RunPlanFactory.Create(settings, suite, context.TestFilter, context.AllTests, new PlanCases(settings, options));
}
```

**What goes wrong.**

- Two tests with one id. The tests run, and the run has no plan: `The plan of the run was not written: Two tests of the run have the id '…', so a plan cannot tell them apart.` The reports, the seeds of the data and the artifact folders are keyed by the id too, so give the tests names of their own.
- No plan at all. A replay (`Reporting:ReplayFile`) runs no test, settings that do not load leave the artifacts path unknown, and `--list-tests` or a filter that matches nothing runs no session hook. None of them writes a plan.
- A case id under `Unknown`. A link that no registered provider takes keeps its id as written, under its own system or under `Unknown`, so a misspelled id shows. A local provider whose cases cannot be read is one warning, `The plan has no ids of …: …`, and the plan then has only the ids that need no case file.
- A test whose data source failed at discovery has no category, so a category filter leaves it out of the run. The run warns about it, for example `The data source of SchemaRestoreTests.Schema_Restore failed at discovery, and the filter left its test out of the run: SchemaRestoreTests.json: …`.
- No warning in the output. `dotnet test` does not show the `ui-automation:` lines of a run that passes, so read them under `dotnet run`.

**Reference.** [The plan of a run](../readme.md#the-plan-of-a-run), and [A variant's identity and cases](../readme.md#a-variants-identity-and-cases).

## The same commit gives the same plan

**The problem.** A plan is useful for a comparison only if it changes when the tests change, and only then. A run id, a start time or a random seed in the compared part of the file would make every two plans differ.

**The concept.** The plan holds what the commit, the settings and the command line decide: the tests with their ids, cases, categories and constraints, and the filter. It holds no run id and no time. Two runs of the same commit, with the same settings and the same filter, give the same plan. Without a target, or with a fixed `Execution:Seed`, it is the same file. A run with a target and a random seed writes the seed it drew, so two such files differ only in the seed, and a comparison leaves it out. Three rules make that hold:

- The ids are stable already: the TUnit adapter builds a test's id from its assembly, class, method and display name, never from TUnit's ids of one run ([14, Stable ids and seeds](14-validating-changes.md#stable-ids-and-seeds) has the code).
- The tests are sorted by id, and the categories, systems, case ids and keys of each test are sorted too, so the order of TUnit's discovery does not matter.
- The seed is random unless `Execution:Seed` sets it ([05 Test data](05-test-data.md#seededdata-and-the-runs-seed)). The plan keeps it, because a person needs it to repeat the run, and says whether it was fixed. A comparison leaves a random seed out.

**Example.** `RunPlan.Create` makes a plan canonical. The writer, the reader and the comparison all go through it, so a plan edited by hand compares as one the writer wrote:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Planning/RunPlan.cs#RunPlan.Create -->
```csharp
public static RunPlan Create(string suite, string? filter, PlanSeed? seed, IEnumerable<PlannedTest> tests)
{
    ArgumentNullException.ThrowIfNull(suite);
    ArgumentNullException.ThrowIfNull(tests);

    var sorted = tests.Select(test => test is null ? throw new ArgumentException("The list 'tests' of the plan holds a null.") : Canonical(test))
        .OrderBy(test => test.Id, StringComparer.Ordinal)
        .ToArray();

    for (var index = 1; index < sorted.Length; index++)
    {
        if (string.Equals(sorted[index - 1].Id, sorted[index].Id, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Two tests of the run have the id '{sorted[index].Id}', so a plan cannot tell them apart.");
        }
    }

    return new RunPlan(SchemaName, suite, sorted, string.IsNullOrWhiteSpace(filter) ? null : filter, seed);
}
```

**What goes wrong.**

- A data row whose arguments hold a generated value, such as a new `Guid`. Its display name, and so its id, changes in every run, and two plans of the same commit differ. Give the row a fixed name, or use JSON models, whose `$name` is the name.
- A variant without a name. The model reader refuses it when the tests are discovered: `…: $name is missing.` Two variants of one method with the same name fail too: `…: $name is the name of …[…] too; a name is unique in the method.`

**Reference.** [The plan of a run](../readme.md#the-plan-of-a-run), and [Execution](../readme.md#execution) for `Execution:Seed`.

## Comparing two runs

**The problem.** A run fails on a branch and passes on `main`. Before anyone reads the failure, they need to know whether the two runs ran the same tests with the same cases. A change that moves or renames tests needs the same answer before it is pushed.

**The concept.** `RunPlan.Compare` compares two plans test by test, by id. The changes of the run come first, then the tests by id, one line per change:

- `+ <id>` is a test only in the newer plan, and `- <id>` a test only in the older one. A renamed test is one of each, because the id is the only link between two plans.
- `~ <id>: <part> <before> -> <after>` is a part of a test that differs, such as `~ …Schema_Restore(type): cases Testiny 491 -> 492`. The parts come in this order: `variant`, `skip`, `model`, `categories`, `cases <System>`, `reported`, `notInParallel`, `parallelGroups`, `limiter`, `dependsOn` and `fixtures`, such as `~ …: fixtures none -> annotation-queries`.
- `~ run: <part> <before> -> <after>` is the suite, the filter or a fixed seed, such as `~ run: filter /**[Category=Elementary] -> none`.

An empty value is `none`, and a line break in a value is a space, so one change is always one line. A test that moves to another class is a `-` and a `+`, because the id has the class. When the five query cases of the CLI suite moved from `AnnotationListTests` to `AnnotationQueryTests`, the comparison with the plan before listed five of each, and the new tests have `fixtures` in their plan. The part `model` is the `ModelHash` of a variant's JSON model, `sha256:<hex>`, left out for a test without JSON models, so a change of a variant's data is a line `~ <id>: model sha256:… -> sha256:…` ([10, Shared data](10-scenario-models.md#shared-data)). The committed example above has none.

`Execution:ComparePlan` names the `plan.json` of another run, relative to the directory of the test assembly. The run writes its own plan, reads the other one, and logs `The plan is the same as <path>.`, or `The plan differs from <path>, <n> change(s):` with one line per change. A difference changes nothing else, because a pull request often changes the plan on purpose. With the results of `results.jsonl` beside it, a test that changed is told apart from a test that only failed in one of the runs.

**Example.** The comparison makes both plans canonical first, so it reads two plans of any order:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Planning/RunPlan.cs#RunPlan.Compare -->
```csharp
public static IReadOnlyList<PlanChange> Compare(RunPlan before, RunPlan after)
{
    ArgumentNullException.ThrowIfNull(before);
    ArgumentNullException.ThrowIfNull(after);

    var earlier = Create(before.Suite, before.Filter, before.Seed, before.Tests);
    var later = Create(after.Suite, after.Filter, after.Seed, after.Tests);

    var changes = new List<PlanChange>();
    AddChange(changes, null, "suite", earlier.Suite, later.Suite);
    AddChange(changes, null, "filter", earlier.Filter, later.Filter);
    AddChange(changes, null, "seed", SeedText(earlier.Seed), SeedText(later.Seed));

    var earlierTests = earlier.Tests.ToDictionary(test => test.Id, StringComparer.Ordinal);
    var laterTests = later.Tests.ToDictionary(test => test.Id, StringComparer.Ordinal);
    foreach (var id in earlierTests.Keys.Union(laterTests.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
    {
        if (!earlierTests.TryGetValue(id, out var old))
        {
            changes.Add(new PlanChange(PlanChangeKind.Added, id));
        }
        else if (!laterTests.TryGetValue(id, out var current))
        {
            changes.Add(new PlanChange(PlanChangeKind.Removed, id));
        }
        else
        {
            foreach (var (part, oldText, currentText) in PartsOf(old, current))
            {
                AddChange(changes, id, part, oldText, currentText);
            }
        }
    }

    return changes;
}
```

The unit test of the order compares two plans whose tests are not sorted. `Test("a")` is a planned test with the id `a` and no case:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/test/Planning/RunPlanCompareTests.cs#RunPlanCompareTests.Compare_ListsTheRunFirst_ThenTheTestsById -->
```csharp
[Fact]
public void Compare_ListsTheRunFirst_ThenTheTestsById()
{
    var before = RunPlan.Create("Suite", null, null, [Test("c"), Test("a") with { Variant = "one" }]);
    var after = RunPlan.Create("Suite", "/**", null, [Test("b"), Test("a") with { Variant = "two" }]);

    Lines(RunPlan.Compare(before, after)).ShouldBe(["~ run: filter none -> /**", "~ a: variant one -> two", "+ b", "- c"]);
}
```

**What goes wrong.**

- The file to compare with is missing, or is not a plan. The run goes on, and the log has the warning `The plan was not compared with …: The plan … does not exist.`, or `The plan was not compared with …: … is not a plan of a run: …` with the serializer's message for a file that is not JSON, such as a `results.jsonl`, or `The plan was not compared with …: … has the schema '…', and this version reads '42.ui-automation.plan.v1'.` for a JSON file with another schema or none.
- Every test differs, and the first line is `~ run: suite … -> …`. Under `dotnet test --solution` the variable reaches both suites, and one of them is compared with the plan of the other. Compare one suite at a time.
- Two runs with different filters or profiles. Their plans differ, and that is right: a filter leaves tests out, and a profile changes skips, limiters and the ids of `Repository`. Use the same filter and the same profile on both sides.
- No line about the comparison. `dotnet test` does not show the `ui-automation:` lines of a run that passes, so compare under `dotnet run`.

**Reference.** [The plan of a run](../readme.md#the-plan-of-a-run), and [Execution](../readme.md#execution) for `Execution:ComparePlan`.

## Try it

Compare what a branch runs with what `main` runs. It needs a build on each side and nothing else: no target and no secrets. Run the suite once in a worktree of `main`, and once on the branch with the path that the first run logged:

```bash
# In a worktree of main. The log names the file: "ui-automation: Plan of the run: <path>".
dotnet run --project src/Platform/Cli.AutomationTests/src

# On the branch.
UITESTS_Execution__ComparePlan="<path>" dotnet run --project src/Platform/Cli.AutomationTests/src
```

The second run says that its plan is the same, or lists the tests that the branch adds, removes or changes. Run both without a filter, or with the same one: a filtered run against a plan of the whole suite lists `~ run: filter none -> …` and a `- <id>` for every test that the filter leaves out.

## Where to go next

- [12 Step libraries and shared fixtures](12-step-libraries-and-shared-fixtures.md): the step classes, and the shared fixtures whose keys a planned test lists.
- [14 Validating changes with tHolistic](14-validating-changes.md#stable-ids-and-seeds): why stable ids and seeds matter when a change is checked, and when to compare two plans.
- [The roadmap](../tholistic-plan.md#roadmap), with each phase's "Done when".
