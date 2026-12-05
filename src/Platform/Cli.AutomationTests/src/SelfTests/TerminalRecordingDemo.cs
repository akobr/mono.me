using System.IO.Abstractions;
using System.Text.Json;
using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Recording.Terminal;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Playwright;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// A whole terminal recording without a target, to look at: the real sform (its version, its help, a mistyped command),
// narrated with steps and checked by SformResult's assertions, composed, rendered in Playwright's local Chromium and
// written as a recording set (recording.cast, recording.webm, timeline.json, recording.vtt, chapters.vtt, recording.srt)
// into RECORDING_DEMO_OUTPUT (a folder of the temp directory by default). Explicit: it needs the installed Chromium and
// takes the video's length; a recorded CliTest does the same through its scope (TestScope.Terminal).
[Explicit]
[Category(CliCategories.SelfTest)]
public sealed class TerminalRecordingDemo
{
    [Test]
    public async Task RecordTheSformWithoutATarget()
    {
        var fileSystem = new FileSystem();
        var output = Environment.GetEnvironmentVariable("RECORDING_DEMO_OUTPUT")
            ?? fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "sform-recording-demo");
        fileSystem.Directory.CreateDirectory(output);

        var recorder = new TerminalRecorder();
        using var sandbox = new SelfTestSandbox(
            finished: result => recorder.Run(new TerminalRun(
                result.CommandLine,
                [.. result.Timeline.Select(line => new TerminalLine(line.At, line.Text, line.Stream == SformStream.StdErr ? "err" : "out"))],
                result.ExitCode,
                result.Duration,
                [.. result.Inputs.Select(input => new TerminalLine(input.At, input.Text, "in"))],
                result.WorkingDirectory,
                result.SformVariableNames)),
            verified: (sentence, held, failure) => recorder.Verification(sentence, held, failure));
        RecordedStep[] steps =
        [
            new(1, 1, "Print the version of sform", "A version number such as 1.2.3"),
            new(2, 2, "List the commands", "The help lists account and storyteller"),
            new(3, 3, "Mistype a command", "sform ends with the parse code -1 and suggests the command"),
        ];

        recorder.Step(steps[0]);
        (await sandbox.RunAsync("--version")).ShouldSucceed().ShouldMatch(new(@"\d+\.\d+"));
        recorder.Step(steps[1]);
        (await sandbox.RunAsync("--help")).ShouldSucceed().ShouldContain("account").ShouldContain("storyteller");
        recorder.Step(steps[2]);
        (await sandbox.RunAsync("storytelr")).ShouldExitWith(CliExit.InputParsing);

        var settings = new RecordingSettings();
        var composition = TerminalComposer.Compose(recorder.Entries, settings.Terminal);
        var startedAt = DateTimeOffset.UtcNow;
        await fileSystem.File.WriteAllTextAsync(fileSystem.Path.Combine(output, "recording.log"), TerminalLog.Write(recorder.Entries, "sform without a target", startedAt));
        await fileSystem.File.WriteAllTextAsync(fileSystem.Path.Combine(output, "recording.cast"), AsciicastWriter.Write(composition, settings.Terminal.Columns, settings.Terminal.Rows, "sform without a target", startedAt));

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        var video = fileSystem.Path.Combine(output, "recording.webm");
        var rendering = await TerminalRenderer.RenderAsync(browser, composition, settings, "sform without a target", video);

        var test = new TestIdentity("demo/RecordTheSformWithoutATarget", "RecordTheSformWithoutATarget", nameof(TerminalRecordingDemo), "RecordTheSformWithoutATarget", "42.Platform.Cli.AutomationTests", [], []);
        var run = new TimelineRun("demo", null, null, null, null, null, "chromium", null, Environment.OSVersion.ToString(), new TimelineSize(settings.Width, settings.Height), startedAt, 1);
        var input = new TimelineInput(test, run, "recording.webm", new TimelineSize(settings.Width, settings.Height), steps, TestOutcome.Passed);
        var timeline = TerminalTimeline.Build(composition, input, rendering.OffsetMs, rendering.DurationMs);
        await fileSystem.File.WriteAllTextAsync(fileSystem.Path.Combine(output, "timeline.json"), JsonSerializer.Serialize(timeline, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
        await fileSystem.File.WriteAllTextAsync(fileSystem.Path.Combine(output, "recording.vtt"), CaptionWriter.Captions(timeline, settings.MinCaptionMs));
        await fileSystem.File.WriteAllTextAsync(fileSystem.Path.Combine(output, "chapters.vtt"), CaptionWriter.Chapters(timeline));
        await fileSystem.File.WriteAllTextAsync(fileSystem.Path.Combine(output, "recording.srt"), CaptionWriter.Srt(timeline, settings.MinCaptionMs));

        Console.WriteLine($"The recording is in {output}: {Math.Round(rendering.DurationMs / 1000, 1)} s.");
        await Assert.That(fileSystem.File.Exists(video)).IsTrue();
    }
}
