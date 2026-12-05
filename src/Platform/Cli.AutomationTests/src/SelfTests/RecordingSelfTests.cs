using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation.Runtime.Recording.Terminal;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// What a recording of a CLI test gets from the tests' own code, without a target: each finished run of the runner, and
// each assertion of SformResult as a verification (its sentence, whether it held, the first line of its failure).
[Category(CliCategories.SelfTest)]
public sealed class RecordingSelfTests
{
    [Test]
    public async Task Runner_ReportsEachFinishedRun_WithItsLinesAndCode()
    {
        var runs = new List<SformResult>();
        using var sandbox = new SelfTestSandbox(finished: runs.Add);

        await sandbox.RunAsync("--version");
        await sandbox.RunAsync("storytelr");

        await Assert.That(runs.Select(run => run.CommandLine)).IsEquivalentTo(["sform --version", "sform storytelr"]);
        await Assert.That(runs[0].Timeline.Count).IsGreaterThan(0);
        await Assert.That(runs[1].Exit).IsEqualTo(CliExit.InputParsing);
    }

    [Test]
    public async Task Runner_RecordsWhatTheTestSent_AndTheVariableNames()
    {
        var runs = new List<SformResult>();
        using var sandbox = new SelfTestSandbox(finished: runs.Add);

        await sandbox.Runner.RunAsync(["--version"], new SformRunOptions { Input = "typed\n" });

        var run = runs.Single();
        await Assert.That(run.Inputs.Select(input => input.Text)).IsEquivalentTo(["typed\n"]);
        await Assert.That(run.VariableNames).Contains("SFORM_HOME");
        await Assert.That(run.SformVariableNames).Contains("SFORM_HOME");
        await Assert.That(run.SformVariableNames).DoesNotContain("PATH");
    }

    [Test]
    public async Task Assertions_AreVerificationsOfTheRecording()
    {
        var verifications = new List<string>();
        using var sandbox = new SelfTestSandbox(verified: (sentence, held, failure) => verifications.Add($"{(held ? "✔" : "✘")} {sentence}{(failure is null ? string.Empty : $" | {failure}")}"));

        var help = (await sandbox.RunAsync("--help")).ShouldSucceed().ShouldContain("account").ShouldNotContain("Total mayhem");
        var unknown = (await sandbox.RunAsync("storytelr")).ShouldExitWith(CliExit.InputParsing);

        await Assert.That(() => help.ShouldHaveLine("no such line")).Throws<SformAssertionException>();
        await Assert.That(verifications).IsEquivalentTo(
        [
            "✔ sform succeeded (exit 0)",
            "✔ the standard output contains \"account\"",
            "✔ the standard output does not contain \"Total mayhem\"",
            "✔ sform exited with -1 (InputParsing)",
            "✘ the standard output has the line \"no such line\" | sform --help wrote no line 'no such line' to the standard output.",
        ]);
        await Assert.That(unknown.Exit).IsEqualTo(CliExit.InputParsing);
    }

    [Test]
    public async Task Recorder_ComposesTheRunsAndVerifications_OnItsClock()
    {
        var recorder = new TerminalRecorder();
        using var sandbox = new SelfTestSandbox(
            finished: result => recorder.Run(new TerminalRun(result.CommandLine, [.. result.Timeline.Select(line => new TerminalLine(line.At, line.Text))], result.ExitCode, result.Duration)),
            verified: (sentence, held, failure) => recorder.Verification(sentence, held, failure));

        (await sandbox.RunAsync("--version")).ShouldSucceed();
        var composition = TerminalComposer.Compose(recorder.Entries, new());

        var typed = string.Concat(composition.Cast.Where(item => item.Kind == "o" && item.Data.Length == 1).Select(item => item.Data));
        await Assert.That(typed).IsEqualTo("sform --version");
        await Assert.That(composition.Events.Select(item => item.Event.Kind)).IsEquivalentTo(["action", "verification"]);
        await Assert.That(composition.Events[1].Event.Caption).IsEqualTo("✔ sform succeeded (exit 0)");
    }
}
