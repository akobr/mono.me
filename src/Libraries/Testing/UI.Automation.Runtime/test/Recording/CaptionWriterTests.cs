using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

public sealed class CaptionWriterTests
{
    [Fact]
    public void Captions_PutEachStepOnTop_AndEachVerificationBelow_FromWhenItWasDecided()
    {
        var timeline = Timeline(
            Step(1, 1, "Open the form", 0, 3000, Verification("field \"Keys\" is visible", 1100, 1300)),
            Step(2, 3, "Type <the> key & save", 3000, 8000, Verification("status has the text \"1 new\"", 5700, 5900, because: "the summary counts 1 new key"), Verification("text \"Missing\" is visible", 6000, 7000, passed: false)));

        var captions = CaptionWriter.Captions(timeline, minCaptionMs: 1200);

        captions.ShouldBe("""
            WEBVTT

            NOTE Steps and verifications of Bulk, from timeline.json (42.ui-automation.timeline.v1)

            00:00:00.000 --> 00:00:03.000 line:0 align:center
            Step 1 · Open the form

            00:00:01.300 --> 00:00:02.500
            ✔ field "Keys" is visible

            00:00:03.000 --> 00:00:08.000 line:0 align:center
            Step 3 · Type &lt;the&gt; key &amp; save

            00:00:05.900 --> 00:00:07.100
            ✔ the summary counts 1 new key

            00:00:07.000 --> 00:00:08.200
            ✘ text "Missing" is visible


            """.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Chapters_HaveOneCuePerStep()
    {
        var timeline = Timeline(Step(1, null, "Prepare", 0, 1500), Step(2, 4, "Click Done", 1500, 4200));

        CaptionWriter.Chapters(timeline).ShouldBe("WEBVTT\n\n00:00:00.000 --> 00:00:01.500\nStep 1 · Prepare\n\n00:00:01.500 --> 00:00:04.200\nStep 4 · Click Done\n\n");
    }

    [Fact]
    public void VerificationCues_StayAtLeastTheMinimum_AndABurstWaitsForAFreeLine()
    {
        var timeline = Timeline(Step(
            1,
            1,
            "Check everything",
            0,
            10000,
            Verification("a", 900, 1000),
            Verification("b", 1000, 1010),
            Verification("c", 1000, 1020),
            Verification("d", 1000, 1030),
            Verification("e", 9500, 9990)));

        var cues = CaptionWriter.VerificationCues(timeline, minCaptionMs: 1200, maxLines: 3);

        cues.Select(cue => (cue.Text, cue.StartMs, cue.EndMs)).ShouldBe(
        [
            ("✔ a", 1000, 2200),
            ("✔ b", 1010, 2210),
            ("✔ c", 1020, 2220),
            ("✔ d", 2200, 3400),
            ("✔ e", 9990, 10000),
        ]);
    }

    [Fact]
    public void VerificationCues_AfterABurst_NeverStartBeforeTheCueBefore_NorShowMoreThanTheLines()
    {
        var timeline = Timeline(Step(
            1,
            1,
            "Check everything",
            0,
            10000,
            Verification("a", 900, 1000),
            Verification("b", 900, 1000),
            Verification("c", 900, 1000),
            Verification("d", 900, 1000),
            Verification("e", 900, 1001)));

        var cues = CaptionWriter.VerificationCues(timeline, minCaptionMs: 1200, maxLines: 3);

        cues.Select(cue => (cue.Text, cue.StartMs, cue.EndMs)).ShouldBe(
        [
            ("✔ a", 1000, 2200),
            ("✔ b", 1000, 2200),
            ("✔ c", 1000, 2200),
            ("✔ d", 2200, 3400),
            ("✔ e", 2200, 3400),
        ]);
        for (var at = 0; at < 10000; at += 50)
        {
            cues.Count(cue => cue.StartMs <= at && at < cue.EndMs).ShouldBeLessThanOrEqualTo(3);
        }
    }

    [Fact]
    public void Srt_HasOneCuePerInterval_WithTheStepAndItsVerifications_AndSnapsNearBoundaries()
    {
        var timeline = Timeline(
            Step(1, 1, "Open the form", 0, 3000, Verification("field \"Keys\" is visible", 1100, 2950)),
            Step(2, 2, "Click --> Create", 3000, 6000));

        var srt = CaptionWriter.Srt(timeline, minCaptionMs: 1200);

        srt.ShouldBe("""
            1
            00:00:00,000 --> 00:00:02,950
            Step 1 · Open the form

            2
            00:00:02,950 --> 00:00:04,150
            Step 2 · Click → Create
            ✔ field "Keys" is visible

            3
            00:00:04,150 --> 00:00:06,000
            Step 2 · Click → Create


            """.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePreparationBeforeTheFirstStep_IsAChapter_WhenTheTestDidSomethingThere()
    {
        var timeline = Timeline(Step(1, 1, "Open the form", 2000, 4000)) with
        {
            Events = [new TimelineEvent(CallText.ActionKind, "click", "button \"Go\"", "click button \"Go\"", 500, 600, true)],
        };
        var withoutPreparation = Timeline(Step(1, 1, "Open the form", 2000, 4000));

        CaptionWriter.Chapters(timeline).ShouldBe("WEBVTT\n\n00:00:00.000 --> 00:00:02.000\nPreparation\n\n00:00:02.000 --> 00:00:04.000\nStep 1 · Open the form\n\n");
        CaptionWriter.Captions(timeline, 1200).ShouldContain("00:00:00.000 --> 00:00:02.000 line:0 align:center\nPreparation\n");
        CaptionWriter.Srt(timeline, 1200).ShouldStartWith("1\n00:00:00,000 --> 00:00:02,000\nPreparation\n");
        CaptionWriter.Chapters(withoutPreparation).ShouldNotContain("Preparation");
    }

    [Theory]
    [InlineData("✔ grid \"Annotations\" is visible", "✔ grid \"Annotations\" is visible")]
    [InlineData("✔ row with text \"uxe.at-20261203-002929-l3ak-4a1f-neque-exped.at-20261203-002929-l3ak-7a25-et-ut\" is visible", "✔ row with text \"uxe.at-20261203-002…929-l3ak-7a25-et-ut\" is visible")]
    public void Shorten_KeepsTheStartAndTheEndOfALongQuotedValue(string caption, string expected)
    {
        CaptionWriter.Shorten(caption).ShouldBe(expected);
    }

    [Theory]
    [InlineData("abcdefghijklmnopqr😀abcdefghijklmnopqrstu", "abcdefghijklmnopqr…cdefghijklmnopqrstu")]
    [InlineData("abcdefghijklmnopqrstu😀abcdefghijklmnopqr", "abcdefghijklmnopqrs…abcdefghijklmnopqr")]
    public void Shorten_NeverCutsASurrogatePair(string value, string expected)
    {
        var shortened = CaptionWriter.Shorten($"✔ text \"{value}\" is visible");

        shortened.ShouldBe($"✔ text \"{expected}\" is visible");
        shortened.ShouldNotContain(character => char.IsSurrogate(character));
    }

    private static RecordingTimeline Timeline(params TimelineStep[] steps)
    {
        var run = new TimelineRun("run", null, null, null, null, null, "chromium", null, null, null, TestData.Start, 1);
        var test = new TimelineTest("42.Tests/Sample/Bulk", "Sample", "Bulk", "Bulk", []);
        return new RecordingTimeline(RecordingTimeline.SchemaName, test, run, new TimelineVideo("recording.webm", 10000, new TimelineSize(1280, 800)), "Passed", steps, []);
    }

    private static TimelineStep Step(int index, int? caseStep, string title, double start, double end, params TimelineEvent[] events)
    {
        return new TimelineStep(index, caseStep, title, null, start, end, "Passed", events);
    }

    private static TimelineEvent Verification(string text, double start, double end, bool passed = true, string? because = null)
    {
        return new TimelineEvent(CallText.VerificationKind, "toBeVisible", "target", text, start, end, passed, Because: because);
    }
}
