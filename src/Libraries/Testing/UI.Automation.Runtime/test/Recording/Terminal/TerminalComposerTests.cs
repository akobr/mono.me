using System.Text.Json;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Recording.Terminal;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording.Terminal;

public sealed class TerminalComposerTests
{
    private static readonly TerminalRecordingSettings Settings = new()
    {
        LeadMs = 500,
        TypingMs = 30,
        MaxTypingMs = 1500,
        CommandPauseMs = 300,
        MaxIdleMs = 800,
        RunPauseMs = 600,
        VerificationMs = 700,
    };

    [Fact]
    public void Compose_TypesTheCommand_KeepsTheOutputsRhythmCut_AndHoldsEachVerification()
    {
        var recorder = new TerminalRecorder();
        recorder.Step(new RecordedStep(1, 1, "List the annotations", null));
        recorder.Run(new TerminalRun(
            "sform story list",
            [new TerminalLine(TimeSpan.FromMilliseconds(2000), "rst.a"), new TerminalLine(TimeSpan.FromMilliseconds(2100), "rst.b"), new TerminalLine(TimeSpan.FromMilliseconds(9000), "2 annotations")],
            0,
            TimeSpan.FromSeconds(9)));
        recorder.Verification("sform succeeded (exit 0)", true);

        var composition = TerminalComposer.Compose(recorder.Entries, Settings);

        composition.StepStarts.ShouldBe([500]);
        composition.Cast[0].ShouldBe(new CastEvent(500, "m", "Step 1 · List the annotations"));
        composition.Cast[1].ShouldBe(new CastEvent(500, "o", "$ "));
        var typed = string.Concat(composition.Cast.Skip(2).TakeWhile(item => item.Data != "\r\n").Select(item => item.Data));
        typed.ShouldBe("sform story list");
        composition.Cast[2].Ms.ShouldBe(530);

        // 16 characters typed at 30 ms, the pause, then the lines: the first gap (2 s) and the third (6.9 s) cut to 800 ms.
        var lines = composition.Cast.Where(item => item.Data.EndsWith("\r\n", StringComparison.Ordinal) && item.Data.Length > 2).ToList();
        lines.Select(item => item.Data).ShouldBe(["rst.a\r\n", "rst.b\r\n", "2 annotations\r\n"]);
        lines.Select(item => item.Ms).ShouldBe([2080, 2180, 2980]);

        var run = composition.Events[0];
        run.Step.ShouldBe(0);
        run.Event.Kind.ShouldBe(CallText.ActionKind);
        run.Event.Text.ShouldBe("sform story list");
        run.Event.StartMs.ShouldBe(500);
        run.Event.EndMs.ShouldBe(2980);
        run.Event.Value.ShouldBe("exit 0");

        var verification = composition.Events[1].Event;
        verification.IsVerification.ShouldBeTrue();
        verification.StartMs.ShouldBe(3580);
        verification.Caption.ShouldBe("✔ sform succeeded (exit 0)");
        composition.DurationMs.ShouldBe(4280);
    }

    [Fact]
    public void Compose_TypesALongCommandFaster_AndRedactsWhatItShows()
    {
        var recorder = new TerminalRecorder();
        var command = "sform kv set secret-key " + new string('x', 200);
        recorder.Run(new TerminalRun(command, [new TerminalLine(TimeSpan.Zero, "stored secret-key")], 0, TimeSpan.Zero));
        recorder.Verification("the output does not contain \"secret-key\"", false, "found secret-key");

        var composition = TerminalComposer.Compose(recorder.Entries, Settings, text => (text ?? string.Empty).Replace("secret-key", "***", StringComparison.Ordinal));

        composition.StepStarts.ShouldBeEmpty();
        composition.Events.ShouldAllBe(item => item.Step == null);
        var typed = composition.Cast.Where(item => item.Kind == "o" && item.Data.Length == 1).ToList();
        (typed[^1].Ms - typed[0].Ms).ShouldBeLessThanOrEqualTo(1500);
        composition.Cast.ShouldContain(item => item.Data == "stored ***\r\n");
        composition.Events[0].Event.Text.ShouldStartWith("sform kv set *** ");
        composition.Events[1].Event.Text.ShouldBe("the output does not contain \"***\"");
        composition.Events[1].Event.Error.ShouldBe("found ***");
        composition.Events[1].Event.Passed.ShouldBeFalse();
    }

    [Fact]
    public void Asciicast_HasTheHeader_AndOneEventALine()
    {
        var recorder = new TerminalRecorder();
        recorder.Step(new RecordedStep(1, 2, "Show the version", null));
        recorder.Run(new TerminalRun("sform --version", [new TerminalLine(TimeSpan.Zero, "1.2.3 \"x\"")], 0, TimeSpan.Zero));
        var composition = TerminalComposer.Compose(recorder.Entries, Settings);

        var lines = AsciicastWriter.Write(composition, 100, 26, "Version", new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero)).TrimEnd('\n').Split('\n');

        using var header = JsonDocument.Parse(lines[0]);
        header.RootElement.GetProperty("version").GetInt32().ShouldBe(2);
        header.RootElement.GetProperty("width").GetInt32().ShouldBe(100);
        header.RootElement.GetProperty("height").GetInt32().ShouldBe(26);
        header.RootElement.GetProperty("timestamp").GetInt64().ShouldBe(1796292000);
        header.RootElement.GetProperty("title").GetString().ShouldBe("Version");
        lines[1].ShouldBe("[0.500, \"m\", \"Step 2 · Show the version\"]");
        lines[2].ShouldBe("[0.500, \"o\", \"$ \"]");
        lines.ShouldContain("[1.250, \"o\", \"1.2.3 \\\"x\\\"\\r\\n\"]");
        lines.Length.ShouldBe(1 + composition.Cast.Count);
    }

    [Fact]
    public void Timeline_MovesEverythingByTheRenderingsOffset_AndFailsTheLastStepOfAFailedTest()
    {
        var recorder = new TerminalRecorder();
        RecordedStep[] steps = [new(1, 1, "Get the annotation", "Its JSON"), new(2, 3, "Delete it", null)];
        recorder.Run(new TerminalRun("sform account", [], 0, TimeSpan.Zero));
        recorder.Step(steps[0]);
        recorder.Run(new TerminalRun("sform story get rst.a", [new TerminalLine(TimeSpan.Zero, "{}")], 0, TimeSpan.Zero));
        recorder.Verification("sform succeeded (exit 0)", true);
        recorder.Step(steps[1]);
        recorder.Verification("sform exited with 4 (NotFound)", false, "exit 0");
        var composition = TerminalComposer.Compose(recorder.Entries, Settings);
        var input = new TimelineInput(TestData.Identity("Delete", new TestCaseLink("40", null)), new TimelineRun("run", null, null, null, null, null, "chromium", null, null, null, TestData.Start, 1), "recording.webm", new TimelineSize(1280, 800), steps, TestOutcome.Failed);

        var timeline = TerminalTimeline.Build(composition, input, offsetMs: 40, videoDurationMs: 100);

        timeline.Events.ShouldHaveSingleItem().Text.ShouldBe("sform account");
        timeline.Steps.Select(step => (step.CaseStep, step.StartMs, step.Outcome)).ShouldBe([(1, composition.StepStarts[0] + 40, "Passed"), (3, composition.StepStarts[1] + 40, "Failed")]);
        timeline.Steps[0].EndMs.ShouldBe(composition.StepStarts[1] + 40);
        timeline.Steps[0].Expected.ShouldBe("Its JSON");
        timeline.Steps[0].Events.Select(item => item.Kind).ShouldBe([CallText.ActionKind, CallText.VerificationKind]);
        timeline.Steps[1].Events.ShouldHaveSingleItem().StartMs.ShouldBe(composition.Events[^1].Event.StartMs + 40);
        timeline.Steps[1].EndMs.ShouldBe(composition.DurationMs + 40);
        timeline.Video.DurationMs.ShouldBe(Math.Round(composition.DurationMs + 40, 1));
        timeline.Test.Cases.ShouldHaveSingleItem().Id.ShouldBe("40");
    }
}
