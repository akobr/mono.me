# 12 Step libraries and shared fixtures

## What you will learn

How a business action that both suites take moves into a step class that both use. How a setup that tests only read is built once and shared by a key. Why the narration stays in the test, whatever the step classes do.

**Not built yet.** Phase 5 of the [roadmap](../tholistic-plan.md#roadmap) builds the step libraries and the keyed fixtures. Its code does not exist, so this page shows it as sketches: they are not compiled, and their names are proposals. The steps that both suites share today are shown by excerpts. When Phase 5 is done, its sketches become excerpts.

## Business actions as step classes

**The problem.** The two suites take the same business actions, each in its own code. Each creates a disposable project its own way: the admin suite's `PlatformTest.CreateDisposableProjectAsync` on the organization overview, and the CLI suite's `CliTest.CreateDisposableProjectAsync` through `sform account points create`. Both check the role of the pool user first, and both write the property `disposableProject` into the report. Two copies of one rule drift apart, and a journey that needs the action in both surfaces ([13 Journeys](13-journeys.md)) cannot reference the two suites.

**The concept.** A step class holds a business action of the Platform: what a user does, such as creating a project, in one place. It lives in `Automation.Shared`, which both suites reference already. It works over the test's `TestScope` and the surface the test drives: the page objects of the admin UI, or the `sform` runner. It returns what the test checks next. A step class is thin: one action per method, no narration, and no assertions of a case's steps.

The steps on the AuthKit hosted page are the precedent. Both suites sign their pool users in there, the admin suite from its `/login` and the CLI suite from the device page of `sform`, and both call `AuthKitHostedPage`.

**Example.** The shared steps on the hosted page, `AuthKitHostedPage.EnterCredentialsAsync`:

<!-- excerpt: src/Platform/Automation.Shared/src/Access/AuthKitHostedPage.cs#AuthKitHostedPage.EnterCredentialsAsync -->
```csharp
public static async Task EnterCredentialsAsync(IPage page, string email, string password)
{
    ArgumentNullException.ThrowIfNull(page);
    ArgumentException.ThrowIfNullOrEmpty(email);
    ArgumentException.ThrowIfNullOrEmpty(password);

    await TypeAsync(page.GetByRole(AriaRole.Textbox, new() { Name = "Email" }), email);
    await page.GetByRole(AriaRole.Button, new() { NameRegex = ContinueButton }).ClickAsync();
    await TypeAsync(page.GetByLabel("Password", new() { Exact = true }), password);
    await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
}
```

A sketch of a step class for the disposable project. The rule and the report's property are in one place; how the project is created stays with the surface:

<!-- sketch: Phase 5 -->
```csharp
// Automation.Shared: the steps of an organization (a proposal).
public sealed class OrganizationSteps(TestScope scope, PlatformTargetSettings target)
{
    // A new project for a test that changes project-wide state. The project stays in the organization (the data rules).
    public async Task<string> CreateDisposableProjectAsync(IProjectCreator surface, CancellationToken cancellationToken = default)
    {
        if (!scope.User.HasRole(PlatformRoles.Owner))
        {
            throw new InvalidOperationException(
                $"A disposable project needs an Owner of Target:Organization '{target.Organization}', and {scope.User} is none; mark the test [UserRole(Role.Owner)].");
        }

        // The admin UI's organization overview, or sform account points create.
        var project = await surface.CreateProjectAsync(target.Organization, cancellationToken);
        scope.Properties["disposableProject"] = project;
        return project;
    }
}
```

**What goes wrong.**

- The two copies of the rule have drifted already. Both throw `A disposable project needs an Owner of Target:Organization '…', and … is none; mark the test [UserRole(Role.Owner)]`, and only the CLI suite's adds `(every P case of the catalogue is an Owner case)`. And the property `disposableProject` has two forms: the admin suite writes `<organization>/<project>`, the CLI suite `<organization>.<project>`, as `sform -p` takes it.
- A recording that shows a shared step as it was before a change. The recording selector compares the declarations of every folder whose code runs in the admin tests, `Automation.Shared` among them, and selects each test that reaches a changed one, also through a helper or a base class. The freshness check warns about such a test when a step it reaches was different at the commit of its newest recording ([09 Recordings](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1)). A shared project that the admin tests start to use joins this list, and `SourceGraphTests` checks that the workflow `Platform.UI.Admin.Recordings-check` runs for each folder of it:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Narration/RecordingSelector.cs#RecordingSelector.SourceFolders -->
```csharp
public static readonly IReadOnlyList<string> SourceFolders = [ProjectFolder, "src/Platform/Automation.Shared/src"];
```

**Reference.** The rows "`[Steps]` and `[Step]`" in [Mapping](../tholistic-plan.md#mapping) and [Where the code goes](../tholistic-plan.md#where-the-code-goes) of the plan; [Steps](../readme.md#steps) in the reference.

## Fixtures shared by key

**The problem.** Some tests only read a setup: a project with a given set of schemas, or a view with seeded annotations. Today each such test builds the setup again. That costs time, and every copy stays in the target, because the data is kept ([05 Test data](05-test-data.md#data-is-kept)). One setup built once per run and shared would be faster, as long as no test changes it.

**The concept.** TUnit shares one object between test classes by a key: `[ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]`. Every class with the same key gets the same instance. TUnit initializes it once, through `IAsyncInitializer.InitializeAsync`, and disposes it through `IAsyncDisposable` when its tests are done. Phase 5 adds the Platform's fixtures on top, with three rules:

- A fixture shared by key is read-only. A test that changes what it reads takes a [disposable project](05-test-data.md#a-disposable-project-for-destructive-tests) instead.
- The key names the setup, not the class that uses it, so two areas can share one setup.
- A fixture is no attempt of a test: it has no `TestScope`, no leased user and no artifacts of its own. How it signs in, and where its failure shows, is for Phase 5 to decide.

**Example.** A sketch of a read-only fixture and of a class that shares it:

<!-- sketch: Phase 5 -->
```csharp
// Automation.Shared: a project with schemas that the tests of the key only read (a proposal).
public sealed class SchemaCatalogFixture : IAsyncInitializer, IAsyncDisposable
{
    public string Project { get; private set; } = string.Empty;

    // Once per key and run.
    public async Task InitializeAsync()
    {
        Project = await SchemaCatalog.CreateAsync(UiAutomationSession.Settings);
    }

    // The data is kept, so there is nothing to delete.
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

[ClassDataSource<SchemaCatalogFixture>(Shared = SharedType.Keyed, Key = "schemas-read-only")]
public sealed class SchemaReadTests(SchemaCatalogFixture schemas) : CliTest
{
    // The tests read schemas.Project and never write to it.
}
```

**What goes wrong.**

- A test that writes to a shared setup. Every other test of the key sees the change, in an order that differs from run to run, so the failure shows in another test than the one that caused it, and only in some runs.
- A setup that is not there. Today the run's one shared read-only setup is the target itself, and the target check refuses a target that lacks it before any test runs, for example `Target:View '…' was not found in …: the project's views are …` ([02 A first test](02-first-test.md#the-target-check)). A fixture's own check belongs in its `InitializeAsync`, with a message as clear.

**Reference.** The rows "Fixtures shared by label" (the prototype's name for what this chapter calls fixtures shared by key; a label in [10](10-scenario-models.md#the-model-file-and-its-descriptors) is a category of a variant) and "`IAsyncLifetime`" in [Mapping](../tholistic-plan.md#mapping), and the data rules of the suites: [the admin UI's](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#data-rules).

## Keeping the narration in the test

**The problem.** A step class hides what a test does. A test that calls `CreateDisposableProjectAsync` and then an export reads like a script whose steps are in another file. The narration checks read the test's own method: its `Step(n, "…")` calls, with numbers they can read. If a step class narrated, the checks would not see the steps, and the captions of a recording would come from a file that the case does not name.

**The concept.** A step class never calls `Step`. The test keeps one `Step(n, "…")` per step of its case, in the case's order, with literal or constant numbers, and calls the step classes after it. So the test still shows its case, step by step, and the narration checks and the recording work as before ([09 Recordings](09-recordings.md#narration-and-its-checks)).

This holds for a shared action of several steps too. Its step class has one method per step, and the test narrates each step before it calls that method. Why not one method that narrates all its steps from a first number the test gives it, such as `Step(first++, "…")`? The checks read only the test's own method, and its numbers only when they are literals or constants. A counter inside the method would also tie the steps of every case that uses it to the order of the method's code. Swap two steps there, and each case's expected results move to other code, with nothing to say so ([03, Steps and `Because`](03-browser-tests.md#steps-and-because)).

**Example.** A sketch of a test that narrates its case and calls the shared steps:

<!-- sketch: Phase 5 -->
```csharp
[Test]
[TestCase(1234)]
[UserRole(Role.Owner)]
[DisposableProject]
public async Task Project_Export_HasItsSchemas()
{
    await Step(1, "Create a project");
    var project = await Organization.CreateDisposableProjectAsync(Projects);

    await Step(2, "Export the project");
    var export = await Exports.ExportProjectAsync(project);

    await Step(3, "Read the schemas of the export");
    await Assert.That(export.Schemas).IsNotEmpty();
}
```

**What goes wrong.**

- A step number passed in from a step class. The check cannot read it: `…: Step(…, "…") has a number the check cannot read; give it as a literal or a constant.`
- Steps that no longer follow the case, for example after a step class took over two of them: `…: the steps are …; case … has … steps, so they are ….`

**Reference.** [Steps](../readme.md#steps) in the reference, [Narrate a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#narrate-a-test) in the admin suite, and the risk "Step libraries hide what a test does" in [Risks](../tholistic-plan.md#risks).

## Try it

Run the CLI suite's self tests of the device page, which call the shared `AuthKitHostedPage` steps on a stand-in of AuthKit's pages. They need no target and no secret, only Playwright's Chromium; without it they are skipped with the install command:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/DevicePageSelfTests/*"
```

Run the admin suite's narration checks, which read each test's `Step(n, "…")` calls. They need nothing:

```bash
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Narration]"
```

## Where to go next

- [13 Journeys](13-journeys.md): Phase 6, the scenarios that the step classes make possible.
- [14 Validating changes with tHolistic](14-validating-changes.md#narration-links-a-case-to-its-test): why the narration links a case to its test.
- [The roadmap](../tholistic-plan.md#roadmap), with each phase's "Done when".
