using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Recording.Review;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

public sealed class RecordingReviewBuilderTests
{
    private static readonly TestCaseLink Link = new("2", "testiny");

    private static readonly TestCaseDetails Case = new(
        "2",
        "Bulk create",
        new Uri("https://cases.example/tc/2"),
        [
            new TestCaseStep(1, "Open the form", "The form is shown"),
            new TestCaseStep(2, "Fill the key", "The key is accepted"),
            new TestCaseStep(3, "Look around", " "),
            new TestCaseStep(4, "Click Create", "The annotation is created"),
            new TestCaseStep(5, "Reload", "The annotation is still there"),
        ]);

    [Fact]
    public void Review_DecidesWhatTheChecksKnow_AndTakesTheReviewersVerdictForTheRest()
    {
        var timeline = Timeline(
            Step(1, Verification("the form is visible")),
            Step(2, Action("fill textbox \"Key\"")),
            Step(3, Action("scroll")),
            Step(4, Verification("toast \"Created\" is visible"), Verification("the grid has 1 row", passed: false)),
            Step(null, Action("clean up")),
            Step(9, Verification("a stray check")));
        var reviewed = new RecordingReview(
            "Mostly backed.",
            [
                new StepReview(1, StepVerdict.Covered, ["the form is visible"], []),
                new StepReview(2, StepVerdict.Covered, ["invented"], []),
                new StepReview(3, StepVerdict.Covered, [], []),
                new StepReview(4, StepVerdict.Partial, ["toast \"Created\" is visible"], ["Nothing checks the grid"]),
                new StepReview(5, StepVerdict.Covered, [], []),
            ]);

        var review = RecordingReviewBuilder.Review(Case, Link, null, timeline, reviewed, "unused");

        review.Steps.Select(step => step.Verdict).ShouldBe(["covered", "uncovered", "no-expectation", "partial", "not-narrated"]);
        review.Verdict.ShouldBe(CaseVerdicts.Gaps);
        review.Summary.ShouldBe("Mostly backed.");
        review.Error.ShouldBeNull();
        review.Title.ShouldBe("Bulk create");
        review.Url.ShouldBe("https://cases.example/tc/2");
        review.Steps[1].Checks.ShouldBe([RecordingReviewBuilder.NoVerificationCheck]);
        review.Steps[2].Expected.ShouldBeNull();
        review.Steps[3].Verifications.ShouldBe(2);
        review.Steps[3].FailedVerifications.ShouldBe(1);
        review.Steps[3].Checks.ShouldBe(["1 of its verifications failed."]);
        review.Steps[4].Narrated.ShouldBeFalse();
        review.Steps[4].Checks.ShouldBe([RecordingReviewBuilder.NotNarratedCheck]);
        review.Counts.ShouldBe(new ReviewCounts(5, 1, 1, 1, 1, 1, 0));
        review.ExtraSteps.Select(step => step.CaseStep).ShouldBe([null, 9]);
    }

    [Fact]
    public void Review_WithoutAReviewer_LeavesTheJudgedStepsUnreviewed_AndSummarisesTheChecks()
    {
        var timeline = Timeline(Step(1, Verification("the form is visible")), Step(2, Action("fill")), Step(4, Verification("toast")), Step(5, Verification("still there")));

        var review = RecordingReviewBuilder.Review(Case, Link, null, timeline, null, "No reviewer: none configured.");

        review.Steps.Select(step => step.Verdict).ShouldBe(["unreviewed", "uncovered", "not-narrated", "unreviewed", "unreviewed"]);
        review.Verdict.ShouldBe(CaseVerdicts.Gaps);
        review.Summary.ShouldBe("The test does not narrate step 3; step 2 makes no verification.");
        review.Error.ShouldBe("No reviewer: none configured.");
    }

    [Fact]
    public void Review_OfEveryStepBacked_IsCovered()
    {
        var steps = Case.Steps.Select(step => Step(step.Number, Verification("a check"))).ToArray();
        var reviewed = new RecordingReview("All backed.", [.. Case.Steps.Select(step => new StepReview(step.Number, StepVerdict.Covered, ["a check"], []))]);

        var review = RecordingReviewBuilder.Review(Case, Link, null, Timeline(steps), reviewed, null);

        review.Verdict.ShouldBe(CaseVerdicts.Covered);
        review.Steps[2].Verdict.ShouldBe(StepVerdicts.NoExpectation);
    }

    [Fact]
    public void Summary_OfChecksWithoutGaps_SaysNoReviewerJudged()
    {
        var steps = Case.Steps.Select(step => Step(step.Number, Verification("a check"))).ToArray();

        var review = RecordingReviewBuilder.Review(Case, Link, null, Timeline(steps), null, null);

        review.Verdict.ShouldBe(CaseVerdicts.Unreviewed);
        review.Summary.ShouldBe("No reviewer judged whether the verifications of steps 1, 2, 4 and 5 back their expected results.");
    }

    [Fact]
    public void Summary_OfAReviewerWithoutOne_FollowsItsVerdicts()
    {
        var steps = Case.Steps.Select(step => Step(step.Number, Verification("a check"))).ToArray();
        var covered = new RecordingReview(string.Empty, [.. Case.Steps.Select(step => new StepReview(step.Number, StepVerdict.Covered, [], []))]);
        var mixed = new RecordingReview(string.Empty, [new StepReview(1, StepVerdict.Partial, [], ["x"]), new StepReview(2, StepVerdict.Uncovered, [], ["y"]), new StepReview(4, StepVerdict.Covered, [], [])]);

        RecordingReviewBuilder.Review(Case, Link, null, Timeline(steps), covered, null).Summary.ShouldBe("Every step that promises something is backed by its verifications.");
        RecordingReviewBuilder.Review(Case, Link, null, Timeline(steps), mixed, null).Summary.ShouldBe("The verifications of step 2 do not back its expected result; step 1 is only partly backed.");
    }

    [Fact]
    public void Review_OfAReviewersNoExpectation_ForAStepThatPromises_IsUnreviewed()
    {
        var single = new TestCaseDetails("2", "One step", null, [new TestCaseStep(1, "Open the form", "The form is shown")]);
        var reviewed = new RecordingReview(string.Empty, [new StepReview(1, StepVerdict.NoExpectation, [], [])]);

        var review = RecordingReviewBuilder.Review(single, Link, null, Timeline(Step(1, Verification("the form is visible"))), reviewed, null);

        review.Steps.ShouldHaveSingleItem().Verdict.ShouldBe(StepVerdicts.Unreviewed);
        review.Verdict.ShouldBe(CaseVerdicts.Unreviewed);
        review.Summary.ShouldBe("No reviewer judged whether the verifications of step 1 back its expected result.");
    }

    [Fact]
    public void Request_MasksTheIdsToo()
    {
        var secret = new TestCaseDetails("2-s3cr3t", "Bulk s3cr3t", new Uri("https://cases.example/s3cr3t/tc/2"), [new TestCaseStep(1, "Open s3cr3t", "s3cr3t is shown")], "Sign in with s3cr3t.");
        var test = TestData.Identity("Bulk_s3cr3t", new TestCaseLink("2-s3cr3t", "testiny"));

        var request = RecordingReviewBuilder.Request(test, RecordingMedium.Page, secret, Timeline(Step(1, Verification("a check"))), text => (text ?? string.Empty).Replace("s3cr3t", "***", StringComparison.Ordinal));

        request.Test.Id.ShouldNotContain("s3cr3t");
        request.Test.DisplayName.ShouldBe("Bulk_***");
        request.Test.MethodName.ShouldBe("Bulk_***");
        request.Test.Cases.ShouldHaveSingleItem().Id.ShouldBe("2-***");
        request.Case.Id.ShouldBe("2-***");
        request.Case.Title.ShouldBe("Bulk ***");
        request.Case.Url.ShouldBeNull();
        request.Case.Steps.ShouldHaveSingleItem().ShouldBe(new TestCaseStep(1, "Open ***", "*** is shown"));
        request.Case.Preconditions.ShouldBe("Sign in with ***.");
    }

    [Fact]
    public void Summary_NamesOnlyTheStepsWithVerifications_NoReviewerJudged()
    {
        var two = new TestCaseDetails("2", "Two steps", null, [new TestCaseStep(1, "Open the form", null), new TestCaseStep(2, "Save", "Saved")]);

        var review = RecordingReviewBuilder.Review(two, Link, null, Timeline(Step(1, Action("click")), Step(2, Verification("toast"))), null, null);

        review.Steps.Select(step => step.Verdict).ShouldBe([StepVerdicts.NoExpectation, StepVerdicts.Unreviewed]);
        review.Summary.ShouldBe("No reviewer judged whether the verifications of step 2 back its expected result.");
    }

    [Fact]
    public void Review_OfACaseWithoutSteps_HasASummary()
    {
        var none = new TestCaseDetails("2", "No steps", null, []);

        var review = RecordingReviewBuilder.Review(none, Link, null, Timeline(Step(null, Action("click"))), null, null);

        review.Steps.ShouldBeEmpty();
        review.Summary.ShouldBe("The case has no steps to review.");
    }

    [Fact]
    public void NeedsReviewer_OnlyWithANarratedStepThatPromisesAndVerifies()
    {
        RecordingReviewBuilder.NeedsReviewer(Case, Timeline(Step(1, Verification("a check")))).ShouldBeTrue();
        RecordingReviewBuilder.NeedsReviewer(Case, Timeline(Step(1, Action("click")), Step(3, Verification("a check")))).ShouldBeFalse();
    }

    [Fact]
    public void Request_CarriesTheStepsAndEventsAsTheTimelineWordsThem()
    {
        var timeline = Timeline(Step(1, Verification("the form is visible", because: "the form opens")));

        var request = RecordingReviewBuilder.Request(TestData.Identity("Bulk", Link), RecordingMedium.Page, Case, timeline);

        request.Preparation.ShouldHaveSingleItem().Text.ShouldBe("open the page");
        var step = request.Steps.ShouldHaveSingleItem();
        step.CaseStep.ShouldBe(1);
        step.Events.ShouldHaveSingleItem().ShouldBe(new ReviewedEvent(true, "the form is visible", true, "the form opens"));
    }

    [Fact]
    public void Unreadable_SaysTheStepsCouldNotBeRead()
    {
        var review = RecordingReviewBuilder.Unreadable(Link, new TimelineCase("testiny", "2", "Bulk create", "https://cases.example/tc/2"));

        review.Verdict.ShouldBe(CaseVerdicts.Unreviewed);
        review.Title.ShouldBe("Bulk create");
        review.Steps.ShouldBeEmpty();
        review.Error!.ShouldContain("could not be read");
    }

    [Fact]
    public void Factory_TakesTheNamedReviewer_OrSaysWhyThereIsNone()
    {
        var logger = new ListLogger();
        var first = new FakeRecordingReviewer.Provider(new FakeRecordingReviewer());
        var settings = SettingsOf(new() { ["Recording:Review:FakeReview:Key"] = "k" });

        RecordingReviewerFactory.Create(settings, [first], EmptyServiceProvider.Instance, logger).Reviewer!.Model.ShouldBe("fake-model-1");
        first.Section!["Key"].ShouldBe("k");

        var none = RecordingReviewerFactory.Create(SettingsOf([]), [first], EmptyServiceProvider.Instance, logger);
        none.Reviewer.ShouldBeNull();
        none.Reason.ShouldBe("No reviewer: configure Recording:Review:FakeReview (e.g. its ApiKey in the user secrets).");

        var refused = RecordingReviewerFactory.Create(settings, [new FakeRecordingReviewer.Provider(new FakeRecordingReviewer()) { Refuse = "no key" }], EmptyServiceProvider.Instance, logger);
        refused.Reason.ShouldBe("No reviewer: no key");

        settings.Recording.Review.Reviewer = "Other";
        RecordingReviewerFactory.Create(settings, [first], EmptyServiceProvider.Instance, logger).Reason.ShouldBe("No reviewer: configure Recording:Review:Other (e.g. its ApiKey in the user secrets).");
    }

    private static UiAutomationSettings SettingsOf(Dictionary<string, string?> values)
    {
        return new UiAutomationSettings(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), AppContext.BaseDirectory);
    }

    private static RecordingTimeline Timeline(params TimelineStep[] steps)
    {
        return new RecordingTimeline(
            RecordingTimeline.SchemaName,
            new TimelineTest("id", "Sample.Tests.SampleTests", "Bulk", "Bulk", []),
            new TimelineRun("run", "3a6b6db", "main", null, null, null, null, null, null, null, DateTimeOffset.UnixEpoch, 1),
            new TimelineVideo("recording.webm", 10_000, new TimelineSize(1280, 800)),
            "Passed",
            steps,
            [Action("open the page")]);
    }

    private static TimelineStep Step(int? caseStep, params TimelineEvent[] events)
    {
        return new TimelineStep(caseStep ?? 0, caseStep, $"Step {caseStep}", null, 0, 1000, "Passed", events);
    }

    private static TimelineEvent Verification(string text, bool passed = true, string? because = null)
    {
        return new TimelineEvent(CallText.VerificationKind, "toBeVisible", "target", text, 0, 10, passed, Because: because);
    }

    private static TimelineEvent Action(string text)
    {
        return new TimelineEvent("action", "click", "target", text, 0, 10, true);
    }
}
