# 01 Overview

## What you will learn

What tHolistic is, which packages it is made of, and which of them a suite references. How a run works: one session per run, one scope per attempt of a test, and the TUnit adapter between the engine and the runtime. What a suite writes itself, and what evidence a run leaves behind.

## tHolistic and its packages

**The problem.** The Platform's suites test a deployed product from the outside: the admin UI in a browser, `sform` on a command line, and journeys across both and the API. All need the same machinery: settings, users, data, browsers, artifacts, reporting and recordings. Written into each suite, that machinery would drift apart, and a fix in one suite would not reach the others.

**The concept.** tHolistic is the name of the testing platform, not a package. Its code is the seven `42.Testing.UI.Automation.*` packages in `src/Libraries/Testing/`:

- `Abstractions` holds the contracts and the records of a run.
- `Runtime` does the work and knows no test engine.
- `Runtime.TUnit` adapts the runtime to TUnit.
- The other four are providers behind the contracts: test management in Testiny (`Reporting.Testiny`) or in the repository (`Reporting.Repository`), a recording store in Azure Blob (`Storage.AzureBlob`), and the QA review of recordings with Claude (`Review.Anthropic`).

A suite references the TUnit adapter and the providers it registers, and no other package of the platform.

**Example.** The project references of the admin suite, from `src/Platform/UI.Admin.AutomationTests/src/UI.Admin.AutomationTests.csproj`. It registers Testiny and Claude, so it references their packages, and it reads the journeys' case files in its narration checks, so it references the repository provider too. `Automation.Shared` is the Platform's code that the suites share (`42.Platform.Automation.Shared`), and `UI.Admin.Automation` has the page objects that the admin suite and the journeys share (`42.Platform.UI.Admin.Automation`):

```xml
<ItemGroup>
  <ProjectReference Include="..\..\..\Libraries\Testing\UI.Automation.Reporting.Repository\src\UI.Automation.Reporting.Repository.csproj" />
  <ProjectReference Include="..\..\..\Libraries\Testing\UI.Automation.Reporting.Testiny\src\UI.Automation.Reporting.Testiny.csproj" />
  <ProjectReference Include="..\..\..\Libraries\Testing\UI.Automation.Review.Anthropic\src\UI.Automation.Review.Anthropic.csproj" />
  <ProjectReference Include="..\..\..\Libraries\Testing\UI.Automation.Runtime.TUnit\src\UI.Automation.Runtime.TUnit.csproj" />
  <ProjectReference Include="..\..\Automation.Shared\src\Automation.Shared.csproj" />
  <ProjectReference Include="..\..\UI.Admin.Automation\src\UI.Admin.Automation.csproj" />
</ItemGroup>
```

The CLI suite references the repository provider and the Azure Blob store, because it registers them, and `Cli.Automation`, the runner of `sform` that it shares with the journeys. The journey suite references the repository provider, its only case system, and all three shared projects.

**What goes wrong.**

- A test project on VSTest. This repository runs `dotnet test` on Microsoft.Testing.Platform (`global.json`), and one project that still references `Microsoft.NET.Test.Sdk` stops the whole run: "global.json defines test runner to be Microsoft.Testing.Platform. All projects must use that test runner …". A suite references `TUnit`, and no `Microsoft.NET.Test.Sdk`, `xunit` or `coverlet`.
- A library of the platform that references the `TUnit` package. The libraries reference `TUnit.Core` only. The `TUnit` package, the engine and the entry point, belongs to the test project.

**Reference.** [Packages](../readme.md#packages) in the reference, and [The layers](../tholistic.md#the-layers) of tHolistic, with a diagram of the references.

## The engine-neutral runtime and the TUnit adapter

**The problem.** A test engine decides which tests run, in which order and how many at once, and it calls hooks around them. If the session, the scope of a test and the reporting lived in the engine's hooks, they could not be tested without the engine, and a second engine would need a second copy of them.

**The concept.** The runtime is engine-neutral: `AutomationSession` and `TestScope` are plain classes that any caller starts and ends. The TUnit adapter calls them from TUnit's hooks:

- the static hooks of `UiAutomationSession` load the settings before discovery, start the session before the first test, and stop it after the last;
- the base classes `AutomationTest` and `UiTest` give each test its scope, in the hooks `BeginUiTest` (`[Before(HookType.Test)]`) and `EndUiTest` (`[After(HookType.Test)]`).

TUnit runs the static hooks of a referenced library, so a suite writes no session class of its own.

**Example.** The adapter's hook before each test, `AutomationTest.BeginUiTest`. It asks for the session, skips a test that does not run in it, and hands the rest to the scope. A failure that holds a secret leaves it masked ([Secrets in a failure](../readme.md#secrets-in-a-failure)):

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/AutomationTest.cs#AutomationTest.BeginUiTest -->
```csharp
[Before(HookType.Test)]
public async Task BeginUiTest(TestContext context, CancellationToken cancellationToken)
{
    ArgumentNullException.ThrowIfNull(context);

    var session = UiAutomationSession.Require();

    // A test that does not run in this session is skipped before it costs a lease, a browser context or a page; the
    // scope stays null, so the end receiver reports the skip with its reason.
    SkipWhenAsked(context, session);

    // The hook's token also ends at TUnit's hook timeout (raised over the start's budget by UiAutomationSession); a
    // start it ends is Blocked by the step that did not finish, not a cancelled test. The variant of the JSON models
    // is the one the identity names (read once per class).
    var details = context.Metadata.TestDetails;
    scope = TestScope.Create(
        session,
        TestIdentityFactory.Create(context),
        CreateScopeOptions(
            context.Execution.CurrentRetryAttempt + 1,
            context.Execution.TestStart,
            context.Execution.CancellationToken,
            TestIdentityFactory.FindVariant(details.ClassType, details.MethodName, context.Metadata.DisplayName)));

    // On failure the scope keeps the exception; After(Test) still runs and reports it. TUnit gets it without the secrets.
    try
    {
        await scope.BeginAsync(cancellationToken);
    }
    catch (Exception exception) when (FailureMasking.Mask(exception, RedactFailure) is { } masked)
    {
        throw masked;
    }
}
```

**What goes wrong.**

- A cleanup in an own `[After(Test)]` hook of a derived class. TUnit runs it before `EndUiTest`, with the result still Passed, so the report says Passed even when the cleanup failed. Override `CleanUpAsync` instead.
- A test that derives from neither `AutomationTest` nor `UiTest` gets no scope. It is not skipped without a target, and `[assembly: ReportResults]` reports it unless its class is `[Unreported]`. The suites' self tests and checks are such plain tests on purpose, so they run without a target.
- The scope used outside the test: `The test has not begun; use its scope from the test body or a Before(Test) hook of the derived class.`

**Reference.** [How a run works](../readme.md#how-a-run-works), [Tests: `UiTest`](../readme.md#tests-uitest) and [Tests without a browser](../readme.md#tests-without-a-browser-automationtest).

## A session and a test's scope

**The problem.** Some things exist once per run: the run's id and data seed, the browsers, the pool of users, the cached sign-ins and the reporters. Others belong to one attempt of one test: its user, its page, its data, its artifacts and its result. When the two are mixed, state leaks from one test into the next, or work such as a sign-in is repeated in every test.

**The concept.** An `AutomationSession` is one run. It starts once, before the first test:

- it picks the run id (`yyyyMMdd-HHmmss-xxxx`) and the data seed, creates the run directory, and writes the [plan of the run](11-the-plan-of-a-run.md#the-plan-file), `plan.json`, into it;
- it builds the user pool and starts the browser provider;
- it creates the reporters, runs the [target check](02-first-test.md#the-target-check), and only then starts the reporters.

It stops after the last test. A run without a target starts no session, and the adapter writes the plan alone.

A `TestScope` is one attempt of one test. `BeginAsync` leases a pool user and, for a test with a browser, opens a context signed in from the cache and a page. `EndAsync` keeps the artifacts, returns the user, releases the browser and reports the result. A retry is a new attempt with a new scope: its own user lease, data seed and artifact folder.

```mermaid
sequenceDiagram
    participant TUnit
    participant Adapter as UiAutomationSession
    participant Session as AutomationSession
    participant Test as AutomationTest
    participant Scope as TestScope
    TUnit->>Adapter: Before(TestDiscovery): ConfigureDiscovery
    Note over Adapter: create the setup, load the settings
    TUnit->>Adapter: Before(TestSession): StartAsync
    Note over Adapter: the plan of the selected tests
    Adapter->>Session: StartAsync
    Note over Session: run id, seed, plan.json, users, browsers, reporters, target check
    loop each attempt of each selected test
        TUnit->>Test: Before(Test): BeginUiTest
        Test->>Scope: Create, BeginAsync
        Note over Scope: lease a user, open the page
        TUnit->>Test: the test body
        TUnit->>Test: After(Test): EndUiTest
        Test->>Scope: EndAsync
        Scope->>Session: the report and the artifacts
    end
    TUnit->>Adapter: After(TestSession): StopAsync
    Adapter->>Session: StopAsync
    Note over Session: drain the reporters, close the browsers
```

**Example.** The runtime's own unit tests run on xUnit and drive a scope without TUnit. This one begins a scope without a browser, attaches a text and ends the scope. The report lists the file, with the pool user's e-mail and password as `***`:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/test/TestScopeWithoutBrowserTests.cs#TestScopeWithoutBrowserTests.AttachTextAsync_ListsARedactedFile_InTheReport -->
```csharp
[Fact]
public async Task AttachTextAsync_ListsARedactedFile_InTheReport()
{
    await using var session = await StartAsync();
    var scope = TestScope.Create(session, TestData.Identity("Command"), new TestScopeOptions { Browser = false });
    await scope.BeginAsync();

    var artifact = await scope.AttachTextAsync("sform-1.txt", "sform account as ada@example.test with pw-1\nexit code: 0\n");
    var report = await scope.EndAsync(TestOutcome.Passed);

    artifact.Kind.ShouldBe(ArtifactKind.Output);
    report.Artifacts.ShouldHaveSingleItem().Name.ShouldBe("sform-1.txt");
    files.File.ReadAllText(artifact.Path).ShouldBe("sform account as *** with ***\nexit code: 0\n");
}
```

**What goes wrong.**

- A start that fails. It stops the run before any test: every test fails at once with `UI automation is not available: …` and the reason, and `[ConfiguredRetry]` never retries it ([06 Selecting and shaping runs](06-selecting-and-shaping-runs.md)).
- State on the test class that is meant to outlive an attempt. TUnit creates an instance per attempt, so everything on the instance belongs to one attempt.
- Two sessions in one process at the same time. Playwright's `Expect` timeout is process-wide, so a process runs one session at a time.

**Reference.** [How a run works](../readme.md#how-a-run-works) and [Retries](../readme.md#retries).

## What a suite owns

**The problem.** The platform cannot know how a product's users sign in, which organization a target must have, or what a page looks like. A suite that does not know where the line is either copies code of the platform or waits for the platform to learn about its product.

**The concept.** The platform owns the layered settings, the browsers and their contexts, the pool of users with their cached sign-ins, the seeded data, the artifacts, the place of the target check in the run, the retries, the reporting, the test management providers and the recording stores. A suite owns:

- its setup, one `IUiAutomationSetup` ([02 A first test](02-first-test.md#the-setup-of-a-suite));
- how its users sign in, an `ISignInFlow`, or none ([03 Browser tests](03-browser-tests.md));
- the keys of its target, a class over `TargetSettings` that it reads with `Settings.Bind<T>("Target")`;
- its page objects, or its runner of a command line ([04 Tests without a browser](04-tests-without-a-browser.md));
- its data generators on top of `Data` ([05 Test data](05-test-data.md));
- its tests and its own checks, such as the admin suite's narration checks and the CLI suite's catalogue check.

In this repository the Platform's three suites (the admin UI's, the CLI's and the journeys) share `42.Platform.Automation.Shared`: the steps on the AuthKit hosted page, `Role` and `[UserRole]`, the shared `Target` keys of `PlatformTargetSettings`, and the step classes. What drives one surface is in a shared project of its own, so that the journeys use it without referencing another suite: `42.Platform.UI.Admin.Automation` (the page objects, the data, the sign-in and the target of the admin UI) and `42.Platform.Cli.Automation` (the runner of `sform`) ([13, The shared page objects and runner](13-journeys.md#the-shared-page-objects-and-runner)).

**Example.** The admin suite's `PlatformTarget` derives from the shared `PlatformTargetSettings` and adds its own keys, such as the domain of the e-mail addresses it generates and the timeouts of a wait for the API. Its rule for a mock target, `IsMock`, is the suite's too ([03, The mock target](03-browser-tests.md#the-mock-target)). `ValidateAdminUi` checks its keys, and the setups of the admin suite and of the journeys call it:

<!-- excerpt: src/Platform/UI.Admin.Automation/src/PlatformTarget.cs#PlatformTarget -->
```csharp
public sealed partial class PlatformTarget : PlatformTargetSettings
{
    // ApiTimeoutMs of testsettings.json, also App's default: two reads at the admin UI's 30 s read timeout, plus a
    // margin.
    public const int DefaultApiTimeoutMs = 65_000;

    // ApiWriteTimeoutMs of testsettings.json, also App's default: a write at the admin UI's 120 s write timeout, then
    // the two reads at its 30 s read timeout with which a configuration save that timed out reads its content again,
    // plus a margin.
    public const int DefaultApiWriteTimeoutMs = 185_000;

    // ?mock-scenario=<name> on the first navigation of each test, e.g. default (also new-user, invited, large and
    // showcase). Only the admin UI's mock build reads it; a deployed build ignores it.
    public string? MockScenario { get; set; }

    // Generated addresses are sub-addresses on it: ui-tests+<slug>@<EmailDomain>.
    public string EmailDomain { get; set; } = "example.com";

    // How long a wait for the answer to a read may take (App.ApiTimeoutMs): two reads in a row (an annotation, then its
    // history or its deletion) at the admin UI's read timeout of 30 s, plus a margin, so that a stalled request ends in
    // the UI's error state, which the wait reports, rather than in a bare test timeout. A wait that passes is not
    // slower; Execution:ExpectTimeoutMs stays for everything else.
    public int ApiTimeoutMs { get; set; } = DefaultApiTimeoutMs;

    // How long a wait for the answer to a write may take (App.ApiWriteTimeoutMs): a save's toast, a created
    // configuration (Bulk create, two writes in a row, waits twice as long). The admin UI gives a write 120 s, and a
    // configuration save that timed out reads its content again before its toast, so ApiTimeoutMs would end such a wait
    // before the UI's error.
    public int ApiWriteTimeoutMs { get; set; } = DefaultApiWriteTimeoutMs;

    // The admin UI's mock build (MSW serves the API in the browser and Ada Lovelace is signed in): a mock scenario is
    // set, or the target needs no sign-in. [MockOnly] tests run only here, and PlatformTest.MockApi works only here.
    public bool IsMock => !string.IsNullOrWhiteSpace(MockScenario) || string.Equals(SignIn, NoSignIn, StringComparison.OrdinalIgnoreCase);

    // Adds a message to errors for each key of the admin UI that is wrong, after the shared ones
    // (PlatformTargetSettings.Validate): the mock scenario, the domain of the e-mail addresses and the two timeouts. Both
    // setups that drive the admin UI call it, the admin suite's and the journeys'.
    public void ValidateAdminUi(ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        Validate(errors);

        if (MockScenario is { } scenario && !ScenarioPattern().IsMatch(scenario))
        {
            errors.Add($"Target:MockScenario '{scenario}' is not a scenario name of the mock build (e.g. default).");
        }

        if (string.IsNullOrWhiteSpace(EmailDomain) || EmailDomain.Contains('@', StringComparison.Ordinal))
        {
            errors.Add("Target:EmailDomain must be a domain such as example.com.");
        }

        if (ApiTimeoutMs < 1)
        {
            errors.Add($"Target:ApiTimeoutMs {ApiTimeoutMs} is not positive; it is how long a wait for the API may take, e.g. 65000 (two reads at the admin UI's 30 s read timeout).");
        }

        if (ApiWriteTimeoutMs < 1)
        {
            errors.Add($"Target:ApiWriteTimeoutMs {ApiWriteTimeoutMs} is not positive; it is how long a wait for a write of the API may take, e.g. 185000 (a write at the admin UI's 120 s write timeout and two reads at its 30 s read timeout).");
        }
    }

    [GeneratedRegex(@"^[a-z][a-z0-9-]*\z")]
    private static partial Regex ScenarioPattern();
}
```

A test reads its keys with `Settings.Bind`, as the CLI suite's base class does with its own `CliTarget`:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/CliTest.cs#CliTest.Target -->
```csharp
protected CliTarget Target => Settings.Bind<CliTarget>(PlatformTargetSettings.Section);
```

**What goes wrong.**

- A rule of the suite that nothing checks. A suite checks its own keys in its setup's `Validate`, and each problem fails the load together with the others. The CLI suite refuses a sign-in flow of the runtime there: `Target:SignIn 'AuthKit' is not None: the CLI's pool users sign in through sform's device code, …`.
- A secret in a committed file. The committed `testsettings.json` has no secrets: passwords and keys go to the user secrets on a machine and to `UITESTS_*` variables in CI ([Settings layers and profiles](02-first-test.md#settings-layers-and-profiles)).

**Reference.** [Adopt the framework in another project](../readme.md#adopt-the-framework-in-another-project), and the suites' pages: [the admin UI's tests](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md), [the CLI's tests](../../../../Platform/Cli.AutomationTests/automation-tests.md) and [the journeys](../../../../Platform/Journeys.AutomationTests/automation-tests.md).

## The evidence of a run

**The problem.** A test that passed or failed on another machine is only a claim. To trust it, or to fix it, a reader needs what the test was given and what it saw: its data, its result, its screenshot and trace, what the product answered, and for a recorded test the video with its steps.

**The concept.** Every run writes into its run directory, `<ArtifactsPath>/<RunId>/`, by default `TestResults/artifacts/<RunId>/` next to the test assembly:

- `plan.json`: the tests the run is going to execute, with their cases, categories and constraints, written before the first test, also by a run without a target ([11 The plan of a run](11-the-plan-of-a-run.md)). It holds no results.
- `results.jsonl`: the run with its planned tests on the first line, then one line per result. The run writes it whether or not a reporter runs, and it can go through the reporters again later ([08 Reporting](08-reporting.md)).
- A folder per test, `<class below the assembly's namespace>/<method>[/attempt-n]/`, with the test's artifacts: `failure.png`, `trace.zip` and `video.webm` as the `Execution` policies keep them, `console.log`, and the text files a test attaches, such as the CLI suite's `sform-<n>.txt`.
- In that folder, the attempt's `input.json` and `output.json`, as `Output` keeps them, by default for every attempt: what the test was given (its model, the values of its placeholders, the facts of the run) and what the product answered in each step ([09, The input and output models](09-recordings.md#the-input-and-output-models)).
- In recording mode, a recording of each test: `recording.webm` with `timeline.json`, `recording.vtt`, `chapters.vtt` and `recording.srt`, and the run's `recordings.jsonl` of what it published ([09 Recordings](09-recordings.md)).
- With the QA review, a `review.json` for each recorded test that passed, and the run's `reviews.jsonl`.

The adapter also attaches each test's artifacts to TUnit's result, so they are in TUnit's HTML and TRX reports.

**Example.** The kinds of artifacts, as the reports name them (`ArtifactKind`):

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/ArtifactKind.cs#ArtifactKind -->
```csharp
public enum ArtifactKind
{
    Screenshot,
    Trace,
    Video,
    ConsoleLog,
    NetworkLog,
    Output,
    Other,

    // The captions and chapters of a recording (recording.vtt, chapters.vtt, recording.srt).
    Subtitles,

    // The timeline of a recording (timeline.json): its steps, actions and verifications on the video's clock.
    Timeline,

    // The QA review of a recording (review.json): each case step's verdict with its evidence and gaps.
    Review,

    // The input model of an attempt (input.json): the test's model as declared, its placeholders and the facts of the run.
    InputModel,

    // The output model of an attempt (output.json): per step what the product answered, normalized.
    OutputModel,
}
```

**What goes wrong.**

- A trace shared outside the team. A `trace.zip` holds the cookies and tokens of the signed-in pool user. Keep traces where the test results are private. The CI workflows delete every `.zip` before they upload the results of a deployed target, and the admin suite's workflow deletes its `output.json` files too, because a snapshot of a page may show a value that no code registered as a secret.
- No session lines on the terminal. `dotnet test` prints a test module's output only when the module fails, so the seed and the run URLs of a passing run are in `results.jsonl`, or on the terminal of `dotnet run`.
- No `results.jsonl` at all. A run without a target starts no session, and neither does a run whose selected tests are all skipped by an attribute. Their run directory holds only `plan.json`.

**Reference.** [Artifacts](../readme.md#artifacts), [The dispatcher and `results.jsonl`](../readme.md#the-dispatcher-and-resultsjsonl), [The plan of a run](../readme.md#the-plan-of-a-run), [Input and output models](../readme.md#input-and-output-models) and [Recording mode](../readme.md#recording-mode); the principle "Evidence over trust" in [tHolistic](../tholistic.md#principles).

## Try it

List the tests of the CLI suite. It needs a build and nothing else:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --list-tests
```

Run one test of the admin suite without a target. It needs nothing: the test is skipped, the terminal says why, and the run writes its plan:

```bash
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/SignInTests/SignIn_ShowsOrganizations"
```

```text
ui-automation: UITESTS_Target__BaseUrl is not configured; see docs/Platform/UI.Admin.AutomationTests/automation-tests.md. Every UI test is skipped.
ui-automation: Plan of the run: …/TestResults/artifacts/<runId>/plan.json
```

Run the same test against the admin UI's mock build, to see a session start and leave its evidence. It needs no secret, but it needs the mock build on `http://localhost:5174` (`npm run dev:mock`, with the TypeScript SDK built once: [The mock target](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-mock-target)) and the browsers of the pinned Playwright:

```bash
pwsh src/Platform/UI.Admin.AutomationTests/src/bin/Debug/net10.0/playwright.ps1 install chromium   # once
UITESTS_PROFILE=mock dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/SignInTests/SignIn_ShowsOrganizations"
```

The `ui-automation:` lines show the run id, the seed, the effective settings with the secrets as `***`, the target check, the totals, and the paths of `plan.json` and `results.jsonl`. The run directory is `src/Platform/UI.Admin.AutomationTests/src/bin/Debug/net10.0/TestResults/artifacts/<runId>/`, and the test's folder in it has its `input.json` and `output.json`.

## Where to go next

- [02 A first test](02-first-test.md): the setup of a suite, its settings, the skip without a target and the target check.
- [tHolistic](../tholistic.md): the principles of the platform and its roadmap.
- [The guide's contents](readme.md), and [the reference of the libraries](../readme.md).
