using System.IO.Abstractions.TestingHelpers;
using System.Text.Encodings.Web;
using System.Text.Json;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Playwright;
using Moq;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models;

// The input and output models of a scope with a page: the snapshot at the end of each step (Output:AriaSnapshots) with
// the three calls of a reading on a mocked page, and input.json and output.json among the attempt's artifacts.
public sealed class TestScopeModelTests
{
    private const string Heading = "- heading \"Organizations\" [level=1]";

    private static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly MockFileSystem files = new();
    private readonly FakeTimeProvider time = new(TestData.Start);
    private readonly ListLogger logger = new();
    private readonly Mock<IBrowser> browser = new();
    private readonly Mock<IPage> page = new();
    private readonly List<string> calls = [];
    private readonly List<float?> timeouts = [];

    public TestScopeModelTests()
    {
        browser.Setup(current => current.NewContextAsync(It.IsAny<BrowserNewContextOptions?>())).ReturnsAsync(() => NewContext().Object);
        page.SetupGet(current => current.Url).Returns(() => PageUrl);
        page.Setup(current => current.Locator(It.IsAny<string>(), It.IsAny<PageLocatorOptions?>())).Returns((string selector, PageLocatorOptions? _) => Root(selector).Object);
    }

    // What the root of the snapshot counts (body counts 1), the values of the password fields, and the snapshot.
    private int RootCount { get; set; } = 1;

    private Func<Task<string?[]>> Passwords { get; set; } = () => Task.FromResult<string?[]>([]);

    private Func<string, Task<string>> Snapshot { get; set; } = _ => Task.FromResult(Heading);

    private string PageUrl { get; set; } = "https://admin.example.test/orgs/acme%20corp?tab=keys#top";

    [Fact]
    public async Task Snapshot_EndsEachStep_InsideItsGroup_AndThePreparationHasOne()
    {
        await using var session = await StartAsync(Settings(aria: true, trace: "Always"));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        await scope.StepAsync("Save it", 2, TestContext.Current.CancellationToken);
        await scope.EndAsync(TestOutcome.Passed);

        calls.ShouldBe(
        [
            "tracing.start",
            "count main", "passwords main", "snapshot main",
            "group Step 1 · Open the form",
            "count main", "passwords main", "snapshot main",
            "groupEnd",
            "group Step 2 · Save it",
            "count main", "passwords main", "snapshot main",
            "groupEnd",
            "tracing.stop",
            "context.close",
        ]);
        timeouts.ShouldBe([2000f, 2000f, 2000f]);
        var output = await ReadOutputAsync(scope);
        output.Steps.Select(step => (step.Index, step.CaseStep, step.Title)).ShouldBe([(0, (int?)null, OutputModel.PreparationTitle), (1, (int?)1, "Open the form"), (2, (int?)2, "Save it")]);
        output.Steps.ShouldAllBe(step => step.Observations.ToJsonString(Relaxed) == """{"page":{"kind":"aria","aria":["- heading \"Organizations\" [level=1]"]},"url":{"kind":"url","url":"/orgs/acme corp"}}""");
    }

    [Fact]
    public async Task CompleteStepsAsync_RunsOnce_AndNothingIsObservedAfterIt()
    {
        await using var session = await StartAsync(Settings(aria: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        scope.Output.Observe("in time", 1);

        var completing = scope.CompleteStepsAsync();
        scope.CompleteStepsAsync().ShouldBeSameAs(completing);
        await completing;
        scope.Output.Observe("too late", 2);
        await scope.EndAsync(TestOutcome.Passed);

        calls.Count(call => call.StartsWith("snapshot", StringComparison.Ordinal)).ShouldBe(2);
        var output = await ReadOutputAsync(scope);
        output.Steps[^1].Observations.Select(pair => pair.Key).ShouldBe(["in time", "page", "url"]);
        logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning && entry.Text == "Bulk: an observation after the end of the test's steps is ignored (does the test go on after its end?).");
    }

    [Fact]
    public async Task Snapshot_IsOfTheBody_WhenTheRootMatchesNothing()
    {
        RootCount = 0;
        await using var session = await StartAsync(Settings(aria: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.EndAsync(TestOutcome.Passed);

        calls.ShouldBe(["count main", "passwords body", "snapshot body", "context.close"]);
    }

    [Fact]
    public async Task Snapshot_MasksTheValuesOfThePasswordFields()
    {
        Passwords = () => Task.FromResult<string?[]>(["two  words\n here", "back\\slash \"quote\"", "abc", null]);
        Snapshot = _ => Task.FromResult("""
            - textbox "Password": two words here
            - textbox "Secret": "back\\slash \"quote\""
            - textbox "Pin": abc
            - text: abc stays
            """);
        await using var session = await StartAsync(Settings(aria: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.EndAsync(TestOutcome.Passed);

        var aria = (await ReadOutputAsync(scope)).Steps.Single().Observations["page"]!["aria"]!.AsArray().Select(line => line!.GetValue<string>());
        aria.ShouldBe(["- textbox \"Password\": ***", "- textbox \"Secret\": \"***\"", "- textbox \"Pin\": ***", "- text: abc stays"]);
    }

    [Fact]
    public async Task Snapshot_ThatFails_IsTheErrorOfThePage_AndTheUrlStays()
    {
        Snapshot = _ => Task.FromException<string>(new PlaywrightException("Target page, context or browser has been closed"));
        await using var session = await StartAsync(Settings(aria: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.EndAsync(TestOutcome.Passed);

        (await ReadOutputAsync(scope)).Steps.Single().Observations.ToJsonString(Relaxed)
            .ShouldBe("""{"page":{"kind":"aria","error":"PlaywrightException: Target page, context or browser has been closed"},"url":{"kind":"url","url":"/orgs/acme corp"}}""");
    }

    [Fact]
    public async Task Snapshot_IsNotTaken_WhenThePasswordsCannotBeRead()
    {
        Passwords = () => Task.FromException<string?[]>(new PlaywrightException("Execution context was destroyed"));
        await using var session = await StartAsync(Settings(aria: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.EndAsync(TestOutcome.Passed);

        calls.ShouldNotContain(call => call.StartsWith("snapshot", StringComparison.Ordinal));
        (await ReadOutputAsync(scope)).Steps.Single().Observations["page"]!["error"]!.GetValue<string>().ShouldBe("PlaywrightException: Execution context was destroyed");
    }

    [Fact]
    public async Task Snapshot_ThatHangs_EndsAfterTwoSecondsOfTheSessionsTime()
    {
        var hanging = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Snapshot = _ => hanging.Task;
        await using var session = await StartAsync(Settings(aria: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        var stepping = scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        stepping.IsCompleted.ShouldBeFalse();
        time.Advance(TimeSpan.FromSeconds(2));
        await stepping.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        hanging.SetException(new PlaywrightException("Target closed"));
        Snapshot = _ => Task.FromResult(Heading);
        await scope.EndAsync(TestOutcome.Passed);

        var output = await ReadOutputAsync(scope);
        output.Steps[0].Observations["page"]!["error"]!.GetValue<string>().ShouldBe("TimeoutException: the snapshot took more than 2 s.");
        output.Steps[1].Observations["page"]!["aria"]!.AsArray().Count.ShouldBe(1);
    }

    [Fact]
    public async Task Snapshots_MakeNoCallToThePage_WhileTheyAreOff()
    {
        await using var session = await StartAsync(Settings(aria: false));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);

        await scope.EndAsync(TestOutcome.Passed);

        page.Verify(current => current.Locator(It.IsAny<string>(), It.IsAny<PageLocatorOptions?>()), Times.Never);
        calls.ShouldBe(["context.close"]);
        var output = await ReadOutputAsync(scope);
        output.Steps.ShouldHaveSingleItem().Observations.Count.ShouldBe(0);
    }

    [Theory]
    [InlineData(TestOutcome.Passed)]
    [InlineData(TestOutcome.Failed)]
    [InlineData(TestOutcome.Blocked)]
    public async Task Models_AreWrittenAfterEachAttempt_WithItsOutcome(TestOutcome outcome)
    {
        await using var session = await StartAsync(Settings(aria: false));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        scope.Output.Observe("greeting", "Signed in as Ada Lovelace to https://admin.example.test/orgs");

        var report = await scope.EndAsync(outcome, outcome == TestOutcome.Passed ? null : new InvalidOperationException("Boom"));

        report.Artifacts.Where(artifact => artifact.Kind is ArtifactKind.InputModel or ArtifactKind.OutputModel).Select(artifact => (artifact.Name, artifact.Kind))
            .ShouldBe([("input.json", ArtifactKind.InputModel), ("output.json", ArtifactKind.OutputModel)]);
        var output = await ReadOutputAsync(scope);
        output.Schema.ShouldBe(OutputModelFile.SchemaName);
        output.Outcome.ShouldBe(outcome);
        output.Attempt.ShouldBe(1);
        output.Layout.ShouldBe(OutputModelFile.DesktopLayout);
        output.Test.Id.ShouldBe("42.Tests/Sample.Tests.SampleTests/Bulk");
        output.Test.Cases.ShouldHaveSingleItem().Id.ShouldBe("2");
        output.Steps.ShouldHaveSingleItem().Observations["greeting"]!["value"]!.GetValue<string>().ShouldBe("Signed in as <user> to <base-url>/orgs");

        using var input = JsonDocument.Parse(await ReadAsync(scope, InputModelFile.FileName));
        var root = input.RootElement;
        root.GetProperty("schema").GetString().ShouldBe(InputModelFile.SchemaName);
        root.GetProperty("model").ValueKind.ShouldBe(JsonValueKind.Null);
        JsonSerializer.Serialize(root.GetProperty("placeholders"), Relaxed).ShouldBe("""{"<run>":"20261031-142500-abcd","<base-url>":"https://admin.example.test","<user>":"Ada Lovelace"}""");
        var run = root.GetProperty("run");
        run.GetProperty("runId").GetString().ShouldBe("20261031-142500-abcd");
        run.GetProperty("seed").GetInt32().ShouldBe(7);
        run.GetProperty("testSeed").GetInt32().ShouldBe(scope.Data.Seed);
        run.GetProperty("profile").ValueKind.ShouldBe(JsonValueKind.Null);
        run.GetProperty("target").GetString().ShouldBe("https://admin.example.test");
        run.GetProperty("user").GetString().ShouldBe(scope.User.Fingerprint);
    }

    [Fact]
    public async Task InputModel_HoldsTheVariantAsDeclared_AndTheNamesOfTheTarget()
    {
        var variant = ScenarioModels.Parse(
            """{ "Bulk": { "$shared": { "kind": "rst" }, "$variants": [ { "$name": "two-words", "keys": [ "<organization>.a" ] } ] } }""",
            "Sample.Tests.SampleTests.json").VariantsOf("Bulk").Single();
        PageUrl = "https://admin.example.test/orgs/acme-corp";
        await using var session = await StartAsync(Settings(aria: true), new Dictionary<string, string> { ["organization"] = "acme-corp" });
        var test = TestData.Identity("Bulk") with { DisplayName = "Bulk(two-words)", Variant = "two-words" };
        var scope = TestScope.Create(session, test, new TestScopeOptions { Variant = variant });
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.EndAsync(TestOutcome.Passed);

        using var input = JsonDocument.Parse(await ReadAsync(scope, InputModelFile.FileName));
        var model = input.RootElement.GetProperty("model");
        model.GetProperty("resource").GetString().ShouldBe("Sample.Tests.SampleTests.json");
        model.GetProperty("method").GetString().ShouldBe("Bulk");
        model.GetProperty("name").GetString().ShouldBe("two-words");
        model.GetProperty("hash").GetString().ShouldBe(variant.ModelHash);
        JsonSerializer.Serialize(model.GetProperty("value"), Relaxed).ShouldBe("""{"kind":"rst","keys":["<organization>.a"]}""");
        input.RootElement.GetProperty("placeholders").GetProperty("<organization>").GetString().ShouldBe("acme-corp");
        input.RootElement.GetProperty("run").GetProperty("organization").GetString().ShouldBe("acme-corp");
        input.RootElement.GetProperty("test").GetProperty("variant").GetString().ShouldBe("two-words");
        (await ReadOutputAsync(scope)).Steps.Single().Observations["url"]!["url"]!.GetValue<string>().ShouldBe("/orgs/<organization>");
    }

    [Theory]
    [InlineData(TestOutcome.Passed, false)]
    [InlineData(TestOutcome.Failed, true)]
    public async Task Models_WithKeepOnFailure_AreWrittenOnlyForAFailure(TestOutcome outcome, bool written)
    {
        await using var session = await StartAsync(Settings(aria: false, keep: "OnFailure"));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        var report = await scope.EndAsync(outcome);

        report.Artifacts.Any(artifact => artifact.Kind is ArtifactKind.InputModel or ArtifactKind.OutputModel).ShouldBe(written);
    }

    [Fact]
    public async Task Models_AreNotWritten_ForAScopeThatIsNotATestOfItsOwn_NorWithOutputOff()
    {
        await using (var session = await StartAsync(Settings(aria: true)))
        {
            var check = TestScope.Create(session, TestData.Identity("Check"), new TestScopeOptions { Record = false });
            await check.BeginAsync(TestContext.Current.CancellationToken);
            check.Output.Observe("value", 1);

            (await check.EndAsync(TestOutcome.Passed)).Artifacts.ShouldBeEmpty();
            check.Output.IsEnabled.ShouldBeFalse();
        }

        calls.ShouldBe(["context.close"]);
        await using var off = await StartAsync(Settings(aria: true, enabled: false));
        var scope = TestScope.Create(off, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        (await scope.EndAsync(TestOutcome.Failed)).Artifacts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("input.json")]
    [InlineData("Output.JSON")]
    public async Task AttachTextAsync_RefusesTheNamesOfTheModels(string fileName)
    {
        await using var session = await StartAsync(Settings(aria: false));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        var exception = await Should.ThrowAsync<ArgumentException>(() => scope.AttachTextAsync(fileName, "{}", cancellationToken: TestContext.Current.CancellationToken));

        exception.Message.ShouldStartWith($"The scope writes {fileName} itself (the input and output models); attach the text under another name.");
        await scope.EndAsync(TestOutcome.Passed);
    }

    private static string Settings(bool aria, string trace = "Off", string keep = "Always", bool enabled = true)
    {
        return $$"""
            {
              "Target": { "BaseUrl": "https://admin.example.test/", "SignIn": "None" },
              "Execution": { "Trace": "{{trace}}", "Screenshot": "Off", "Seed": 7 },
              "Output": { "Enabled": {{(enabled ? "true" : "false")}}, "AriaSnapshots": {{(aria ? "true" : "false")}}, "Keep": "{{keep}}" },
              "Users": { "Pool": [ { "Email": "ada@example.test", "Password": "pw-1", "DisplayName": "Ada Lovelace" } ] }
            }
            """;
    }

    private async Task<string> ReadAsync(TestScope scope, string fileName)
    {
        return await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, fileName), TestContext.Current.CancellationToken);
    }

    private async Task<OutputModelFile> ReadOutputAsync(TestScope scope)
    {
        return OutputModelFile.Read(await ReadAsync(scope, OutputModelFile.FileName));
    }

    private Task<AutomationSession> StartAsync(string settingsJson, IReadOnlyDictionary<string, string>? targetPlaceholders = null)
    {
        files.AddFile(files.Path.Combine(BaseDirectory, "testsettings.json"), new MockFileData(settingsJson));
        var settings = UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            BaseDirectory = BaseDirectory,
            FileSystem = files,
            EnvironmentVariables = new Dictionary<string, string?>(),
        });

        var browserProvider = new FakeBrowserProvider { Browser = browser.Object };
        return AutomationSession.StartAsync(settings, new AutomationSessionOptions
        {
            FileSystem = files,
            TimeProvider = time,
            Logger = logger,
            RunId = "20261031-142500-abcd",
            Environment = new RunEnvironment(null, null, null, null, "runner"),
            BrowserProviderFactory = (_, _) => Task.FromResult<IBrowserProvider>(browserProvider),
            TargetPlaceholders = targetPlaceholders is null ? null : _ => targetPlaceholders,
        });
    }

    // A root of the snapshot: its count, First (itself), its password fields and its snapshot, each call in calls.
    private Mock<ILocator> Root(string selector)
    {
        var fields = new Mock<ILocator>();
        fields.Setup(current => current.EvaluateAllAsync<string?[]>(AriaSnapshots.PasswordValues, It.IsAny<object?>())).Returns(() =>
        {
            calls.Add($"passwords {selector}");
            return Passwords();
        });

        var root = new Mock<ILocator>();
        root.Setup(current => current.CountAsync()).Returns(() =>
        {
            calls.Add($"count {selector}");
            return Task.FromResult(selector == AriaSnapshots.BodyRoot ? 1 : RootCount);
        });
        root.SetupGet(current => current.First).Returns(() => root.Object);
        root.Setup(current => current.Locator(AriaSnapshots.PasswordFields, It.IsAny<LocatorLocatorOptions?>())).Returns(fields.Object);
        root.Setup(current => current.AriaSnapshotAsync(It.IsAny<LocatorAriaSnapshotOptions?>())).Returns((LocatorAriaSnapshotOptions? options) =>
        {
            calls.Add($"snapshot {selector}");
            timeouts.Add(options?.Timeout);
            return Snapshot(selector);
        });
        return root;
    }

    private Mock<IBrowserContext> NewContext()
    {
        var tracing = new Mock<ITracing>();
        tracing.Setup(current => current.StartAsync(It.IsAny<TracingStartOptions?>())).Callback(() => calls.Add("tracing.start")).Returns(Task.CompletedTask);
        tracing.Setup(current => current.GroupAsync(It.IsAny<string>(), It.IsAny<TracingGroupOptions?>())).Callback((string name, TracingGroupOptions? _) => calls.Add($"group {name}")).ReturnsAsync(Mock.Of<IAsyncDisposable>());
        tracing.Setup(current => current.GroupEndAsync()).Callback(() => calls.Add("groupEnd")).Returns(Task.CompletedTask);
        tracing.Setup(current => current.StopAsync(It.IsAny<TracingStopOptions?>())).Callback(() => calls.Add("tracing.stop")).Returns(Task.CompletedTask);

        var context = new Mock<IBrowserContext>();
        context.SetupGet(current => current.Tracing).Returns(tracing.Object);
        context.SetupGet(current => current.Pages).Returns([page.Object]);
        context.Setup(current => current.NewPageAsync()).ReturnsAsync(page.Object);
        context.Setup(current => current.CloseAsync(It.IsAny<BrowserContextCloseOptions?>())).Callback(() => calls.Add("context.close")).Returns(Task.CompletedTask);
        return context;
    }
}
