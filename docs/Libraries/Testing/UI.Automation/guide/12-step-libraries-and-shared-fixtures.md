# 12 Step libraries and shared fixtures

## What you will learn

How a business action that both suites take moves into a step class that both use. How a setup that tests only read is built once and shared by a key. Why the narration stays in the test, whatever the step classes and the fixtures do.

Phase 5 of the [roadmap](../tholistic-plan.md#roadmap) built both: the step class `OrganizationSteps`, through which both suites create their disposable projects, and the first shared fixture, `annotation-queries` of the CLI suite. Phase 6 added the journeys, a third suite that uses the step classes of both surfaces ([13 Journeys](13-journeys.md)).

## Business actions as step classes

**The problem.** The two suites take the same business actions. Before Phase 5 each suite created a disposable project its own way, with its own copy of the rule: the admin suite's `PlatformTest.CreateDisposableProjectAsync` on the organization overview, and the CLI suite's `CliTest.CreateDisposableProjectAsync` through `sform account points create`. The two copies had drifted apart. Both refused a pool user who is no Owner, but only the CLI suite's message added `(every P case of the catalogue is an Owner case)`. And the report's property `disposableProject` had two forms: the admin suite wrote `<organization>/<project>`, the CLI suite `<organization>.<project>`. A journey that needs the action in both surfaces ([13 Journeys](13-journeys.md)) cannot reference the two suites either.

**The concept.** A step class holds a business action of the Platform: what a user does, such as creating a project, in one place. It lives in `Automation.Shared/src/Steps`, which every suite references and which has no test engine. A step class of one surface lives in the shared project of that surface: `ConfigurationSteps` in `UI.Admin.Automation/src/Steps`, `ConfigurationExportSteps` in `Cli.Automation/src/Steps`, which the journeys use beside their suite. It works over the test's `TestScope` and an interface for the surface the test drives, and it returns what the test checks next. A step class is thin: one action per method, no narration, and no assertions of a case's steps.

`OrganizationSteps` is the first. Its `CreateDisposableProjectAsync` checks the role, lets the surface create the project, and then names the project in the report and in the placeholders. The surface is an `IProjectCreator`: `OverviewProjectCreator` in the page objects of `UI.Admin.Automation` (`Pages/`), which the journeys use too, and in the CLI suite `SformProjectCreator`, a class nested in `CliTest`, because it needs the test's terminal and home. The caller gives the name, because each suite has its generator and its prefix, which its purge knows. The property `disposableProject` has one form now, the key `<organization>.<project>`, which a person copies from the report into `sform … -p <key>`. Both helpers keep their signatures, so no test changed.

The steps on the AuthKit hosted page came first. Both suites sign their pool users in there, the admin suite from its `/login` and the CLI suite from the device page of `sform`, and both call `AuthKitHostedPage`.

**Example.** The step, `OrganizationSteps.CreateDisposableProjectAsync`:

<!-- excerpt: src/Platform/Automation.Shared/src/Steps/OrganizationSteps.cs#OrganizationSteps.CreateDisposableProjectAsync -->
```csharp
public async Task<DisposableProject> CreateDisposableProjectAsync(string name, CancellationToken cancellationToken = default)
{
    ArgumentException.ThrowIfNullOrWhiteSpace(name);

    if (!scope.User.HasRole(PlatformRoles.Owner))
    {
        throw new InvalidOperationException(
            $"A disposable project needs an Owner of Target:Organization '{target.Organization}', and {scope.User} is none; mark the test [UserRole(Role.Owner)].");
    }

    await projects.CreateProjectAsync(target.Organization, name, cancellationToken);

    var project = new DisposableProject(target.Organization, name);
    scope.Properties[DisposableProjectProperty] = project.Key;
    scope.Placeholders.Set(DisposableProjectPlaceholder, name);
    return project;
}
```

The surface it takes, `IProjectCreator`:

<!-- excerpt: src/Platform/Automation.Shared/src/Steps/IProjectCreator.cs#IProjectCreator -->
```csharp
public interface IProjectCreator
{
    // Returns when the project can be used; throws when the surface did not create it.
    Task CreateProjectAsync(string organization, string project, CancellationToken cancellationToken);
}
```

The CLI suite's helper over the step, `CliTest.CreateDisposableProjectAsync`. The admin suite's is in [05, A disposable project for destructive tests](05-test-data.md#a-disposable-project-for-destructive-tests):

<!-- excerpt: src/Platform/Cli.AutomationTests/src/CliTest.Projects.cs#CliTest.CreateDisposableProjectAsync -->
```csharp
protected async Task<string> CreateDisposableProjectAsync(bool actInIt = true)
{
    var organization = new OrganizationSteps(Scope, Target, new SformProjectCreator(this));
    var project = await organization.CreateDisposableProjectAsync(CliData.ProjectName());
    DeleteDisposableTargetAtCleanup(project.Key);
    ownProjects.Add(project.Key);
    if (actInIt)
    {
        UseProject(project.Key);
    }

    return project.Key;
}
```

The shared steps on the hosted page, `AuthKitHostedPage.EnterCredentialsAsync`:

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

**What goes wrong.**

- A test whose pool user is no Owner fails before anything is created, with one message in every suite: `A disposable project needs an Owner of Target:Organization '…', and … is none; mark the test [UserRole(Role.Owner)].`
- A step class that narrates. `StepClassTests`, a check of the admin suite's category `Checks`, reads the step classes of `Automation.Shared`, `UI.Admin.Automation`, `Cli.Automation` and the three suites: every type in a folder named `Steps`, and every type whose name ends in `Steps`, also a nested one. A call of `Step` or `StepAsync` there, with or without a receiver, fails it: `<file>:<line>: <class> calls <method>(…). A step class never narrates: the test calls Step(n, "…") with the number of the step in its own case, and then the step class.` A comment, a string and a `nameof` do not count. The check reads the syntax only, so it does not see a call through a delegate.
- A recording that shows a shared step as it was before a change. The recording selector follows the calls from each test into `Automation.Shared`, through the helpers, the base classes and the interfaces, and selects each test that reaches a changed declaration. A change of `OrganizationSteps.cs` selects the 54 tests that call the admin suite's helper, and no other. That is more than `Record-Tests.ps1` records at once (`-MaxTests`, 25), and no test method changed, so `-DirectOnly` selects none of them. The pull request records a few of them with `-Selection Cases`, and `Platform.UI.Admin.Recordings.yml` with the selection `changed` records the rest after the merge. Until then the freshness check warns about them in its shared warning ([09 Recordings](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1)). A shared project that the admin tests start to use joins this list, and `SourceGraphTests` checks that the workflow `Platform.UI.Admin.Recordings-check` runs for each folder of it:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Narration/RecordingSelector.cs#RecordingSelector.SourceFolders -->
```csharp
public static readonly IReadOnlyList<string> SourceFolders = [ProjectFolder, "src/Platform/UI.Admin.Automation/src", "src/Platform/Automation.Shared/src"];
```

**Reference.** The rows "`[Steps]` and `[Step]`" in [Mapping](../tholistic-plan.md#mapping) and [Where the code goes](../tholistic-plan.md#where-the-code-goes) of the plan; [Steps](../readme.md#steps) and [The Platform's shared code](../readme.md#the-platforms-shared-code) in the reference.

## Fixtures shared by key

**The problem.** Some tests only read a setup: a view with seeded annotations, or a project with a given set of schemas. When each such test builds the setup again, that costs time and leases, and every copy stays in the target, because the data is kept ([05 Test data](05-test-data.md#data-is-kept)). Before Phase 5 the five query cases of `sform story`, 251 to 255, each created the annotations they query: 29 in all, with five leases of an Editor. One setup built once per run and shared is faster, as long as no test changes it.

**The concept.** TUnit shares one object between test classes by a key: `[ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]`. Every class that names the same key gets the same instance. TUnit initializes it once, through `IAsyncInitializer.InitializeAsync`, before the first test that reads it. The base class `SharedFixture` of `Runtime.TUnit` builds the Platform's fixtures on it, with these rules:

- A fixture shared by key is read-only. A test that changes what it reads takes a [disposable project](05-test-data.md#a-disposable-project-for-destructive-tests) instead.
- The key names the setup, not the class that uses it, so two areas can share one setup.
- A test class takes a fixture through a `required` property with the attribute, never through its constructor. A class argument changes the ids of the class's tests, and a test whose argument cannot be made is missing from `results.jsonl`.
- A class that takes a fixture holds only tests that read it, because every test of the class waits for the set-up and fails with it. No check sees this rule: whether a test reads a property through a helper is not visible in its attributes. So the five query cases have a class of their own, `AnnotationQueryTests`, next to `AnnotationListTests` in one sub-folder.
- A fixture is no attempt of a test. Its `SetUpAsync` runs in a scope of its own (`AutomationSession.SetUpSharedAsync`), with a leased pool user (`RequiredUser`) and without a page. The scope is neither recorded nor reported. Its files are in `<run>/<fixture class>/<key>/`, its names come from `scope.Data`, which `Execution:Seed` repeats, and it ends before the tests, so no lease is held while they run.
- When the set-up fails, every test that reads the fixture fails with one `SharedFixtureException`, and no retry sets it up again. When no pool user or browser was there for it, each of these tests is `Blocked` instead of `Failed`.
- `SetUpLimit` bounds the set-up, 5 minutes by default; `Users:LeaseTimeoutSeconds` bounds the wait for the user. While a set-up runs, each test that waits for it holds one of the places of `Execution:MaxParallelTests`, so a set-up should be short.
- Without a session (no target, a replay) the set-up does not run, and the tests skip themselves with their usual reason.

The recording of a test that reads a fixture starts with step 1: the set-up is in no test's recording.

**Example.** The first fixture, `annotation-queries` of the CLI suite: one view of `Target:Project` with the 16 annotations that cases 251 to 255 read, created once per run by an Editor:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Fixtures/AnnotationQueriesFixture.cs#AnnotationQueriesFixture -->
```csharp
public sealed class AnnotationQueriesFixture : SharedFixture
{
    public const string SharedKey = "annotation-queries";

    private string? view;
    private QueryAnnotations? annotations;

    public string View => view ?? throw NotSetUp();

    public QueryAnnotations Annotations => annotations ?? throw NotSetUp();

    protected override UserRequirement RequiredUser => CliFeatures.WithoutFeatureUsers(PlatformRoles.Editing);

    // 1. The names of the view and the annotations, from a CliData over the scope's data and the run's id, without a
    //    PlaceholderMap: the tests register the names in their own scopes (AnnotationQueryTests.ReadQueries).
    // 2. A working directory, removed at the end, and a runner over the scope.
    // 3. The user's home of the run, signed in through the device code also when it is signed in already: sform account
    //    then checks the session, and signs in again when it is no longer valid.
    // 4. sform story set <key> -p <Target:Project> -v <view> for each key, ancestors first; each must succeed.
    protected override async Task SetUpAsync(TestScope scope, CancellationToken cancellationToken)
    {
        var session = scope.Session;
        var target = session.Settings.Bind<CliTarget>(PlatformTargetSettings.Section);
        var data = new CliData(scope.Data, session.RunId);
        var name = data.ViewName();
        var queries = QueryAnnotations.Create(data);

        var workingDirectory = SformHomes.NewWorkingDirectory(session, SharedKey);
        try
        {
            var runner = new SformRunner(SformRunnerOptions.For(scope, target.BaseUrl, workingDirectory, cancellationToken));
            var home = SformHomes.ForUser(session, scope.User);
            home.ResetDefaults();

            var signIn = await new DeviceCodeSignIn(runner, scope, target.AuthKitOrganizationId).SignInAsync(scope.User, home, cancellationToken: cancellationToken);
            if (!signIn.IsSignedIn)
            {
                throw signIn.Result.Fail("did not sign the pool user in");
            }

            foreach (var key in queries.Keys)
            {
                (await runner.RunAsync(["story", "set", key, "-p", target.ProjectKey, "-v", name], new SformRunOptions { Home = home })).ShouldSucceed();
            }
        }
        finally
        {
            SformHomes.RemoveDirectory(workingDirectory, session.FileSystem);
        }

        view = name;
        annotations = queries;
    }

    private InvalidOperationException NotSetUp()
    {
        return new InvalidOperationException($"The shared fixture '{Key}' ({nameof(AnnotationQueriesFixture)}) was not set up: it has no view yet.");
    }
}
```

The test class takes it through its property, `AnnotationQueryTests.Queries`:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Annotations/AnnotationQueryTests.cs#AnnotationQueryTests.Queries -->
```csharp
[ClassDataSource<AnnotationQueriesFixture>(Shared = SharedType.Keyed, Key = AnnotationQueriesFixture.SharedKey)]
public required AnnotationQueriesFixture Queries { get; init; }
```

Each test reads the view through the class's helper `ReadQueries()`. It acts in the shared view and registers the generated names as the test's placeholders, such as `<queries-view>` and `<other-context>`, so the output model of each run, `output.json`, names them the same. The names and the keys are in `QueryAnnotations`, without any I/O, so the self tests check them without a target: 16 different keys, each after its ancestors, and per case the keys that its query must return.

**What goes wrong.**

- A test that writes to a shared setup. Every other test of the key sees the change, in an order that differs from run to run, so the failure shows in another test than the one that caused it, and only in some runs.
- A set-up that fails. Every test that reads the fixture fails with one message, which names the key, the class, the target, the reason and the fixture's files, for example `The shared fixture 'annotation-queries' (AnnotationQueriesFixture) was not set up on http://localhost:7071/api: SformAssertionException: … . Every test that reads it fails with this message, and a retry does not set it up again. Its sform-1.txt, sform-2.txt are in <run>/…/annotation-queries.` A set-up past its limit has the reason `TimeoutException: the set-up did not end within 300 s`. The reason and the target are redacted, also of the secrets that the set-up's own runs registered.
- A fixture taken through the constructor, or a property of a fixture type without the keyed attribute. `SharedFixtureRules.Check` refuses both, in each suite's checks without a target (`SharedFixtureTests` in the admin suite's `Checks`, `SharedFixtureSelfTests` in the CLI suite's `SelfTest`): `<class>: its constructor has parameters. A class argument changes the ids of the class's tests, and a test whose argument cannot be made is missing from results.jsonl. …`, and `<class>.<property>: a shared fixture needs [ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]; without it each test sets the fixture up again, or never.`
- A fixture without a key: `The shared fixture <type> has no key: take it with [ClassDataSource<…>(Shared = SharedType.Keyed, Key = "…")], so the tests that name one key share one set-up.`
- A member read when nothing was set up: `The shared fixture 'annotation-queries' (AnnotationQueriesFixture) was not set up: it has no view yet.`
- A fixture whose tests are all skipped in their `[Before(Test)]` hook is still set up. Today only a recording run whose `Recording:Tests` names other tests skips them there.
- A setup of the target that is not there. The target check refuses a target that lacks its organization, project or view before any test runs, for example `Target:View '…' was not found in …: the project's views are …` ([02 A first test](02-first-test.md#the-target-check)). A fixture creates what its tests read, so it needs only what the target check checks.

**Reference.** [Shared fixtures](../readme.md#shared-fixtures) in the reference; the CLI suite's [Shared fixtures](../../../../Platform/Cli.AutomationTests/automation-tests.md#shared-fixtures); the rows "Fixtures shared by label" (the prototype's name for what this chapter calls fixtures shared by key; a label in [10](10-scenario-models.md#the-model-file-and-its-descriptors) is a category of a variant) and "`IAsyncLifetime`" in [Mapping](../tholistic-plan.md#mapping); and the data rules of the suites: [the admin UI's](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#data-rules).

## Keeping the narration in the test

**The problem.** A step class hides what a test does. A test that calls `CreateDisposableProjectAsync` and then an export reads like a script whose steps are in another file. The narration checks read the test's own method: its `Step(n, "…")` calls, with numbers they can read. If a step class narrated, the checks would not see the steps, and the captions of a recording would come from a file that the case does not name.

**The concept.** A step class never calls `Step`. The test keeps one `Step(n, "…")` per step of its case, in the case's order, with literal or constant numbers, and calls the step classes after it. So the test still shows its case, step by step, and the narration checks and the recording work as before ([09 Recordings](09-recordings.md#narration-and-its-checks)). `StepClassTests` checks the first rule ([Business actions as step classes](#business-actions-as-step-classes)). A test whose case creates its project in a step narrates that step and then calls the helper; the other tests of a disposable project call it as their arrangement, before `Step(1, …)`. A fixture's set-up is no step of a case either: it narrates nothing, and the test that reads it narrates all of its case.

This holds for a shared action of several steps too. Its step class has one method per step, and the test narrates each step before it calls that method. Why not one method that narrates all its steps from a first number the test gives it, such as `Step(first++, "…")`? The checks read only the test's own method, and its numbers only when they are literals or constants. A counter inside the method would also tie the steps of every case that uses it to the order of the method's code. Swap two steps there, and each case's expected results move to other code, with nothing to say so ([03, Steps and `Because`](03-browser-tests.md#steps-and-because)).

**Example.** Case 252 reads the shared view and narrates its two steps, `AnnotationQueryTests.Story_Usages_Combined`:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Annotations/AnnotationQueryTests.cs#AnnotationQueryTests.Story_Usages_Combined -->
```csharp
[Test]
[TestCase(252)]
[UserRole(Role.Reader)]
[Covers("story", "-u", "--usages")]
public async Task Story_Usages_Combined()
{
    var annotations = ReadQueries();

    await Step(1, "Run sform story -s with the subject's name -u");
    var bySubject = (await Sform(InProject("story", "-s", annotations.SubjectName, "-u"))).ShouldSucceed();
    await Assert.That(AnnotationOutput.Section(bySubject, "Subjects")).IsEquivalentTo(new[] { annotations.Subject });
    await Assert.That(AnnotationOutput.Section(bySubject, "Usages")).IsEquivalentTo(new[] { annotations.Usage });

    await Step(2, "Run sform story -r with the responsibility's name --usages");
    var byResponsibility = (await Sform(InProject("story", "-r", annotations.ResponsibilityName, "--usages"))).ShouldSucceed();
    await Assert.That(AnnotationOutput.Section(byResponsibility, "Responsibilities")).IsEquivalentTo(new[] { annotations.Responsibility });
    await Assert.That(AnnotationOutput.Section(byResponsibility, "Usages")).IsEquivalentTo(new[] { annotations.Usage });
}
```

**What goes wrong.**

- A step number passed in from a step class. The check cannot read it: `…: Step(…, "…") has a number the check cannot read; give it as a literal or a constant.`
- Steps that no longer follow the case, for example after a step class took over two of them: `…: the steps are …; case … has … steps, so they are ….`
- A `Step` or `StepAsync` in a step class: `StepClassTests` names its file and line, as in [Business actions as step classes](#business-actions-as-step-classes).

**Reference.** [Steps](../readme.md#steps) in the reference, [Narrate a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#narrate-a-test) in the admin suite, and the risk "Step libraries hide what a test does" in [Risks](../tholistic-plan.md#risks).

## Try it

Run the admin suite's checks of the step classes and of the fixtures' rules. They need no target and no secret:

```bash
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/*/*/StepClassTests/*"
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/*/*/SharedFixtureTests/*"
```

Run the CLI suite's self tests of the fixture: the rules, and the annotations with the keys that each query case must find. They need nothing either:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/SharedFixtureSelfTests/*"
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/QueryAnnotationsSelfTests/*"
```

Run the unit tests of `OrganizationSteps`, with a fake surface, and the integration tests of `SharedFixture` in TUnit's own engine. Each integration test starts the same executable again as a child process, with sample fixtures and a target that nothing contacts:

```bash
dotnet test --project src/Platform/Automation.Shared/test --filter-class "*OrganizationStepsTests"
dotnet test --project src/Libraries/Testing/UI.Automation.Runtime.TUnit/testint
```

Run the CLI suite's self tests of the device page, which call the shared `AuthKitHostedPage` steps on a stand-in of AuthKit's pages. They need no target and no secret, only Playwright's Chromium; without it they are skipped with the install command:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/DevicePageSelfTests/*"
```

Run the admin suite's narration checks, which read each test's `Step(n, "…")` calls. They need nothing:

```bash
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Narration]"
```

## Where to go next

- [13 Journeys](13-journeys.md): Phase 6, the scenarios across the surfaces that the step classes make possible.
- [14 Validating changes with tHolistic](14-validating-changes.md#narration-links-a-case-to-its-test): why the narration links a case to its test.
- [The roadmap](../tholistic-plan.md#roadmap), with each phase's "Done when".
