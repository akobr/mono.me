# 15 Extending the platform

## What you will learn

Where a provider plugs into the platform, and how to write each kind: a test management system, a recording store, a reviewer of recordings, a browser provider and a sign-in flow. How to test a provider against fakes, never against the live system.

A suite lists its providers in its setup, and the session takes each one by its contract. A browser provider is the exception: it comes through the session's options.

```mermaid
flowchart LR
    Setup["IUiAutomationSetup"] -- TestManagementProviders --> TM["ITestManagementProvider<br/>and its capabilities"]
    Setup -- RecordingStoreProviders --> RS["IRecordingStoreProvider"]
    Setup -- RecordingReviewerProviders --> RR["IRecordingReviewerProvider"]
    Setup -- SignInFlows --> SF["ISignInFlow"]
    Options["AutomationSessionOptions"] -- BrowserProviderFactory --> BP["IBrowserProvider"]
    TM --> Session["AutomationSession"]
    RS --> Session
    RR --> Session
    SF --> Session
    BP --> Session
```

## A test management system

**The problem.** A team keeps its cases in a tool that the platform does not know. If the platform called that tool's client from the runtime, every suite would carry every client, and the runtime would change with each tool.

**The concept.** A test management system comes into the platform as a package, `42.Testing.UI.Automation.Reporting.<System>`, that references the Abstractions only. The package has one provider class, which names the system (`System`) and implements `ITestManagementProvider` and the capabilities that the system has: reporting a run, reading a case's steps, publishing recordings, reading recordings back ([07 Cases and test management](07-cases-and-test-management.md#capabilities)). Each capability's `Create…` binds the section `Reporting:<System>`, validates it and throws with the setting at fault. The suite registers the provider once, in its setup's `TestManagementProviders`.

**Example.** The base contract, `ITestManagementProvider`, is in [07, Systems and providers](07-cases-and-test-management.md#systems-and-providers). Testiny's provider has all four capabilities, and every `Create…` binds its section through one method, which names every problem at once:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Reporting.Testiny/src/TestinyReporterProvider.cs#TestinyReporterProvider.BindOptions -->
```csharp
public static TestinyOptions BindOptions(IConfiguration section)
{
    ArgumentNullException.ThrowIfNull(section);

    var options = new TestinyOptions();
    section.Bind(options);

    var errors = options.Validate((section as IConfigurationSection)?.Path ?? TestinyOptions.SectionName);
    if (errors.Count > 0)
    {
        throw new InvalidOperationException(string.Join(" ", errors));
    }

    return options;
}
```

`NormalizeCaseId` gives the canonical form of a case id, and none for an id that the system does not read. Testiny's ids are numbers, so its provider overrides the default:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Reporting.Testiny/src/TestinyReporterProvider.cs#TestinyReporterProvider.NormalizeCaseId -->
```csharp
public string? NormalizeCaseId(string id)
{
    ArgumentNullException.ThrowIfNull(id);
    return TestinyCaseIds.TryParse(id, out var caseId) ? caseId.ToString(CultureInfo.InvariantCulture) : null;
}
```

A suite registers the provider's `Instance` in its setup's `TestManagementProviders`, as the CLI suite registers Testiny and the repository ([07, Systems and providers](07-cases-and-test-management.md#systems-and-providers)).

**What goes wrong.**

- A system named in the settings that the setup does not register: `Reporting:Systems names '…', but no reporter provider is registered for it; registered: ….`
- A section that the provider does not check. Check every key in `Create…`, and name every problem at once, as Testiny does: `ApiKey is empty; set Reporting:Testiny:ApiKey in the user secrets of the test project or in an environment variable (UITESTS_Reporting__Testiny__ApiKey). ProjectId is required: the numeric id of the Testiny project (Reporting:Testiny:ProjectId).`

**Reference.** [Add a test management provider](../readme.md#add-a-test-management-provider), with the steps in full, [The reporter contract](../readme.md#the-reporter-contract) and [The case system](../readme.md#the-case-system).

## A recording store

**The problem.** Recordings have to live somewhere a reader can open them. The platform has two stores, a folder and Azure Blob. A team on another storage service needs a third, without a change of the runtime.

**The concept.** A new store is a package, `42.Testing.UI.Automation.Storage.<Kind>`, whose `IRecordingStoreProvider` creates the `IRecordingStore`. The provider's `Kind` is what `Recording:Store:Kind` names, and its `Create` binds `Recording:Store:<Kind>`. The store has two rules: `PutAsync` never replaces a file, so one that exists is a `RecordingStoreConflictException`, and there are no deletes. The suite registers the provider in its setup's `RecordingStoreProviders` ([09 Recordings](09-recordings.md#recording-stores-folder-and-azure-blob) has the stores and their layout).

**Example.** The contract:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/IRecordingStoreProvider.cs#IRecordingStoreProvider -->
```csharp
public interface IRecordingStoreProvider
{
    // The kind Recording:Store:Kind names, e.g. AzureBlob.
    string Kind { get; }

    IRecordingStore Create(IServiceProvider services, IConfiguration section);
}
```

The Azure Blob store's `Create`, which binds and validates its section before it makes a client:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Storage.AzureBlob/src/AzureBlobRecordingStoreProvider.cs#AzureBlobRecordingStoreProvider.Create -->
```csharp
public IRecordingStore Create(IServiceProvider services, IConfiguration section)
{
    ArgumentNullException.ThrowIfNull(services);

    // The services' credential is asked for only when it signs in: a SAS or a connection string needs none.
    var options = BindOptions(section);
    var identity = options.SignsInWithCredential() ? credential ?? services.GetService(typeof(TokenCredential)) as TokenCredential : null;
    return new AzureBlobRecordingStore(CreateContainerClient(options, identity, clientOptions));
}
```

**What goes wrong.**

- A kind that the setup does not register: `Recording:Store:Kind '…' names no recording store; use one of: Folder, ….` For `AzureBlob` the message adds where the provider comes from: `AzureBlob needs the store provider of the package 42.Testing.UI.Automation.Storage.AzureBlob in IUiAutomationSetup.RecordingStoreProviders.`
- A secret in a message. A connection string or the query of a URL is a secret: a message names the setting, never its value.

**Reference.** [The recording store](../readme.md#the-recording-store) and [Recording](../readme.md#recording) in the reference.

## A reviewer of recordings

**The problem.** The QA review of a recording asks Claude. Another team may want another model, or a reviewer of its own rules, and the runtime should not know either.

**The concept.** A reviewer, `IRecordingReviewer`, comes from an `IRecordingReviewerProvider`: the provider's `Name` is the section `Recording:Review:<Name>`, and its `CreateReviewer` validates that section. The reviewer it creates is called once per case of a recorded test that passed. When it cannot review, it throws a `RecordingReviewException`, and the runtime keeps the review's checks. A reviewer never stops a run. The suite lists the provider in its setup's `RecordingReviewerProviders` ([09 Recordings](09-recordings.md#the-qa-review-with-claude) has the review itself).

**Example.** Claude's provider, all of it:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Review.Anthropic/src/AnthropicRecordingReviewerProvider.cs#AnthropicRecordingReviewerProvider -->
```csharp
public sealed class AnthropicRecordingReviewerProvider(HttpClient? httpClient = null) : IRecordingReviewerProvider
{
    public string Name => AnthropicRecordingReviewer.ReviewerName;

    public IRecordingReviewer CreateReviewer(IServiceProvider services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(section);

        var options = new AnthropicReviewOptions();
        section.Bind(options);
        var path = section is IConfigurationSection named ? named.Path : $"Recording:Review:{Name}";
        var errors = options.Validate(path);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        return new AnthropicRecordingReviewer(options, httpClient);
    }
}
```

**What goes wrong.** A reviewer that cannot be created leaves the reviews with the checks only, and the run says why: `The QA reviews of the recordings have the checks only. No reviewer: …`. For example:

- `No reviewer: the setup lists no reviewer of recordings (IUiAutomationSetup.RecordingReviewerProviders).`
- `No reviewer: Recording:Review:Anthropic:ApiKey is not set (the Claude API key: the user secrets, or UITESTS_Recording__Review__Anthropic__ApiKey).`

**Reference.** [Recording mode](../readme.md#recording-mode) in the reference.

## A browser provider

**The problem.** A team runs its browsers on another grid than BrowserStack. The tests should not change for it: only where their browsers come from.

**The concept.** A browser provider is an `IBrowserProvider`, one per session. It hands out browsers; the browser context of a test is the scope's business. Parallel tests call its `AcquireAsync` and `ReleaseAsync`, and `ReleaseAsync` gets the test's result, for example to mark a remote session passed or failed. `MaxParallelSessions` is its own limit, and `TestCompleted` tells it that a test is done, so a session that tests share can close.

The seam is `AutomationSessionOptions.BrowserProviderFactory`, and today only a host that starts `AutomationSession` itself can set it, as the runtime's tests do with their `FakeBrowserProvider`. Two things stand between a TUnit suite and a provider of its own:

- The TUnit adapter builds the session's options from the setup, and the setup has no browser provider.
- `Kind` is a `BrowserProviderKind`, `Local` or `BrowserStack`, and `Browser:Provider` names one of the two.

So a new provider is a change of the runtime: a kind, its settings and its case in `BrowserProviderFactory.CreateAsync`. Local and BrowserStack, and how a suite uses them, are in [03 Browser tests](03-browser-tests.md#browser-providers-local-and-browserstack).

**Example.** The contract:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Browsers/IBrowserProvider.cs#IBrowserProvider -->
```csharp
public interface IBrowserProvider : IAsyncDisposable
{
    BrowserProviderKind Kind { get; }

    // The parallel remote sessions the provider allows; null when it has no limit of its own.
    int? MaxParallelSessions { get; }

    // The device descriptors of its Playwright, for Browser:Device.
    DeviceCatalog Devices { get; }

    // What the run descriptor shows of it: provider, engine, channel, headless, browser version (TestRunProperties keys).
    IReadOnlyDictionary<string, string> Properties { get; }

    ValueTask<BrowserLease> AcquireAsync(TestIdentity test, CancellationToken cancellationToken);

    // result: the test's report, known at release, e.g. for the pass/fail status of a remote session.
    ValueTask ReleaseAsync(BrowserLease lease, TestResultReport? result, CancellationToken cancellationToken);

    // The final report of the test is known (AutomationSession.Report), whether it acquired a browser or not: an
    // attribute skipped it, it was blocked before its browser, or its last attempt ended. A provider that shares a
    // remote session between tests closes it once its tests are done. Never throws.
    void TestCompleted(TestIdentity test)
    {
    }
}
```

The seam on the session's options:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/AutomationSessionOptions.cs#AutomationSessionOptions.BrowserProviderFactory -->
```csharp
public Func<BrowserProviderContext, CancellationToken, Task<IBrowserProvider>>? BrowserProviderFactory { get; set; }
```

**What goes wrong.** A provider whose browsers do not come blocks its tests, and the messages say so ([16 Troubleshooting](16-troubleshooting.md#blocked-tests)):

- `The Playwright driver did not start: …`
- `No … browser was available before ….`

**Reference.** [Browser providers](../readme.md#browser-providers) and [Browser](../readme.md#browser) in the reference.

## A sign-in flow

**The problem.** A product signs its users in through its own page. The platform cannot know that page, and a suite that signed in inside every test would repeat the slowest part of each.

**The concept.** A sign-in flow is an `ISignInFlow` that the suite writes and lists in its setup's `SignInFlows`. Its `Name` is what `Target:SignIn` names. Its `SignInAsync` leads a blank page through the product's sign-in until the product shows the user signed in. The runtime runs it once per pool user and session, in a throw-away context, and gives the user's later tests the captured storage state ([03 Browser tests](03-browser-tests.md#sign-in-flows-and-the-cached-storage-state)). `IsSignedOutAsync` tells a page that shows the user signed out, and `IsSignInStorageItem` names the local storage items of the sign-in that the next test of the user takes over.

**Example.** The Platform's base of the AuthKit flow, in `Automation.Shared`. `AuthKitSignIn` of `UI.Admin.Automation` derives from it, and leads the page from the admin UI's `/login` to the hosted page and back; the admin suite and the journeys register it. The CLI suite has no flow of the runtime: its pool users sign in through `sform`'s device code ([Sign-in](../../../../Platform/Cli.AutomationTests/automation-tests.md#sign-in) of the CLI suite):

<!-- excerpt: src/Platform/Automation.Shared/src/Access/AuthKitSignInFlow.cs#AuthKitSignInFlow -->
```csharp
public abstract class AuthKitSignInFlow : ISignInFlow
{
    // What Target:SignIn names.
    public const string FlowName = "AuthKit";

    // The keys authkit-js keeps in local storage: workos:refresh-token:<client id> and others.
    public const string StoragePrefix = "workos:";

    public string Name => FlowName;

    public abstract Task SignInAsync(IPage page, TestUser user, CancellationToken cancellationToken);

    // Not signed out by default; the derived class knows its application's signed-out pages.
    public virtual ValueTask<bool> IsSignedOutAsync(IPage page, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(false);
    }

    public bool IsSignInStorageItem(string origin, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.StartsWith(StoragePrefix, StringComparison.Ordinal);
    }
}
```

**What goes wrong.**

- A flow that the setup does not list: `Target:SignIn '…' names no sign-in flow; use one of: None, ….`
- A pool user without a password, for a flow that needs one: `Users:Pool:<n>:Password is required by the sign-in flow AuthKit; set it in the user secrets or UITESTS_Users__Pool__<n>__Password.`
- A sign-in that fails. The runtime reports it with the typed values as `***`: `The sign-in flow AuthKit failed for …: …: …`.

**Reference.** [Sign-in](../readme.md#sign-in) and [Users](../readme.md#users) in the reference, and the [AuthKit checklist](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#authkit-checklist) of the admin suite.

## Testing a provider against fakes

**The problem.** A test against the live system is slow, needs a secret, writes into a real project and fails for reasons that have nothing to do with the provider. It cannot run in every pull request.

**The concept.** Each package of the platform has a `test` project on xUnit v3 that runs without the live systems and without secrets:

- Testiny's tests run against `FakeTestiny`, an `HttpMessageHandler` that answers as Testiny does and records each request.
- The Azure Blob store's tests run against `FakeBlobService`, the Blob service in memory as the SDK's transport.
- The runtime's tests use a fake of each contract, such as `FakeRecordingStoreProvider`, `FakeSignInFlow` and `FakeBrowserProvider`.

A test asserts what the provider sent, what it returned and the message it threw.

**Example.** Testiny's recording source takes the digits of a prefixed id, and finds the case's sets by their names:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Reporting.Testiny/test/TestinyRecordingSourceTests.cs#TestinyRecordingSourceTests.ListAsync_TakesTheDigitsOfAPrefixedId -->
```csharp
[Fact]
public async Task ListAsync_TakesTheDigitsOfAPrefixedId()
{
    testiny.AddBlob("case-12-20261219-2222222.webm", new byte[] { 1 });

    var set = (await Source().ListAsync(" TC-12 ", TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

    set.CaseId.ShouldBe("12");
    set.Complete.ShouldBeTrue();
    testiny.To("POST", "blob/find").ShouldHaveSingleItem().Json.GetProperty("filter").GetProperty("filename").GetProperty("value").GetString().ShouldBe("case-12-%");
}
```

The Azure Blob store keeps a blob that exists, which is the rule of every store:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Storage.AzureBlob/test/AzureBlobRecordingStoreTests.cs#AzureBlobRecordingStoreTests.PutAsync_OfABlobThatExists_IsAConflict_AndKeepsTheBlob -->
```csharp
[Fact]
public async Task PutAsync_OfABlobThatExists_IsAConflict_AndKeepsTheBlob()
{
    service.Add(Container, $"SCH-TYP-06/{BaseName}.webm", "earlier");
    var store = Stores.Store(service);

    var conflict = await Should.ThrowAsync<RecordingStoreConflictException>(() => store.PutAsync($"SCH-TYP-06/{BaseName}.webm", Text("later"), "video/webm", TestContext.Current.CancellationToken));

    conflict.Path.ShouldBe($"SCH-TYP-06/{BaseName}.webm");
    conflict.InnerException.ShouldBeOfType<RequestFailedException>().Status.ShouldBe(409);
    service.Find(Container, $"SCH-TYP-06/{BaseName}.webm").ShouldNotBeNull().Text.ShouldBe("earlier");
}
```

**What goes wrong.**

- A test project that the solution does not list. `dotnet test --solution 42.mono.slnx` runs only what `42.mono.slnx` lists, so the provider's tests never run in CI. Add the project to the solution.
- A test project without tests. A module with no test exits `8` and fails the run of the solution.
- A test that reaches the live system. It needs a secret that CI does not give, and it writes into a real project. Fake the transport instead: an `HttpMessageHandler`, or the SDK's `HttpPipelineTransport` as `FakeBlobService` does.

**Reference.** [Add a test management provider](../readme.md#add-a-test-management-provider), and "Testing" in the root `CLAUDE.md` for the rules of a test project.

## Try it

Run the tests of Testiny's recording source and of the Azure Blob store. They need nothing:

```bash
dotnet test --project src/Libraries/Testing/UI.Automation.Reporting.Testiny/test --filter-class "*TestinyRecordingSourceTests"
dotnet test --project src/Libraries/Testing/UI.Automation.Storage.AzureBlob/test
```

## Where to go next

- [16 Troubleshooting](16-troubleshooting.md): the messages of the settings validator and of the run, which a provider's checks join.
- [Adopt the framework in another project](../readme.md#adopt-the-framework-in-another-project), for a suite of another product.
