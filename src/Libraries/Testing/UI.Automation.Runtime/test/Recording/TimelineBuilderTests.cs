using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

public sealed class TimelineBuilderTests
{
    private static readonly TimelineRun Run = new("20261202-233802-5g1t", "abc123", "feat/424-375", "238", "http://localhost:5174", "mock,recording", "chromium", null, "Ubuntu 24.04.3 LTS", new TimelineSize(1440, 900), TestData.Start, 1);

    [Fact]
    public void Build_PutsEveryCallOnTheVideosClock_InTheStepItIsNestedIn()
    {
        var (fixture, _) = TwoSteps();

        var timeline = Build(fixture, TestOutcome.Passed).ShouldNotBeNull();

        timeline.Schema.ShouldBe("42.ui-automation.timeline.v1");
        timeline.Video.ShouldBe(new TimelineVideo("recording.webm", 9000, new TimelineSize(1280, 800)));
        timeline.Outcome.ShouldBe("Passed");
        timeline.Test.Method.ShouldBe("Bulk");
        timeline.Test.Cases.ShouldBe([new TimelineCase(null, "2")]);
        timeline.Run.ShouldBe(Run);

        var first = timeline.Steps[0];
        first.Label.ShouldBe("Step 1 · Open the form");
        first.Expected.ShouldBe("The field \"Keys\" is shown");
        (first.StartMs, first.EndMs).ShouldBe((10, 3000));
        first.Outcome.ShouldBe("Passed");
        first.Events.Select(item => (item.Kind, item.Text, item.StartMs, item.EndMs)).ShouldBe(
        [
            ("action", "open acme/billing (its query is left out)", 500, 1000),
            ("verification", "field \"Keys\" is visible", 1100, 1300),
        ]);

        var second = timeline.Steps[1];
        second.Label.ShouldBe("Step 3 · Type the key");
        (second.StartMs, second.EndMs).ShouldBe((3000, 8000));
        second.Events.Select(item => item.Text).ShouldBe(
        [
            "fill field \"Keys\" with \"rst.spike\"",
            "fill field \"Password\" with \"***\"",
            "status has the text \"1 new\"",
            "region \"Notifications\" › li has no matches",
        ]);
        second.Events[3].Because.ShouldBe("no toast is shown");
        second.Events[3].Caption.ShouldBe("✔ no toast is shown");
        second.Events[2].Because.ShouldBeNull();
        timeline.Events.ShouldBeEmpty();
    }

    [Fact]
    public void Build_MarksAFailedVerification_AndTheLastStepOfATestThatFailed()
    {
        var (fixture, second) = TwoSteps();
        fixture.Expect("internal:text=\"Missing\"i", "to.be.visible", 8500, 9500, second, error: "Expect failed");

        var timeline = Build(fixture, TestOutcome.Failed).ShouldNotBeNull();

        timeline.Outcome.ShouldBe("Failed");
        timeline.Steps[0].Outcome.ShouldBe("Passed");
        timeline.Steps[1].Outcome.ShouldBe("Failed");
        var failed = timeline.Steps[1].Events[^1];
        failed.Passed.ShouldBeFalse();
        failed.Error.ShouldBe("Expect failed");
        failed.Caption.ShouldBe("✘ text \"Missing\" is visible");
        (failed.StartMs, failed.EndMs).ShouldBe((7500, 8500));
    }

    [Fact]
    public void Build_RedactsValuesExpectedResultsAndErrors()
    {
        var (fixture, _) = TwoSteps();

        var timeline = Build(fixture, TestOutcome.Passed, text => text!.Replace("rst.spike", "***", StringComparison.Ordinal).Replace("Keys", "K***", StringComparison.Ordinal)).ShouldNotBeNull();

        timeline.Steps[1].Events[0].Value.ShouldBe("***");
        timeline.Steps[0].Expected.ShouldBe("The field \"K***\" is shown");
    }

    [Fact]
    public void Build_KeepsTheCallsOfNoStep_AsEventsOfTheTimeline()
    {
        var fixture = new TraceFixture();
        fixture.Call("Page", "screencastStart", 990, 1000);
        fixture.Call("Frame", "click", 1200, 1300, new { selector = "internal:role=button[name=\"Go\"i]" });
        fixture.Call("Page", "screencastStop", 2000, 2100);

        var timeline = TimelineBuilder.Build(TraceReader.Parse(fixture.Lines), Input([], TestOutcome.Passed)).ShouldNotBeNull();

        timeline.Steps.ShouldBeEmpty();
        timeline.Events.ShouldHaveSingleItem().Text.ShouldBe("click button \"Go\"");
        timeline.Video.DurationMs.ShouldBe(1000);
    }

    [Fact]
    public void Build_RedactsTheStepTitles_AndDoesNotPassAnUnfinishedVerification()
    {
        var fixture = new TraceFixture();
        fixture.Call("Page", "screencastStart", 990, 1000, new { size = new { width = 1280, height = 800 }, quality = 80 });
        var first = fixture.Group("Step 1 · Open the form", 1010);
        fixture.Call("Frame", "expect", 1100, null, new { selector = "internal:role=status", expression = "to.be.visible", isNot = false }, "Expect \"ToBeVisibleAsync\"", first);
        fixture.Call("Page", "screencastStop", 3000, 3100);
        RecordedStep[] steps = [new(1, 1, "Open the form as tok-123456", null)];

        var timeline = TimelineBuilder.Build(TraceReader.Parse(fixture.Lines), Input(steps, TestOutcome.Failed), text => text!.Replace("tok-123456", "***", StringComparison.Ordinal)).ShouldNotBeNull();

        timeline.Steps[0].Title.ShouldBe("Open the form as ***");
        timeline.Steps[0].Events.ShouldHaveSingleItem().Passed.ShouldBeFalse();
    }

    // A check of TestScope.VerifyAsync is a group in the step, but no step: the step after it keeps its own events.
    [Fact]
    public void Build_ReadsTheChecksOfTheTest_AndNeverTakesThemForSteps()
    {
        var fixture = new TraceFixture();
        fixture.Call("Page", "screencastStart", 990, 1000);
        var first = fixture.Group("Step 1 · Open the form", 1010);
        var because = fixture.Group("Because: the export has its name", 1100, first);
        fixture.EndGroup(because, 1101);
        var passed = fixture.Group("Verify: the file is named \"acme.env\"", 1200, first);
        fixture.Expect("internal:role=status", "to.be.visible", 1250, 1300, passed);
        fixture.EndGroup(passed, 1400);
        fixture.EndGroup(first, 2000);
        var second = fixture.Group("Step 3 · Type the key", 2000);
        var failed = fixture.Group("Verify: the page sent 3 requests", 2100, second);
        var reason = fixture.Group("Failed: it sent 2 with tok-123456", 2200, failed);
        fixture.EndGroup(reason, 2201);
        fixture.EndGroup(failed, 2202);
        fixture.Group("Verify: the page answers", 2300, second);
        fixture.Call("Page", "screencastStop", 3000, 3100);

        var timeline = Build(fixture, TestOutcome.Failed, text => text?.Replace("tok-123456", "***", StringComparison.Ordinal) ?? string.Empty).ShouldNotBeNull();

        timeline.Steps.Select(step => (step.StartMs, step.EndMs)).ShouldBe([(10, 1000), (1000, 2000)]);
        timeline.Steps[0].Events.Select(item => (item.Name, item.Text, item.Passed, item.Because, item.StartMs, item.EndMs)).ShouldBe(
        [
            ("verify", "the file is named \"acme.env\"", true, "the export has its name", 200, 400),
            ("toBeVisible", "status is visible", true, null, 250, 300),
        ]);
        timeline.Steps[1].Events.Select(item => (item.Text, item.Passed, item.Error)).ShouldBe(
        [
            ("the page sent 3 requests", false, "it sent 2 with ***"),
            ("the page answers", false, null),
        ]);
        timeline.Steps[1].Events.ShouldAllBe(item => item.IsVerification);
    }

    [Fact]
    public void Build_IsNull_WithoutAScreencastStartToAlignTo()
    {
        var fixture = new TraceFixture();
        fixture.Call("Frame", "click", 1200, 1300, new { selector = "internal:role=button" });

        TimelineBuilder.Build(TraceReader.Parse(fixture.Lines), Input([], TestOutcome.Passed)).ShouldBeNull();
    }

    // Recording starts at trace time 1000; step 1 (case step 1) from 1010 to 4000, step 2 (case step 3) from 4000 to
    // 9000, the video stops at 10000.
    private static (TraceFixture Fixture, string SecondStep) TwoSteps()
    {
        var fixture = new TraceFixture();
        fixture.Call("Page", "screencastStart", 990, 1000, new { size = new { width = 1280, height = 800 }, quality = 80 });
        fixture.Call("Page", "screencastShowActions", 1002, 1003);
        var first = fixture.Group("Step 1 · Open the form", 1010);
        fixture.Call("Page", "screencastChapter", 1012, 1400, parentId: first);
        fixture.Call("Frame", "goto", 1500, 2000, new { url = "acme/billing?mock-scenario=default" }, parentId: first);
        fixture.Call("Frame", "evaluateExpression", 2010, 2020, new { expression = "() => 1" }, parentId: first);
        fixture.Expect("internal:label=\"Keys\"i", "to.be.visible", 2100, 2300, first);
        fixture.EndGroup(first, 4000);

        var second = fixture.Group("Step 3 · Type the key", 4000);
        fixture.Call("Frame", "fill", 4500, 5000, new { selector = "internal:label=\"Keys\"i", value = "rst.spike" }, parentId: second);
        fixture.Call("Frame", "fill", 5100, 5600, new { selector = "internal:label=\"Password\"i", value = "S3cret-Pa55word" }, parentId: second);
        fixture.Expect("internal:role=status", "to.have.text", 5700, 5900, second, expected: "1 new");
        var marker = fixture.Group("Because: no toast is shown", 6000, second);
        fixture.EndGroup(marker, 6001);
        fixture.Call("Frame", "expect", 6100, 6200, new { selector = "internal:role=region[name=\"Notifications\"i] >> li", expression = "to.have.count", expectedNumber = 0, isNot = false }, "Expect \"ToHaveCountAsync\"", second);
        fixture.EndGroup(second, 9000);
        fixture.Call("Page", "screencastStop", 10000, 10200);
        return (fixture, second);
    }

    private static RecordingTimeline? Build(TraceFixture fixture, TestOutcome outcome, Func<string?, string>? redact = null)
    {
        RecordedStep[] steps = [new(1, 1, "Open the form", "The field \"Keys\" is shown"), new(2, 3, "Type the key", null)];
        return TimelineBuilder.Build(TraceReader.Parse(fixture.Lines), Input(steps, outcome), redact);
    }

    private static TimelineInput Input(IReadOnlyList<RecordedStep> steps, TestOutcome outcome)
    {
        return new TimelineInput(TestData.Identity("Bulk", new TestCaseLink("2", null)), Run, "recording.webm", new TimelineSize(1280, 800), steps, outcome);
    }
}
