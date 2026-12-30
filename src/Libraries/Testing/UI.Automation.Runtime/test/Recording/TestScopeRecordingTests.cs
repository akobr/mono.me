using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using _42.Testing.UI.Automation.Runtime.Access;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Recording.Terminal;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Playwright;
using Moq;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

public sealed partial class TestScopeRecordingTests
{
    // A terminal recording on a quick clock: no lead, typing or pauses.
    private const string QuickTerminal = "{ \"LeadMs\": 0, \"TypingMs\": 0, \"CommandPauseMs\": 0, \"RunPauseMs\": 0, \"VerificationMs\": 10 }";

    private static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");

    private readonly MockFileSystem files = new();
    private readonly FakeTimeProvider time = new(TestData.Start);
    private readonly ListLogger logger = new();
    private readonly Mock<IBrowser> browser = new();
    private readonly List<string> calls = [];
    private TraceFixture trace = new();
    private bool traceIsGone;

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
            ("input.json", ArtifactKind.InputModel),
            ("output.json", ArtifactKind.OutputModel),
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
    public async Task Verify_IsAGroupAroundTheCheck_WithItsReasonWhenItFails()
    {
        await using var session = await StartAsync(Settings(recording: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Export", 1, TestContext.Current.CancellationToken);
        scope.AddSecret("tok-123456");
        calls.Clear();

        await scope.VerifyAsync(" the page copied \"tok-123456\" ", () => Checked("copied"));
        var exception = await Should.ThrowAsync<InvalidOperationException>(() => scope.VerifyAsync(
            "the file has its name",
            async () =>
            {
                await Checked("name");
                throw new InvalidOperationException("\nIt is named tok-123456.\nmore");
            }));

        exception.Message.ShouldBe("\nIt is named tok-123456.\nmore");
        calls.ShouldBe(
        [
            "group Verify: the page copied \"***\"",
            "check copied",
            "groupEnd",
            "group Verify: the file has its name",
            "check name",
            "group Failed: It is named ***.",
            "groupEnd",
            "groupEnd",
        ]);
    }

    // Playwright ends an open group without an error, so a check that hangs would look like a passed one.
    [Fact]
    public async Task Verify_IsAFailedCheck_WhenTheTestEndsBeforeIt()
    {
        await using var session = await StartAsync(Settings(recording: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Export", 1, TestContext.Current.CancellationToken);
        await scope.VerifyAsync("the menu is open", () => Task.CompletedTask);
        calls.Clear();

        var answer = new TaskCompletionSource();
        var check = scope.VerifyAsync("the page answers", () => answer.Task);
        await scope.EndAsync(TestOutcome.Timeout);

        calls.Take(5).ShouldBe(
        [
            "group Verify: the page answers",
            "group Failed: the test ended before the check did",
            "groupEnd",
            "groupEnd",
            "groupEnd",
        ]);

        answer.SetResult();
        await check;
    }

    // A sentence may quote a whole document, and a secret in it may go over several lines.
    [Fact]
    public async Task Verify_WritesALongTextOnOneLine_AndCutsItOnlyAfterTheSecrets()
    {
        await using var session = await StartAsync(Settings(recording: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        scope.AddSecret("-----BEGIN KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASC\n-----END KEY-----");
        calls.Clear();

        await scope.VerifyAsync(
            $"the page copied \"{{\n  \"key\": \"-----BEGIN KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASC\n-----END KEY-----\"\n}}{new string('x', 2_000)}\"",
            () => Task.CompletedTask);

        var title = calls[0];
        title.ShouldStartWith("group Verify: the page copied \"{ \"key\": \"***\" }xxx");
        title.ShouldEndWith("x…");
        title.Length.ShouldBe("group Verify: ".Length + TestScope.MaxSentenceLength + 1);
    }

    [Fact]
    public async Task Verify_OnlyRunsTheCheck_WithoutATrace()
    {
        await using var session = await StartAsync(Settings(recording: false));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.VerifyAsync("the check runs", () => Checked("once"));

        calls.ShouldBe(["check once"]);
    }

    // The trace of a page that is gone takes no group: the check's own exception is the one the test fails with.
    [Fact]
    public async Task Verify_KeepsTheChecksException_WhenTheTraceIsGone()
    {
        await using var session = await StartAsync(Settings(recording: true));
        var scope = TestScope.Create(session, TestData.Identity("Bulk"));
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        (await Should.ThrowAsync<InvalidOperationException>(() => scope.VerifyAsync(
            "the page answers",
            () =>
            {
                traceIsGone = true;
                throw new InvalidOperationException("No answer.");
            }))).Message.ShouldBe("No answer.");
    }

    [Fact]
    public async Task Verify_IsACaptionOfATerminalRecording()
    {
        await using var session = await StartAsync(Settings(recording: true, terminal: QuickTerminal));
        var scope = TestScope.Create(session, TestData.Identity("Version"), new TestScopeOptions { Browser = false });
        await scope.BeginAsync(TestContext.Current.CancellationToken);

        await scope.VerifyAsync("the list has 3 annotations", () => Task.CompletedTask);
        await Should.ThrowAsync<InvalidOperationException>(() => scope.VerifyAsync("the list is empty", () => throw new InvalidOperationException("It has 3.")));

        scope.Terminal!.Entries.Select(entry => (entry.Text, entry.Passed, entry.Error)).ShouldBe([("the list has 3 annotations", true, null), ("the list is empty", false, "It has 3.")]);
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
    public async Task Terminal_OfAScopeWithoutABrowser_BecomesACastAVideoAndATimeline()
    {
        await using var session = await StartAsync(Settings(recording: true, terminal: QuickTerminal));
        var scope = TestScope.Create(session, TestData.Identity("Version", new TestCaseLink("12", null)), new TestScopeOptions { Browser = false, LeaseUser = false });
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        var terminal = scope.Terminal.ShouldNotBeNull();
        scope.IsRecording.ShouldBeTrue();

        await scope.StepAsync("Show the version", 1, TestContext.Current.CancellationToken);
        terminal.Run(new TerminalRun("sform --version", [new TerminalLine(TimeSpan.Zero, "1.2.3")], 0, TimeSpan.FromSeconds(1)));
        terminal.Verification("sform succeeded (exit 0)", true);
        await scope.EndAsync(TestOutcome.Passed);

        calls.ShouldBe(
        [
            "content",
            "evaluate options => window.setup(options)",
            "screencast.start recording.webm 1280x800 q80",
            "evaluate events => window.play(events)",
            "screencast.stop",
            "context.close",
        ]);
        var cast = await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, TestScope.CastFileName), TestContext.Current.CancellationToken);
        cast.ShouldContain("\"m\", \"Step 1 · Show the version\"");
        cast.ShouldContain("\"o\", \"1.2.3\\r\\n\"");
        scope.Artifacts.Artifacts.Select(artifact => artifact.Name).ShouldBe(["recording.cast", "recording.log", "recording.webm", "timeline.json", "recording.vtt", "chapters.vtt", "recording.srt", "input.json", "output.json"], ignoreOrder: true);

        using var timeline = JsonDocument.Parse(await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, "timeline.json"), TestContext.Current.CancellationToken));
        var step = timeline.RootElement.GetProperty("steps")[0];
        step.GetProperty("title").GetString().ShouldBe("Show the version");
        step.GetProperty("events").EnumerateArray().Select(item => item.GetProperty("text").GetString()).ShouldBe(["sform --version", "sform succeeded (exit 0)"]);
        timeline.RootElement.GetProperty("video").GetProperty("file").GetString().ShouldBe("recording.webm");
        (await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, "recording.vtt"), TestContext.Current.CancellationToken)).ShouldContain("✔ sform succeeded (exit 0)");
    }

    [Fact]
    public async Task Terminal_WithoutARun_RecordsNothing()
    {
        await using var session = await StartAsync(Settings(recording: true, terminal: QuickTerminal));
        var scope = TestScope.Create(session, TestData.Identity("Plain"), new TestScopeOptions { Browser = false, LeaseUser = false });
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Check the catalogue", 1, TestContext.Current.CancellationToken);

        await scope.EndAsync(TestOutcome.Passed);

        calls.ShouldBeEmpty();
        scope.Artifacts.Artifacts.Select(artifact => artifact.Name).ShouldBe(["input.json", "output.json"]);
    }

    [Fact]
    public async Task Terminal_IsPublishedWithItsCast()
    {
        var publisher = new FakeRecordingPublisher();
        await using var session = await StartAsync(Settings(recording: true, publish: true, terminal: QuickTerminal), new FakeRecordingPublisher.Provider(publisher));
        var scope = TestScope.Create(session, TestData.Identity("Version", new TestCaseLink("12", null)), new TestScopeOptions { Browser = false, LeaseUser = false });
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        scope.Terminal!.Run(new TerminalRun("sform --version", [], 0, TimeSpan.Zero));

        await scope.EndAsync(TestOutcome.Passed);

        publisher.Submissions.ShouldHaveSingleItem().Files.Select(file => file.Name).ShouldBe(["recording.cast", "recording.log", "recording.webm", "timeline.json", "recording.vtt", "chapters.vtt", "recording.srt", "input.json", "output.json"], ignoreOrder: true);
    }

    [Fact]
    public async Task Timeline_NamesEachCase_WithItsTitleAndLink()
    {
        var source = new FakeStepSource("Fake", new Dictionary<string, IReadOnlyList<TestCaseStep>> { ["2"] = [new TestCaseStep(1, "Open the form", null)] });
        source.Details["2"] = ("Bulk create a responsibility", new Uri("https://cases.example/p/tc/2"));
        await using var session = await StartAsync(Settings(recording: true, reporting: true), new FakeStepSource.Provider(source));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null), new TestCaseLink("7", "Other")));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        trace = Trace();

        await scope.EndAsync(TestOutcome.Passed);

        using var timeline = JsonDocument.Parse(await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, "timeline.json"), TestContext.Current.CancellationToken));
        var cases = timeline.RootElement.GetProperty("test").GetProperty("cases");
        cases[0].GetProperty("title").GetString().ShouldBe("Bulk create a responsibility");
        cases[0].GetProperty("url").GetString().ShouldBe("https://cases.example/p/tc/2");
        cases[1].GetProperty("id").GetString().ShouldBe("7");
        cases[1].TryGetProperty("url", out _).ShouldBeFalse();
        source.Reads.ShouldBe(1);
    }

    // A link by an alias names the case by its own id, and the system of the source that resolved it; a link by the
    // case's id keeps its system.
    [Fact]
    public async Task Timeline_NamesACaseLinkedByAnAlias_ByItsOwnId()
    {
        var source = new FakeStepSource("Fake", new Dictionary<string, IReadOnlyList<TestCaseStep>> { ["SCH-TYP-06"] = [new TestCaseStep(1, "Restore version 1", null)] });
        source.Aliases["491"] = "SCH-TYP-06";
        source.Details["SCH-TYP-06"] = ("Restore an earlier version", new Uri("https://github.example/cases/SCH-TYP-06.md"));
        await using var session = await StartAsync(Settings(recording: true, reporting: true), new FakeStepSource.Provider(source));
        var scope = TestScope.Create(session, TestData.Identity("Restore", new TestCaseLink("491", null), new TestCaseLink("SCH-TYP-06", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Restore version 1", 1, TestContext.Current.CancellationToken);
        trace = Trace();

        await scope.EndAsync(TestOutcome.Passed);

        using var timeline = JsonDocument.Parse(await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, "timeline.json"), TestContext.Current.CancellationToken));
        var cases = timeline.RootElement.GetProperty("test").GetProperty("cases");
        cases[0].GetProperty("id").GetString().ShouldBe("SCH-TYP-06");
        cases[0].GetProperty("system").GetString().ShouldBe("Fake");
        cases[0].GetProperty("title").GetString().ShouldBe("Restore an earlier version");
        cases[1].GetProperty("id").GetString().ShouldBe("SCH-TYP-06");
        cases[1].TryGetProperty("system", out _).ShouldBeFalse();
    }

    // A recorded attempt keeps both models whatever Output:Keep says: its set is published with them.
    [Fact]
    public async Task Recording_KeepsTheModels_WhenOutputKeepsThemOnlyOnFailure()
    {
        await using var session = await StartAsync(Settings(recording: true, output: "{ \"Keep\": \"OnFailure\" }"));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        trace = Trace();

        var report = await scope.EndAsync(TestOutcome.Passed);

        report.Artifacts.Where(artifact => artifact.Kind is ArtifactKind.InputModel or ArtifactKind.OutputModel).Select(artifact => artifact.Name).ShouldBe(["input.json", "output.json"]);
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
        submission.Files.Select(file => file.Name).ShouldBe(["recording.webm", "timeline.json", "recording.vtt", "chapters.vtt", "recording.srt", "input.json", "output.json"]);
        var log = await files.File.ReadAllLinesAsync(files.Path.Combine(session.RunDirectory, AutomationSession.RecordingLogFileName), TestContext.Current.CancellationToken);
        log.ShouldHaveSingleItem().ShouldContain("\"test\":\"SampleTests.Bulk\",\"variant\":null");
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

    // The recording script joins the lines on test, <Class>.<Method>: a variant keeps it, and names itself in variant.
    [Fact]
    public async Task Publish_OfAVariant_GivesThePublisherItsVariant_AndNamesItInRecordingsJsonl()
    {
        var publisher = new FakeRecordingPublisher();
        await using var session = await StartAsync(Settings(recording: true, publish: true), new FakeRecordingPublisher.Provider(publisher));
        var test = TestData.Identity("Bulk", new TestCaseLink("2", null)) with { DisplayName = "Bulk(two-words)", Variant = "two-words" };
        var scope = TestScope.Create(session, test);
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        trace = Trace();

        await scope.EndAsync(TestOutcome.Passed);

        publisher.Submissions.ShouldHaveSingleItem().Test.Variant.ShouldBe("two-words");
        var log = await files.File.ReadAllLinesAsync(files.Path.Combine(session.RunDirectory, AutomationSession.RecordingLogFileName), TestContext.Current.CancellationToken);
        log.ShouldHaveSingleItem().ShouldContain("\"test\":\"SampleTests.Bulk\",\"variant\":\"two-words\",\"system\":");
        log[0].ShouldContain("\"case\":\"2\"");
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

    // The set has the two models by their kinds; a text the test attached stays an artifact of the attempt only.
    [Fact]
    public async Task Publish_SendsBothModels_ButNoTextTheTestAttached()
    {
        var publisher = new FakeRecordingPublisher();
        await using var session = await StartAsync(Settings(recording: true, publish: true), new FakeRecordingPublisher.Provider(publisher));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        await scope.AttachTextAsync("notes.txt", "a note", cancellationToken: TestContext.Current.CancellationToken);
        trace = Trace();

        var report = await scope.EndAsync(TestOutcome.Passed);

        report.Artifacts.Select(artifact => artifact.Name).ShouldContain("notes.txt");
        var submitted = publisher.Submissions.ShouldHaveSingleItem().Files;
        submitted.ShouldNotContain(file => file.Name == "notes.txt");
        submitted.Where(file => file.Kind is ArtifactKind.InputModel or ArtifactKind.OutputModel).Select(file => (file.Name, file.Kind))
            .ShouldBe([("input.json", ArtifactKind.InputModel), ("output.json", ArtifactKind.OutputModel)]);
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

    private static string Settings(bool recording, bool reporting = false, string signIn = "None", bool publish = false, string? tests = null, bool chapterCards = true, int stepHoldMs = 0, string? terminal = null, string? review = null, string? output = null)
    {
        var outputSection = output is null ? string.Empty : $"\"Output\": {output},";
        var publishing = publish ? ", \"Publish\": true, \"Commit\": \"3a6b6db6fa59593bbec879394eb853051bc2180f\", \"Branch\": \"feat/424-375\", \"PullRequest\": \"238\"" : string.Empty;
        var selection = tests is null ? string.Empty : $", \"Tests\": \"{tests}\"";
        selection += terminal is null ? string.Empty : $", \"Terminal\": {terminal}";
        selection += review is null ? string.Empty : $", \"Review\": {review}";
        return $$"""
            {
              "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "{{signIn}}" },
              "Execution": { "Trace": "Off", "Screenshot": "Off" },
              "Users": { "Pool": [ { "Email": "ada@example.test", "Password": "pw-1" } ] },{{outputSection}}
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

    private Task<AutomationSession> StartAsync(string settingsJson, ITestRunReporterProvider? provider = null, ISignInFlow? signInFlow = null, IRecordingReviewerProvider? reviewer = null)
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
            TestManagementProviders = provider is null ? [] : [provider],
            RecordingReviewerProviders = reviewer is null ? [] : [reviewer],
            FileSystem = files,
            TimeProvider = time,
            Logger = logger,
            RunId = "20261031-142500-abcd",
            Environment = new RunEnvironment(null, null, null, null, "runner"),
            BrowserProviderFactory = (_, _) => Task.FromResult<IBrowserProvider>(browserProvider),
        });
    }

    private Task Checked(string what)
    {
        calls.Add($"check {what}");
        return Task.CompletedTask;
    }

    private Mock<IBrowserContext> NewContext()
    {
        var tracing = new Mock<ITracing>();
        tracing.Setup(current => current.StartAsync(It.IsAny<TracingStartOptions?>())).Callback((TracingStartOptions? options) => calls.Add($"tracing.start screenshots={options?.Screenshots} snapshots={options?.Snapshots}")).Returns(Task.CompletedTask);
        tracing.Setup(current => current.GroupAsync(It.IsAny<string>(), It.IsAny<TracingGroupOptions?>())).Returns((string name, TracingGroupOptions? _) =>
        {
            calls.Add($"group {name}");
            return traceIsGone ? throw new PlaywrightException("Target page, context or browser has been closed") : Task.FromResult(Mock.Of<IAsyncDisposable>());
        });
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
        page.Setup(current => current.SetContentAsync(It.IsAny<string>(), It.IsAny<PageSetContentOptions?>())).Callback(() => calls.Add("content")).Returns(Task.CompletedTask);
        page.Setup(current => current.EvaluateAsync(It.IsAny<string>(), It.IsAny<object?>())).Callback((string expression, object? _) => calls.Add($"evaluate {expression}")).ReturnsAsync((JsonElement?)null);

        var context = new Mock<IBrowserContext>();
        context.SetupGet(current => current.Tracing).Returns(tracing.Object);
        context.SetupGet(current => current.Pages).Returns([page.Object]);
        context.Setup(current => current.NewPageAsync()).ReturnsAsync(page.Object);
        context.Setup(current => current.CloseAsync(It.IsAny<BrowserContextCloseOptions?>())).Callback(() => calls.Add("context.close")).Returns(Task.CompletedTask);
        return context;
    }
}
