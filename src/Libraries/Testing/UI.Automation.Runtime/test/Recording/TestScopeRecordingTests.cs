using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using _42.Testing.UI.Automation.Runtime.Access;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Playwright;
using Moq;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

public sealed class TestScopeRecordingTests
{
    private static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");

    private readonly MockFileSystem files = new();
    private readonly FakeTimeProvider time = new(TestData.Start);
    private readonly ListLogger logger = new();
    private readonly Mock<IBrowser> browser = new();
    private readonly List<string> calls = [];
    private TraceFixture trace = new();

    public TestScopeRecordingTests()
    {
        browser.Setup(current => current.NewContextAsync(It.IsAny<BrowserNewContextOptions?>())).ReturnsAsync(() => NewContext().Object);
    }

    [Fact]
    public async Task Recording_TracesWithoutScreenshots_ThenRecordsThePage_AndWritesTheTimelineAndCaptions()
    {
        await using var session = await StartAsync(Settings(recording: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        scope.IsRecording.ShouldBeTrue();

        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        await scope.BecauseAsync("the form opens", TestContext.Current.CancellationToken);
        await scope.StepAsync("Type the key", 3, TestContext.Current.CancellationToken);
        trace = Trace();
        var report = await scope.EndAsync(TestOutcome.Passed);

        calls.ShouldBe(
        [
            "tracing.start screenshots=False snapshots=True",
            "screencast.start recording.webm 1280x800 q80",
            "actions.show Bottom 800",
            "group Step 1 · Open the form",
            "chapter Step 1 · Open the form | ",
            "group Because: the form opens",
            "groupEnd",
            "groupEnd",
            "group Step 3 · Type the key",
            "chapter Step 3 · Type the key | ",
            "groupEnd",
            "screencast.stop",
            "tracing.stop trace.zip",
            "context.close",
        ]);
        report.Artifacts.Select(artifact => (artifact.Name, artifact.Kind)).ShouldBe(
        [
            ("recording.webm", ArtifactKind.Video),
            ("timeline.json", ArtifactKind.Timeline),
            ("recording.vtt", ArtifactKind.Subtitles),
            ("chapters.vtt", ArtifactKind.Subtitles),
            ("recording.srt", ArtifactKind.Subtitles),
        ]);
        files.File.Exists(files.Path.Combine(scope.Artifacts.Directory, "trace.zip")).ShouldBeFalse();

        using var timeline = JsonDocument.Parse(await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, "timeline.json"), TestContext.Current.CancellationToken));
        var root = timeline.RootElement;
        root.GetProperty("schema").GetString().ShouldBe("42.ui-automation.timeline.v1");
        root.GetProperty("run").GetProperty("runId").GetString().ShouldBe("20261031-142500-abcd");
        root.GetProperty("steps").GetArrayLength().ShouldBe(2);
        root.GetProperty("steps")[1].GetProperty("events")[0].GetProperty("text").GetString().ShouldBe("click button \"Go\"");
        (await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, "chapters.vtt"), TestContext.Current.CancellationToken))
            .ShouldContain("Step 3 · Type the key");
    }

    [Fact]
    public async Task Recording_ShowsTheExpectedResultOfTheCaseStep_OnItsCard()
    {
        var source = new FakeStepSource("Fake", new Dictionary<string, IReadOnlyList<TestCaseStep>> { ["2"] = [new TestCaseStep(1, "Open the form", "The field \"Keys\" is shown")] });
        await using var session = await StartAsync(Settings(recording: true, reporting: true), new FakeStepSource.Provider(source));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        await scope.StepAsync("Something else", 2, TestContext.Current.CancellationToken);
        await scope.EndAsync(TestOutcome.Passed);

        calls.ShouldContain("chapter Step 1 · Open the form | Expected: The field \"Keys\" is shown");
        calls.ShouldContain("chapter Step 2 · Something else | ");
        scope.Steps[0].Expected.ShouldBe("The field \"Keys\" is shown");
    }

    [Fact]
    public async Task Recording_HidesTheSecrets_OnTheStepCard()
    {
        var source = new FakeStepSource("Fake", new Dictionary<string, IReadOnlyList<TestCaseStep>> { ["2"] = [new TestCaseStep(1, "Use the token", "tok-123456 is accepted")] });
        await using var session = await StartAsync(Settings(recording: true, reporting: true), new FakeStepSource.Provider(source));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        scope.AddSecret("tok-123456");

        await scope.StepAsync("Use tok-123456", 1, TestContext.Current.CancellationToken);
        await scope.EndAsync(TestOutcome.Passed);

        calls.ShouldContain("chapter Step 1 · Use *** | Expected: *** is accepted");
        calls.ShouldNotContain(call => call.StartsWith("chapter", StringComparison.Ordinal) && call.Contains("tok-123456", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Recording_WithoutChapterCards_ShowsNoCard_AndDoesNotHoldBetweenSteps()
    {
        await using var session = await StartAsync(Settings(recording: true, chapterCards: false, stepHoldMs: 60000));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        await scope.StepAsync("Type the key", 2, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await scope.EndAsync(TestOutcome.Passed);

        calls.ShouldNotContain(call => call.StartsWith("chapter ", StringComparison.Ordinal));
        calls.ShouldContain("group Step 2 · Type the key");
        scope.Steps.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Timeline_NamesEachCase_WithItsTitleAndLink()
    {
        var source = new FakeStepSource("Fake", new Dictionary<string, IReadOnlyList<TestCaseStep>> { ["2"] = [new TestCaseStep(1, "Open the form", null)] });
        source.Details["2"] = ("Bulk create a responsibility", new Uri("https://cases.example/p/tcf/10/tc/2"));
        await using var session = await StartAsync(Settings(recording: true, reporting: true), new FakeStepSource.Provider(source));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null), new TestCaseLink("7", "Other")));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        trace = Trace();

        await scope.EndAsync(TestOutcome.Passed);

        using var timeline = JsonDocument.Parse(await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, "timeline.json"), TestContext.Current.CancellationToken));
        var cases = timeline.RootElement.GetProperty("test").GetProperty("cases");
        cases[0].GetProperty("title").GetString().ShouldBe("Bulk create a responsibility");
        cases[0].GetProperty("url").GetString().ShouldBe("https://cases.example/p/tcf/10/tc/2");
        cases[1].GetProperty("id").GetString().ShouldBe("7");
        cases[1].TryGetProperty("url", out _).ShouldBeFalse();
        source.Reads.ShouldBe(1);
    }

    [Fact]
    public async Task Recording_HidesTheActionLabels_AroundASecret()
    {
        await using var session = await StartAsync(Settings(recording: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        calls.Clear();

        await using (await scope.HideActionsAsync())
        {
            await using (await scope.HideActionsAsync())
            {
                calls.Add("fill");
            }
        }

        calls.ShouldBe(["actions.hide", "fill", "actions.show Bottom 800"]);
        await scope.EndAsync(TestOutcome.Passed);
    }

    [Fact]
    public async Task Recording_ShowsNoActionLabels_ForATestThatSignsInItself()
    {
        await using var session = await StartAsync(Settings(recording: true, signIn: "AuthKit"), signInFlow: new FakeSignInFlow());
        var scope = TestScope.Create(session, TestData.Identity("SignIn"), new TestScopeOptions { SignedIn = false });
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        calls.ShouldNotContain(call => call.StartsWith("actions.show", StringComparison.Ordinal));
        (await scope.HideActionsAsync()).ShouldNotBeNull();
        calls.ShouldNotContain("actions.hide");
        await scope.EndAsync(TestOutcome.Passed);
    }

    [Fact]
    public async Task Recording_IsOff_ForAScopeThatIsNotATestOfItsOwn()
    {
        await using var session = await StartAsync(Settings(recording: true));
        var scope = TestScope.Create(session, TestData.Identity("Check"), new TestScopeOptions { Record = false });
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.StepAsync("Check the target", null, TestContext.Current.CancellationToken);
        var report = await scope.EndAsync(TestOutcome.Passed);

        scope.IsRecording.ShouldBeFalse();
        calls.ShouldBe(["context.close"]);
        report.Artifacts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Report_NamesTheStepThatWasRunning_WhenTheTestFailed()
    {
        await using var session = await StartAsync(Settings(recording: false));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        await scope.StepAsync("Click \"Create\"", 4, TestContext.Current.CancellationToken);
        await scope.BecauseAsync("nothing without a trace", TestContext.Current.CancellationToken);
        var report = await scope.EndAsync(TestOutcome.Failed, new InvalidOperationException("Boom"));

        report.Failure.ShouldNotBeNull().Message.ShouldBe("Step 4 · Click \"Create\": Boom");
        calls.ShouldBe(["context.close"]);
        scope.Steps.Select(step => step.Label).ShouldBe(["Step 1 · Open the form", "Step 4 · Click \"Create\""]);
    }

    [Fact]
    public async Task Report_RedactsTheStepItNames()
    {
        await using var session = await StartAsync(Settings(recording: false));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        scope.AddSecret("tok-123456");

        await scope.StepAsync("Use tok-123456", 1, TestContext.Current.CancellationToken);
        var report = await scope.EndAsync(TestOutcome.Failed, new InvalidOperationException("Boom"));

        report.Failure.ShouldNotBeNull().Message.ShouldBe("Step 1 · Use ***: Boom");
    }

    [Fact]
    public async Task Step_RefusesAStepNumberBelowOne_AndAScopeThatHasNotBegun()
    {
        await using var session = await StartAsync(Settings(recording: false));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));

        await Should.ThrowAsync<InvalidOperationException>(() => scope.StepAsync("Too early", 1, TestContext.Current.CancellationToken));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => scope.StepAsync("Zero", 0, TestContext.Current.CancellationToken));
        await scope.EndAsync(TestOutcome.Passed);
    }

    [Fact]
    public async Task Publish_SendsTheRecordingOfAPassedTest_AndListsItInRecordingsJsonl()
    {
        var publisher = new FakeRecordingPublisher();
        files.AddFile(files.Path.Combine(BaseDirectory, "recording-selection.json"), new MockFileData("""{ "base": "origin/main", "tests": [ { "test": "SampleTests.Bulk", "cases": [ "2" ], "area": "Annotations", "sourceHash": "sha256:abc", "source": "src/Tests/SampleTests.cs", "line": 12 } ] }"""));
        await using var session = await StartAsync(Settings(recording: true, publish: true, tests: "recording-selection.json"), new FakeRecordingPublisher.Provider(publisher));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        await scope.StepAsync("Type the key", 3, TestContext.Current.CancellationToken);
        trace = Trace();

        await scope.EndAsync(TestOutcome.Passed);

        var submission = publisher.Submissions.ShouldHaveSingleItem();
        submission.Commit.ShouldBe("3a6b6db6fa59593bbec879394eb853051bc2180f");
        submission.Files.Select(file => file.Name).ShouldBe(["recording.webm", "timeline.json", "recording.vtt", "chapters.vtt", "recording.srt"]);
        var log = await files.File.ReadAllLinesAsync(files.Path.Combine(session.RunDirectory, AutomationSession.RecordingLogFileName), TestContext.Current.CancellationToken);
        log.ShouldHaveSingleItem().ShouldContain("\"test\":\"SampleTests.Bulk\"");
        log[0].ShouldContain("\"case\":\"2\"");

        using var timeline = JsonDocument.Parse(await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, "timeline.json"), TestContext.Current.CancellationToken));
        timeline.RootElement.GetProperty("test").GetProperty("sourceHash").GetString().ShouldBe("sha256:abc");
        timeline.RootElement.GetProperty("test").GetProperty("source").GetProperty("path").GetString().ShouldBe("src/Tests/SampleTests.cs");
        timeline.RootElement.GetProperty("test").GetProperty("source").GetProperty("line").GetInt32().ShouldBe(12);
        timeline.RootElement.GetProperty("run").GetProperty("commit").GetString().ShouldBe("3a6b6db6fa59593bbec879394eb853051bc2180f");
        timeline.RootElement.GetProperty("run").GetProperty("branch").GetString().ShouldBe("feat/424-375");
        timeline.RootElement.GetProperty("run").GetProperty("pullRequest").GetString().ShouldBe("238");
        timeline.RootElement.GetProperty("run").GetProperty("os").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Publish_RunsAfterTheBrowserIsReleased_AndLogsTheCaseThatFailed()
    {
        var publisher = new FakeRecordingPublisher(onPublish: () => calls.Add("publish"), failingCase: "18");
        await using var session = await StartAsync(Settings(recording: true, publish: true), new FakeRecordingPublisher.Provider(publisher));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null), new TestCaseLink("18", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        trace = Trace();

        await scope.EndAsync(TestOutcome.Passed);

        calls.ShouldContain("context.close");
        calls.IndexOf("publish").ShouldBeGreaterThan(calls.IndexOf("context.close"));
        var log = await files.File.ReadAllLinesAsync(files.Path.Combine(session.RunDirectory, AutomationSession.RecordingLogFileName), TestContext.Current.CancellationToken);
        log.Length.ShouldBe(2);
        log[0].ShouldContain("\"error\":null");
        log[1].ShouldContain("\"error\":\"Testiny answered 500\"");
    }

    [Fact]
    public async Task Publish_LeavesOutATestThatDidNotPass()
    {
        var publisher = new FakeRecordingPublisher();
        await using var session = await StartAsync(Settings(recording: true, publish: true), new FakeRecordingPublisher.Provider(publisher));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        await scope.StepAsync("Type the key", 3, TestContext.Current.CancellationToken);
        trace = Trace();

        await scope.EndAsync(TestOutcome.Failed, new InvalidOperationException("Boom"));

        publisher.Submissions.ShouldBeEmpty();
        files.File.Exists(files.Path.Combine(session.RunDirectory, AutomationSession.RecordingLogFileName)).ShouldBeFalse();
    }

    [Fact]
    public async Task Publish_StopsTheSession_WithoutASystemThatKeepsRecordings()
    {
        var exception = await Should.ThrowAsync<UiAutomationSettingsException>(() => StartAsync(Settings(recording: true, publish: true)));

        exception.Message.ShouldContain("Recording:Publish needs a system that keeps recordings");
    }

    private static string Settings(bool recording, bool reporting = false, string signIn = "None", bool publish = false, string? tests = null, bool chapterCards = true, int stepHoldMs = 0)
    {
        var publishing = publish ? ", \"Publish\": true, \"Commit\": \"3a6b6db6fa59593bbec879394eb853051bc2180f\", \"Branch\": \"feat/424-375\", \"PullRequest\": \"238\"" : string.Empty;
        var selection = tests is null ? string.Empty : $", \"Tests\": \"{tests}\"";
        return $$"""
            {
              "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "{{signIn}}" },
              "Execution": { "Trace": "Off", "Screenshot": "Off" },
              "Users": { "Pool": [ { "Email": "ada@example.test", "Password": "pw-1" } ] },
              "Recording": { "Enabled": {{(recording ? "true" : "false")}}, "ChapterCards": {{(chapterCards ? "true" : "false")}}, "StepHoldMs": {{stepHoldMs}}, "EndHoldMs": 0{{publishing}}{{selection}} },
              "Reporting": { "Fake": { "ProjectId": {{(reporting ? "1" : "0")}} } }
            }
            """;
    }

    // The trace Tracing.StopAsync writes: the screencast from 1000, step 1 from 1010, step 2 from 3000 with a click.
    private static TraceFixture Trace()
    {
        var fixture = new TraceFixture();
        fixture.Call("Page", "screencastStart", 990, 1000);
        var first = fixture.Group("Step 1 · Open the form", 1010);
        fixture.Expect("internal:label=\"Keys\"i", "to.be.visible", 1500, 1600, first);
        fixture.EndGroup(first, 3000);
        var second = fixture.Group("Step 3 · Type the key", 3000);
        fixture.Call("Frame", "click", 3500, 3600, new { selector = "internal:role=button[name=\"Go\"i]" }, parentId: second);
        fixture.EndGroup(second, 5000);
        fixture.Call("Page", "screencastStop", 5000, 5100);
        return fixture;
    }

    private Task<AutomationSession> StartAsync(string settingsJson, ITestRunReporterProvider? provider = null, ISignInFlow? signInFlow = null)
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
            SignInFlows = signInFlow is null ? [] : [signInFlow],
            ReporterProviders = provider is null ? [] : [provider],
            FileSystem = files,
            TimeProvider = time,
            Logger = logger,
            RunId = "20261031-142500-abcd",
            Environment = new RunEnvironment(null, null, null, null, "runner"),
            BrowserProviderFactory = (_, _) => Task.FromResult<IBrowserProvider>(browserProvider),
        });
    }

    private Mock<IBrowserContext> NewContext()
    {
        var tracing = new Mock<ITracing>();
        tracing.Setup(current => current.StartAsync(It.IsAny<TracingStartOptions?>())).Callback((TracingStartOptions? options) => calls.Add($"tracing.start screenshots={options?.Screenshots} snapshots={options?.Snapshots}")).Returns(Task.CompletedTask);
        tracing.Setup(current => current.GroupAsync(It.IsAny<string>(), It.IsAny<TracingGroupOptions?>())).Callback((string name, TracingGroupOptions? _) => calls.Add($"group {name}")).ReturnsAsync(Mock.Of<IAsyncDisposable>());
        tracing.Setup(current => current.GroupEndAsync()).Callback(() => calls.Add("groupEnd")).Returns(Task.CompletedTask);
        tracing.Setup(current => current.StopAsync(It.IsAny<TracingStopOptions?>())).Returns((TracingStopOptions? options) =>
        {
            if (options?.Path is { } path)
            {
                calls.Add($"tracing.stop {files.Path.GetFileName(path)}");
                trace.WriteZip(files, path);
            }
            else
            {
                calls.Add("tracing.stop");
            }

            return Task.CompletedTask;
        });

        var screencast = new Mock<IScreencast>();
        string? videoPath = null;
        screencast.Setup(current => current.StartAsync(It.IsAny<ScreencastStartOptions?>())).Callback((ScreencastStartOptions? options) =>
        {
            videoPath = options?.Path;
            calls.Add($"screencast.start {files.Path.GetFileName(videoPath)} {options?.Size?.Width}x{options?.Size?.Height} q{options?.Quality}");
        }).ReturnsAsync(Mock.Of<IAsyncDisposable>());
        screencast.Setup(current => current.ShowActionsAsync(It.IsAny<ScreencastShowActionsOptions?>())).Callback((ScreencastShowActionsOptions? options) => calls.Add($"actions.show {options?.Position} {options?.Duration}")).ReturnsAsync(Mock.Of<IAsyncDisposable>());
        screencast.Setup(current => current.HideActionsAsync()).Callback(() => calls.Add("actions.hide")).Returns(Task.CompletedTask);
        screencast.Setup(current => current.ShowChapterAsync(It.IsAny<string>(), It.IsAny<ScreencastShowChapterOptions?>())).Callback((string title, ScreencastShowChapterOptions? options) => calls.Add($"chapter {title} | {options?.Description}")).Returns(Task.CompletedTask);
        screencast.Setup(current => current.StopAsync()).Callback(() =>
        {
            calls.Add("screencast.stop");
            files.AddFile(videoPath!, new MockFileData([0x1a, 0x45, 0xdf, 0xa3]));
        }).Returns(Task.CompletedTask);

        var page = new Mock<IPage>();
        page.SetupGet(current => current.Screencast).Returns(screencast.Object);
        page.SetupGet(current => current.Url).Returns("https://admin.example.test/orgs");

        var context = new Mock<IBrowserContext>();
        context.SetupGet(current => current.Tracing).Returns(tracing.Object);
        context.SetupGet(current => current.Pages).Returns([page.Object]);
        context.Setup(current => current.NewPageAsync()).ReturnsAsync(page.Object);
        context.Setup(current => current.CloseAsync(It.IsAny<BrowserContextCloseOptions?>())).Callback(() => calls.Add("context.close")).Returns(Task.CompletedTask);
        return context;
    }
}
