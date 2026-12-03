using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Recording.Terminal;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording.Terminal;

public sealed class TerminalLogTests
{
    [Fact]
    public void Write_RecordsEveryCommandWithItsInputOutputAndChecks_InTheirOrder_Redacted()
    {
        var recorder = new TerminalRecorder();
        recorder.Run(new TerminalRun("sform account", [new TerminalLine(TimeSpan.FromMilliseconds(1200), "Signed in")], 0, TimeSpan.FromSeconds(1.3)));
        recorder.Step(new RecordedStep(1, 2, "Register in a terminal", null));
        recorder.Run(new TerminalRun(
            "sform account register",
            [new TerminalLine(TimeSpan.FromMilliseconds(500), "Name of your organization", "tty"), new TerminalLine(TimeSpan.FromMilliseconds(900), "! key secret-123 is weak", "err")],
            43,
            TimeSpan.FromSeconds(2),
            [new TerminalLine(TimeSpan.FromMilliseconds(700), "acme\r", "in"), new TerminalLine(TimeSpan.FromMilliseconds(800), "[Down]", "in"), new TerminalLine(TimeSpan.FromMilliseconds(850), "\u0003", "in")],
            "/work/test",
            ["SFORM_HOME", "STORYTELLER_API_KEY"]));
        recorder.Verification("sform exited with 43 (InteractionNeeded)", true);
        recorder.Verification("the output does not contain \"secret-123\"", false, "found secret-123");

        var log = TerminalLog.Write(recorder.Entries, "Register", new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero), text => (text ?? string.Empty).Replace("secret-123", "***", StringComparison.Ordinal));

        log.Split('\n').ShouldBe(
        [
            "# Register",
            "# Recorded 2026-12-03 10:00:00 UTC; times since each command started; known secrets are ***.",
            string.Empty,
            "$ sform account",
            "[  1.200 s out] Signed in",
            "exit 0 after 1.3 s",
            string.Empty,
            "== Step 2 · Register in a terminal ==",
            string.Empty,
            "$ sform account register",
            "  in /work/test",
            "  with SFORM_HOME, STORYTELLER_API_KEY",
            "[  0.500 s tty] Name of your organization",
            "[  0.700 s  in] acme⏎",
            "[  0.800 s  in] [Down]",
            "[  0.850 s  in] ^C",
            "[  0.900 s err] ! key *** is weak",
            "exit 43 after 2.0 s",
            "✔ sform exited with 43 (InteractionNeeded)",
            "✘ the output does not contain \"***\" — found ***",
            string.Empty,
        ]);
    }
}
