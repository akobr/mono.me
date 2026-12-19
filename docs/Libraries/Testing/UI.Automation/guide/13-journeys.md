# 13 Journeys

## What you will learn

What a journey is: one scenario whose steps cross the admin UI, `sform` and the API. Which code has to move before the first journey can be written, and how journeys are kept from taking the sessions and users that the other suites need.

**Not built yet.** Phase 6 of the [roadmap](../tholistic-plan.md#roadmap) builds the journeys, on the step classes of Phase 5 ([12 Step libraries and shared fixtures](12-step-libraries-and-shared-fixtures.md)). Its code does not exist, so this page shows it as sketches: they are not compiled, and their names are proposals. The code that the phase moves or copies is shown by excerpts. When Phase 6 is done, its sketches become excerpts.

## A scenario across the admin UI, sform and the API

**The problem.** Each suite tests one surface. A value that one surface writes and another reads is tested by neither: the admin suite checks that the admin UI saves a configuration, the CLI suite checks that `sform story config export` exports one, and the seam between the two is left untested. A user who sets a value in the admin UI and deploys with the exported configuration meets that seam every day.

**The concept.** A journey is a test whose steps cross surfaces in one scenario: a step in the admin UI, a step with `sform`, a check through the API. Journeys are the tests of a new suite under `src/Platform/`, so they run apart from the other two. A journey is a test like any other:

- it links its case with `[TestCase(id)]` and narrates it with `Step(n, "…")` per step;
- it acts through the step classes of Phase 5, and keeps no business action of its own;
- it follows the suites' users and data rules ([05 Test data](05-test-data.md)): a pool user with a role, generated names, the data kept.

**Example.** A sketch of a journey, a value set in the admin UI that `sform` exports:

<!-- sketch: Phase 6 -->
```csharp
// The journey suite (a proposal): JourneyTest gives a page, the sform runner and the step classes.
[Area(Area.Configurations)]
public sealed class ConfigurationJourneyTests : JourneyTest
{
    [Test]
    [TestCase(1234)]
    [UserRole(Role.Editor)]
    public async Task Configuration_SetInTheAdminUi_IsExportedBySform()
    {
        var key = Data.ResponsibilityKey();

        await Step(1, "Set the value on the configuration page");
        await Configurations.SetValueAsync(key, "timeout", "30");

        await Step(2, "Export the configuration with sform");
        var export = (await Sform(InProject("story", "config", "export", key))).ShouldSucceed();

        await Step(3, "Read the value through the API");
        await Assert.That(await Api.ReadValueAsync(key, "timeout")).IsEqualTo("30");
        await Assert.That(export.Output).Contains("30");
    }
}
```

**What goes wrong.**

- A journey that checks what a suite checks already. A journey costs a browser, a run of `sform` and more time than either. It tests a seam, and leaves each surface's own behaviour to its suite.
- A journey that takes a business action of its own. It is then a third copy of the action, which the step classes of Phase 5 were made to avoid.

**Reference.** Phase 6 in the [roadmap](../tholistic-plan.md#roadmap), and the journey suite in [Where the code goes](../tholistic-plan.md#where-the-code-goes).

## The shared page objects and runner

**The problem.** A journey needs the admin suite's page objects (`Pages/`) and the CLI suite's runner of `sform` (`Running/`). Both live inside their suites. A journey suite that referenced the two suites would depend on two test projects, each an executable with its own setup (`[assembly: UiAutomationSetup<T>]`), its own settings files and its own user secrets.

**The concept.** Before the first journey, the page objects and the runner move into a shared project: `Automation.Shared`, or a new project beside it. Each of the three suites references the shared project, and no suite references another:

```mermaid
flowchart LR
    Admin["UI.Admin.AutomationTests"] --> Shared["Automation.Shared<br/>step classes, page objects, the sform runner"]
    Cli["Cli.AutomationTests"] --> Shared
    Journeys["The journey suite, new"] --> Shared
    Shared --> Runtime["UI.Automation.Runtime"]
```

What moves has to work outside the assembly it came from. The runner finds `sform` by a path that MSBuild records in the test assembly when it builds the CLI suite (the target `RecordSformPath` of its project file), and it reads that path from its own assembly:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Running/SformLocator.cs#SformLocator.RecordedPath -->
```csharp
public static string? RecordedPath { get; } = typeof(SformLocator).Assembly
    .GetCustomAttributes<AssemblyMetadataAttribute>()
    .FirstOrDefault(attribute => attribute.Key == MetadataKey)?.Value;
```

Moved into a shared library, `typeof(SformLocator).Assembly` is that library, which records nothing. So the move takes the recording of the path with it, or each suite hands its own path to the runner.

**What goes wrong.**

- The runner moved without the path. The CLI suite's setup checks the path with the settings, so every test fails at once ([16 Troubleshooting](16-troubleshooting.md#every-test-fails-at-once)) with `The path of sform is unknown: the test assembly records none (build the tests with dotnet build, which builds src/Platform/Cli/src too), and Cli:Path is not set.`
- A recorded path with no build behind it, for example after the CLI's output was cleaned: `sform is not built at '…'; build the tests (dotnet build src/Platform/Cli.AutomationTests/src), which builds src/Platform/Cli/src too, or set Cli:Path.`
- The recordings of the moved code. The recording selector diffs only the admin suite's folder, as [12](12-step-libraries-and-shared-fixtures.md#business-actions-as-step-classes) shows; after the move it diffs the shared project too.

**Reference.** [Running sform](../../../../Platform/Cli.AutomationTests/automation-tests.md#running-sform) in the CLI suite, [Write a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#write-a-test) in the admin suite, and [Running a command line](04-tests-without-a-browser.md#running-a-command-line) in 04 Tests without a browser.

## Limits on sessions

**The problem.** A journey holds a browser for its whole scenario and runs `sform` beside it. On BrowserStack each journey is a session for longer than a test of the admin suite. Run together with the admin suite's tests, journeys would hold sessions and pool users that other tests wait for, and their starts would time out.

**The concept.** Journeys run as a suite of their own, and a run picks them by a category. Within their suite they have a limit of their own: TUnit's `[ParallelLimiter<T>]`, where `T` is an `IParallelLimit` whose `Limit` comes from the settings. The runtime's `[BrowserStackSessionLimit]` sets a limit the same way ([06 Selecting and shaping runs](06-selecting-and-shaping-runs.md#parallel-limits)). Its limit:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/BrowserStackSessionLimitAttribute.cs#BrowserStackSessionLimitAttribute.SessionLimit -->
```csharp
private sealed class SessionLimit : IParallelLimit
{
    public static readonly SessionLimit Instance = new();

    public int Limit => Math.Max(1, UiAutomationSession.LoadedSettings?.BrowserStack.MaxParallelSessions ?? 1);
}
```

**Example.** A sketch of the journeys' own limit and category:

<!-- sketch: Phase 6 -->
```csharp
// The journey suite (a proposal): at most Journeys:MaxParallel journeys at once, one by default.
public sealed class JourneyLimit : IParallelLimit
{
    public int Limit => Math.Max(1, UiAutomationSession.LoadedSettings?.Bind<JourneySettings>("Journeys").MaxParallel ?? 1);
}

[ParallelLimiter<JourneyLimit>]
[Category("Journey")]
public abstract class JourneyTest : UiTest
{
}
```

**What goes wrong.** A journey that waits too long for its user or its browser is Blocked, not failed ([16 Troubleshooting](16-troubleshooting.md#blocked-tests)):

- `No free user with … within … s; the pool has …, … leased.`: the pool is smaller than the journeys and the other tests that run at once.
- `No BrowserStack browser was available before ….`: the sessions of the account are taken.

**Reference.** [BrowserStack](../readme.md#browserstack) and [Attributes and filters](../readme.md#attributes-and-filters) in the reference, and the risk "Journeys are slow and use more BrowserStack sessions" in [Risks](../tholistic-plan.md#risks).

## Try it

No journey exists yet. A journey combines what the two suites' Elementary sets do on their own. Run both against the local platform: they need the Aspire host running, and the pool passwords of each suite in its user secrets ([the admin UI's Configure](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#configure), [the CLI's Configure](../../../../Platform/Cli.AutomationTests/automation-tests.md#configure)):

```bash
UITESTS_PROFILE=dev dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"
UITESTS_PROFILE=dev dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"
```

## Where to go next

- [14 Validating changes with tHolistic](14-validating-changes.md): what the suites, and later the journeys, prove about a change.
- [15 Extending the platform](15-extending-the-platform.md): the providers a suite plugs in, such as a sign-in flow.
- [The roadmap](../tholistic-plan.md#roadmap), with each phase's "Done when".
