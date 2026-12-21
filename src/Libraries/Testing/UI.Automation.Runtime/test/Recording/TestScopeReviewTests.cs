using System.Text.Json;
using _42.Testing.UI.Automation.Runtime.Recording.Terminal;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

// The QA review of a recording (Recording:Review): review.json and reviews.jsonl, with and without a reviewer. The trace
// narrates case steps 1 (one verification) and 3 (a click only) of case 2, whose steps are 1 to 4 (4 promises nothing).
public sealed partial class TestScopeRecordingTests
{
    private const string Review = "{ \"Enabled\": true, \"FakeReview\": { \"Key\": \"k\" } }";

    private static readonly IReadOnlyList<TestCaseStep> CaseSteps =
    [
        new TestCaseStep(1, "Open the form", "The form \"Keys\" is shown"),
        new TestCaseStep(2, "Pick a type", "The type is picked"),
        new TestCaseStep(3, "Type the key", "The key is accepted"),
        new TestCaseStep(4, "Close the form", null),
    ];

    [Fact]
    public async Task Review_WritesTheChecksAndTheReviewersVerdicts_AndListsTheCaseInReviewsJsonl()
    {
        var reviewer = new FakeRecordingReviewer();
        await using var session = await StartAsync(Settings(recording: true, review: Review), CaseSource(), reviewer: new FakeRecordingReviewer.Provider(reviewer));
        var scope = await RecordedScopeAsync(session);

        await scope.EndAsync(TestOutcome.Passed);

        var request = reviewer.Requests.ShouldHaveSingleItem();
        request.Medium.ShouldBe(RecordingMedium.Page);
        request.Case.Steps.Count.ShouldBe(4);
        request.Steps.Select(step => step.CaseStep).ShouldBe([1, 3]);
        request.Steps[0].Events.ShouldContain(item => item.IsVerification);

        using var review = await ReviewOfAsync(scope);
        var root = review.RootElement;
        root.GetProperty("schema").GetString().ShouldBe("42.ui-automation.review.v1");
        root.GetProperty("reviewer").GetProperty("model").GetString().ShouldBe("fake-model-1");
        root.GetProperty("reviewer").GetProperty("inputTokens").GetInt64().ShouldBe(1000);
        root.TryGetProperty("error", out _).ShouldBeFalse();

        var reviewed = root.GetProperty("cases").EnumerateArray().ShouldHaveSingleItem();
        reviewed.GetProperty("id").GetString().ShouldBe("2");
        reviewed.GetProperty("verdict").GetString().ShouldBe("gaps");
        reviewed.GetProperty("summary").GetString().ShouldBe("Every narrated step is backed.");
        reviewed.GetProperty("steps").EnumerateArray().Select(step => step.GetProperty("verdict").GetString()).ShouldBe(["covered", "not-narrated", "uncovered", "not-narrated"]);
        reviewed.GetProperty("steps")[0].GetProperty("evidence").EnumerateArray().Select(item => item.GetString()).ShouldBe(["a check"]);
        reviewed.GetProperty("steps")[1].GetProperty("checks").EnumerateArray().Select(item => item.GetString()).ShouldBe(["The test does not narrate this step."]);
        reviewed.GetProperty("steps")[2].GetProperty("checks").EnumerateArray().Select(item => item.GetString()).ShouldBe(["The step makes no verification."]);
        reviewed.GetProperty("counts").GetProperty("notNarrated").GetInt32().ShouldBe(2);

        var line = (await files.File.ReadAllLinesAsync(files.Path.Combine(session.RunDirectory, AutomationSession.ReviewLogFileName), TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        line.ShouldContain("\"test\":\"SampleTests.Bulk\",\"variant\":null");
        line.ShouldContain("\"case\":\"2\"");
        line.ShouldContain("\"verdict\":\"gaps\"");
        line.ShouldContain("\"reviewer\":\"fake-model-1\"");
        line.ShouldContain("{\"step\":3,\"verdict\":\"uncovered\",\"gaps\":[\"The step makes no verification.\"]}");
    }

    // The recording script joins the lines on test, <Class>.<Method>: a variant keeps it, and names itself in variant.
    [Fact]
    public async Task ReviewsJsonl_NamesTheVariantOfTheTest_AndTheTestByItsClassAndMethod()
    {
        await using var session = await StartAsync(Settings(recording: true, review: "{ \"Enabled\": true }"), CaseSource());
        var test = TestData.Identity("Bulk", new TestCaseLink("2", null)) with { DisplayName = "Bulk(two-words)", Variant = "two-words" };
        var scope = await RecordedScopeAsync(session, test);

        await scope.EndAsync(TestOutcome.Passed);

        var line = (await files.File.ReadAllLinesAsync(files.Path.Combine(session.RunDirectory, AutomationSession.ReviewLogFileName), TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        line.ShouldContain("\"test\":\"SampleTests.Bulk\",\"variant\":\"two-words\",\"system\":");
        line.ShouldContain("\"case\":\"2\"");
    }

    [Fact]
    public async Task Review_WithoutAReviewer_HasTheChecksOnly_AndSaysWhy()
    {
        await using var session = await StartAsync(Settings(recording: true, review: "{ \"Enabled\": true }"), CaseSource());
        var scope = await RecordedScopeAsync(session);

        await scope.EndAsync(TestOutcome.Passed);

        using var review = await ReviewOfAsync(scope);
        review.RootElement.TryGetProperty("reviewer", out _).ShouldBeFalse();
        review.RootElement.GetProperty("error").GetString().ShouldStartWith("No reviewer: the setup lists no reviewer of recordings");
        var reviewed = review.RootElement.GetProperty("cases")[0];
        reviewed.GetProperty("steps")[0].GetProperty("verdict").GetString().ShouldBe("unreviewed");
        reviewed.GetProperty("summary").GetString().ShouldBe("The test does not narrate steps 2 and 4; step 3 makes no verification.");
        logger.Entries.ShouldContain(entry => entry.Text.Contains("have the checks only"));
    }

    [Fact]
    public async Task Review_ByAReviewerThatRefusesItsSection_HasTheChecksOnly()
    {
        var provider = new FakeRecordingReviewer.Provider(new FakeRecordingReviewer()) { Refuse = "Recording:Review:FakeReview:ApiKey is not set." };
        await using var session = await StartAsync(Settings(recording: true, review: Review), CaseSource(), reviewer: provider);
        var scope = await RecordedScopeAsync(session);

        await scope.EndAsync(TestOutcome.Passed);

        using var review = await ReviewOfAsync(scope);
        review.RootElement.GetProperty("error").GetString().ShouldBe("No reviewer: Recording:Review:FakeReview:ApiKey is not set.");
    }

    [Fact]
    public async Task Review_ThatFails_KeepsTheChecks_AndItsErrorInTheCase()
    {
        var reviewer = new FakeRecordingReviewer { Fail = new RecordingReviewException("The review is not JSON.") };
        await using var session = await StartAsync(Settings(recording: true, review: Review), CaseSource(), reviewer: new FakeRecordingReviewer.Provider(reviewer));
        var scope = await RecordedScopeAsync(session);

        var report = await scope.EndAsync(TestOutcome.Passed);

        report.Outcome.ShouldBe(TestOutcome.Passed);
        using var review = await ReviewOfAsync(scope);
        review.RootElement.GetProperty("reviewer").GetProperty("model").GetString().ShouldBe("fake-model-1");
        review.RootElement.GetProperty("reviewer").TryGetProperty("inputTokens", out _).ShouldBeFalse();
        var reviewed = review.RootElement.GetProperty("cases")[0];
        reviewed.GetProperty("error").GetString().ShouldBe("FakeReview did not review case 2: The review is not JSON.");
        reviewed.GetProperty("steps")[0].GetProperty("verdict").GetString().ShouldBe("unreviewed");
    }

    [Fact]
    public async Task Review_ThatFailsAfterTheModelAnswered_CountsItsTokens_AndRedactsItsError()
    {
        var reviewer = new FakeRecordingReviewer { Fail = new RecordingReviewException("The answer named pw-1.", new ReviewUsage(900, 300)) };
        await using var session = await StartAsync(Settings(recording: true, review: Review), CaseSource(), reviewer: new FakeRecordingReviewer.Provider(reviewer));
        var scope = await RecordedScopeAsync(session);

        await scope.EndAsync(TestOutcome.Passed);

        using var review = await ReviewOfAsync(scope);
        review.RootElement.GetProperty("reviewer").GetProperty("inputTokens").GetInt64().ShouldBe(900);
        review.RootElement.GetProperty("cases")[0].GetProperty("error").GetString().ShouldBe("FakeReview did not review case 2: The answer named ***.");
        logger.Entries.ShouldNotContain(entry => entry.Text.Contains("pw-1"));
        (await files.File.ReadAllTextAsync(files.Path.Combine(session.RunDirectory, AutomationSession.ReviewLogFileName), TestContext.Current.CancellationToken)).ShouldNotContain("pw-1");
    }

    [Fact]
    public async Task Review_SendsTheReviewerRedactedTexts_AndRecordsTheModelThatAnswered()
    {
        var reviewer = new FakeRecordingReviewer();
        reviewer.Review = request => new RecordingReview("Backed.", [new StepReview(1, StepVerdict.Covered, ["a check"], [])], new ReviewUsage(10, 5), "fallback-model-2");
        await using var session = await StartAsync(Settings(recording: true, review: Review), CaseSource(), reviewer: new FakeRecordingReviewer.Provider(reviewer));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form as pw-1", 1, TestContext.Current.CancellationToken);
        await scope.StepAsync("Type the key", 3, TestContext.Current.CancellationToken);
        trace = Trace();

        await scope.EndAsync(TestOutcome.Passed);

        reviewer.Requests.ShouldHaveSingleItem().Steps[0].Title.ShouldBe("Open the form as ***");
        using var review = await ReviewOfAsync(scope);
        review.RootElement.GetProperty("cases")[0].GetProperty("model").GetString().ShouldBe("fallback-model-2");
        var line = (await files.File.ReadAllLinesAsync(files.Path.Combine(session.RunDirectory, AutomationSession.ReviewLogFileName), TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        line.ShouldContain("\"reviewer\":\"fallback-model-2\"");
    }

    [Fact]
    public async Task ReviewsJsonl_MasksASecretTheTestRegistered_InTheReviewersWords()
    {
        var reviewer = new FakeRecordingReviewer();
        reviewer.Review = request => new RecordingReview(
            "The key machine-secret-123 is shown, but nothing checks the grid.",
            [new StepReview(1, StepVerdict.Partial, ["a check"], ["Nothing checks machine-secret-123 in the grid"])]);
        await using var session = await StartAsync(Settings(recording: true, review: Review), CaseSource(), reviewer: new FakeRecordingReviewer.Provider(reviewer));
        var scope = await RecordedScopeAsync(session);
        scope.AddSecret("machine-secret-123");

        await scope.EndAsync(TestOutcome.Passed);

        var line = (await files.File.ReadAllLinesAsync(files.Path.Combine(session.RunDirectory, AutomationSession.ReviewLogFileName), TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        line.ShouldNotContain("machine-secret-123");
        line.ShouldContain("The key *** is shown");
        line.ShouldContain("Nothing checks *** in the grid");
    }

    [Fact]
    public async Task Terminal_Timeline_RedactsTheStepTitles()
    {
        await using var session = await StartAsync(Settings(recording: true, terminal: QuickTerminal));
        var scope = TestScope.Create(session, TestData.Identity("Version", new TestCaseLink("2", null)), new TestScopeOptions { Browser = false, LeaseUser = false });
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Sign in as pw-1", 1, TestContext.Current.CancellationToken);
        scope.Terminal!.Run(new TerminalRun("sform --version", [], 0, TimeSpan.Zero));

        await scope.EndAsync(TestOutcome.Passed);

        var timeline = await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, "timeline.json"), TestContext.Current.CancellationToken);
        timeline.ShouldContain("Sign in as ***");
        timeline.ShouldNotContain("pw-1");
    }

    [Fact]
    public async Task Review_IsPublishedWithTheRecording()
    {
        var publisher = new FakeRecordingPublisher();
        await using var session = await StartAsync(Settings(recording: true, publish: true, review: Review), CaseSource(publisher), reviewer: new FakeRecordingReviewer.Provider(new FakeRecordingReviewer()));
        var scope = await RecordedScopeAsync(session);

        await scope.EndAsync(TestOutcome.Passed);

        publisher.Submissions.ShouldHaveSingleItem().Files.Select(file => file.Name).ShouldContain("review.json");
    }

    [Fact]
    public async Task Review_LeavesOutATestThatDidNotPass_AndATestWithoutACase()
    {
        var reviewer = new FakeRecordingReviewer();
        await using var session = await StartAsync(Settings(recording: true, review: Review), CaseSource(), reviewer: new FakeRecordingReviewer.Provider(reviewer));
        var failed = await RecordedScopeAsync(session);
        await failed.EndAsync(TestOutcome.Failed, new InvalidOperationException("Boom"));
        var plain = TestScope.Create(session, TestData.Identity("Plain"));
        await plain.BeginAsync(TestContext.Current.CancellationToken);
        trace = Trace();
        await plain.EndAsync(TestOutcome.Passed);

        reviewer.Requests.ShouldBeEmpty();
        failed.Artifacts.Artifacts.ShouldNotContain(artifact => artifact.Name == "review.json");
        plain.Artifacts.Artifacts.ShouldNotContain(artifact => artifact.Name == "review.json");
    }

    [Fact]
    public async Task Review_OfATerminal_TellsTheReviewer()
    {
        var reviewer = new FakeRecordingReviewer();
        await using var session = await StartAsync(Settings(recording: true, terminal: QuickTerminal, review: Review), CaseSource(), reviewer: new FakeRecordingReviewer.Provider(reviewer));
        var scope = TestScope.Create(session, TestData.Identity("Version", new TestCaseLink("2", null)), new TestScopeOptions { Browser = false, LeaseUser = false });
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        scope.Terminal!.Run(new TerminalRun("sform --version", [], 0, TimeSpan.Zero));
        scope.Terminal.Verification("sform succeeded (exit 0)", true);

        await scope.EndAsync(TestOutcome.Passed);

        reviewer.Requests.ShouldHaveSingleItem().Medium.ShouldBe(RecordingMedium.Terminal);
        scope.Artifacts.Artifacts.ShouldContain(artifact => artifact.Name == "review.json" && artifact.Kind == ArtifactKind.Review);
    }

    // A link by an alias (as repository mode's 491 of SCH-TYP-06) is reviewed as its case: review.json and reviews.jsonl
    // name the case by its own id, which the timeline's case has too.
    [Fact]
    public async Task Review_OfACaseLinkedByAnAlias_NamesTheCaseByItsOwnId()
    {
        var source = new FakeStepSource("Fake", new Dictionary<string, IReadOnlyList<TestCaseStep>> { ["SCH-TYP-06"] = CaseSteps });
        source.Aliases["491"] = "SCH-TYP-06";
        await using var session = await StartAsync(Settings(recording: true, review: "{ \"Enabled\": true }"), new CaseProvider(source, null));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("491", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        trace = Trace();

        await scope.EndAsync(TestOutcome.Passed);

        using var review = await ReviewOfAsync(scope);
        var reviewed = review.RootElement.GetProperty("cases").EnumerateArray().ShouldHaveSingleItem();
        reviewed.GetProperty("id").GetString().ShouldBe("SCH-TYP-06");
        reviewed.GetProperty("steps").GetArrayLength().ShouldBe(4);
        var line = (await files.File.ReadAllLinesAsync(files.Path.Combine(session.RunDirectory, AutomationSession.ReviewLogFileName), TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        line.ShouldContain("\"case\":\"SCH-TYP-06\"");
    }

    // Two systems with a case of the same id: the review of each link takes the timeline's case of its own system.
    [Fact]
    public async Task Review_OfCasesOfTwoSystemsWithOneId_TakesTheCaseOfTheLinksSystem()
    {
        var source = new FakeStepSource("Fake", new Dictionary<string, IReadOnlyList<TestCaseStep>> { ["SCH-TYP-06"] = [] });
        source.Aliases["491"] = "SCH-TYP-06";
        source.Details["SCH-TYP-06"] = ("Restore an earlier version", new Uri("https://cases.example/SCH-TYP-06"));
        await using var session = await StartAsync(Settings(recording: true, review: "{ \"Enabled\": true }"), new CaseProvider(source, null));
        var scope = TestScope.Create(session, TestData.Identity("Bulk", new TestCaseLink("SCH-TYP-06", "Other"), new TestCaseLink("491", "Fake")));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        trace = Trace();

        await scope.EndAsync(TestOutcome.Passed);

        using var review = await ReviewOfAsync(scope);
        var cases = review.RootElement.GetProperty("cases");
        cases[0].GetProperty("system").GetString().ShouldBe("Other");
        cases[0].TryGetProperty("title", out _).ShouldBeFalse();
        cases[1].GetProperty("system").GetString().ShouldBe("Fake");
        cases[1].GetProperty("id").GetString().ShouldBe("SCH-TYP-06");
        cases[1].GetProperty("title").GetString().ShouldBe("Restore an earlier version");
    }

    private static CaseProvider CaseSource(FakeRecordingPublisher? publisher = null)
    {
        return new CaseProvider(new FakeStepSource("Fake", new Dictionary<string, IReadOnlyList<TestCaseStep>> { ["2"] = CaseSteps }), publisher);
    }

    private async Task<TestScope> RecordedScopeAsync(AutomationSession session, TestIdentity? test = null)
    {
        var scope = TestScope.Create(session, test ?? TestData.Identity("Bulk", new TestCaseLink("2", null)));
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        await scope.StepAsync("Open the form", 1, TestContext.Current.CancellationToken);
        await scope.StepAsync("Type the key", 3, TestContext.Current.CancellationToken);
        trace = Trace();
        return scope;
    }

    private async Task<JsonDocument> ReviewOfAsync(TestScope scope)
    {
        return JsonDocument.Parse(await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, "review.json"), TestContext.Current.CancellationToken));
    }

    // A reporter provider of the system Fake that reads the case's steps and, when given a publisher, publishes.
    private sealed class CaseProvider(FakeStepSource source, FakeRecordingPublisher? publisher) : ITestRunReporterProvider, ITestCaseStepSourceProvider, ITestRecordingPublisherProvider
    {
        public string System => source.System;

        public ITestRunReporter Create(IServiceProvider services, IConfiguration section, TestRunDescriptor run)
        {
            return new FakeReporter();
        }

        public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
        {
            return source;
        }

        public ITestRecordingPublisher CreateRecordingPublisher(IServiceProvider services, IConfiguration section)
        {
            return publisher ?? throw new InvalidOperationException("This provider publishes nothing.");
        }
    }
}
