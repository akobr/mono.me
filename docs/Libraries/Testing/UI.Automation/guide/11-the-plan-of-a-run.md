# 11 The plan of a run

## What you will learn

What the plan of a run is: the tests a run is going to execute, with their cases, categories and constraints, written once before the first test. Why the same commit must give the same plan, and how two runs are compared through their plans.

**Not built yet.** Phase 4 of the [roadmap](../tholistic-plan.md#roadmap) builds the plan. Its code does not exist, so this page shows it as sketches: they are not compiled, and their names are proposals. What exists today, the planned tests on the first line of `results.jsonl`, is shown by excerpts. When Phase 4 is done, its sketches become excerpts.

## The plan file

**The problem.** A run selects its tests by its filter and by the attributes of the tests, and only TUnit knows the result of that selection. Today the selection is kept in one place: the first line of `results.jsonl`, written when the session starts. It holds the identities of the reported tests and nothing about the filter, the parallel constraints or the seed. A run without a target starts no session, so it writes no `results.jsonl` at all. A reader who wants to know what a run is going to do has nothing to read.

**The concept.** `plan.json` is the run's plan: what the run is going to execute, written once, after TUnit's discovery and before the first test. As the roadmap puts it, a hook in `Runtime.TUnit` runs after discovery and hands the tests to a writer in `Runtime`. The file goes into the run's artifacts, next to `results.jsonl`. It holds:

- the tests, each with its id, its categories and its case ids by system;
- the parallel constraints of each test, such as `[Serial]` or a parallel limiter;
- the filter of the run;
- the data seed.

A plan holds no results. The results stay in `results.jsonl` ([08 Reporting](08-reporting.md#the-dispatcher-and-resultsjsonl)).

**Example.** The plan builds on the record that the planned tests have today, `TestIdentity`:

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

A sketch of a plan with one variant of the CLI suite's `SchemaRestoreTests`. The variant links Testiny case 491 by its `$case`, and the case file `SCH-TYP-06.md` names `testiny: 491` in its `links`, so the plan has the variant's case in both systems:

<!-- sketch: Phase 4 -->
```json
{
  "schema": "42.testing.ui-automation.plan.v1",
  "filter": "/**[Category=Area-Schemas]",
  "seed": { "value": 1234, "fixed": true },
  "tests": [
    {
      "id": "42.Platform.Cli.AutomationTests/_42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreTests/Schema_Restore/Schema_Restore(type)",
      "categories": [ "Area-Schemas", "DisposableProject" ],
      "cases": { "Testiny": [ "491" ], "Repository": [ "SCH-TYP-06" ] },
      "constraints": { "serial": false, "parallelLimiter": null }
    }
  ]
}
```

The hook, as a sketch. The hook runs before the session starts, so it builds the plan, and the session writes it into the run directory when that directory exists:

<!-- sketch: Phase 4 -->
```csharp
// Runtime.TUnit, next to UiAutomationSession (a proposal).
[After(HookType.TestDiscovery)]
public static void PlanRun(TestDiscoveryContext context)
{
    ArgumentNullException.ThrowIfNull(context);

    if (UiAutomationSession.LoadedSettings is not { IsConfigured: true, IsReplay: false } settings)
    {
        return;
    }

    // The writer in Runtime; the session writes plan.json into the run directory when it starts.
    plan = RunPlan.Create(
        context.AllTests.Select(TestIdentityFactory.Create),
        filter: TestParameters.Filter(),
        seed: settings.Execution.Seed);
}
```

**What goes wrong.**

- No plan of a run without a target. Such a run starts no session, and neither does a run whose selected tests are all skipped by an attribute (the reference's [Limits](../readme.md#limits)). Whether the hook writes a plan for them, and where, is a question Phase 4 answers.
- A plan that lists tests the run does not report. Today's planned tests leave out the classes marked `[Unreported]`, such as the narration checks. The plan has to say which of its tests are reported, or the totals of a plan and its results differ.

**Reference.** [The dispatcher and `results.jsonl`](../readme.md#the-dispatcher-and-resultsjsonl), and the roadmap's row "Plan artifacts" in [Mapping](../tholistic-plan.md#mapping).

## The same commit gives the same plan

**The problem.** A plan is useful for a comparison only if it changes when the tests change, and only then. A run id, a start time or a random seed in the compared part of the file would make every two plans differ.

**The concept.** The plan holds what the commit and the command line decide: the tests with their ids, cases, categories and constraints, and the filter. Two runs of the same commit, with the same settings and the same filter, give the same plan. Three rules make that hold:

- The ids are stable already: the TUnit adapter builds a test's id from its assembly, class, method and display name, never from TUnit's ids of one run ([14, Stable ids and seeds](14-validating-changes.md#stable-ids-and-seeds) has the code).
- The tests are sorted by id, so the order of TUnit's discovery does not matter.
- The values of one run stay out of the compared part. The run id and the start time are in `results.jsonl`. The seed is random unless `Execution:Seed` sets it ([05 Test data](05-test-data.md#seededdata-and-the-runs-seed)), so the plan says whether it was fixed, and a comparison leaves a random seed out.

**Example.** How the plan would keep the order and the seed out of a comparison, as a sketch:

<!-- sketch: Phase 4 -->
```csharp
// Runtime, in RunPlan.Create (a proposal): the tests sorted by id, so the order of discovery does not matter, and the
// seed marked as fixed or random, so a comparison can leave a random one out.
var tests = identities.Select(PlannedTest.Of).OrderBy(test => test.Id, StringComparer.Ordinal).ToList();
var planSeed = new PlanSeed(seed.Value, Fixed: seed.IsFixed);
```

**What goes wrong.**

- A data row whose arguments hold a generated value, such as a new `Guid`. Its display name, and so its id, changes in every run, and two plans of the same commit differ. Give the row a fixed name, or use JSON models, whose `$name` is the name.
- A variant without a name. The model reader refuses it when the tests are discovered: `…: $name is missing.` Two variants of one method with the same name fail too: `…: $name is the name of …[…] too; a name is unique in the method.`

**Reference.** [A variant's identity and cases](../readme.md#a-variants-identity-and-cases), and [Execution](../readme.md#execution) for `Execution:Seed`.

## Comparing two runs

**The problem.** A run fails on a branch and passes on `main`. Before anyone reads the failure, they need to know whether the two runs ran the same tests with the same cases. Today a reader compares the first lines of the two `results.jsonl` files by hand, and only for runs that had a target.

**The concept.** Two plans compare test by test, by id. The comparison lists the tests that only one plan has, and the tests whose cases, categories or constraints differ. With the results of `results.jsonl` beside it, a test that changed is told apart from a test that only failed in one of the runs.

**Example.** The runtime already reads a `results.jsonl` back, with its planned tests, as `ResultsFileContent`: the comparison starts from that reader ([08, Replaying a run](08-reporting.md#replaying-a-run)). A sketch of the comparison of two plans:

<!-- sketch: Phase 4 -->
```csharp
// Runtime, next to ResultsFile (a proposal).
var before = RunPlan.Read(fileSystem, "main/plan.json");
var after = RunPlan.Read(fileSystem, "branch/plan.json");

foreach (var change in RunPlan.Compare(before, after))
{
    // "+ <id>" only in after, "- <id>" only in before, "~ <id>: cases Testiny 491 -> 492".
    Console.WriteLine(change);
}
```

**What goes wrong.**

- A run without a target has no `results.jsonl` to compare: `The results file … does not exist.`
- A run that crashed ends with a cut line. The reader skips it with a warning, `…, line …, was skipped: …`, and the comparison has one result fewer.
- Two runs with different profiles or filters. Their plans differ, and that is right: compare runs of the same settings.

**Reference.** [The dispatcher and `results.jsonl`](../readme.md#the-dispatcher-and-resultsjsonl), and [Replaying a run](08-reporting.md#replaying-a-run) in 08 Reporting.

## Try it

List the tests that a plan of the CLI suite's Schemas area would hold. It needs a build and nothing else:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --list-tests --treenode-filter "/**[Category=Area-Schemas]"
```

See today's planned tests: the first line of `results.jsonl` of a run with a target. It needs the local platform from the Aspire host and the CLI pool's passwords in the user secrets ([Configure](../../../../Platform/Cli.AutomationTests/automation-tests.md#configure)):

```bash
UITESTS_PROFILE=dev dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"
head -n 1 src/Platform/Cli.AutomationTests/src/bin/Debug/net10.0/TestResults/artifacts/<runId>/results.jsonl
```

## Where to go next

- [12 Step libraries and shared fixtures](12-step-libraries-and-shared-fixtures.md): Phase 5, the next phase of the roadmap.
- [14 Validating changes with tHolistic](14-validating-changes.md#stable-ids-and-seeds): why stable ids and seeds matter when a change is checked.
- [The roadmap](../tholistic-plan.md#roadmap), with each phase's "Done when".
