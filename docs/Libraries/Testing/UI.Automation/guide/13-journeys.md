# 13 Journeys

## What you will learn

What a journey is: one scenario whose steps cross the admin UI, `sform` and the API. Which code moved into shared projects so that a third suite could use it, how a journey observes its calls of the API, and how journeys are kept from taking the sessions and users that the other suites need.

Phase 6 of the [roadmap](../tholistic-plan.md#roadmap) built the journeys, on the step classes of Phase 5 ([12 Step libraries and shared fixtures](12-step-libraries-and-shared-fixtures.md)): the suite `src/Platform/Journeys.AutomationTests`, its first journey JRN-CFG-01, the shared projects `UI.Admin.Automation` and `Cli.Automation`, and the HTTP client of a test scope. The suite's page is [Journey Automation Tests](../../../../Platform/Journeys.AutomationTests/automation-tests.md).

## A scenario across the admin UI, sform and the API

**The problem.** Each suite tests one surface. A value that one surface writes and another reads is tested by neither: the admin suite checks that the admin UI saves a configuration, the CLI suite checks that `sform story config export` exports one, and the seam between the two is left untested. A user who sets a value in the admin UI and deploys with the exported configuration meets that seam every day.

**The concept.** A journey is a test whose steps cross surfaces in one scenario: a step in the admin UI, a step with `sform`, a check through the API. Journeys are the tests of a suite of their own, `src/Platform/Journeys.AutomationTests`, so they run apart from the other two. A journey is a test like any other:

- it derives from `JourneyTest`, a `UiTest` with a page of the admin UI, the runs of `sform` as machines (`Sform`), an HTTP client of the API (`Api`) and the step classes;
- it links its case with `[TestCase(id)]`, a case file of repository mode in `docs/Platform/Journeys.AutomationTests/cases/`, and narrates it with `Step(n, "…")` per step;
- it acts through the step classes and page objects of the shared projects, and keeps no business action of its own;
- it follows the suites' users and data rules ([05 Test data](05-test-data.md)): a pool user with a role, generated names, a disposable project for what it changes. A journey does not delete that project itself: the admin suite's maintenance test `PurgeDisposableTargets` does it later ([Data is kept](05-test-data.md#data-is-kept)).

**Example.** JRN-CFG-01, a value set in the admin UI that `sform` exports and the API returns, for the same machine. Each step calls a step class or a page object: `ConfigurationSteps` of `UI.Admin.Automation`, `ConfigurationExportSteps` of `Cli.Automation` and `ConfigurationApiSteps` of `Automation.Shared`:

<!-- excerpt: src/Platform/Journeys.AutomationTests/src/Tests/Configurations/ConfigurationJourneyTests.cs#ConfigurationJourneyTests.Configuration_SetInTheAdminUi_IsExportedBySform -->
```csharp
[Test]
[TestCase("JRN-CFG-01")]
[UserRole(Role.Owner)]
public async Task Configuration_SetInTheAdminUi_IsExportedBySform(CancellationToken cancellationToken)
{
    var project = await Organization.CreateDisposableProjectAsync(PlatformData.ProjectKey(), cancellationToken);
    var routes = AppRoutes.For(Target) with { Organization = project.Organization, Project = project.Project, View = AppRoutes.DefaultView };
    var export = new ConfigurationExportSteps(Sform);
    var api = new ConfigurationApiSteps(Api);
    var configuration = new ConfigurationDetail(App, routes);
    var first = new JsonObject { ["greeting"] = Greeting, ["timeout"] = 30 };

    await Step(1, "In the admin UI, create a responsibility and save its configuration");
    var key = await ConfigurationSteps.CreateResponsibilityAsync(App, routes, PlatformData);
    await configuration.OpenAsync(key);
    await ConfigurationSteps.StoreVersionsAsync(App, configuration, first.ToJsonString(EditorJson));

    await Step(2, "In the admin UI, create a machine with an API key");
    var machines = new MachinesPage(App, routes);
    machinesPages.Add(machines);
    await machines.OpenAsync();
    var (id, apiKey) = await machines.CreateApiKeyMachineAsync(machineIds.Add);
    var machine = MachineCredentials.ForApiKey(apiKey, ApiBaseUrl, project.Key, AppRoutes.DefaultView, id);

    await Step(3, "As the machine, export the configuration with sform");
    await ExpectDocumentAsync("sform's first export", await export.ExportAsync(machine, key, "first.json"), first);

    await Step(4, "Read the resolved configuration from the API with the same key");
    var resolved = await api.ReadResolvedAsync(project.Organization, project.Project, AppRoutes.DefaultView, key, apiKey, cancellationToken);
    await ExpectDocumentAsync("the API", resolved, first);

    await Step(5, "In the admin UI, change the timeout");
    var second = new JsonObject { ["greeting"] = Greeting, ["timeout"] = 45 };
    await configuration.OpenAsync(key);
    await configuration.SetDocumentAsync(second.ToJsonString(EditorJson));
    await configuration.SaveAsync(3);

    await Step(6, "As the machine, export the configuration again");
    await ExpectDocumentAsync("sform's second export", await export.ExportAsync(machine, key, "second.json"), second);
}
```

The documents are compared whole and typed, so the number `30` is not the text `"30"`, and an extra or a lost key fails. The message has both documents:

<!-- excerpt: src/Platform/Journeys.AutomationTests/src/Tests/Configurations/ConfigurationJourneyTests.cs#ConfigurationJourneyTests.ExpectDocumentAsync -->
```csharp
private static async Task ExpectDocumentAsync(string where, JsonObject actual, JsonObject expected)
{
    await Assert.That(JsonNode.DeepEquals(actual, expected))
        .IsTrue()
        .Because($"{where} has {actual.ToJsonString(EditorJson)}, and the admin UI saved {expected.ToJsonString(EditorJson)}");
}
```

The API key of the machine is a secret that the journey makes. The page object of the dialog that shows it registers it with `Scope.AddSecret` before its first check, so the journey does not: from then on the key is `***` in every report, TUnit's own included, in every text artifact and in the output model. A secret that a journey gets in another way, such as from an answer of the API, goes to `Scope.AddSecret` at once. The machine is deleted in the journey's clean-up, an override of `CleanUpJourneyAsync`, which `JourneyTest` runs also after a failure and before it ends `Sform`:

<!-- excerpt: src/Platform/Journeys.AutomationTests/src/Tests/Configurations/ConfigurationJourneyTests.cs#ConfigurationJourneyTests.CleanUpJourneyAsync -->
```csharp
protected override async Task CleanUpJourneyAsync()
{
    foreach (var machines in machinesPages)
    {
        // The dialog with the key is gone after this line, also when the admin UI does not answer any more.
        await Page.GotoAsync("about:blank");
        await machines.OpenAsync();
        foreach (var id in machineIds)
        {
            // The id comes only once the API created the machine, so a page without its row (no access, an error)
            // means that it was not deleted and that its key stays valid.
            if (await machines.DeleteButton(id).CountAsync() == 0)
            {
                throw new InvalidOperationException($"The machine {id} is not listed on the machines page of the project, so it was not deleted and its API key stays valid; delete it in the admin UI.");
            }

            await machines.DeleteMachineAsync(id);
        }
    }
}
```

`JourneyTest.CleanUpAsync` is sealed: it runs the journey's clean-up, then ends `Sform`, then the library's clean-up, each part also when one before it failed, so no journey ends `Sform` before its own clean-up ran.

**What goes wrong.**

- A journey that checks what a suite checks already. A journey costs a browser, runs of `sform`, calls of the API and more time than any of them. It tests a seam, and leaves each surface's own behaviour to its suite.
- A journey that takes a business action of its own. It is then a third copy of the action, which the step classes of Phase 5 were made to avoid. The action goes into the shared project of its surface.
- A clean-up that does not find what it made. JRN-CFG-01 fails then, so a valid key never stays behind unnoticed: `The machine <id> is not listed on the machines page of the project, so it was not deleted and its API key stays valid; delete it in the admin UI.` Several failures of the clean-up are one `AggregateException`, `The clean-up of the journey failed more than once.`, with the journey's own first.
- A class below `Tests/` that derives from `UiTest` alone. It would miss the category `Journey` and the limit of journeys. The suite's `JourneyClassTests` fails on it ([The checks](../../../../Platform/Journeys.AutomationTests/automation-tests.md#the-checks)).

**Reference.** [Write a journey](../../../../Platform/Journeys.AutomationTests/automation-tests.md#write-a-journey) and [The case files](../../../../Platform/Journeys.AutomationTests/automation-tests.md#the-case-files) of the suite's page, and Phase 6 in the [roadmap](../tholistic-plan.md#roadmap).

## The shared page objects and runner

**The problem.** A journey needs the admin suite's page objects and the CLI suite's runner of `sform`. Both lived inside their suites. A journey suite that referenced the two suites would depend on two test projects, each an executable with its own setup (`[assembly: UiAutomationSetup<T>]`), its own settings files and its own user secrets.

**The concept.** Before the first journey, what drives each surface moved into a shared project of its own, and each of the three suites references what it uses. No suite references another:

```mermaid
flowchart LR
    Admin["UI.Admin.AutomationTests"] --> AdminShared["UI.Admin.Automation<br/>page objects, data, sign-in, target check"]
    Journeys["Journeys.AutomationTests"] --> AdminShared
    Journeys --> CliShared["Cli.Automation<br/>the sform runner, homes, sign-ins"]
    Cli["Cli.AutomationTests"] --> CliShared
    AdminShared --> Shared["Automation.Shared<br/>step classes, roles, target keys"]
    CliShared --> Shared
    Journeys --> Shared
    Shared --> Runtime["UI.Automation.Runtime"]
```

- `UI.Admin.Automation` (`src/Platform/UI.Admin.Automation/src`) has the page objects (`Pages/`), the generated data (`Data/`), the AuthKit sign-in (`Access/`), the support of the tests (`Support/`), `PlatformTarget` with `PlatformTargetCheck`, and the step class `ConfigurationSteps`. It references the TUnit adapter for `TUnit.Core`, because a page object skips a test.
- `Cli.Automation` (`src/Platform/Cli.Automation/src`) has the runner of `sform` (`Running/`, `SformSession` among it), the homes and the sign-ins (`Access/`), `CliData`, `CliSettings` and the step class `ConfigurationExportSteps`. It has no test engine.
- `Automation.Shared` keeps what every surface shares, and the step classes of no surface, such as `ConfigurationApiSteps` over an `HttpClient`.

What moved has to work outside the assembly it came from. The runner finds `sform` by a path that MSBuild records when it builds `sform`, and reads that path from its own assembly:

<!-- excerpt: src/Platform/Cli.Automation/src/Running/SformLocator.cs#SformLocator.RecordedPath -->
```csharp
public static string? RecordedPath { get; } = typeof(SformLocator).Assembly
    .GetCustomAttributes<AssemblyMetadataAttribute>()
    .FirstOrDefault(attribute => attribute.Key == MetadataKey)?.Value;
```

So the recording moved with the runner: `Cli.Automation.csproj` references `src/Platform/Cli/src` as build output, and its target `RecordSformPath` writes the path of `42.Platform.Cli.dll` into `42.Platform.Cli.Automation`. Every suite that references the project builds `sform` and finds it, without a path of its own.

**What goes wrong.**

- A copy of a suite's output without its build. The setup checks the path with the settings, so every test fails at once ([16 Troubleshooting](16-troubleshooting.md#every-test-fails-at-once)) with `The path of sform is unknown: the build recorded none (build the tests with dotnet build, which builds src/Platform/Cli/src too), and Cli:Path is not set.`
- A recorded path with no build behind it, for example after the CLI's output was cleaned: `sform is not built at '…'; build the tests with dotnet build, which builds src/Platform/Cli/src too, or set Cli:Path.`
- The recordings of the moved code. The recording selector reads `UI.Admin.Automation` and `Automation.Shared` beside the admin suite's folder, as [12](12-step-libraries-and-shared-fixtures.md#business-actions-as-step-classes) shows, so a change of a page object still selects the admin tests that reach it.

**Reference.** The READMEs of [`UI.Admin.Automation`](../../../../../src/Platform/UI.Admin.Automation/README.md) and [`Cli.Automation`](../../../../../src/Platform/Cli.Automation/README.md), [The Platform's shared code](../readme.md#the-platforms-shared-code) in the reference, and [Running a command line](04-tests-without-a-browser.md#running-a-command-line) in 04 Tests without a browser.

## Calls of the API as observations

**The problem.** A journey reads the API to check what the other surfaces wrote. The output model ([09, The input and output models](09-recordings.md#the-input-and-output-models)) records the runs of `sform` and the snapshots of the page. A read through a plain `HttpClient` would be missing from it, so a reviewer would not see what the API answered.

**The concept.** `TestScope.CreateHttpClient(baseAddress)` gives the test an `HttpClient` whose every call is an observation of the output model, of the kind `http`, or `mcp` for a call of an MCP server. It follows no redirect and keeps no cookies, and the scope disposes it at its end. `JourneyTest` makes one for the API:

<!-- excerpt: src/Platform/Journeys.AutomationTests/src/JourneyTest.cs#JourneyTest.Api -->
```csharp
protected HttpClient Api => api ??= Scope.CreateHttpClient(new Uri(ApiBaseUrl));
```

An observation is named by the method and the path below the base address, and keeps the status, the content type and the body: JSON as JSON, other text as text, a body over 1 MiB as its length (`bytes`). An `mcp` observation is named by the JSON-RPC method and its tool, and keeps the `result` or the `rpcError`. The observer reads the body of a request only for a `POST` of `application/json`, to find a JSON-RPC request. Never kept: the value of any header but the answer's content type, the query, the user info of an address, and the body and the arguments of a request (of a JSON-RPC request, only its method and tool, in the observation's name). So a machine's key goes on the request's `Authorization` header, as `ConfigurationApiSteps` does, and stays out of the output. Step 4 of JRN-CFG-01 in the `output.json` of a run against the local platform, shortened:

```text
"GET /v1/<organization>/<disposable-project>/default/configuration/<rst-1>/resolved": {
  "kind": "http", "status": 200, "contentType": "application/json",
  "body": { "AnnotationKey": "<rst-1>", "Version": 2,
    "Content": { "greeting": "Grüezi & \"welcome\"", "timeout": 30 },
    "Modified": { "At": "<time>", "By": { "Kind": "Account", "Id": "<account>", "Name": "<user>" } }, … } }
```

**What goes wrong.**

- A synchronous call. `Send` would pass by the observer, so the client refuses it, also while nothing is observed: `The HTTP client of a test scope observes only asynchronous calls: use SendAsync, GetAsync or another asynchronous method in place of Send.`
- A client made outside the scope's life: `The test scope has ended (EndAsync); it makes no more HTTP clients.` A relative base address is refused at once: `The base address '…' of an HTTP client is not an absolute http or https URL, e.g. http://127.0.0.1:7071/api.`
- A call in the clean-up is not observed: the model closes with the last step. The client still works.
- A body that does not end, or the event stream of an MCP server that stays open after its answer, holds the call until its token or `HttpClient.Timeout` (100 s by default) ends it.

**Reference.** [Observations](../readme.md#observations) and [Limits](../readme.md#limits) in the reference.

## Limits on sessions

**The problem.** A journey holds a browser for its whole scenario and runs `sform` beside it. On BrowserStack each journey is a session for longer than a test of the admin suite. Run together with the admin suite's tests, journeys would hold sessions and pool users that other tests wait for, and their starts would time out.

**The concept.** Journeys run as a suite of their own, and a run picks them by the category `Journey`. Within their suite they have a limit of their own: TUnit's `[ParallelLimiter<T>]`, where `T` is an `IParallelLimit` whose `Limit` comes from the settings. The runtime's `[BrowserStackSessionLimit]` sets a limit the same way ([06 Selecting and shaping runs](06-selecting-and-shaping-runs.md#parallel-limits)). Its limit:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/BrowserStackSessionLimitAttribute.cs#BrowserStackSessionLimitAttribute.SessionLimit -->
```csharp
private sealed class SessionLimit : IParallelLimit
{
    public static readonly SessionLimit Instance = new();

    public int Limit => Math.Max(1, UiAutomationSession.LoadedSettings?.BrowserStack.MaxParallelSessions ?? 1);
}
```

**Example.** The journeys' own limit, `Journeys:MaxParallel` (1 by default). A class has one parallel limiter, so `JourneyLimit` replaces the library's and takes the sessions of BrowserStack into account itself:

<!-- excerpt: src/Platform/Journeys.AutomationTests/src/JourneyLimit.cs#JourneyLimit -->
```csharp
public sealed class JourneyLimit : IParallelLimit
{
    public int Limit => UiAutomationSession.LoadedSettings is { } settings ? Of(settings) : 1;

    internal static int Of(UiAutomationSettings settings)
    {
        var journeys = Math.Max(1, settings.Bind<JourneySettings>(JourneySettings.Section).MaxParallel);
        return settings.Browser.Provider == BrowserProviderKind.BrowserStack
            ? Math.Min(journeys, Math.Max(1, settings.BrowserStack.MaxParallelSessions))
            : journeys;
    }
}
```

`JourneyTest` carries `[Category(JourneyCategories.Journey)]` and `[ParallelLimiter<JourneyLimit>]`, and TUnit gives both to every class below it, so every journey has the category and the limit.

The journeys also lease the admin suite's pool, its eight users in its order, with the passwords of its user secrets. Two runs that sign one user in at the same time replace each other's sessions, so the admin suite and the journeys never run at the same time against one target. In CI both workflows share the concurrency group `ui-admin-automation-target`.

**What goes wrong.** A journey that waits too long for its user or its browser is Blocked, not failed ([16 Troubleshooting](16-troubleshooting.md#blocked-tests)):

- `No free user with … within … s; the pool has …, … leased.`: the pool is smaller than the journeys and the other tests that run at once, or another run leases it.
- `No BrowserStack browser was available before ….`: the sessions of the account are taken.

**Reference.** [One suite at a time on a target](../../../../Platform/Journeys.AutomationTests/automation-tests.md#one-suite-at-a-time-on-a-target) of the suite's page, [BrowserStack](../readme.md#browserstack) and [Attributes and filters](../readme.md#attributes-and-filters) in the reference, and the risk "Journeys are slow and use more BrowserStack sessions" in [Risks](../tholistic-plan.md#risks).

## Try it

Run JRN-CFG-01 against the local platform. It needs the Aspire host running (or `func start` and `npm run dev`), the pool's passwords in the admin suite's user secrets ([Configure](../../../../Platform/Journeys.AutomationTests/automation-tests.md#configure)), and no run of the admin suite at the same time:

```bash
dotnet build src/Platform/Journeys.AutomationTests/src
UITESTS_PROFILE=dev dotnet run --project src/Platform/Journeys.AutomationTests/src -- --treenode-filter "/*/*/ConfigurationJourneyTests/*"
```

It takes about a minute. Open `output.json` of the journey in `bin/Debug/net10.0/TestResults/artifacts/<runId>/`: the two exports of `sform` are `command` observations of steps 3 and 6, and the read of the API is the `http` observation of step 4. Without a target, the suite's checks run alone:

```bash
dotnet test --project src/Platform/Journeys.AutomationTests/src --treenode-filter "/**[Category=Checks]"
```

## Where to go next

- [14 Validating changes with tHolistic](14-validating-changes.md): what the suites and the journeys prove about a change, and which checks to run.
- [15 Extending the platform](15-extending-the-platform.md): the providers a suite plugs in, such as a sign-in flow.
- [The roadmap](../tholistic-plan.md#roadmap), with each phase's "Done when", and what is left of Phase 6 after the merge.
